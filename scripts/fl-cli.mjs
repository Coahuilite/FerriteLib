import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { loadJson, parseCliArgs, getBoolFlag, runGitSync, runSync, findPwsh7 } from './engine/runtime.mjs';

export const repoRoot = fileURLToPath(new URL('../', import.meta.url));
export const config = loadJson(new URL('./repo.config.json', import.meta.url));
export const ci = process.env.GITHUB_ACTIONS === 'true';
export const dotnet = process.env.SCRIPT_ENGINE_DOTNET_EXE || (process.platform === 'win32' ? 'dotnet.exe' : 'dotnet');

export function options(argv, values = [], switches = []) {
  const { flags, positionals } = parseCliArgs(argv);
  if (positionals.length) throw new Error('Unexpected positional argument.');
  const opts = Object.create(null);
  for (const [name, value] of Object.entries(flags)) {
    if (Array.isArray(value)) throw new Error('Duplicate --' + name);
    if (values.includes(name)) {
      if (value === true || !value.trim()) throw new Error('--' + name + ' needs a value.');
      opts[name] = value;
    } else if (switches.includes(name)) {
      if (value !== true && !/^(true|false|yes|no|0|1)$/i.test(value)) throw new Error('Invalid --' + name + ' switch.');
      opts[name] = getBoolFlag(flags, name);
    } else throw new Error('Unknown option --' + name);
  }
  return opts;
}

export function required(opts, name) {
  if (!opts[name]) throw new Error('--' + name + ' is required.');
  return opts[name];
}

export function checked(result, action) {
  if (result.exitCode !== 0) {
    const error = new Error(action + ' failed (exit ' + result.exitCode + ').\n' + result.stdout + result.stderr);
    error.exitCode = result.exitCode;
    throw error;
  }
  return result.stdout;
}

export function git(root, args, opts = {}) {
  return checked(runGitSync(root, args, opts), 'git ' + args[0]);
}

export function pwshArgs(relativeScript, args) {
  return ['-NoProfile', '-NonInteractive', '-File', path.resolve(repoRoot, relativeScript), ...args];
}

export function powershell(relativeScript, args, opts = {}) {
  return runSync(findPwsh7(), pwshArgs(relativeScript, args), opts);
}

export function main(fn, errorExit = 1, { redact = false } = {}) {
  Promise.resolve().then(fn).then((exit) => {
    process.exitCode = exit ?? 0;
  }).catch((error) => {
    console.error(redact ? 'Script failed; inspect the retained run log.' : error.message);
    process.exitCode = errorExit;
  });
}

export function statIfPresent(p) {
  try { return fs.lstatSync(p); } catch (error) { if (error.code !== 'ENOENT') throw error; }
}


export function moveWithoutOverwrite(source, destination, directory = false) {
  const tuple = Buffer.from(JSON.stringify([source, destination])).toString('base64');
  const command = "$ErrorActionPreference = 'Stop'; $a = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('" + tuple +
    "')) | ConvertFrom-Json; [IO." + (directory ? 'Directory' : 'File') + "]::Move($a[0], $a[1])";
  checked(runSync(findPwsh7(), ['-NoProfile', '-NonInteractive', '-Command', command]), 'No-overwrite move');
}
