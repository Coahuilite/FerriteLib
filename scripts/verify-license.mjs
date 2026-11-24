import path from 'node:path';
import { verifyLicense } from './engine/license-core.mjs';
import { options, repoRoot, config, main } from './fl-cli.mjs';

main(() => {
  const o = options(process.argv.slice(2), ['project-root']);
  const result = verifyLicense({ repoRoot: path.resolve(o['project-root'] || repoRoot), expectedSha256: config.licenseSha256 });
  console.log('MPL-2.0 LICENSE verified: ' + result.bytes + ' bytes; SHA-256 ' + result.sha256);
});
