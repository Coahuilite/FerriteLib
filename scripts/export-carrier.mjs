import path from 'node:path';
import { exportCarrier } from './fl-carrier.mjs';
import { options, repoRoot, main } from './fl-cli.mjs';

main(() => {
  const o = options(process.argv.slice(2), ['project-root', 'target', 'build-root']);
  const root = path.resolve(o['project-root'] || repoRoot);
  exportCarrier({ root, target: o.target, buildRoot: path.resolve(root, o['build-root'] || 'dist/build') });
});
