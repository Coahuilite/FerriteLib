import fs from 'node:fs';
import path from 'node:path';
import crypto from 'node:crypto';
import { execFileSync, spawn } from 'node:child_process';

export const ENGINE_VERSION = '1.0.0';
export const DEFAULT_ARGV_UTF16_BUDGET = 24000;

export function parseCliArgs(argv) {
  const flags = Object.create(null);
  const positionals = [];
  for (let i = 0; i < argv.length; i += 1) {
    const token = argv[i];
    if (token === '--') {
      positionals.push(...argv.slice(i + 1));
      break;
    }
    if (token.startsWith('--')) {
      const eq = token.indexOf('=');
      if (eq > 2) {
        const key = token.slice(2, eq);
        const val = token.slice(eq + 1);
        appendFlag(flags, key, val);
      } else {
        const key = token.slice(2);
        const next = argv[i + 1];
        if (next !== undefined && !next.startsWith('--')) {
          appendFlag(flags, key, next);
          i += 1;
        } else {
          appendFlag(flags, key, true);
        }
      }
    } else {
      positionals.push(token);
    }
  }
  return { flags, positionals };
}

function appendFlag(flags, key, value) {
  if (!(key in flags)) {
    flags[key] = value;
  } else if (Array.isArray(flags[key])) {
    flags[key].push(value);
  } else {
    flags[key] = [flags[key], value];
  }
}

export function getStringFlag(flags, key, fallback = '') {
  const v = flags[key];
  if (v === undefined || v === true) return fallback;
  return Array.isArray(v) ? String(v[v.length - 1]) : String(v);
}

export function getBoolFlag(flags, key, fallback = false) {
  const v = flags[key];
  if (v === undefined) return fallback;
  if (typeof v === 'boolean') return v;
  const s = String(Array.isArray(v) ? v[v.length - 1] : v).trim().toLowerCase();
  return s === '1' || s === 'true' || s === 'yes';
}

export function getListFlag(flags, key) {
  const v = flags[key];
  if (v === undefined || v === true) return [];
  return Array.isArray(v) ? v.map(String) : [String(v)];
}

export function sha256Buffer(buf) {
  return crypto.createHash('sha256').update(buf).digest('hex');
}

export function sha256File(filePath) {
  return sha256Buffer(fs.readFileSync(filePath));
}

export function toPosixRel(rootDir, targetPath) {
  return path.relative(rootDir, targetPath).split(path.sep).join('/');
}

export function loadJson(filePath) {
  return JSON.parse(fs.readFileSync(filePath, 'utf8'));
}

export function writeJsonAtomicNew(filePath, obj) {
  fs.writeFileSync(filePath, `${JSON.stringify(obj, null, 2)}\n`, 'utf8');
}

export function estimateWindowsArgUtf16Length(arg) {
  const s = String(arg);
  if (s.length === 0) return 2;
  if (!/[\s"&|<>^()]/.test(s)) return s.length;
  let extra = 2;
  for (let i = 0; i < s.length; i += 1) {
    if (s[i] === '"' || s[i] === '\\') extra += 1;
  }
  return s.length + extra;
}

export function batchByUtf16Budget(fixedArgs, items, budget = DEFAULT_ARGV_UTF16_BUDGET) {
  let fixedLen = 64;
  for (const a of fixedArgs) fixedLen += estimateWindowsArgUtf16Length(a) + 1;
  if (fixedLen >= budget) {
    throw new Error(`Fixed arguments alone (${fixedLen} UTF-16 chars) exceed budget ${budget}.`);
  }
  const batches = [];
  let current = [];
  let currentLen = fixedLen;
  for (const item of items) {
    const itemLen = estimateWindowsArgUtf16Length(item) + 1;
    if (fixedLen + itemLen > budget) {
      throw new Error(`Single argument exceeds UTF-16 argv budget (${fixedLen + itemLen} > ${budget}): ${String(item).slice(0, 80)}`);
    }
    if (current.length > 0 && currentLen + itemLen > budget) {
      batches.push(current);
      current = [];
      currentLen = fixedLen;
    }
    current.push(item);
    currentLen += itemLen;
  }
  if (current.length > 0) batches.push(current);
  return batches;
}

export function runSync(command, args, options = {}) {
  const {
    cwd,
    env = process.env,
    timeoutMs = 120000,
    maxBuffer = 64 * 1024 * 1024,
    encoding = 'utf8',
  } = options;
  try {
    const stdout = execFileSync(command, args, {
      cwd,
      env,
      timeout: timeoutMs,
      maxBuffer,
      encoding,
      stdio: ['ignore', 'pipe', 'pipe'],
      windowsHide: true,
    });
    return { exitCode: 0, stdout, stderr: '', error: null };
  } catch (err) {
    if (err && typeof err.status === 'number') {
      return {
        exitCode: err.status,
        stdout: err.stdout ?? (encoding ? '' : Buffer.alloc(0)),
        stderr: err.stderr ?? (encoding ? '' : Buffer.alloc(0)),
        error: null,
      };
    }
    return {
      exitCode: -1,
      stdout: encoding ? '' : Buffer.alloc(0),
      stderr: err?.message ?? String(err),
      error: err,
    };
  }
}

export function spawnStreaming(command, args, options = {}) {
  const {
    cwd,
    env = process.env,
    onStdoutChunk = null,
    onStderrChunk = null,
    collectStdout = true,
    collectStderr = true,
  } = options;
  return new Promise((resolve) => {
    const child = spawn(command, args, {
      cwd,
      env,
      stdio: ['ignore', 'pipe', 'pipe'],
      windowsHide: true,
    });
    const outChunks = [];
    const errChunks = [];
    let settled = false;
    child.stdout.on('data', (chunk) => {
      if (onStdoutChunk) onStdoutChunk(chunk);
      if (collectStdout) outChunks.push(chunk);
    });
    child.stderr.on('data', (chunk) => {
      if (onStderrChunk) onStderrChunk(chunk);
      if (collectStderr) errChunks.push(chunk);
    });
    child.on('error', (error) => {
      if (settled) return;
      settled = true;
      resolve({
        exitCode: -1,
        stdout: Buffer.concat(outChunks),
        stderr: Buffer.concat(errChunks),
        error,
      });
    });
    child.on('close', (code) => {
      if (settled) return;
      settled = true;
      resolve({
        exitCode: typeof code === 'number' ? code : -1,
        stdout: Buffer.concat(outChunks),
        stderr: Buffer.concat(errChunks),
        error: null,
      });
    });
  });
}

export function resolveGitExe() {
  if (process.env.SCRIPT_ENGINE_GIT_EXE) return process.env.SCRIPT_ENGINE_GIT_EXE;
  return 'git';
}

export function runGitSync(repoRoot, args, options = {}) {
  const git = resolveGitExe();
  const fullArgs = ['--no-pager', '-C', repoRoot, ...args];
  return runSync(git, fullArgs, options);
}

export function spawnGitStreaming(repoRoot, args, options = {}) {
  const git = resolveGitExe();
  const fullArgs = ['--no-pager', '-C', repoRoot, ...args];
  return spawnStreaming(git, fullArgs, options);
}

let cachedPwsh7 = null;
export function findPwsh7() {
  if (cachedPwsh7) return cachedPwsh7;
  const candidates = [];
  if (process.env.SCRIPT_ENGINE_PWSH7) candidates.push(process.env.SCRIPT_ENGINE_PWSH7);
  if (process.platform === 'win32') {
    candidates.push('pwsh.exe', 'pwsh');
  } else {
    candidates.push('pwsh', 'pwsh.exe');
  }
  for (const candidate of candidates) {
    const probe = runSync(candidate, ['-NoProfile', '-NonInteractive', '-Command', '$PSVersionTable.PSVersion.Major'], {
      timeoutMs: 15000,
    });
    if (probe.exitCode === 0) {
      const major = Number.parseInt(String(probe.stdout).trim(), 10);
      if (Number.isFinite(major) && major >= 7) {
        cachedPwsh7 = candidate;
        return candidate;
      }
    }
  }
  throw new Error('PowerShell 7+ (pwsh) is required for this probe and was not found; Windows PowerShell 5.x is forbidden.');
}

export function isWindowsHost() {
  return process.platform === 'win32';
}

export function normalizeComparePath(p) {
  const resolved = path.resolve(p);
  return isWindowsHost() ? resolved.toLowerCase() : resolved;
}

export function isChildPath(parentDir, candidatePath) {
  const parent = normalizeComparePath(parentDir);
  const child = normalizeComparePath(candidatePath);
  const rel = path.relative(parent, child);
  return rel !== '' && !rel.startsWith('..') && !path.isAbsolute(rel);
}

export function getVolumeRoot(p) {
  const root = path.parse(path.resolve(p)).root;
  return isWindowsHost() ? root.toLowerCase() : root;
}
