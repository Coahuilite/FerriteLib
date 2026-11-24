import { checkReleaseTagContract, parseReleaseTag, verifyGitHubRelease } from './engine/release-guard.mjs';
import { config, main, options, repoRoot, required } from './fl-cli.mjs';
import { projectIdentity } from './fl-pack.mjs';

main(() => {
  const o = options(process.argv.slice(2), ['tag', 'repo', 'asset-prefix', 'zip-local'], ['check-tag']);
  const { tag } = parseReleaseTag(required(o, 'tag'));
  if (o['check-tag']) {
    if (o.repo || o['asset-prefix'] || o['zip-local']) throw new Error('--check-tag only accepts --tag.');
    const result = checkReleaseTagContract({
      repoRoot, tag, expectedBaseVersion: projectIdentity(repoRoot, 'Release', 'RimWorld16').VersionPrefix,
      enforceRcChain: config.release.enforceRcChain, requireOriginMainAncestry: true,
    });
    console.log('Tag, build axis, main ancestry and rc chain verified for ' + result.tag);
    return;
  }

  const assetPrefix = o['asset-prefix'] || config.release.assetPrefix;
  const result = verifyGitHubRelease({
    tag, repo: o.repo || config.repository,
    expectedAssets: [{ name: assetPrefix + '-' + tag + '.zip', localPath: o['zip-local'] }],
  });
  for (const p of result.passes) console.log('ok    ' + p);
  for (const f of result.failures) console.error('FAIL  ' + f);
  return result.ok ? 0 : 1;
});
