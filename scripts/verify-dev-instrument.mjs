import path from 'node:path';
import { main, options, powershell, repoRoot } from './fl-cli.mjs';

main(() => {
  // Keep the original named assertions, control cases and exit/geometry thresholds in one owner.
  const o = options(process.argv.slice(2), ['project-root', 'log-path'], ['no-build']);
  const root = path.resolve(o['project-root'] || repoRoot);
  const args = ['-ProjectRoot', root];
  if (o['log-path']) args.push('-LogPath', path.resolve(root, o['log-path']));
  if (o['no-build']) args.push('-NoBuild');
  const result = powershell('scripts/verify-dev-instrument.ps1', args, { cwd: root, timeoutMs: 600000 });
  process.stdout.write(result.stdout);
  process.stderr.write(result.stderr);
  return result.exitCode < 0 ? 1 : result.exitCode;
}, 1, { redact: false }); // verify-local captures this output into the private gate log.
