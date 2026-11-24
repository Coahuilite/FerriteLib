import fs from 'node:fs';
import path from 'node:path';
import { createDeterministicZipFromDirectory } from './archive.mjs';
import { ExclusiveDraft, promoteReusableDeliverySlot } from './dist-stage.mjs';
import { auditPublicArchiveBytes, auditPublicDirectoryBytes } from './software-pack.mjs';
import { runGitSync, sha256File, toPosixRel } from './runtime.mjs';

export function pruneModXmlForVersions(aboutXmlText, loadFoldersXmlText, versions) {
  const versionSet = new Set(versions);
  const prunedAbout = aboutXmlText.replace(
    /(<supportedVersions\b[^>]*>)([\s\S]*?)(<\/supportedVersions>)/i,
    (_m, open, inner, close) => {
      const kept = inner.replace(/<li\b[^>]*>([\s\S]*?)<\/li>\s*/gi, (liMatch, v) => (
        versionSet.has(String(v).trim()) ? liMatch : ''
      ));
      return `${open}${kept}${close}`;
    },
  );
  for (const v of versions) {
    const re = new RegExp(`<li\\b[^>]*>\\s*${v.replace('.', '\\.')}\\s*<\\/li>`, 'i');
    if (!re.test(prunedAbout)) {
      throw new Error(`About.xml does not declare supportedVersion '${v}'.`);
    }
  }

  const prunedLoadFolders = loadFoldersXmlText.replace(
    /<v(\d+\.\d+)\b[^>]*>[\s\S]*?<\/v\1>\s*/gi,
    (block, v) => (versionSet.has(v) ? block : ''),
  );
  for (const v of versions) {
    const re = new RegExp(`<v${v.replace('.', '\\.')}\\b[^>]*>[\\s\\S]*?<\\/v${v.replace('.', '\\.')}>`, 'i');
    if (!re.test(prunedLoadFolders)) {
      throw new Error(`LoadFolders.xml does not declare <v${v}>.`);
    }
  }
  return { aboutXml: prunedAbout, loadFoldersXml: prunedLoadFolders };
}

export function parseFerriteLibVersionTxt(text, expectedTag) {
  const lines = String(text || '').split(/\r?\n/).map((l) => l.trim()).filter(Boolean);
  if (lines.length === 0) throw new Error('FerriteLib version.txt is empty.');
  const expectedFirst = `FerriteLib ${expectedTag}`;
  if (lines[0] !== expectedFirst) {
    throw new Error(`version.txt header '${lines[0]}' does not match '${expectedFirst}'.`);
  }

  // Legacy 5-line format (published RW1.6 pre-target-stamp releases)
  if (lines.length === 5) {
    if (lines[1] !== 'build=github') throw new Error(`version.txt build line mismatch: '${lines[1]}'`);
    const cm = /^commit=([0-9a-f]{7,40})$/.exec(lines[2]);
    if (!cm) throw new Error(`version.txt commit line invalid: '${lines[2]}'`);
    const sm = /^payload-sha256=([0-9a-fA-F]{64})$/.exec(lines[3]);
    if (!sm) throw new Error(`version.txt payload-sha256 line invalid: '${lines[3]}'`);
    if (!lines[4].startsWith('source ')) throw new Error(`version.txt source line invalid: '${lines[4]}'`);
    return {
      format: 'legacy-5line',
      tag: expectedTag,
      build: 'github',
      commit: cm[1],
      target: 'RimWorld16',
      payloadSha256: sm[1].toLowerCase(),
      source: lines[4].slice('source '.length).trim(),
      target16: null,
    };
  }

  // Current 10-line target-stamped format (FL 0.9 stage-package output)
  const kv = new Map();
  let source = null;
  for (let i = 1; i < lines.length; i += 1) {
    const line = lines[i];
    if (line.startsWith('source ')) {
      if (source !== null) throw new Error('Duplicate source line in version.txt.');
      source = line.slice('source '.length).trim();
      continue;
    }
    const eq = line.indexOf('=');
    if (eq <= 0) throw new Error(`Malformed key=value line in version.txt: '${line}'`);
    const k = line.slice(0, eq);
    const v = line.slice(eq + 1);
    if (kv.has(k)) throw new Error(`Duplicate field '${k}' in version.txt.`);
    kv.set(k, v);
  }

  const requiredKeys = [
    'build',
    'commit',
    'target',
    'payload-1.6-sha256',
    'framework-1.6',
    'mvid-1.6',
    'identity-1.6',
    'payload-sha256',
  ];
  const target = kv.get('target');
  if (target !== 'RimWorld16') {
    throw new Error(`RW1.6 carrier acquisition refuses non-RimWorld16 target '${target ?? '(missing)'}'.`);
  }
  if (lines.length !== 10 || !source) {
    throw new Error(`Expected 10-line RimWorld16 version.txt (got ${lines.length} lines).`);
  }
  for (const req of requiredKeys) {
    if (!kv.has(req) || !kv.get(req)) {
      throw new Error(`Missing required field '${req}' in 10-line version.txt.`);
    }
  }
  if (kv.get('build') !== 'github') {
    throw new Error(`version.txt build flavor must be 'github', found '${kv.get('build')}'.`);
  }
  const commit = kv.get('commit');
  if (!/^[0-9a-f]{7,40}$/.test(commit)) {
    throw new Error(`Invalid commit '${commit}' in version.txt.`);
  }
  const sha16 = kv.get('payload-1.6-sha256').toLowerCase();
  const shaCompat = kv.get('payload-sha256').toLowerCase();
  if (!/^[0-9a-f]{64}$/.test(sha16) || !/^[0-9a-f]{64}$/.test(shaCompat)) {
    throw new Error('Invalid SHA-256 hex in version.txt.');
  }
  if (sha16 !== shaCompat) {
    throw new Error(`Conflicting SHA-256 values in version.txt: payload-1.6-sha256=${sha16} vs payload-sha256=${shaCompat}`);
  }
  return {
    format: 'target-10line',
    tag: expectedTag,
    build: 'github',
    commit,
    target,
    payloadSha256: sha16,
    source,
    target16: {
      sha256: sha16,
      framework: kv.get('framework-1.6'),
      mvid: kv.get('mvid-1.6').toLowerCase(),
      identity: kv.get('identity-1.6'),
    },
  };
}

export function stageModPackage({
  repoRoot,
  repoStyle,
  slotName,
  deliveryDir,
  topLevelFolder,
  versions,
  payloadFiles,
  extraContentCopies = [],
  versionTxtLines,
  forbiddenTopDirs = [],
  forbiddenFileNames = [],
  expectedExactFiles = null,
  createZip = false,
  zipTargetPath = null,
  includeRootEntryInZip = false,
  utcTimestamp = null,
  excludeRecoveryInside = [],
  auditReleaseBytes = false,
}) {
  const absRoot = path.resolve(repoRoot);
  const aboutPath = path.join(absRoot, 'About', 'About.xml');
  const loadPath = path.join(absRoot, 'LoadFolders.xml');
  const licensePath = path.join(absRoot, 'LICENSE');
  for (const req of [aboutPath, loadPath, licensePath]) {
    if (!fs.existsSync(req)) throw new Error(`Missing required mod packaging input: ${req}`);
  }
  for (const pf of payloadFiles) {
    if (!fs.existsSync(pf.sourcePath)) throw new Error(`Missing payload DLL: ${pf.sourcePath}`);
  }

  const draft = new ExclusiveDraft(absRoot, `mod-${slotName}`, { repoStyle });
  try {
    const candidateDir = path.join(draft.dir, topLevelFolder);
    fs.mkdirSync(path.join(candidateDir, 'About'), { recursive: true });
    for (const v of versions) {
      fs.mkdirSync(path.join(candidateDir, v, 'Assemblies'), { recursive: true });
    }

    const { aboutXml, loadFoldersXml } = pruneModXmlForVersions(
      fs.readFileSync(aboutPath, 'utf8'),
      fs.readFileSync(loadPath, 'utf8'),
      versions,
    );
    fs.writeFileSync(path.join(candidateDir, 'About', 'About.xml'), aboutXml, 'utf8');
    fs.writeFileSync(path.join(candidateDir, 'LoadFolders.xml'), loadFoldersXml, 'utf8');
    fs.copyFileSync(licensePath, path.join(candidateDir, 'LICENSE'));

    for (const pf of payloadFiles) {
      const dst = path.join(candidateDir, pf.relativePath);
      fs.mkdirSync(path.dirname(dst), { recursive: true });
      fs.copyFileSync(pf.sourcePath, dst);
      if (sha256File(dst) !== sha256File(pf.sourcePath)) {
        throw new Error(`Payload byte verification failed after copy: ${pf.relativePath}`);
      }
    }

    for (const item of extraContentCopies) {
      const dst = path.join(candidateDir, item.relativePath);
      fs.mkdirSync(path.dirname(dst), { recursive: true });
      fs.copyFileSync(item.sourcePath, dst);
    }

    fs.writeFileSync(path.join(candidateDir, 'version.txt'), `${versionTxtLines.join('\r\n')}\r\n`, 'utf8');

    // Assertions on finished candidate tree before any existing delivery is touched.
    for (const forbDir of forbiddenTopDirs) {
      if (fs.existsSync(path.join(candidateDir, forbDir))) {
        throw new Error(`Staged mod package contains forbidden directory: ${forbDir}`);
      }
    }
    const stagedFiles = [];
    const walk = (d) => {
      for (const e of fs.readdirSync(d, { withFileTypes: true })) {
        const full = path.join(d, e.name);
        if (e.isDirectory()) walk(full);
        else if (e.isFile()) stagedFiles.push(toPosixRel(candidateDir, full));
      }
    };
    walk(candidateDir);
    stagedFiles.sort();

    const lowerStaged = stagedFiles.map((f) => f.toLowerCase());
    for (const forbName of forbiddenFileNames) {
      if (lowerStaged.some((f) => f.endsWith(`/${forbName.toLowerCase()}`) || f === forbName.toLowerCase())) {
        throw new Error(`Staged mod package contains forbidden file: ${forbName}`);
      }
    }
    if (lowerStaged.some((f) => f.endsWith('.pdb') || f.endsWith('.gitkeep'))) {
      throw new Error('Staged mod package contains build debris (.pdb or .gitkeep).');
    }

    if (expectedExactFiles) {
      const expLower = expectedExactFiles.map((f) => f.toLowerCase()).sort();
      const actLower = [...lowerStaged].sort();
      if (JSON.stringify(actLower) !== JSON.stringify(expLower)) {
        throw new Error(`Closed file set mismatch.\nExpected: ${expLower.join(', ')}\nActual:   ${actLower.join(', ')}`);
      }
    }

    let zipCandidatePath = null;
    let zipReceipt = null;
    if (createZip) {
      if (!zipTargetPath) throw new Error('zipTargetPath is required when createZip=true.');
      let ts = utcTimestamp;
      if (!ts) {
        const dateRes = runGitSync(absRoot, ['log', '-1', '--format=%aI']);
        if (dateRes.exitCode !== 0 || !String(dateRes.stdout).trim()) {
          throw new Error('Cannot resolve git commit timestamp for deterministic ZIP; pass explicit utcTimestamp.');
        }
        ts = String(dateRes.stdout).trim();
      }
      zipCandidatePath = path.join(draft.dir, path.basename(zipTargetPath));
      zipReceipt = createDeterministicZipFromDirectory({
        sourceDir: candidateDir,
        zipPath: zipCandidatePath,
        topLevelFolder,
        includeRootEntry: includeRootEntryInZip,
        utcTimestamp: ts,
      });
    }

    if (auditReleaseBytes) {
      const byteAudit = createZip
        ? auditPublicArchiveBytes(fs.readFileSync(zipCandidatePath), {
            expectedExactFiles: null,
            nestedZipCheck: true,
            label: path.basename(zipTargetPath),
          })
        : auditPublicDirectoryBytes(candidateDir, topLevelFolder);
      if (!byteAudit.ok) {
        throw new Error(`Post-build release byte privacy gate failed:\n${byteAudit.violations.join('\n')}`);
      }
    }

    const promoted = promoteReusableDeliverySlot({
      repoRoot: absRoot,
      repoStyle,
      slotName,
      deliveryDir,
      candidateDir,
      zipTargetPath: createZip ? zipTargetPath : null,
      zipCandidatePath,
      excludeRecoveryInside,
    });

    const disposal = draft.dispose(`Completed mod staging (${slotName})`);
    return {
      ok: true,
      deliveryDir: promoted.deliveryDir,
      stagedFiles,
      zip: zipReceipt ? { ...zipReceipt, zipPath: promoted.zipTargetPath } : null,
      retained: promoted.retained,
      draftDisposal: disposal,
    };
  } catch (err) {
    try { draft.dispose(`Failed mod staging rollback (${slotName})`); } catch {}
    throw err;
  }
}
