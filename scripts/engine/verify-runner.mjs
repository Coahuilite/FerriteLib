import fs from 'node:fs';
import path from 'node:path';
import crypto from 'node:crypto';
import { createExclusiveLogDirectory } from './dist-stage.mjs';
import { runGitSync, sha256Buffer, sha256File } from './runtime.mjs';

const SENSITIVE_OUTBOUND_RE = [
  /(?<![A-Za-z0-9/:\\])[A-Za-z]:[\\/]{1,2}/,
  /(?<![A-Za-z0-9/:])\/ho(?:me)\/[A-Za-z0-9._-]+/,
  /ghp_[A-Za-z0-9]{36}/,
  /github_pat_[A-Za-z0-9_]{20,}/,
  /sk-[A-Za-z0-9]{20,}/,
];

function classifyError(message) {
  const m = String(message || '');
  if (/restore|nuget/i.test(m)) return 'restore-error';
  if (/build|msbuild|compile/i.test(m)) return 'build-error';
  if (/privacy|anonym/i.test(m)) return 'privacy-error';
  if (/carrier|identity|stamp|version/i.test(m)) return 'identity-error';
  if (/license/i.test(m)) return 'license-error';
  return 'check-failed';
}

export class VerifyRunner {
  constructor(options) {
    this.repoRoot = path.resolve(options.repoRoot);
    this.ciMode = Boolean(options.ciMode || process.env.GITHUB_ACTIONS === 'true');
    this.style = options.style || 'fl';
    this.defaultLogSubdir = options.defaultLogSubdir || (this.style === 'us' ? 'dist/verify' : 'dist/verification');
    const stamp = `${new Date().toISOString().replace(/[-:T]/g, '').slice(0, 15)}-${crypto.randomBytes(4).toString('hex')}`;
    const targetLogDir = options.logDirectory
      ? path.resolve(this.repoRoot, options.logDirectory)
      : path.join(this.repoRoot, this.defaultLogSubdir, stamp);
    this.logsDir = createExclusiveLogDirectory(this.repoRoot, targetLogDir);
    this.startedAt = Date.now();
    this.groups = [];
    this.gateResults = [];
    this.failed = 0;
    this.meta = { ...(options.meta || {}) };

    const headRes = runGitSync(this.repoRoot, ['rev-parse', 'HEAD']);
    this.sourceHead = headRes.exitCode === 0 ? String(headRes.stdout).trim() : 'unknown';
    const stRes = runGitSync(this.repoRoot, ['status', '--porcelain=v1']);
    this.sourceChanges = stRes.exitCode === 0
      ? String(stRes.stdout).split(/\r?\n/).filter(Boolean)
      : [];
  }

  writeSummary(extra = {}) {
    const summary = {
      source_head: this.sourceHead,
      source_changes: this.sourceChanges,
      source_dirty: this.sourceChanges.length > 0,
      runtime: `node ${process.version}`,
      elapsed_ms: Date.now() - this.startedAt,
      failures: this.failed,
      groups: this.groups,
      ...this.meta,
      ...extra,
    };
    fs.writeFileSync(path.join(this.logsDir, 'summary.json'), `${JSON.stringify(summary, null, 2)}\n`, 'utf8');
    return summary;
  }

  async runCheck({
    id = null,
    name,
    retryHint = '',
    configuration = 'n/a',
    ready = true,
    actionDescription = '',
    continueAfterFailure = false,
    fn,
  }) {
    const index = id ?? (this.groups.length + 1);
    const safeName = name.replace(/[^A-Za-z0-9]+/g, '-').replace(/^-|-$/g, '').slice(0, 64);
    const logFileName = this.style === 'us'
      ? `gate-${String(index).padStart(2, '0')}.log`
      : `${String(index).padStart(2, '0')}-${safeName}.log`;
    const logPath = path.join(this.logsDir, logFileName);
    const startedUtc = new Date().toISOString();
    const t0 = Date.now();
    let status = 'PASS';
    let exitCode = 0;
    let errorClass = null;
    const outputChunks = [];

    if (!ready) {
      status = 'BLOCKED';
      exitCode = null;
      outputChunks.push('Not executed: required prerequisite group failed.\n');
    } else {
      try {
        const res = await fn({
          logPath,
          writeLog: (line) => outputChunks.push(`${line}\n`),
        });
        if (res && typeof res.exitCode === 'number' && res.exitCode !== 0) {
          status = 'FAIL';
          exitCode = res.exitCode;
          errorClass = classifyError(res.message || name);
          if (res.output) outputChunks.push(`${res.output}\n`);
          if (res.message) outputChunks.push(`${res.message}\n`);
        } else if (res && res.output) {
          outputChunks.push(`${res.output}\n`);
        }
      } catch (err) {
        status = 'FAIL';
        exitCode = 1;
        errorClass = classifyError(err?.message || name);
        outputChunks.push(`${err?.stack || err?.message || String(err)}\n`);
      }
    }

    const elapsedMs = Date.now() - t0;
    fs.writeFileSync(logPath, outputChunks.join(''), 'utf8');
    if (status !== 'PASS') this.failed += 1;
    this.gateResults.push(`${name}=${status}`);
    this.groups.push({
      id: index,
      name,
      status,
      exit: exitCode,
      error_class: errorClass,
      configuration,
      source_head: this.sourceHead,
      started_utc: startedUtc,
      elapsed_ms: elapsedMs,
      action: ready ? actionDescription : null,
      retry_hint: retryHint,
      log: logFileName,
    });
    this.writeSummary();

    if (this.ciMode) {
      // CI stdout uses structured projection only: never print raw log tails or local absolute paths.
      console.log(`[${status}] gate=${index} name="${name}" exit=${exitCode ?? 'n/a'} elapsed_ms=${elapsedMs}${errorClass ? ` class=${errorClass}` : ''}`);
    } else {
      console.log(`[${status}] ${name} (${elapsedMs} ms) -> ${logPath}`);
      if (status === 'FAIL') {
        const lines = outputChunks.join('').split(/\r?\n/).filter(Boolean);
        for (const tailLine of lines.slice(-12)) console.log(`    ${tailLine}`);
        if (retryHint) console.log(`  [hint] retry: ${retryHint}`);
      }
    }

    if (status === 'FAIL' && !continueAfterFailure && this.style === 'us') {
      throw new Error(`Gate ${index} (${name}) failed (exit ${exitCode}; class=${errorClass}). Full log retained locally.`);
    }
    return status === 'PASS';
  }

  writeCiProjection(projectionDir, extraReceipts = {}) {
    const absProj = createExclusiveLogDirectory(this.repoRoot, projectionDir);
    const projectedSummary = {
      source_head: this.sourceHead,
      source_dirty: this.sourceChanges.length > 0,
      runtime: `node ${process.version}`,
      elapsed_ms: Date.now() - this.startedAt,
      failures: this.failed,
      groups: this.groups.map((g) => ({
        id: g.id,
        name: g.name,
        status: g.status,
        exit: g.exit,
        error_class: g.error_class,
        configuration: g.configuration,
        elapsed_ms: g.elapsed_ms,
      })),
    };
    const allowedFiles = new Map();
    allowedFiles.set('ci-summary.json', `${JSON.stringify(projectedSummary, null, 2)}\n`);
    for (const [fileName, obj] of Object.entries(extraReceipts)) {
      if (!/^[A-Za-z0-9._-]+\.json$/.test(fileName)) {
        throw new Error(`Refusing non-allowlisted CI projection filename: ${fileName}`);
      }
      allowedFiles.set(fileName, `${JSON.stringify(obj, null, 2)}\n`);
    }

    for (const [fileName, content] of allowedFiles.entries()) {
      for (const re of SENSITIVE_OUTBOUND_RE) {
        if (re.test(content)) {
          throw new Error(`CI outbound projection blocked: sensitive pattern matched in ${fileName}.`);
        }
      }
      fs.writeFileSync(path.join(absProj, fileName), content, 'utf8');
    }

    const actualFiles = fs.readdirSync(absProj).sort();
    const expectedFiles = [...allowedFiles.keys()].sort();
    if (JSON.stringify(actualFiles) !== JSON.stringify(expectedFiles)) {
      throw new Error(`CI projection closed-set mismatch: actual=${actualFiles.join(',')} expected=${expectedFiles.join(',')}`);
    }
    return { projectionDir: absProj, files: actualFiles, verified: true };
  }
}

export function formatEvidenceFooter({
  repoRoot,
  generatorPath,
  configuration,
  subject,
  command,
  exitCode,
  gates = [],
  pinPaths = [],
  artifactPaths = [],
  carrierPaths = [],
  recomputed = false,
  ranAtHead = '',
}) {
  const absRoot = path.resolve(repoRoot);
  const fingerprint = (rel) => {
    const full = path.join(absRoot, rel);
    if (!fs.existsSync(full)) return `${rel} (missing)`;
    const st = fs.statSync(full);
    return `${rel} sha256=${sha256File(full).toUpperCase()} bytes=${st.size} mtime=${st.mtime.toISOString()}`;
  };
  const headRes = runGitSync(absRoot, ['rev-parse', 'HEAD']);
  const head = headRes.exitCode === 0 ? String(headRes.stdout).trim() : 'unknown';
  const stRes = runGitSync(absRoot, ['status', '--porcelain=v1']);
  const dirty = stRes.exitCode === 0 ? String(stRes.stdout).split(/\r?\n/).filter(Boolean).join(';') : '';
  const genHash = sha256File(generatorPath).toUpperCase();
  const batchHash = sha256Buffer(Buffer.from(`${subject}|${command}|${configuration}|${exitCode}|${head}|${dirty}`, 'utf8')).toUpperCase();

  const lines = [];
  lines.push(recomputed ? '--- M6 FOOTER (recomputed, not recorded at run time) ---' : '--- M6 FOOTER ---');
  lines.push(`# generator: sha256=${genHash}`);
  lines.push(`# batch: sha256=${batchHash}`);
  if (subject) lines.push(`subject: ${subject}`);
  lines.push(`run: ${command}`);
  lines.push(`exit: ${exitCode}`);
  lines.push(`git HEAD: ${head}`);
  lines.push(`git dirty: ${dirty}`);
  if (ranAtHead) lines.push(`# HEAD at run time (supplied): ${ranAtHead}`);
  if (artifactPaths.length > 0) {
    lines.push(`# artifacts (derived from configuration: ${configuration}):`);
    for (const a of artifactPaths) lines.push(`  ${fingerprint(a)}`);
  }
  if (carrierPaths.length > 0) {
    lines.push('# carriers (hash + mtime pairs):');
    for (const c of carrierPaths) lines.push(`  ${fingerprint(c)}`);
  }
  if (gates.length > 0) {
    lines.push('# gates / lanes:');
    for (const g of gates) lines.push(`  ${g}`);
  }
  if (pinPaths.length > 0) {
    lines.push('# pin carriers:');
    for (const p of [...new Set(pinPaths)]) lines.push(`  ${fingerprint(p)}`);
  }
  return lines.join('\n');
}
