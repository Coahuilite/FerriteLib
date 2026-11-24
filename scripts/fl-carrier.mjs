import fs from 'node:fs';
import path from 'node:path';
import { randomUUID } from 'node:crypto';
import { assertNoReparseInAncestors, assertNoTrackedDescendants, retainItemSameVolume, resolveRecoveryRoot } from './engine/dist-stage.mjs';
import { isChildPath, normalizeComparePath, sha256File } from './engine/runtime.mjs';
import { moveWithoutOverwrite, repoRoot, statIfPresent } from './fl-cli.mjs';
import { payloadPath, projectIdentity, readPayload, selectTargets } from './fl-pack.mjs';

export function exportCarrier({ root = repoRoot, buildRoot = path.join(root, 'dist/build'), target = 'RimWorld16' } = {}) {
  selectTargets(target, false);
  const source = payloadPath(buildRoot, 'Release', target);
  if (!fs.statSync(source, { throwIfNoEntry: false })?.isFile()) throw new Error('Build Release before exporting the carrier.');
  // The real project owns identity even when verification supplies a fixture delivery root.
  const identity = projectIdentity(repoRoot, 'Release', target);
  const sourceHash = sha256File(source);
  const metadata = readPayload(source, identity);
  const directory = path.join(root, identity.FerriteGameVersion, 'Assemblies');
  const destination = path.join(directory, 'FerriteLib.UiKit.dll');
  const pdb = path.join(directory, 'FerriteLib.UiKit.pdb');
  const recoveryRoot = resolveRecoveryRoot(root, 'fl');
  if (isChildPath(directory, recoveryRoot) || isChildPath(recoveryRoot, directory) ||
      normalizeComparePath(directory) === normalizeComparePath(recoveryRoot) ||
      isChildPath(path.join(repoRoot, 'dist/ci-artifacts'), recoveryRoot) ||
      normalizeComparePath(path.join(repoRoot, 'dist/ci-artifacts')) === normalizeComparePath(recoveryRoot)) {
    throw new Error('Carrier delivery, recovery and CI projection must be disjoint.');
  }
  if (!normalizeComparePath(recoveryRoot).startsWith(normalizeComparePath(path.parse(directory).root))) {
    throw new Error('Carrier recovery must remain on the delivery volume.');
  }
  assertNoReparseInAncestors(root, destination);
  assertNoReparseInAncestors(root, pdb);
  assertNoReparseInAncestors(path.parse(recoveryRoot).root, recoveryRoot);
  assertNoTrackedDescendants(root, destination);
  assertNoTrackedDescendants(root, pdb);
  if (normalizeComparePath(source) === normalizeComparePath(destination)) throw new Error('The build input is the delivery path.');
  fs.mkdirSync(directory, { recursive: true });
  const candidate = path.join(directory, '.carrier-' + randomUUID() + '.tmp');
  const retire = (sourcePath, reason) => retainItemSameVolume({ sourcePath, repoRoot: root, recoveryRoot, reason });
  let retained;
  let step = 'prepare the carrier';
  try {
    fs.copyFileSync(source, candidate, fs.constants.COPYFILE_EXCL);
    if (sha256File(candidate) !== sourceHash) throw new Error('Carrier copy differs from measured build input.');
    step = 'retire the previous carrier';
    const prior = statIfPresent(destination);
    if (prior) {
      if (!prior.isFile()) throw new Error('Expected a regular file at the delivery path.');
      retained = retire(destination, 'Previous carrier of an explicit export');
      if (!retained) throw new Error('Previous carrier disappeared during retirement.');
      const receipt = JSON.parse(fs.readFileSync(retained.manifestPath, 'utf8'));
      if (receipt.original_path !== destination || receipt.retained_path !== retained.destination ||
          receipt.file_count !== 1 || !statIfPresent(retained.destination)?.isFile() ||
          receipt.files[0].sha256 !== sha256File(retained.destination)) {
        throw new Error('Recovery manifest does not identify the retained carrier bytes.');
      }
      console.log('[carrier] retained=' + retained.destination + ' manifest=' + retained.manifestPath);
    }
    // File.Move without overwrite refuses a destination created during the gap.
    step = 'install the carrier';
    moveWithoutOverwrite(candidate, destination);
    step = 'retain stale symbols';
    retire(pdb, 'Superseded export debug symbols');
  } catch (error) {
    const delivery = statIfPresent(destination);
    throw new Error('Could not ' + step + ': ' + error.message +
      '. Delivery ' + destination + ': ' + (delivery?.isFile() ? 'file' : delivery ? 'non-file' : 'absent') +
      '. Candidate ' + candidate + ' (present: ' + Boolean(statIfPresent(candidate)) + '). ' +
      (retained ? 'Previous carrier: ' + retained.destination + '; manifest: ' + retained.manifestPath : 'No previous carrier receipt.'));
  }
  console.log('[carrier] identity=' + metadata.productVersion + ' sha256=' + sourceHash +
    ' mtime=' + fs.statSync(destination).mtime.toISOString());
  return destination;
}
