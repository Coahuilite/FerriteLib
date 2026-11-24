import { installGitHooks } from './engine/hooks.mjs';
import { options, repoRoot, main, git } from './fl-cli.mjs';

main(() => {
  const o = options(process.argv.slice(2), [], ['verify-only']);
  // Writing the runtime is a separate opt-in. Never install or change hooksPath here.
  const pathSetting = git(repoRoot, ['config', '--local', '--get-all', 'core.hooksPath']).trim();
  if (pathSetting !== 'scripts/githooks') throw new Error('Expected exactly one local core.hooksPath=scripts/githooks.');
  const result = installGitHooks({ repoRoot, writeHooksPath: false, writeRuntimeKey: !o['verify-only'] });
  for (const action of result.actions) console.log(action);
  if (o['verify-only']) console.log('Verified prerequisites; no Git configuration written.');
});
