import fs from 'node:fs';
import path from 'node:path';
import { normalizeComparePath } from './engine/runtime.mjs';
import { git, main, options, repoRoot } from './fl-cli.mjs';

function* statements(lines) {
  let depth = 0, buffer = '', start = 0;
  for (const [i, raw] of lines.entries()) {
    const code = raw.split('//', 1)[0];
    if (!buffer) start = i + 1;
    buffer += ' ' + code;
    for (const ch of code) {
      if (ch === '(' || ch === '[') depth++;
      else if ((ch === ')' || ch === ']') && depth > 0) depth--;
    }
    if (!depth) {
      yield { start, text: buffer };
      buffer = '';
    }
  }
  if (buffer.trim()) yield { start, text: buffer };
}

function* argumentsOf(text, method) {
  // Keep the original single nested-group rule without ambiguous regex backtracking on long C# lines.
  const start = new RegExp(method + '\\(', 'gi');
  for (const match of text.matchAll(start)) {
    const argStart = match.index + match[0].length;
    let depth = 0;
    let nested = 0;
    for (let i = argStart; i < text.length; i++) {
      if (text[i] === '(') {
        if (++nested > 1) break;
        depth++;
      } else if (text[i] === ')') {
        if (depth === 0) {
          yield text.slice(argStart, i);
          break;
        }
        depth--;
      }
    }
  }
}

function scan(name, source) {
  const lines = source.split(/\r?\n/);
  const code = lines.map((line) => line.split('//', 1)[0]).join('\n');
  const knownArrays = new Set();
  for (const [, id] of code.matchAll(/\b(?:char|string)\s*\[\s*\]\s+([A-Za-z_][A-Za-z0-9_]*)/g)) {
    const scalar = new RegExp('\\b[A-Za-z_][A-Za-z0-9_.<>?]*\\s+' + id + '\\b');
    if (!scalar.test(code)) knownArrays.add(id);
  }
  const hits = [];
  for (const { start, text } of statements(lines)) {
    const hit = (reason) => hits.push(name + ':' + start + ': ' + reason + ' :: ' + text.trim());
    for (const argument of argumentsOf(text, '\\.Split')) {
      const normalized = argument.replace(/'(?:[^'\\]|\\.)*'|"(?:[^"\\]|\\.)*"/g, 'LIT');
      if (!normalized.trim() || /new\b|\[/i.test(normalized)) continue;
      const parts = normalized.split(',');
      if (knownArrays.has(parts[0].trim())) continue;
      if (parts.length === 1) hit('Split(single element) binds the optional-options overload net472 lacks');
      else if (/StringSplitOptions/i.test(normalized)) hit('Split(single element, StringSplitOptions)');
    }

    if (/\.Contains\([^)]*StringComparison/i.test(text)) hit('Contains(String, StringComparison)');
    for (const method of ['Contains', 'StartsWith', 'EndsWith']) {
      for (const arg of argumentsOf(text, '\\.' + method)) {
        if (arg.trim().startsWith("'")) hit(method + '(char) is a netstandard2.1-only overload (EndsWith throws MethodAccessException)');
      }
    }
    if (/\.Replace\([^)]*StringComparison/i.test(text)) hit('Replace(String, String, StringComparison)');
    for (const arg of argumentsOf(text, 'string\\.Join')) {
      if (arg.trim().startsWith("'")) hit('string.Join(char, ...) is a netstandard2.1-only overload');
    }
    if (/Path\.GetRelativePath\(/i.test(text)) hit('Path.GetRelativePath');
    if (/\.Trim(Start|End)\(\s*\)/i.test(text)) hit('TrimStart()/TrimEnd() with no arguments');
  }
  return hits;
}

function selfTest() {
  // Port of the five retained PowerShell controls, with the same hit counts.
  const cases = [
    ['explicit array', "class C { void M(string s) { s.Split(new[] { ',' }, StringSplitOptions.None); } }", 0],
    ['typed array variable', "class C { static readonly char[] Lines = new[] { ',',';' }; void M(string s) { s.Split(Lines, StringSplitOptions.None); } }", 0],
    ['scalar overload', "class C { void M(string s) { s.Split(',', StringSplitOptions.None); } }", 1],
    ['unknown variable', "class C { void M(string s) { s.Split(separators, StringSplitOptions.None); } }", 1],
    ['shadowed scalar', "class C { static readonly char[] Lines = new[] { ',',';' }; void M(string s) { char Lines = ','; s.Split(Lines, StringSplitOptions.None); } }", 1],
  ];
  for (const [name, code, expected] of cases) {
    const hits = scan(name, code).length;
    if (hits !== expected) throw new Error('net472 trap fixture failed: ' + name + ', hits=' + hits + ', expected=' + expected);
    console.log('[net472-traps] fixture ' + name + ': hits=' + hits + ' expected=' + expected);
  }
}

function* csFiles(dir) {
  for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
    const full = path.join(dir, entry.name);
    if (entry.isDirectory() && !/^(obj|bin)$/i.test(entry.name)) yield* csFiles(full);
    else if (entry.isFile() && /\.cs$/i.test(entry.name)) yield full;
  }
}

main(() => {
  const o = options(process.argv.slice(2), ['sha', 'path', 'repo-root', 'minimum-repo-files'], ['self-test']);
  if (o['self-test']) return selfTest();
  if (o.sha && o.path) throw new Error('Use either --sha or --path.');
  const minimum = Number(o['minimum-repo-files'] || 10);
  if (!Number.isSafeInteger(minimum) || minimum < 1) throw new Error('--minimum-repo-files must be a positive integer.');

  let hits = [];
  if (o.path) {
    const root = path.resolve(o.path);
    const files = [...csFiles(root)];
    if (!files.length) throw new Error('NOT SCANNED: no C# files found (obj and bin are skipped).');
    for (const file of files) hits = hits.concat(scan(path.relative(root, file), fs.readFileSync(file, 'utf8')));
    console.log('scan scope: ' + root + ' (' + files.length + ' .cs files)');
  } else {
    const root = path.resolve(o['repo-root'] || repoRoot);
    const top = git(root, ['rev-parse', '--show-toplevel']).trim();
    if (normalizeComparePath(top) !== normalizeComparePath(root) ||
        !fs.existsSync(path.join(root, 'Source/FerriteLib.UiKit')) ||
        !fs.existsSync(path.join(root, 'About/About.xml'))) {
      throw new Error('NOT SCANNED: not the selected FerriteLib work tree. Use --path for an exported tree.');
    }
    const commit = git(root, ['rev-parse', '--verify', '--end-of-options', (o.sha || 'HEAD') + '^{commit}']).trim();
    const files = git(root, ['ls-tree', '-r', '--name-only', '-z', commit, '--', 'Source', 'tools'])
      .split('\0').filter((name) => /\.cs$/i.test(name));
    if (files.length < minimum) throw new Error('NOT SCANNED: revision holds only ' + files.length + ' C# files, below the floor of ' + minimum + '.');
    for (const file of files) hits = hits.concat(scan(file, git(root, ['show', commit + ':' + file])));
    console.log('scan scope: ' + commit + ' (' + files.length + ' .cs files)');
  }
  for (const hit of hits) console.log(hit);
  console.log('HITS=' + hits.length);
  return hits.length ? 2 : 0;
}, 3, { redact: false });
