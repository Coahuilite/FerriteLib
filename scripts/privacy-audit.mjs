import fs from 'node:fs';
import path from 'node:path';
import { batchByUtf16Budget, runGitSync, spawnGitStreaming } from './engine/runtime.mjs';
import { runPrivacyAudit, resolveRuntimeIdentity } from './engine/privacy-core.mjs';
import { options, config, repoRoot, main, git } from './fl-cli.mjs';

// Expand only block-prefix tabs. Slicing N columns then leaves the unused
// spaces of a split tab without changing tabs in the Markdown content.
function expandBlockTabs(line) {
  if (!line.includes('\t')) return line;
  const prefix = /^[ \t>]*(?:(?:[-+*]|[0-9]{1,9}[.)])[ \t]+)?/.exec(line)[0];
  let expanded = '';
  for (const ch of prefix) expanded += ch === '\t' ? ' '.repeat(4 - expanded.length % 4) : ch;
  return expanded + line.slice(prefix.length);
}

// Keep code examples out of the link scan. A fence closes only with its own
// marker; an inline code span closes with a backtick run of exactly its length.
function* markdownProse(text) {
  let fence = '', quoteDepth = 0, listIndent = 0, lines = [];
  for (const raw of [...text.split('\n'), '']) {
    let line = expandBlockTabs(raw);
    const prefix = /^(?: {0,3}> ?)+/.exec(line)?.[0] || '';
    const depth = prefix.split('>').length - 1;
    line = line.slice(prefix.length);
    const inItem = !line.trim() || line.startsWith(' '.repeat(listIndent));
    if (fence && depth >= quoteDepth && inItem) {
      const close = /^ {0,3}(`+|~+)[ \t]*$/.exec(line.slice(listIndent));
      if (depth === quoteDepth && close?.[1].startsWith(fence)) fence = '';
      continue;
    }
    fence = ''; // Leaving a list item or quotation also ends its code block.
    if (!inItem || depth !== quoteDepth) listIndent = 0;
    quoteDepth = depth;
    line = line.slice(listIndent);
    if (!lines.length && line.startsWith('    ')) continue; // Indented code cannot interrupt a paragraph.
    const divider = /^ {0,3}(?:(?:\*[ \t]*){3,}|(?:_[ \t]*){3,}|(?:-[ \t]*){3,})$/.test(line);
    const item = !divider && /^ {0,3}(?:[-+*]|\d{1,9}[.)]) {1,4}(?=\S)/.exec(line);
    if (item) { listIndent += item[0].length; line = line.slice(item[0].length); }
    const marker = /^ {0,3}(`{3,}|~{3,})(.*)$/.exec(line);
    if (marker && !(marker[1][0] === '`' && marker[2].includes('`'))) fence = marker[1];
    if (!fence && line.trim()) lines.push(line);
    if (lines.length && (fence || divider || !line.trim() || /^ {0,3}(?:#{1,6}(?:\s|$)|(?:=+|-+)[ \t]*$)/.test(line))) {
      yield lines.join('\n').replace(/(?<![\\`])(`+)(?!`)[\s\S]*?(?<!`)\1(?!`)/g, 'CODE');
      lines = [];
    }
  }
}

// A bare destination can contain balanced parentheses. Stop at its closing
// delimiter, not at a parenthesis that belongs to the path itself.
function linkDestination(tail, inline) {
  const input = tail.trimStart();
  const angle = input.startsWith('<');
  let i = angle ? 1 : 0, depth = 0;
  for (; i < input.length; i++) {
    const c = input[i];
    if (c === '\\' && /[!-/:-@\[-`{-~]/.test(input.charAt(i + 1))) { i++; continue; }
    if (angle) {
      if (c === '>') break;
      if (c === '<' || c === '\n') return;
    } else {
      if (/\s/.test(c) || (c === ')' && depth === 0)) break;
      if (c === '(') depth++;
      if (c === ')') depth--;
    }
  }
  if (depth || (angle && input[i] !== '>')) return;
  const rest = input.slice(i + (angle ? 1 : 0));
  if (inline && !/^(?:\s+(?:"(?:\\.|[^"\\])*"|'(?:\\.|[^'\\])*'|\((?:\\.|[^)\\])*\)))?\s*\)/.test(rest)) return;
  return input.slice(angle ? 1 : 0, i).replace(/\\([!-/:-@\[-`{-~])/g, '$1');
}

function publicDocRules(name, text) {
  const rules = new Set();
  text = text.replace(/\r\n?/g, '\n');
  const header = text.startsWith('---') && /^---[ \t]*\n([\s\S]*?)^---[ \t]*$/m.exec(text);
  // Strip only the first mapping key's indentation. Nested fields stay indented.
  const indent = header && header.index === 0 && /^( *)(?![ \t#\n])[^\n]+?:(?=[ \t]|$)/m.exec(header[1]);
  const fields = indent ? header[1].split('\n').filter(s => s.startsWith(indent[1])).map(s => s.slice(indent[1].length)).join('\n') : '';
  if (/^["']?document_type["']?[ \t]*:[ \t]+["']?(?:work_order|dispatch|worker_report|coordinator_summary)["']?[ \t]*(?:#.*)?$/im.test(fields) &&
      /^["']?(?:work_order_id|attempt_id|writeScope)["']?[ \t]*:([ \t]|$)/im.test(fields)) {
    rules.add('private exchange frontmatter: remove internal dispatch metadata');
  }
  for (const block of markdownProse(text)) {
    const opens = [];
    for (const token of block.matchAll(/\\[!-/:-@\[-`{-~]|<file:\/\/[^<>\x00-\x20]*>|\[|\]/gi)) {
      if (token[0][0] === '<') { rules.add('file URI: use a repository link or public URL'); continue; }
      if (token[0] === '[') { opens.push(token.index); continue; }
      if (token[0] !== ']' || !opens.length) continue;
      const start = opens.pop(), end = token.index + 1;
      const inline = block[end] === '(';
      if (!inline && !(block[end] === ':' && /^ {0,3}$/.test(block.slice(block.lastIndexOf('\n', start) + 1, start)))) continue;
      const target = linkDestination(block.slice(end + 1), inline);
      if (!target) continue;
      if (/^file:\/\//i.test(target)) {
        rules.add('file URI: use a repository link or public URL');
        continue;
      }
      if (/^(?:[a-z][a-z0-9+.-]*:|\/|#|\?)/i.test(target)) continue;
      let local = target.split(/[?#]/, 1)[0];
      // Decode valid runs independently so a literal or malformed percent cannot hide a control byte.
      local = local.replace(/(?:%[0-9a-f]{2})+/gi, run => Buffer.from(run.replaceAll('%', ''), 'hex').toString('utf8'));
      if (/[\x00-\x1f]/.test(local)) {
        rules.add('invalid link target: remove control characters from the path');
        continue;
      }
      const resolved = path.resolve(repoRoot, path.dirname(name), local.replaceAll('\\', '/'));
      const rel = path.relative(repoRoot, resolved);
      if (rel === '..' || rel.startsWith('..' + path.sep) || path.isAbsolute(rel)) {
        rules.add('repo-escaping relative link: link inside the repository or use a public URL');
      }
    }
  }
  return rules;
}

function readWorkingDoc(name) {
  // Do not traverse a directory link, even if the index still lists regular children.
  let file = repoRoot;
  const parts = path.normalize(name).split(path.sep);
  for (const [i, part] of parts.entries()) {
    file = path.join(file, part);
    const stat = fs.lstatSync(file, { throwIfNoEntry: false });
    if (!stat || stat.isSymbolicLink() || (i === parts.length - 1 ? !stat.isFile() : !stat.isDirectory())) return;
  }
  return fs.readFileSync(file);
}

function decodeMarkdown(bytes) {
  const bom = bytes.length >= 2 && bytes.readUInt16BE(0);
  const encoding = bom === 0xfffe ? 'utf-16le' : bom === 0xfeff ? 'utf-16be' : 'utf-8';
  const text = new TextDecoder(encoding, { fatal: true }).decode(bytes);
  if (/[\x00-\x08\x0b\x0c\x0e-\x1f\x7f]/.test(text)) throw new Error('Binary Markdown');
  return text;
}

const isPublicDoc = name => /\.md$/i.test(name) && !/^dist[\\/]/i.test(name);
const regularMode = mode => mode === '100644' || mode === '100755';

function auditDoc(name, blob, revision = '') {
  if (!isPublicDoc(name)) return true;
  const label = '[FAIL] public-doc ' + (revision ? revision + ':' : '') + name + ': ';
  let text;
  try {
    const bytes = blob ? git(repoRoot, ['cat-file', 'blob', blob], { encoding: null, maxBuffer: Infinity }) : readWorkingDoc(name);
    if (bytes === undefined) return true; // Deleted or no longer a regular working file.
    text = decodeMarkdown(bytes);
  } catch {
    console.error(label + 'encoding: unreadable or binary Markdown; use UTF-8 or BOM-marked UTF-16');
    return false;
  }
  const rules = publicDocRules(name, text);
  for (const rule of rules) console.error(label + rule);
  return !rules.size;
}

function auditPublicDocs(o) {
  const candidates = o['candidate-list'];
  let names;
  if (candidates) {
    names = fs.readFileSync(candidates, 'utf8').split(/\r?\n/).map(s => s.trim());
  } else if (o.staged) {
    names = git(repoRoot, ['ls-files', '--stage', '-z']).split('\0')
      .filter(record => regularMode(record.split(' ', 1)[0]))
      .map(record => record.slice(record.indexOf('\t') + 1));
  } else {
    names = git(repoRoot, ['ls-files', '-z']).split('\0');
  }
  let ok = true;
  for (const name of new Set(names)) {
    if (!auditDoc(name, o.staged ? ':' + name : undefined)) ok = false;
  }
  return ok;
}

function auditOutgoingDocs(revisions) {
  let ok = true;
  // A later fix does not remove an earlier blob from the outgoing payload.
  for (const rev of git(repoRoot, ['rev-list', ...revisions]).trim().split(/\s+/).filter(Boolean)) {
    const raw = git(repoRoot, ['diff-tree', '--root', '-m', '-r', '--no-renames', '--diff-filter=AMT',
      '--no-commit-id', '--raw', '--no-abbrev', '-z', rev]).split('\0');
    for (let i = 0; i < raw.length - 1; i += 2) {
      const [, mode, , blob] = raw[i].split(' ');
      if (regularMode(mode) && !auditDoc(raw[i + 1], blob, rev)) ok = false;
    }
  }
  return ok;
}

// Compare endpoints without canonicalizing paths, usernames, ports, or protocols.
function normalizeRemoteUrl(url) {
  const stripSuffix = value => value.replace(/\/+$/, '').replace(/\.git$/, '').replace(/\/+$/, '');
  const scheme = /^([a-z][a-z0-9+.-]*:\/\/)([^/?#]*)(.*)$/i.exec(url);
  if (scheme) {
    const [, prefix, authority, rest] = scheme;
    const hostStart = authority.lastIndexOf('@') + 1;
    const host = authority.slice(hostStart).replace(/^(\[[^\]]+\]|[^:]+)/, s => s.toLowerCase());
    // A repository suffix is not a hostname suffix or a query/fragment.
    const endpoint = /[?#]/.test(rest) ? rest : stripSuffix(rest);
    return prefix.toLowerCase() + authority.slice(0, hostStart) + host + endpoint;
  }
  // Git also accepts scp-style SSH addresses; do not interpret a drive path as a host.
  if (/^[a-z]:/i.test(url)) return stripSuffix(url);
  const scp = /^((?:[^@/:\\]+@)?)(\[[^\]]+\]|[^@/:\\]+):(.*)$/.exec(url);
  return scp ? scp[1] + scp[2].toLowerCase() + ':' + stripSuffix(scp[3]) : stripSuffix(url);
}

function newRefExclusions(remote, pushUrl, ref) {
  const fail = reason => {
    throw new Error('Cannot determine outgoing range for ' + ref + ': ' + reason +
      '. Use a named remote with matching fetch and push URLs, or after correcting the addresses run git fetch <remote> before retrying.');
  };
  let names, pushUrls, fetchUrl;
  try {
    names = git(repoRoot, ['remote']).split(/\r?\n/);
  } catch {
    fail('Git could not list named remotes');
  }
  if (!names.includes(remote)) fail('push target is not a named remote');
  try {
    pushUrls = git(repoRoot, ['remote', 'get-url', '--push', '--all', remote]).replace(/\r?\n$/, '').split(/\r?\n/);
    fetchUrl = git(repoRoot, ['remote', 'get-url', remote]).replace(/\r?\n$/, '');
  } catch {
    fail('Git could not read the remote fetch and push addresses');
  }
  if (pushUrls.length !== 1 || !pushUrls[0]) fail('remote must have exactly one push URL');
  if (normalizeRemoteUrl(pushUrls[0]) !== normalizeRemoteUrl(pushUrl)) fail('remote push URL differs from the hook URL');
  if (!fetchUrl || normalizeRemoteUrl(fetchUrl) !== normalizeRemoteUrl(pushUrls[0])) fail('remote fetch and push URLs differ');
  return ['--not', '--remotes=' + remote];
}

function auditPushRecords(remote, pushUrl, input) {
  let ok = true;
  let exclusions;
  for (const line of input.split(/\r?\n/).filter(Boolean)) {
    const record = /^([^\x00-\x20\x7f]+) ([0-9a-f]{40}|[0-9a-f]{64}) ([^\x00-\x20\x7f]+) ([0-9a-f]{40}|[0-9a-f]{64})$/i.exec(line);
    if (!record || record[2].length !== record[4].length) {
      throw new Error('Cannot determine outgoing range: malformed pre-push record.');
    }
    const [, , local, ref, previous] = record;
    if (/^0+$/.test(local)) continue; // Deleting a ref sends no commits.
    const revisions = /^0+$/.test(previous)
      ? [local, ...(exclusions ??= newRefExclusions(remote, pushUrl, ref))]
      : [previous + '..' + local];
    console.log('pre-push: checking outgoing documents for ' + ref);
    try {
      if (!auditOutgoingDocs(revisions)) ok = false;
    } catch {
      throw new Error('Cannot determine outgoing range for ' + ref + ': Git could not resolve or read the commits.');
    }
  }
  return ok;
}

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
    if (!auditOutgoingDocs([range])) return false;
  } else console.log('pre-push: no upstream configured; report all local commits manually');
  const tags = git(repoRoot, ['tag', '--list']).trim();
  console.log(tags ? 'pre-push: local tags; pushing a tag triggers Release CI\n' + tags : 'pre-push: no local tags');
  return true;
}

async function auditLegacyRuntimeTokens(o) {
  if (process.env.GITHUB_ACTIONS === 'true' || process.env.TF_BUILD === 'True') return true;
  const { username, hostname } = resolveRuntimeIdentity();
  const effective = [username, hostname];
  // The shared core intentionally ignores short/common tokens. Check precisely those original FL
  // tokens it did not check: the legacy contract has no token-length or common-name exemption.
  const ignored = new Set(['runner', 'admin', 'administrator', 'user', 'root', 'localhost', 'desktop', 'laptop', 'workstation']);
  const scanned = new Set([username, hostname].filter((t) => t.length >= 4 && !ignored.has(t.toLowerCase())));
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
  const o = options(process.argv.slice(2), ['candidate-list', 'push-remote', 'push-url'], ['full-history', 'pre-push', 'staged']);
  const hookPush = o['push-remote'] || o['push-url'];
  if (hookPush && (!o['push-remote'] || !o['push-url'] || !o['full-history'] || o['pre-push'] || o.staged || o['candidate-list'])) {
    throw new Error('Hook mode requires --push-remote, --push-url and --full-history without other review modes.');
  }
  // Only the hook mode consumes stdin; read it before launching Git children.
  // The URL is required hook context, never printed (it may contain credentials).
  const records = hookPush && fs.readFileSync(0, 'utf8');
  if (hookPush) {
    const shallow = git(repoRoot, ['rev-parse', '--is-shallow-repository']).trim();
    if (shallow === 'true') throw new Error('Cannot determine outgoing range in a shallow repository; run git fetch --unshallow first.');
    if (shallow !== 'false') throw new Error('Cannot determine outgoing range: Git could not establish whether this repository is shallow.');
  }
  const result = await runPrivacyAudit({
    repoRoot,
    policy: config.privacy,
    fullHistory: o['full-history'],
    prePush: o['pre-push'],
    staged: o.staged,
    candidateList: o['candidate-list'] && path.resolve(o['candidate-list']),
    log: (message) => { if (message !== 'PRIVACY AUDIT CLEAN') console.log(message); },
  });
  if (!result.ok || !await auditLegacyRuntimeTokens(o) || !auditPublicDocs(o)) return 1;
  if (o['pre-push'] && !await reportPrePush()) return 1;
  if (hookPush && !auditPushRecords(o['push-remote'], o['push-url'], records)) return 1;
  console.log('PRIVACY AUDIT CLEAN');
  return 0;
});
