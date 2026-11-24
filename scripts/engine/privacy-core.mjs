import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import zlib from 'node:zlib';
import {
  batchByUtf16Budget,
  DEFAULT_ARGV_UTF16_BUDGET,
  runGitSync,
  spawnGitStreaming,
} from './runtime.mjs';

const BS = String.fromCharCode(92);
const PATH_PATTERN_ERE = '(^|[^A-Za-z0-9/:\\\\])[A-Za-z]:[\\\\/]{1,2}';
export const PATH_PATTERN_JS = /(?<![A-Za-z0-9/:\\])[A-Za-z]:[\\/]{1,2}/;
const UNC_COMPONENT = `[^\\]\\[(){}\\s${BS}${BS}/"'|<>?*:;=,+]+`;
const UNC_COMPONENT_ERE = `[^][(){}[:space:]${BS}${BS}/"'|<>?*:;=,+]+`;
const UNC_PATTERN_ERE = `(${BS.repeat(4)}${UNC_COMPONENT_ERE}[${BS}/]${UNC_COMPONENT_ERE}|${BS.repeat(4)}[?.]${BS.repeat(2)}(UNC${BS.repeat(2)}|[A-Za-z]:))`;
export const UNC_PATTERN_JS = new RegExp(`(${BS.repeat(4)}${UNC_COMPONENT}[${BS}${BS}/]${UNC_COMPONENT}|${BS.repeat(4)}[?.]${BS.repeat(2)}(UNC${BS.repeat(2)}|[A-Za-z]:))`);
const POSIX_HOME_ERE = `(^|[^A-Za-z0-9/:])/ho` + `me/[A-Za-z0-9._-]+`;
export const POSIX_HOME_JS = new RegExp(`(?<![A-Za-z0-9/:])/ho` + `me/[A-Za-z0-9._-]+`);
const EMAIL_ERE = '[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\\.[A-Za-z]{2,}';
export const EMAIL_JS = /[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}/g;
const PUBLISHED_ID_ERE = '<PublishedFileId>[0-9]+';
export const PUBLISHED_ID_JS = /<PublishedFileId>[0-9]+/;
const BINARY_EXT_RE = /\.(dll|png|jpg|jpeg|gif|tga|bmp|zip|pdb|ttf|otf|mp3|ogg|wav)$/i;
const NOREPLY_RE = /^[^<]+ <[0-9]+\+[^@]+@users\.noreply\.github\.com>$/;
const BOT_RE = /^GitHub <noreply@github\.com>$/;
export const ALLOWED_EMAIL_RE = /^(?:noreply@github\.com|[^@]+@(?:users\.noreply\.github\.com|example\.(?:com|org|net)|localhost|w3\.org))$/i;

export const CRED_PATTERNS = [
  ['github-classic-pat', 'ghp_[A-Za-z0-9]{36}', /ghp_[A-Za-z0-9]{36}/],
  ['github-fine-grained', 'github_pat_[A-Za-z0-9_]{20,}', /github_pat_[A-Za-z0-9_]{20,}/],
  ['openai-style-key', '(^|[^A-Za-z0-9_-])sk-[A-Za-z0-9_-]{20,}', /(?<![A-Za-z0-9_-])sk-[A-Za-z0-9_-]{20,}/],
  ['aws-access-key', '(AKIA|ASIA)[0-9A-Z]{16}', /(?:AKIA|ASIA)[0-9A-Z]{16}/],
  ['private-key-block', `${'-----'}BEGIN ([A-Z0-9]+ )*PRIVATE KEY-----`, new RegExp(`${'-----'}BEGIN ([A-Z0-9]+ )*PRIVATE KEY-----`)],
];

export function resolveRuntimeIdentity() {
  let username = process.env.USERNAME?.trim() || process.env.USER?.trim() || '';
  let usernameSource = username ? 'env' : '';
  if (!username) {
    try {
      username = os.userInfo().username?.trim() || '';
      if (username) usernameSource = 'os.userInfo';
    } catch {}
  }
  if (!username) {
    const profile = process.platform === 'win32' ? process.env.USERPROFILE : process.env.HOME;
    const base = profile && path.isAbsolute(profile) ? path.basename(profile).trim() : '';
    if (base) {
      username = base;
      usernameSource = 'profile-basename';
    }
  }
  let hostname = process.env.COMPUTERNAME?.trim() || '';
  if (!hostname) {
    try {
      hostname = os.hostname()?.trim() || '';
    } catch {}
  }
  if (!username || !hostname) {
    throw new Error('Cannot determine the effective runtime identities (username/hostname).');
  }
  return { username, hostname, usernameSource };
}

function splitNul(buf) {
  const text = Buffer.isBuffer(buf) ? buf.toString('utf8') : String(buf);
  return text.split('\0').filter((s) => s.length > 0);
}

function escapeRegex(s) {
  return s.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
}

const PNG_SIG = Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]);

export function extractPngMetadataChunks(bytes) {
  const texts = [];
  const names = [];
  const parseErrors = [];
  if (!Buffer.isBuffer(bytes) || bytes.length < 8 || !bytes.subarray(0, 8).equals(PNG_SIG)) {
    parseErrors.push('invalid PNG signature');
    return { text: '', names, parseErrors };
  }
  let i = 8;
  let sawIend = false;
  while (i < bytes.length) {
    if (i + 12 > bytes.length) {
      parseErrors.push(`truncated PNG chunk header at offset ${i}`);
      break;
    }
    const len = bytes.readUInt32BE(i);
    if (len > bytes.length - i - 12) {
      const rawType = bytes.subarray(i + 4, i + 8).toString('ascii');
      parseErrors.push(`truncated PNG chunk '${rawType}' at offset ${i}`);
      break;
    }
    const type = bytes.subarray(i + 4, i + 8).toString('ascii');
    const data = bytes.subarray(i + 8, i + 8 + len);
    if (type === 'tEXt') {
      names.push(type);
      texts.push(`${type}: ${data.toString('latin1')}`);
    } else if (type === 'zTXt') {
      names.push(type);
      const nul = data.indexOf(0);
      if (nul < 0 || nul + 2 > data.length || data[nul + 1] !== 0) {
        parseErrors.push('malformed zTXt chunk');
        texts.push(`${type}: ${data.toString('latin1')}`);
      } else {
        const keyword = data.subarray(0, nul).toString('latin1');
        try {
          texts.push(`${type}: ${keyword}\0${zlib.inflateSync(data.subarray(nul + 2)).toString('latin1')}`);
        } catch {
          parseErrors.push('unreadable zTXt compressed stream');
        }
      }
    } else if (type === 'iTXt') {
      names.push(type);
      const nul1 = data.indexOf(0);
      const compFlag = nul1 >= 0 && nul1 + 2 < data.length ? data[nul1 + 1] : -1;
      const compMethod = nul1 >= 0 && nul1 + 2 < data.length ? data[nul1 + 2] : -1;
      const nul2 = nul1 >= 0 ? data.indexOf(0, nul1 + 3) : -1;
      const nul3 = nul2 >= 0 ? data.indexOf(0, nul2 + 1) : -1;
      if (nul3 < 0 || (compFlag !== 0 && compFlag !== 1)) {
        parseErrors.push('malformed iTXt chunk');
        texts.push(`${type}: ${data.toString('utf8')}`);
      } else {
        const header = data.subarray(0, nul3 + 1).toString('utf8');
        const payload = data.subarray(nul3 + 1);
        if (compFlag === 1) {
          if (compMethod !== 0) {
            parseErrors.push(`unsupported iTXt compression method ${compMethod}`);
          } else {
            try {
              texts.push(`${type}: ${header}\n${zlib.inflateSync(payload).toString('utf8')}`);
            } catch {
              parseErrors.push('unreadable iTXt compressed stream');
            }
          }
        } else {
          texts.push(`${type}: ${header}\n${payload.toString('utf8')}`);
        }
      }
    } else if (type === 'eXIf' || type === 'caBX') {
      names.push(type);
      const extracted = extractPrintableStrings(data, 4).join('\n');
      if (extracted) texts.push(`${type}: ${extracted}`);
    }
    i += 12 + len;
    if (type === 'IEND') {
      sawIend = true;
      break;
    }
  }
  if (!sawIend && parseErrors.length === 0) {
    parseErrors.push('missing PNG IEND terminator');
  }
  return { text: texts.join('\n'), names, parseErrors };
}

export function extractPrintableStrings(bytes, minLen = 6) {
  const out = [];
  let run = '';
  for (let i = 0; i < bytes.length; i += 1) {
    const b = bytes[i];
    if (b >= 32 && b <= 126) {
      run += String.fromCharCode(b);
    } else {
      if (run.length >= minLen) out.push(run);
      run = '';
    }
  }
  if (run.length >= minLen) out.push(run);

  for (const startOffset of [0, 1]) {
    run = '';
    for (let i = startOffset; i + 1 < bytes.length; i += 2) {
      const lo = bytes[i];
      const hi = bytes[i + 1];
      if (hi === 0 && lo >= 32 && lo <= 126) {
        run += String.fromCharCode(lo);
      } else {
        if (run.length >= minLen) out.push(run);
        run = '';
      }
    }
    if (run.length >= minLen) out.push(run);
  }
  return out;
}

export function scanBinaryBufferForPrivacy(bytes, fileLabel, isPng) {
  const hits = [];
  const regions = [];
  if (isPng) {
    const meta = extractPngMetadataChunks(bytes);
    if (meta.parseErrors.length > 0) {
      hits.push(`${fileLabel}: unreadable PNG metadata (${meta.parseErrors.join('; ')})`);
    }
    if (meta.text) regions.push(meta.text);
  } else {
    const strings = extractPrintableStrings(bytes, 6);
    if (strings.length > 0) regions.push(strings.join('\n'));
  }
  const combined = regions.join('\n');
  if (!combined) return hits;

  const checks = [
    ['personal-path', PATH_PATTERN_JS],
    ['unc-path', UNC_PATTERN_JS],
    ['posix-home', POSIX_HOME_JS],
    ['published-file-id-value', PUBLISHED_ID_JS],
    ...CRED_PATTERNS.map(([label, , re]) => [`credential '${label}'`, re]),
  ];
  for (const [label, re] of checks) {
    if (re.test(combined)) {
      hits.push(`${fileLabel}: ${label}`);
    }
  }
  const emailMatches = combined.match(EMAIL_JS) || [];
  if (emailMatches.some((email) => !ALLOWED_EMAIL_RE.test(email))) {
    hits.push(`${fileLabel}: non-placeholder email (value withheld)`);
  }
  return hits;
}

function checkBadFilename(repoPath, filenamePolicy) {
  if (filenamePolicy === 'path-component') {
    if (/[A-Za-z]:/.test(repoPath) || /\\\\/.test(repoPath)) return true;
    const parts = repoPath.split(/[\\/]/);
    for (const part of parts) {
      if (/^(users?|workspace)$/i.test(part)) return true;
    }
    return false;
  }
  return (
    /[A-Za-z]:/.test(repoPath)
    || /(^|\/)users?\//i.test(repoPath)
    || /workspace/i.test(repoPath)
    || /\\\\/.test(repoPath)
  );
}

async function runBatchedGitGrep(repoRoot, fixedArgs, items, budget = DEFAULT_ARGV_UTF16_BUDGET) {
  const allBufs = [];
  if (items === null) {
    const res = await spawnGitStreaming(repoRoot, fixedArgs);
    if (res.error) throw new Error(`git spawn error: ${res.error.message}`);
    if (res.exitCode !== 0 && res.exitCode !== 1) {
      throw new Error(`git grep failed (exit ${res.exitCode}): ${res.stderr.toString('utf8').trim()}`);
    }
    if (res.exitCode === 0) allBufs.push(res.stdout);
    return Buffer.concat(allBufs);
  }
  const batches = batchByUtf16Budget(fixedArgs, items, budget);
  for (const batch of batches) {
    const res = await spawnGitStreaming(repoRoot, [...fixedArgs, ...batch]);
    if (res.error) throw new Error(`git spawn error: ${res.error.message}`);
    if (res.exitCode !== 0 && res.exitCode !== 1) {
      throw new Error(`git grep batch failed (exit ${res.exitCode}): ${res.stderr.toString('utf8').trim()}`);
    }
    if (res.exitCode === 0) allBufs.push(res.stdout);
  }
  return Buffer.concat(allBufs);
}

function loadCandidateList(repoRoot, candidateListPath) {
  const raw = fs.readFileSync(candidateListPath, 'utf8');
  const candidates = raw.split(/\r?\n/).map((l) => l.trim()).filter(Boolean);
  if (candidates.length === 0) throw new Error('Candidate list is empty.');
  const absRoot = path.resolve(repoRoot);
  for (const rel of candidates) {
    if (path.isAbsolute(rel)) {
      throw new Error(`Candidate list contains rooted path: ${rel}`);
    }
    const full = path.resolve(absRoot, rel);
    const relCheck = path.relative(absRoot, full);
    if (relCheck.startsWith('..') || path.isAbsolute(relCheck)) {
      throw new Error(`Candidate list escapes repo root: ${rel}`);
    }
    if (/(^|[\\/])(dist|bin|obj|\.git)([\\/]|$)/i.test(rel) || /\.local\.(props|psd1)$/i.test(rel)) {
      throw new Error(`Candidate list contains private/ignored path: ${rel}`);
    }
    if (!fs.existsSync(full) || !fs.statSync(full).isFile()) {
      throw new Error(`Candidate list contains missing or non-file path: ${rel}`);
    }
  }
  return candidates;
}

function loadHistoryExceptions(repoRoot, exceptionsRelPath, failures) {
  if (!exceptionsRelPath) return { enabled: false, map: new Map() };
  const full = path.resolve(repoRoot, exceptionsRelPath);
  if (!fs.existsSync(full)) {
    failures.push(`history-exception ledger missing: ${exceptionsRelPath}`);
    return { enabled: true, map: new Map() };
  }
  let parsed;
  try {
    parsed = JSON.parse(fs.readFileSync(full, 'utf8'));
  } catch (err) {
    failures.push(`history-exception ledger cannot be parsed (${exceptionsRelPath}): ${err.message}`);
    return { enabled: true, map: new Map() };
  }
  if (!parsed || !Array.isArray(parsed.exceptions)) {
    failures.push(`history-exception ledger missing exceptions array: ${exceptionsRelPath}`);
    return { enabled: true, map: new Map() };
  }
  const map = new Map();
  for (let i = 0; i < parsed.exceptions.length; i += 1) {
    const e = parsed.exceptions[i];
    if (!e || typeof e.blob !== 'string' || !/^[0-9a-f]{40}$/.test(e.blob)
      || typeof e.path !== 'string' || !e.path
      || typeof e.pattern !== 'string' || !e.pattern) {
      failures.push(`history-exception ledger has malformed entry #${i}: ${exceptionsRelPath}`);
      continue;
    }
    const key = `${e.blob}\0${e.path}\0${e.pattern}`;
    map.set(key, e);
  }
  return { enabled: true, map };
}

export async function runPrivacyAudit(options) {
  const {
    repoRoot,
    policy = {},
    fullHistory = false,
    prePush = false,
    staged = false,
    candidateList = '',
    log = (msg) => console.log(msg),
  } = options;

  const absRoot = path.resolve(repoRoot);
  if (candidateList && (staged || fullHistory || prePush)) {
    throw new Error('CandidateList is pre-Git content review only.');
  }
  if (staged && (fullHistory || prePush)) {
    throw new Error('Run staged and post-commit/history review separately.');
  }

  const filenamePolicy = policy.filenamePolicy || 'substring';
  const acceptedAutomationIdentities = new Set(policy.acceptedAutomationIdentities || []);
  const historyExceptionsFile = policy.historyExceptionsFile || null;
  const requireStagedCleanMatch = Boolean(policy.requireStagedCleanMatch);
  const requireRemoteOnPrePush = policy.requireRemoteOnPrePush !== false;
  const requirePrePushMainBranch = policy.requirePrePushMainBranch !== false;

  const failures = [];
  const knownHits = [];
  const candidates = candidateList ? loadCandidateList(absRoot, candidateList) : null;
  if (!candidates && !fs.existsSync(path.join(absRoot, '.git'))) {
    throw new Error('No Git repository here. Use --candidate-list before git init.');
  }

  // Resolve tracked / staged / candidate file list.
  let allFiles = [];
  if (candidates) {
    allFiles = [...candidates];
  } else if (staged) {
    const ls = runGitSync(absRoot, ['ls-files', '-z', '--cached']);
    if (ls.exitCode !== 0) throw new Error(`git ls-files --cached failed: ${ls.stderr}`);
    allFiles = splitNul(ls.stdout);
    if (allFiles.length === 0) {
      failures.push('staged mode: Git index is empty.');
    }
    if (requireStagedCleanMatch) {
      const diff = runGitSync(absRoot, ['diff', '--name-only']);
      if (diff.exitCode !== 0) throw new Error(`git diff failed: ${diff.stderr}`);
      const unstaged = String(diff.stdout).split(/\r?\n/).map((s) => s.trim()).filter(Boolean);
      if (unstaged.length > 0) {
        failures.push(`staged mode: tracked working tree differs from index (${unstaged.length} file(s)): ${unstaged.slice(0, 5).join(', ')}`);
      }
    }
  } else {
    const ls = runGitSync(absRoot, ['ls-files', '-z']);
    if (ls.exitCode !== 0) throw new Error(`git ls-files failed: ${ls.stderr}`);
    allFiles = splitNul(ls.stdout);
  }

  const ledger = loadHistoryExceptions(absRoot, historyExceptionsFile, failures);

  // ---- Vector 1: Content & filenames ----
  const v1Checks = [
    ['personal-path', PATH_PATTERN_ERE],
    ['unc-path', UNC_PATTERN_ERE],
    ['posix-home', POSIX_HOME_ERE],
    ['published-file-id-value', PUBLISHED_ID_ERE],
    ...CRED_PATTERNS.map(([label, ere]) => [`credential '${label}'`, ere]),
  ];

  const baseGrepArgs = candidates
    ? ['grep', '--no-index', '-l', '-z', '-I', '-E']
    : staged
      ? ['grep', '--cached', '-l', '-z', '-I', '-E']
      : ['grep', '-l', '-z', '-I', '-E'];

  for (const [label, ere] of v1Checks) {
    const args = [...baseGrepArgs, '-e', ere];
    const buf = candidates
      ? await runBatchedGitGrep(absRoot, [...args, '--'], candidates)
      : await runBatchedGitGrep(absRoot, args, null);
    const hits = splitNul(buf);
    if (hits.length > 0) {
      failures.push(`vector1 ${label} (${hits.length} file(s)): ${hits.join(', ')}`);
    }
  }

  // Vector 1 line-level email filtering (distinct from -l filename hits).
  const emailArgs = candidates
    ? ['grep', '--no-index', '-n', '-z', '-I', '-E', '-e', EMAIL_ERE]
    : staged
      ? ['grep', '--cached', '-n', '-z', '-I', '-E', '-e', EMAIL_ERE]
      : ['grep', '-n', '-z', '-I', '-E', '-e', EMAIL_ERE];
  const emailBuf = candidates
    ? await runBatchedGitGrep(absRoot, [...emailArgs, '--'], candidates)
    : await runBatchedGitGrep(absRoot, emailArgs, null);
  if (emailBuf.length > 0) {
    const badEmailFiles = new Set();
    const lines = emailBuf.toString('utf8').split(/\r?\n/).filter(Boolean);
    for (const line of lines) {
      const firstNul = line.indexOf('\0');
      if (firstNul <= 0) continue;
      const filePart = line.slice(0, firstNul);
      const rest = line.slice(firstNul + 1);
      const secondNul = rest.indexOf('\0');
      const content = secondNul >= 0 ? rest.slice(secondNul + 1) : rest;
      const matches = content.match(EMAIL_JS) || [];
      for (const email of matches) {
        if (!ALLOWED_EMAIL_RE.test(email)) {
          badEmailFiles.add(filePart);
        }
      }
    }
    if (badEmailFiles.size > 0) {
      failures.push(`vector1 non-placeholder email (${badEmailFiles.size} file(s)): ${[...badEmailFiles].sort().join(', ')}`);
    }
  }

  // Tracked filenames check
  const badNames = allFiles.filter((f) => checkBadFilename(f, filenamePolicy));
  if (badNames.length > 0) {
    failures.push(`vector1 forbidden filename(s) (${badNames.length}): ${badNames.join(', ')}`);
  }
  const pfidFiles = allFiles.filter((f) => /(^|\/)PublishedFileId\.txt$/i.test(f));
  if (pfidFiles.length > 0) {
    failures.push(`vector1 tracked PublishedFileId.txt: ${pfidFiles.join(', ')}`);
  }
  log(`vector1 (${candidates ? 'candidate-list' : staged ? 'staged' : 'working-tree'}): ${allFiles.length} file(s) scanned`);

  // ---- Vector 2: Commit/tag messages & identities ----
  if (!candidates && !staged) {
    const msgRes = await spawnGitStreaming(absRoot, ['log', '--all', '--format=%B']);
    if (msgRes.exitCode !== 0) throw new Error(`git log messages failed: ${msgRes.stderr.toString('utf8')}`);
    const tagRes = await spawnGitStreaming(absRoot, ['for-each-ref', '--format=%(contents)', 'refs/tags']);
    if (tagRes.exitCode !== 0) throw new Error(`git for-each-ref tags failed: ${tagRes.stderr.toString('utf8')}`);
    const messageText = `${msgRes.stdout.toString('utf8')}\n${tagRes.stdout.toString('utf8')}`;
    const v2Checks = [
      ['personal-path', PATH_PATTERN_JS],
      ['unc-path', UNC_PATTERN_JS],
      ['posix-home', POSIX_HOME_JS],
      ['published-file-id-value', PUBLISHED_ID_JS],
      ...CRED_PATTERNS.map(([label, , re]) => [`credential '${label}'`, re]),
    ];
    for (const [label, re] of v2Checks) {
      if (re.test(messageText)) {
        failures.push(`vector2 commit/tag messages hit ${label} (matched content withheld; inspect locally)`);
      }
    }
    log('vector2 (commit/tag messages): scanned');

    const aRes = await spawnGitStreaming(absRoot, ['log', '--all', '--format=%an <%ae>']);
    const cRes = await spawnGitStreaming(absRoot, ['log', '--all', '--format=%cn <%ce>']);
    if (aRes.exitCode !== 0 || cRes.exitCode !== 0) {
      throw new Error('git log identity scan failed.');
    }
    const idSet = new Set(
      `${aRes.stdout.toString('utf8')}\n${cRes.stdout.toString('utf8')}`
        .split(/\r?\n/)
        .map((s) => s.trim())
        .filter(Boolean),
    );
    const identities = [...idSet].sort();
    if (identities.length === 0) {
      failures.push('identity scan found no commits');
    } else {
      const badIds = identities.filter(
        (id) => !NOREPLY_RE.test(id) && !BOT_RE.test(id) && !acceptedAutomationIdentities.has(id),
      );
      const autoCount = identities.filter((id) => acceptedAutomationIdentities.has(id)).length;
      if (badIds.length > 0) {
        failures.push(`identity: ${badIds.length} unaccepted identity/identities (values withheld; inspect git log locally)`);
      }
      log(`identity: ${identities.length} unique; ${badIds.length} unaccepted${autoCount > 0 ? ` (${autoCount} exact accepted automation placeholder)` : ''}`);
    }
  } else {
    log('vector2 & identity: SKIPPED (content-only staged/candidate-list mode)');
  }

  // ---- Vector 3: Historical blobs (--full-history) ----
  if (fullHistory) {
    const revRes = await spawnGitStreaming(absRoot, ['rev-list', '--all']);
    if (revRes.exitCode !== 0) throw new Error(`git rev-list --all failed: ${revRes.stderr.toString('utf8')}`);
    const revs = revRes.stdout.toString('utf8').split(/\r?\n/).map((s) => s.trim()).filter(Boolean);
    log(`vector3 (historical blobs): scanning ${revs.length} revision(s) in UTF-16 bounded batches`);

    const v3Checks = [
      ['personal-path', PATH_PATTERN_ERE],
      ['unc-path', UNC_PATTERN_ERE],
      ['posix-home', POSIX_HOME_ERE],
      ['published-file-id-value', PUBLISHED_ID_ERE],
      ...CRED_PATTERNS.map(([label, ere]) => [`credential '${label}'`, ere]),
    ];

    const blobCache = new Map();
    const resolveBlob = (rev, repoPath) => {
      const spec = `${rev}:${repoPath}`;
      if (blobCache.has(spec)) return blobCache.get(spec);
      const r = runGitSync(absRoot, ['rev-parse', '--verify', spec]);
      const val = r.exitCode === 0 ? String(r.stdout).trim() : null;
      blobCache.set(spec, val);
      return val;
    };

    for (const [label, ere] of v3Checks) {
      const buf = await runBatchedGitGrep(absRoot, ['grep', '-l', '-z', '-I', '-E', '-e', ere], revs);
      const entries = splitNul(buf);
      const unknown = [];
      for (const entry of entries) {
        const colon = entry.indexOf(':');
        if (colon <= 0 || colon === entry.length - 1) {
          failures.push(`vector3 malformed hit for ${label}: ${entry}`);
          continue;
        }
        const rev = entry.slice(0, colon);
        const repoPath = entry.slice(colon + 1);
        const blob = resolveBlob(rev, repoPath);
        if (!blob) {
          failures.push(`vector3 cannot resolve blob for ${rev}:${repoPath} (${label})`);
          continue;
        }
        const key = `${blob}\0${repoPath}\0${label}`;
        if (ledger.enabled && ledger.map.has(key)) {
          knownHits.push(`[known-debt] ${label} ${blob} ${repoPath}`);
        } else {
          unknown.push(`${rev.slice(0, 12)}:${repoPath} (blob=${blob.slice(0, 12)})`);
        }
      }
      if (unknown.length > 0) {
        failures.push(`vector3 ${label} (${unknown.length} unaccepted hit(s)): ${unknown.slice(0, 10).join(', ')}`);
      }
    }
    const uniqueKnown = [...new Set(knownHits)].sort();
    log(`vector3: scanned (${uniqueKnown.length} exact accepted historical debt tuple(s))`);
  } else {
    log('vector3 (historical blobs): SKIPPED (pass --full-history for pre-push/CI)');
  }

  // ---- Vector 4: Binary metadata (from exact selected byte source) ----
  const binaries = allFiles.filter((f) => BINARY_EXT_RE.test(f));
  for (const b of binaries) {
    let bytes = null;
    if (staged) {
      const showRes = runGitSync(absRoot, ['show', `:${b}`], { encoding: null });
      if (showRes.exitCode !== 0) {
        failures.push(`vector4 cannot read staged binary :${b}`);
        continue;
      }
      bytes = showRes.stdout;
    } else {
      const full = path.resolve(absRoot, b);
      if (!fs.existsSync(full)) continue;
      bytes = fs.readFileSync(full);
    }
    const isPng = /\.png$/i.test(b);
    if (isPng) {
      const meta = extractPngMetadataChunks(bytes);
      if (meta.names.length > 0) {
        log(`  [chunk] ${b}: metadata chunks: ${[...new Set(meta.names)].join(', ')}`);
      }
    }
    const binHits = scanBinaryBufferForPrivacy(bytes, b, isPng);
    for (const h of binHits) failures.push(`vector4 ${h}`);
  }
  log(`vector4 (binary metadata): ${binaries.length} file(s) scanned`);

  // ---- Vector 5: Runtime self-anonymity (case-sensitive fixed string + original word boundary) ----
  const hostedCi = process.env.GITHUB_ACTIONS === 'true' || process.env.TF_BUILD === 'True';
  if (hostedCi) {
    log('vector5 (runtime self-anonymity): SKIPPED (explicit hosted CI runner)');
  } else {
    const { username, hostname, usernameSource } = resolveRuntimeIdentity();
    if (usernameSource === 'profile-basename') {
      log('vector5: account lookup unavailable; checking OS profile name.');
    }
    const rawTokens = new Set([username, hostname]);
    const ignoreTokens = new Set(['runner', 'admin', 'administrator', 'user', 'root', 'localhost', 'desktop', 'laptop', 'workstation']);
    const tokens = [...rawTokens].filter((t) => t.length >= 4 && !ignoreTokens.has(t.toLowerCase()));

    for (const token of tokens) {
      // Exact case-sensitive fixed string search (NO -i, matching original FL/US/Tools contract).
      const fixedArgs = candidates
        ? ['grep', '--no-index', '-l', '-z', '-I', '-F', '-e', token]
        : staged
          ? ['grep', '--cached', '-l', '-z', '-I', '-F', '-e', token]
          : ['grep', '-l', '-z', '-I', '-F', '-e', token];
      const buf = candidates
        ? await runBatchedGitGrep(absRoot, [...fixedArgs, '--'], candidates)
        : await runBatchedGitGrep(absRoot, fixedArgs, null);
      const matchedFiles = splitNul(buf);
      const wordRe = new RegExp(`(?<![A-Za-z0-9])${escapeRegex(token)}(?![A-Za-z0-9])`);
      const confirmed = [];
      for (const mf of matchedFiles) {
        let content = '';
        if (staged) {
          const r = runGitSync(absRoot, ['show', `:${mf}`]);
          if (r.exitCode !== 0) {
            failures.push(`vector5 cannot read staged file :${mf}`);
            continue;
          }
          content = String(r.stdout);
        } else {
          const full = path.resolve(absRoot, mf);
          if (!fs.existsSync(full)) continue;
          content = fs.readFileSync(full, 'utf8');
        }
        if (wordRe.test(content)) confirmed.push(mf);
      }
      if (confirmed.length > 0) {
        failures.push(`vector5 runtime token matched in ${confirmed.length} file(s) (token withheld): ${confirmed.join(', ')}`);
      }
    }
    log(`vector5 (runtime self-anonymity): ${tokens.length} runtime token(s) checked`);
  }

  // ---- --pre-push mechanical checks ----
  if (prePush) {
    const st = runGitSync(absRoot, ['status', '--porcelain=v1']);
    if (st.exitCode !== 0) throw new Error('git status failed in --pre-push');
    const dirtyLines = String(st.stdout).split(/\r?\n/).filter(Boolean);
    if (dirtyLines.length > 0) {
      failures.push(`pre-push: working tree is dirty (${dirtyLines.length} path(s))`);
    }
    if (requirePrePushMainBranch) {
      const br = runGitSync(absRoot, ['branch', '--show-current']);
      log(`pre-push: current branch = ${String(br.stdout).trim() || '(detached)'}`);
    }
    if (requireRemoteOnPrePush) {
      const rem = runGitSync(absRoot, ['remote']);
      const remotes = String(rem.stdout).split(/\r?\n/).map((s) => s.trim()).filter(Boolean);
      if (remotes.length === 0) {
        failures.push('pre-push: no git remote configured');
      }
    }
    log('pre-push: mechanical checks completed');
  }

  const uniqueKnown = [...new Set(knownHits)].sort();
  if (failures.length > 0) {
    for (const f of failures) log(`[FAIL] ${f}`);
    return { ok: false, failures, knownHits: uniqueKnown };
  }
  log('PRIVACY AUDIT CLEAN');
  return { ok: true, failures: [], knownHits: uniqueKnown };
}
