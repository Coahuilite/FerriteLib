import fs from 'node:fs';
import path from 'node:path';
import { runGitSync } from './runtime.mjs';

export function installGitHooks({
  repoRoot,
  expectedHooksPath = 'scripts/githooks',
  writeHooksPath = true,
  writeRuntimeKey = false,
  runtimeValue = 'node',
}) {
  const absRoot = path.resolve(repoRoot);
  const hookFile = path.join(absRoot, expectedHooksPath, 'pre-push');
  if (!fs.existsSync(hookFile)) {
    throw new Error(`Missing pre-push hook at ${hookFile}`);
  }
  const hookBytes = fs.readFileSync(hookFile);
  if (hookBytes.includes(0x0d)) {
    throw new Error('pre-push must use LF line endings (CR byte detected).');
  }

  const prevRes = runGitSync(absRoot, ['config', '--local', '--get', 'core.hooksPath']);
  const previous = prevRes.exitCode === 0 ? String(prevRes.stdout).trim() : '';
  if (previous && previous !== expectedHooksPath) {
    throw new Error(`An existing local core.hooksPath ('${previous}') requires manual reconciliation before installation.`);
  }

  const actions = [];
  if (writeHooksPath) {
    if (previous !== expectedHooksPath) {
      const setRes = runGitSync(absRoot, ['config', '--local', 'core.hooksPath', expectedHooksPath]);
      if (setRes.exitCode !== 0) throw new Error(`git config --local core.hooksPath failed: ${setRes.stderr}`);
      actions.push(`set --local core.hooksPath=${expectedHooksPath}`);
    } else {
      actions.push(`verified --local core.hooksPath=${expectedHooksPath}`);
    }
  } else {
    if (previous !== expectedHooksPath) {
      throw new Error(`Expected existing --local core.hooksPath='${expectedHooksPath}', found '${previous || '(unset)'}'.`);
    }
    actions.push(`verified --local core.hooksPath=${expectedHooksPath}`);
  }

  if (writeRuntimeKey) {
    const rtRes = runGitSync(absRoot, ['config', '--local', 'coahuilite.privacyHookRuntime', runtimeValue]);
    if (rtRes.exitCode !== 0) {
      throw new Error(`git config --local coahuilite.privacyHookRuntime failed: ${rtRes.stderr}`);
    }
    actions.push(`set --local coahuilite.privacyHookRuntime=${runtimeValue}`);
  }

  return { ok: true, hookFile, actions };
}
