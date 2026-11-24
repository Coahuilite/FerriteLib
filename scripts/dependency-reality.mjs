import fs from 'node:fs';
import path from 'node:path';
import { main, options, powershell } from './fl-cli.mjs';

const backendPatterns = [
  /(?<![A-Za-z0-9_.])(UnityEngine\.|Verse\.)?(GUI|GUIUtility|GenMapUI|Mouse|Text|VerseWidgets|Widgets|Event)\s*\.\s*[A-Za-z_][A-Za-z0-9_]*/,
  /(?<![A-Za-z0-9_])UiNative\s*\.\s*Button\s*\((?:[^,()]|\([^()]*\))*\)/,
];

function findSites(text) {
  const sites = [];
  for (const [i, line] of text.split(/\r?\n/).entries()) {
    if (!line.trimStart().startsWith('//') && backendPatterns.some((p) => p.test(line))) sites.push(i + 1);
  }
  return sites;
}

function* scanFiles(root) {
  for (const entry of fs.readdirSync(root, { withFileTypes: true })) {
    const full = path.join(root, entry.name);
    if (entry.isDirectory() && entry.name !== 'obj' && entry.name !== 'bin') yield* scanFiles(full);
    else if (entry.isFile() && /\.cs$/i.test(entry.name)) yield full;
  }
}

function selfTest() {
  // The existing PowerShell rule-(c) controls, run over the same line scanner as real inputs.
  const cases = [
    ['Planted.cs', 'class Planted { void M() { bool b = Verse.Mouse.IsOver(default); } }\n// Mouse.IsOver in a comment must not count'],
    ['PlantedWorldLabel.cs', 'class Planted { void M() { GenMapUI.DrawPawnLabel(default, "x", default); } }\n// GenMapUI.DrawPawnLabel in a comment must not count'],
    ['PlantedRawHit.cs', 'class Planted { void M(Rect r) { if (UiNative.Button(r)) { } } }\n// UiNative.Button(r) in a comment must not count'],
    ['PlantedMigratedHit.cs', 'class Migrated { void M(Rect r, UiWidgetContext ctx) { if (UiNative.Button(r, ctx)) { } } }'],
    ['PlantedLocals.cs', 'class PlantedLocals { int M(string text, int mouseX) { return text.Length + mouseX; } }'],
  ];
  const sites = cases.flatMap(([file, content]) => findSites(content).map((line) => file + ':' + line));
  if (sites.length !== 3 || !sites[0].endsWith(':1') ||
      !sites.includes('PlantedWorldLabel.cs:1') || !sites.includes('PlantedRawHit.cs:1') ||
      sites.some((s) => /^Planted(MigratedHit|Locals)\.cs:/.test(s))) {
    console.error('SELFTEST: rule (c) did not classify the retained control cases correctly.');
    return false;
  }
  console.log('selftest ok: raw backend, in-world and context-free calls detected; comments, migrated hit and lowercase locals ignored');
  return true;
}

main(() => {
  const o = options(process.argv.slice(2), ['assembly', 'source-root', 'allowlist'], ['self-test']);
  if (o['self-test'] && !selfTest()) return 1;
  if (!o.assembly && !o['source-root']) {
    if (o['self-test']) {
      console.log('[dependency-reality] selftest only: scan proven live, no target supplied.');
      return 0;
    }
    console.error('Nothing to check: pass --assembly and/or --source-root (or --self-test).');
    return 2;
  }
  if (o['source-root'] && !o.allowlist) {
    console.error('Rule (c) needs both --source-root and --allowlist.');
    return 2;
  }

  let failed = false;
  if (o.assembly) {
    // The supported legacy reader checks AssemblyRef and actual MemberRef -> TypeRef ownership.
    const result = powershell('tools/dependency-reality.ps1', ['-Assembly', path.resolve(o.assembly)]);
    process.stdout.write(result.stdout);
    process.stderr.write(result.stderr);
    failed = result.exitCode !== 0;
  }
  if (o['source-root']) {
    const root = path.resolve(o['source-root']);
    const entries = fs.readFileSync(o.allowlist, 'utf8').split(/\r?\n/).map((line) => line.trim())
      .filter((line) => line && !line.startsWith('#')).map((name) => path.resolve(root, name));
    const allowed = new Set(entries.map((name) => name.toLowerCase()));
    const offenders = [];
    let count = 0;
    for (const name of entries) {
      if (!fs.statSync(name, { throwIfNoEntry: false })?.isFile()) {
        console.error('FAIL (c) allowlist names a file that no longer exists: ' + name);
        failed = true;
      }
    }
    for (const file of scanFiles(root)) {
      const lines = findSites(fs.readFileSync(file, 'utf8'));
      count += lines.length;
      if (lines.length && !allowed.has(file.toLowerCase())) offenders.push(file);
    }
    if (offenders.length) {
      console.error('FAIL (c) undeclared boundary call sites (' + offenders.length + ' file(s)): ' + offenders.join('; ') +
        ' — declare the chrome boundary or use the context-aware library seam.');
      failed = true;
    } else console.log('boundary call sites: ' + count + ', all inside the declared allowlist');
  }
  if (!failed) console.log('[dependency-reality] requested rule groups satisfied.');
  return failed ? 1 : 0;
}, 1, { redact: false });
