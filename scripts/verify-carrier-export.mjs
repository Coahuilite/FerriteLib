import fs from 'node:fs';
import path from 'node:path';
import { assertDistChildPath, retainItemSameVolume, resolveRecoveryRoot } from './engine/dist-stage.mjs';
import { sha256File } from './engine/runtime.mjs';
import { exportCarrier } from './fl-carrier.mjs';
import { payloadPath } from './fl-pack.mjs';
import { main, options, repoRoot, statIfPresent } from './fl-cli.mjs';

main(() => {
  const o = options(process.argv.slice(2), ['project-root', 'build-root']);
  const root = path.resolve(o['project-root'] || repoRoot);
  const buildRoot = path.resolve(root, o['build-root'] || 'dist/build');
  const dist = path.join(root, 'dist');
  const recoveryRoot = resolveRecoveryRoot(root, 'fl');
  process.env.FERRITE_RETIRE_ROOT = recoveryRoot;
  fs.mkdirSync(dist, { recursive: true });
  assertDistChildPath(root, path.join(dist, '.verify-export'));
  const fixture = fs.mkdtempSync(path.join(dist, '.verify-export-'));
  const build = path.join(fixture, 'dist/build');
  const source = payloadPath(build, 'Release', 'RimWorld16');
  try {
    fs.mkdirSync(path.dirname(source), { recursive: true });
    fs.copyFileSync(payloadPath(buildRoot, 'Release', 'RimWorld16'), source);
    const target = exportCarrier({ root: fixture });
    const pdb = path.join(path.dirname(target), 'FerriteLib.UiKit.pdb');
    fs.writeFileSync(pdb, 'stale debug symbols', { flag: 'wx' });
    exportCarrier({ root: fixture });
    if (sha256File(target) !== sha256File(source)) throw new Error('Exported bytes differ.');
    if (statIfPresent(pdb)) throw new Error('Export left stale compatibility symbols.');
    const snapshot = () => sha256File(target) + ':' + fs.statSync(target).mtimeMs;
    const before = snapshot();
    fs.copyFileSync(payloadPath(buildRoot, 'Dev', 'RimWorld16'), source);
    let refused = false;
    try { exportCarrier({ root: fixture }); } catch (error) {
      if (error.message !== 'The export source must be a Release assembly.') throw error;
      refused = true;
    }
    if (!refused) throw new Error('Dev bytes were exported into the Release compatibility path.');
    if (before !== snapshot()) throw new Error('Rejected export changed the delivery.');
    console.log('[carrier-export] creation/replacement passed; Dev refused without touching the delivery.');
  } finally {
    retainItemSameVolume({ sourcePath: fixture, repoRoot: root, recoveryRoot, reason: 'Carrier export fixture' });
  }
});
