import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { batchByUtf16Budget, runGitSync, spawnGitStreaming } from './engine/runtime.mjs';
import { runPrivacyAudit } from './engine/privacy-core.mjs';
import { options, config, repoRoot, main, git } from './fl-cli.mjs';


async function reportPrePush() {
  // Keep FL's legacy local-main check. The core also checks clean source and a configured remote.
  git(repoRoot, ['rev-parse', '--verify', '--quiet', 'refs/heads/main']);
  const branch = git(repoRoot, ['rev-parse', '--abbrev-ref', 'HEAD']).trim();
  const head = git(repoRoot, ['rev-parse', '--short', 'HEAD']).trim();
  console.log('pre-push: HEAD = ' + branch + ' @ ' + head);
  const upstream = runGitSync(repoRoot, ['rev-parse', '--abbrev-ref', '--symbolic-full-name', '@{u}']);
  if (upstream.exitCode === 0 && upstream.stdout.trim()) {
    const range = upstream.stdout.trim() + '..HEAD';
    console.log('pre-push: commits ahead of ' + range);
    const log = await spawnGitStreaming(repoRoot, ['log', '--oneline', range], {
      onStdoutChunk: (bytes) => process.stdout.write(bytes), collectStdout: false,
    });
    if (log.exitCode !== 0) throw new Error('Cannot report commits ahead of the configured upstream.');
  } else console.log('pre-push: no upstream configured; report all local commits manually');
  const tags = git(repoRoot, ['tag', '--list']).trim();
  console.log(tags ? 'pre-push: local tags; pushing a tag triggers Release CI\n' + tags : 'pre-push: no local tags');
}

async function auditLegacyRuntimeTokens(o) {
  if (process.env.GITHUB_ACTIONS === 'true' || process.env.TF_BUILD === 'True') return true;
  let user = '';
  try { user = os.userInfo().username; } catch { /* Use the effective Windows environment identity below. */ }
  const host = os.hostname();
  const effective = [process.env.USERNAME?.trim() ? process.env.USERNAME : user,
    process.env.COMPUTERNAME?.trim() ? process.env.COMPUTERNAME : host];
  if (effective.some((token) => !token?.trim())) throw new Error('Cannot determine the effective runtime identities.');
  // The shared core intentionally ignores short/common tokens. Check precisely those original FL
  // tokens it did not check: the legacy contract has no token-length or common-name exemption.
  const ignored = new Set(['runner', 'admin', 'administrator', 'user', 'root', 'localhost', 'desktop', 'laptop', 'workstation']);
  const scanned = new Set([user, host].filter((t) => t.length >= 4 && !ignored.has(t.toLowerCase())));
  const missing = [...new Set(effective)].filter((t) => !scanned.has(t));
  const candidates = o['candidate-list'] && fs.readFileSync(o['candidate-list'], 'utf8').split(/\r?\n/)
    .map((line) => line.trim()).filter(Boolean);
  const hits = new Set();
  for (const token of missing) {
    const args = ['grep', ...(candidates ? ['--no-index'] : o.staged ? ['--cached'] : []),
      '-l', '-z', '-I', '-F', '-e', token, '--'];
    const batches = candidates ? batchByUtf16Budget(args, candidates) : [[]];
    const word = new RegExp('(?<![A-Za-z0-9])' + token.replace(/[.*+?^${}()|[\]\\]/g, '\\$&') + '(?![A-Za-z0-9])');
    for (const batch of batches) {
      const result = await spawnGitStreaming(repoRoot, [...args, ...batch]);
      if (result.exitCode === 1) continue;
      if (result.exitCode !== 0) throw new Error('Git could not complete the runtime anonymity check.');
      for (const name of result.stdout.toString('utf8').split('\0').filter(Boolean)) {
        const file = path.resolve(repoRoot, name);
        if (!o.staged && !fs.existsSync(file)) continue;
        const content = o.staged ? git(repoRoot, ['show', ':' + name]) : fs.readFileSync(file, 'utf8');
        if (word.test(content)) hits.add(name);
      }
    }
  }
  if (missing.length) console.log('vector5 (FL legacy runtime tokens): ' + missing.length + ' additional token(s) checked');
  if (hits.size) console.error('[FAIL] vector5 runtime anonymity matched in ' + hits.size + ' file(s): ' + [...hits].join(', '));
  return !hits.size;
}

main(async () => {
  const o = options(process.argv.slice(2), ['candidate-list'], ['full-history', 'pre-push', 'staged']);
  const result = await runPrivacyAudit({
    repoRoot,
    policy: config.privacy,
    fullHistory: o['full-history'],
    prePush: o['pre-push'],
    staged: o.staged,
    candidateList: o['candidate-list'] && path.resolve(o['candidate-list']),
    log: (message) => { if (message !== 'PRIVACY AUDIT CLEAN') console.log(message); },
  });
  if (!result.ok || !await auditLegacyRuntimeTokens(o)) return 1;
  if (o['pre-push']) await reportPrePush();
  console.log('PRIVACY AUDIT CLEAN');
  return 0;
});
