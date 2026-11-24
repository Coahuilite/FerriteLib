import fs from 'node:fs';
import path from 'node:path';
import crypto from 'node:crypto';
import {
  getVolumeRoot,
  isChildPath,
  normalizeComparePath,
  runGitSync,
  sha256File,
  toPosixRel,
} from './runtime.mjs';

function assertNoDeviceOrUncPrefix(rawPath) {
  const s = String(rawPath);
  if (/^\\\\[?.]\\/.test(s) || /^\\\\[^\\]/.test(s)) {
    throw new Error(`Refusing device/UNC path: ${rawPath}`);
  }
}

export function assertNoReparseInAncestors(stopRoot, targetPath) {
  assertNoDeviceOrUncPrefix(stopRoot);
  assertNoDeviceOrUncPrefix(targetPath);
  const absRoot = path.resolve(stopRoot);
  const absTarget = path.resolve(targetPath);
  const realRoot = fs.realpathSync.native(absRoot);
  if (normalizeComparePath(realRoot) !== normalizeComparePath(absRoot)) {
    throw new Error(`Root resolves through link/reparse point: ${absRoot} -> ${realRoot}`);
  }
  const rel = path.relative(absRoot, absTarget);
  if (rel.startsWith('..') || path.isAbsolute(rel)) {
    throw new Error(`Path escapes root ${absRoot}: ${absTarget}`);
  }
  const parts = rel ? rel.split(path.sep).filter(Boolean) : [];
  let cursor = absRoot;
  for (const part of parts) {
    cursor = path.join(cursor, part);
    if (!fs.existsSync(cursor)) break;
    const st = fs.lstatSync(cursor);
    if (st.isSymbolicLink()) {
      throw new Error(`Refusing symbolic link / reparse point in path: ${cursor}`);
    }
    const realCursor = fs.realpathSync.native(cursor);
    if (normalizeComparePath(realCursor) !== normalizeComparePath(cursor)) {
      throw new Error(`Path component resolves outside canonical location: ${cursor} -> ${realCursor}`);
    }
  }
}

export function assertNoReparseInTree(targetPath) {
  if (!fs.existsSync(targetPath)) return;
  const st = fs.lstatSync(targetPath);
  if (st.isSymbolicLink()) throw new Error(`Refusing symlink/reparse entry: ${targetPath}`);
  if (!st.isDirectory()) return;
  for (const entry of fs.readdirSync(targetPath, { withFileTypes: true })) {
    const child = path.join(targetPath, entry.name);
    const childStat = fs.lstatSync(child);
    if (childStat.isSymbolicLink()) throw new Error(`Refusing symlink/reparse descendant: ${child}`);
    if (childStat.isDirectory()) assertNoReparseInTree(child);
  }
}

export function assertNoTrackedDescendants(repoRoot, targetPath) {
  const gitMarker = path.join(repoRoot, '.git');
  if (!fs.existsSync(gitMarker)) return;
  const rel = toPosixRel(repoRoot, targetPath);
  if (!rel || rel.startsWith('..')) {
    throw new Error(`Target outside repo root during git tracked check: ${targetPath}`);
  }
  const res = runGitSync(repoRoot, ['ls-files', '-z', '--', rel]);
  if (res.exitCode !== 0) {
    throw new Error(`git ls-files failed checking tracked descendants for ${rel}: ${res.stderr}`);
  }
  if (String(res.stdout).length > 0) {
    throw new Error(`Refusing operation on path containing tracked Git files: ${rel}`);
  }
}

export function collectFileRecords(basePath, destinationBasePath) {
  const records = [];
  const walk = (src, dst) => {
    const st = fs.lstatSync(src);
    if (st.isSymbolicLink()) throw new Error(`Refusing symlink during manifest capture: ${src}`);
    if (st.isDirectory()) {
      const entries = fs.readdirSync(src).sort();
      for (const name of entries) walk(path.join(src, name), path.join(dst, name));
      return;
    }
    if (st.isFile()) {
      records.push({
        original_path: path.resolve(src),
        retained_path: path.resolve(dst),
        sha256: sha256File(src),
        bytes: st.size,
      });
    }
  };
  walk(basePath, destinationBasePath);
  return records;
}

export function assertDistChildPath(repoRoot, candidatePath) {
  const distRoot = path.resolve(repoRoot, 'dist');
  const absCandidate = path.resolve(candidatePath);
  assertNoDeviceOrUncPrefix(repoRoot);
  assertNoDeviceOrUncPrefix(candidatePath);
  if (!isChildPath(distRoot, absCandidate)) {
    throw new Error(`Path must be strictly inside repository dist/: ${absCandidate}`);
  }
  if (fs.existsSync(distRoot)) {
    assertNoReparseInAncestors(repoRoot, absCandidate);
  } else {
    assertNoReparseInAncestors(repoRoot, repoRoot);
  }
  assertNoTrackedDescendants(repoRoot, absCandidate);
  return absCandidate;
}

export function resolveRecoveryRoot(repoRoot, repoStyle = 'fl') {
  let configured = '';
  if (repoStyle === 'fl') {
    configured = process.env.FERRITE_RETIRE_ROOT || path.join(repoRoot, 'dist', 'recovery');
  } else if (repoStyle === 'us') {
    configured = process.env.US_RETIRE_ROOT || path.join(repoRoot, 'dist', '.retired-packages');
  } else {
    configured = process.env.SCRIPT_ENGINE_RETAIN_ROOT || path.join(repoRoot, 'dist', 'recovery');
  }
  return path.resolve(repoRoot, configured);
}

export function retainItemSameVolume({
  sourcePath,
  repoRoot,
  recoveryRoot,
  reason,
  manifestStyle = 'fl',
  excludeInside = [],
}) {
  const absSource = path.resolve(sourcePath);
  if (!fs.existsSync(absSource)) return null;
  const absRecovery = path.resolve(recoveryRoot);
  assertNoDeviceOrUncPrefix(absSource);
  assertNoDeviceOrUncPrefix(absRecovery);
  if (getVolumeRoot(absSource) !== getVolumeRoot(absRecovery)) {
    throw new Error(`Same-volume retention required: ${absSource} -> ${absRecovery}`);
  }
  if (normalizeComparePath(absRecovery) === normalizeComparePath(absSource) || isChildPath(absSource, absRecovery)) {
    throw new Error(`Recovery root cannot be inside retained item: ${absRecovery}`);
  }
  for (const forbidden of excludeInside) {
    if (!forbidden) continue;
    const absForb = path.resolve(forbidden);
    if (normalizeComparePath(absRecovery) === normalizeComparePath(absForb) || isChildPath(absForb, absRecovery)) {
      throw new Error(`Recovery root cannot lie inside ${absForb}: ${absRecovery}`);
    }
  }
  assertNoReparseInTree(absSource);
  fs.mkdirSync(absRecovery, { recursive: true });
  const slotId = crypto.randomBytes(16).toString('hex');
  const slotDir = path.join(absRecovery, slotId);
  fs.mkdirSync(slotDir, { recursive: false });
  const destName = manifestStyle === 'us' ? 'payload' : path.basename(absSource);
  const destination = path.join(slotDir, destName);
  const fileRecords = collectFileRecords(absSource, destination);
  const nowUtc = new Date().toISOString();
  const manifestPath = path.join(slotDir, 'RESTORE-MANIFEST.json');
  const manifest = manifestStyle === 'us'
    ? {
        originalPath: absSource,
        retiredPath: destination,
        reason,
        recordedAt: nowUtc,
        original_path: absSource,
        retained_path: destination,
        recorded_at_utc: nowUtc,
        file_count: fileRecords.length,
        total_bytes: fileRecords.reduce((acc, r) => acc + r.bytes, 0),
        files: fileRecords,
      }
    : {
        original_path: absSource,
        retained_path: destination,
        reason,
        recorded_at_utc: nowUtc,
        file_count: fileRecords.length,
        total_bytes: fileRecords.reduce((acc, r) => acc + r.bytes, 0),
        files: fileRecords,
      };
  fs.writeFileSync(manifestPath, `${JSON.stringify(manifest, null, 2)}\n`, 'utf8');
  fs.renameSync(absSource, destination);
  return { slotDir, destination, manifestPath, fileCount: fileRecords.length };
}

export class ExclusiveDraft {
  constructor(repoRoot, purpose, options = {}) {
    this.repoRoot = path.resolve(repoRoot);
    this.purpose = String(purpose).replace(/[^A-Za-z0-9_-]/g, '-');
    this.runId = `${Date.now()}-${crypto.randomBytes(6).toString('hex')}`;
    this.allowDraftPrune = options.allowDraftPrune ?? (process.env.SCRIPT_ENGINE_ALLOW_DRAFT_PRUNE !== '0');
    this.recoveryRoot = options.recoveryRoot || resolveRecoveryRoot(this.repoRoot, options.repoStyle || 'fl');
    this.manifestStyle = options.manifestStyle || (options.repoStyle === 'us' ? 'us' : 'fl');
    const distRoot = path.join(this.repoRoot, 'dist');
    fs.mkdirSync(distRoot, { recursive: true });
    assertNoReparseInAncestors(this.repoRoot, distRoot);
    this.dir = path.join(distRoot, `.draft-${this.purpose}-${this.runId}`);
    assertDistChildPath(this.repoRoot, this.dir);
    fs.mkdirSync(this.dir, { recursive: false });
    this.active = true;
  }

  dispose(reason = 'Completed exclusive distribution draft') {
    if (!this.active) return { mode: 'already-disposed', path: this.dir };
    this.active = false;
    if (!fs.existsSync(this.dir)) return { mode: 'promoted-or-absent', path: this.dir };
    assertDistChildPath(this.repoRoot, this.dir);
    assertNoReparseInTree(this.dir);
    if (this.allowDraftPrune) {
      fs.rmSync(this.dir, { recursive: true, force: false, maxRetries: 2 });
      return { mode: 'pruned', path: this.dir };
    }
    const retained = retainItemSameVolume({
      sourcePath: this.dir,
      repoRoot: this.repoRoot,
      recoveryRoot: this.recoveryRoot,
      reason,
      manifestStyle: this.manifestStyle,
    });
    return { mode: 'retained', path: this.dir, retained };
  }
}

export function createExclusiveLogDirectory(repoRoot, requestedDir) {
  const abs = assertDistChildPath(repoRoot, requestedDir);
  const parent = path.dirname(abs);
  fs.mkdirSync(parent, { recursive: true });
  assertNoReparseInAncestors(repoRoot, parent);
  try {
    fs.mkdirSync(abs, { recursive: false });
  } catch (err) {
    if (err && err.code === 'EEXIST') {
      throw new Error(`Log directory already exists (Mode 3b refuses overwrite): ${abs}`);
    }
    throw err;
  }
  return abs;
}

export function promoteImmutableDirectory(draftCandidateDir, targetDir, options = {}) {
  const absCandidate = path.resolve(draftCandidateDir);
  const absTarget = path.resolve(targetDir);
  if (options.repoRoot) {
    assertDistChildPath(options.repoRoot, absTarget);
    assertNoReparseInAncestors(options.repoRoot, path.dirname(absTarget));
  }
  if (!fs.existsSync(absCandidate)) {
    throw new Error(`Immutable promotion source missing: ${absCandidate}`);
  }
  if (fs.existsSync(absTarget)) {
    throw new Error(`Immutable target already exists (Mode 3a refuses overwrite): ${absTarget}`);
  }
  const parent = path.dirname(absTarget);
  fs.mkdirSync(parent, { recursive: true });
  if (getVolumeRoot(absCandidate) !== getVolumeRoot(absTarget)) {
    throw new Error(`Immutable promotion requires same volume: ${absCandidate} -> ${absTarget}`);
  }
  // On Windows NTFS and POSIX, renaming a directory onto a non-empty existing directory fails with EEXIST/ENOTEMPTY/EPERM.
  // Re-check immediately after acquiring a parent-scoped lock file to eliminate check-then-rename races.
  const lockPath = path.join(parent, `.immutable-lock-${path.basename(absTarget)}.lock`);
  let fd;
  try {
    fd = fs.openSync(lockPath, 'wx');
  } catch (err) {
    throw new Error(`Immutable promotion lock held for ${absTarget}: ${err.message}`);
  }
  try {
    if (fs.existsSync(absTarget)) {
      throw new Error(`Immutable target appeared concurrently (Mode 3a refuses overwrite): ${absTarget}`);
    }
    fs.renameSync(absCandidate, absTarget);
  } finally {
    try { fs.closeSync(fd); } catch {}
    try { fs.unlinkSync(lockPath); } catch {}
  }
  return absTarget;
}

export function assertUsOutputRootSlotsFree(repoRoot, outputRoot, options = {}) {
  const absOut = assertDistChildPath(repoRoot, outputRoot);
  const slots = [
    path.join(absOut, 'UniversalSqueaker'),
    path.join(absOut, 'build'),
    path.join(absOut, 'obj'),
    path.join(absOut, '.staging-UniversalSqueaker'),
  ];
  if (options.rimWorld17) {
    slots.push(path.join(absOut, 'obj17'));
  }
  if (options.zipPath) {
    slots.push(path.resolve(options.zipPath));
  }
  for (const slot of slots) {
    if (fs.existsSync(slot)) {
      throw new Error(`Choose a fresh OutputRoot; write slot already exists (Mode 3c): ${slot}`);
    }
  }
  return absOut;
}

export function promoteReusableDeliverySlot({
  repoRoot,
  repoStyle,
  slotName,
  deliveryDir,
  candidateDir,
  zipTargetPath = null,
  zipCandidatePath = null,
  excludeRecoveryInside = [],
}) {
  const absDelivery = assertDistChildPath(repoRoot, deliveryDir);
  const absZipTarget = zipTargetPath ? assertDistChildPath(repoRoot, zipTargetPath) : null;
  const distRoot = path.join(repoRoot, 'dist');
  fs.mkdirSync(distRoot, { recursive: true });
  const safeSlot = String(slotName).replace(/[^A-Za-z0-9._-]/g, '_');
  const lockPath = path.join(distRoot, `.lock-${safeSlot}`);
  const txPath = path.join(distRoot, `.tx-state-${safeSlot}.json`);

  if (fs.existsSync(txPath)) {
    const prev = fs.readFileSync(txPath, 'utf8');
    throw new Error(`Incomplete previous delivery transaction detected at ${txPath}; inspect recovery before retrying:\n${prev}`);
  }

  let fd;
  try {
    fd = fs.openSync(lockPath, 'wx');
  } catch (err) {
    throw new Error(`Delivery slot lock already held (${lockPath}): ${err.message}`);
  }

  const recoveryRoot = resolveRecoveryRoot(repoRoot, repoStyle);
  const manifestStyle = repoStyle === 'us' ? 'us' : 'fl';
  const excludeList = [
    absDelivery,
    path.dirname(candidateDir),
    ...excludeRecoveryInside,
  ];
  const tx = {
    slot: safeSlot,
    phase: 'init',
    started_at_utc: new Date().toISOString(),
    deliveryDir: absDelivery,
    zipTargetPath: absZipTarget,
    retained: [],
  };

  try {
    fs.mkdirSync(path.dirname(absDelivery), { recursive: true });
    tx.phase = 'retiring';
    fs.writeFileSync(txPath, `${JSON.stringify(tx, null, 2)}\n`, 'utf8');

    if (fs.existsSync(absDelivery)) {
      const rDir = retainItemSameVolume({
        sourcePath: absDelivery,
        repoRoot,
        recoveryRoot,
        reason: `Superseded staged package (${safeSlot})`,
        manifestStyle,
        excludeInside: excludeList,
      });
      tx.retained.push({ kind: 'directory', ...rDir });
      fs.writeFileSync(txPath, `${JSON.stringify(tx, null, 2)}\n`, 'utf8');
    }
    if (absZipTarget && fs.existsSync(absZipTarget)) {
      const rZip = retainItemSameVolume({
        sourcePath: absZipTarget,
        repoRoot,
        recoveryRoot,
        reason: `Superseded package archive (${safeSlot})`,
        manifestStyle,
        excludeInside: excludeList,
      });
      tx.retained.push({ kind: 'zip', ...rZip });
      fs.writeFileSync(txPath, `${JSON.stringify(tx, null, 2)}\n`, 'utf8');
    }

    tx.phase = 'promoting-directory';
    fs.writeFileSync(txPath, `${JSON.stringify(tx, null, 2)}\n`, 'utf8');
    fs.renameSync(candidateDir, absDelivery);

    if (absZipTarget && zipCandidatePath) {
      tx.phase = 'promoting-zip';
      fs.writeFileSync(txPath, `${JSON.stringify(tx, null, 2)}\n`, 'utf8');
      fs.mkdirSync(path.dirname(absZipTarget), { recursive: true });
      fs.renameSync(zipCandidatePath, absZipTarget);
    }

    tx.phase = 'committed';
    tx.committed_at_utc = new Date().toISOString();
    fs.writeFileSync(txPath, `${JSON.stringify(tx, null, 2)}\n`, 'utf8');
    // Remove completed transaction state marker (lock/state files are owned exclusively by this transaction).
    try { fs.unlinkSync(txPath); } catch {}
    return { deliveryDir: absDelivery, zipTargetPath: absZipTarget, retained: tx.retained };
  } catch (err) {
    tx.phase = `failed:${tx.phase}`;
    tx.error = err.message;
    try { fs.writeFileSync(txPath, `${JSON.stringify(tx, null, 2)}\n`, 'utf8'); } catch {}
    const recoveryInfo = tx.retained.map((r) => `${r.kind}: ${r.destination} (manifest: ${r.manifestPath})`).join('; ');
    throw new Error(`Delivery promotion failed (${tx.phase}): ${err.message}. Retained items: ${recoveryInfo || 'none'}. Tx state: ${txPath}`);
  } finally {
    try { fs.closeSync(fd); } catch {}
    try { fs.unlinkSync(lockPath); } catch {}
  }
}
