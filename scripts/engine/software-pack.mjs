import fs from 'node:fs';
import path from 'node:path';
import {
  buildDeterministicZipBuffer,
  createDeterministicZipFromDirectory,
  readAndValidateZipBuffer,
} from './archive.mjs';
import { ExclusiveDraft, promoteImmutableDirectory } from './dist-stage.mjs';
import {
  scanBinaryBufferForPrivacy,
  EMAIL_JS,
  ALLOWED_EMAIL_RE,
  PATH_PATTERN_JS,
  UNC_PATTERN_JS,
  POSIX_HOME_JS,
  PUBLISHED_ID_JS,
  CRED_PATTERNS,
} from './privacy-core.mjs';
import { sha256Buffer, sha256File } from './runtime.mjs';

const PUBLIC_TEXT_FORBIDDEN_RE = [
  ['personal-path', PATH_PATTERN_JS],
  ['unc-path', UNC_PATTERN_JS],
  ['posix-home', POSIX_HOME_JS],
  ['published-file-id-value', PUBLISHED_ID_JS],
  ...CRED_PATTERNS.map(([label, , re]) => [`credential '${label}'`, re]),
];

export function isPeBinary(buf) {
  if (!Buffer.isBuffer(buf) || buf.length < 0x40) return false;
  if (buf[0] !== 0x4d || buf[1] !== 0x5a) return false; // 'MZ'
  const peOff = buf.readUInt32LE(0x3c);
  if (peOff + 24 > buf.length) return false;
  return buf.readUInt32LE(peOff) === 0x00004550; // 'PE\0\0'
}

export function extractPeCodeViewRsdsPaths(buf) {
  if (!isPeBinary(buf)) return [];
  const peOff = buf.readUInt32LE(0x3c);
  const numSections = buf.readUInt16LE(peOff + 6);
  const optHeaderSize = buf.readUInt16LE(peOff + 20);
  const optOff = peOff + 24;
  if (optOff + optHeaderSize > buf.length) return [];
  const magic = buf.readUInt16LE(optOff);
  const dataDirOff = magic === 0x10b ? optOff + 96 : magic === 0x20b ? optOff + 112 : -1;
  if (dataDirOff < 0 || dataDirOff + 56 > buf.length) return [];

  // DataDirectory[6] = IMAGE_DIRECTORY_ENTRY_DEBUG
  const debugRva = buf.readUInt32LE(dataDirOff + 6 * 8);
  const debugSize = buf.readUInt32LE(dataDirOff + 6 * 8 + 4);
  if (debugRva === 0 || debugSize === 0) return [];

  const sectionsOff = optOff + optHeaderSize;
  const sections = [];
  for (let i = 0; i < numSections; i += 1) {
    const s = sectionsOff + i * 40;
    if (s + 40 > buf.length) break;
    sections.push({
      virtualSize: buf.readUInt32LE(s + 8),
      virtualAddress: buf.readUInt32LE(s + 12),
      rawSize: buf.readUInt32LE(s + 16),
      rawPtr: buf.readUInt32LE(s + 20),
    });
  }
  const rvaToOffset = (rva) => {
    for (const sec of sections) {
      const span = Math.max(sec.virtualSize, sec.rawSize);
      if (rva >= sec.virtualAddress && rva < sec.virtualAddress + span) {
        const off = sec.rawPtr + (rva - sec.virtualAddress);
        return off < buf.length ? off : -1;
      }
    }
    return -1;
  };

  const debugOff = rvaToOffset(debugRva);
  if (debugOff < 0) return [];

  const paths = [];
  const count = Math.floor(debugSize / 28);
  for (let i = 0; i < count; i += 1) {
    const e = debugOff + i * 28;
    if (e + 28 > buf.length) break;
    const type = buf.readUInt32LE(e + 12);
    const sizeOfData = buf.readUInt32LE(e + 16);
    const ptrRaw = buf.readUInt32LE(e + 24);
    if (type !== 2 || sizeOfData < 24 || ptrRaw === 0 || ptrRaw + sizeOfData > buf.length) continue;
    const sig = buf.subarray(ptrRaw, ptrRaw + 4).toString('ascii');
    if (sig === 'RSDS') {
      const end = buf.indexOf(0, ptrRaw + 24);
      const limit = end > 0 && end < ptrRaw + sizeOfData ? end : ptrRaw + sizeOfData;
      paths.push(buf.subarray(ptrRaw + 24, limit).toString('utf8'));
    }
  }
  return paths;
}

function auditPublicEntryBytes(entryName, data, entryLabel, nestedZipCheck, violations, zipDepth = 0, maxZipDepth = 4) {
  if (nestedZipCheck && /\.zip$/i.test(entryName)) {
    if (zipDepth >= maxZipDepth) {
      violations.push(`${entryLabel}: nested ZIP depth limit (${maxZipDepth}) exceeded`);
      return;
    }
    const nested = auditPublicArchiveBytes(data, {
      expectedExactFiles: null,
      nestedZipCheck: true,
      label: entryLabel,
      maxZipDepth,
      _zipDepth: zipDepth + 1,
    });
    violations.push(...nested.violations);
    return;
  }

  if (isPeBinary(data)) {
    const rsds = extractPeCodeViewRsdsPaths(data);
    for (const p of rsds) {
      for (const [rule, re] of PUBLIC_TEXT_FORBIDDEN_RE) {
        if (re.test(p)) {
          violations.push(`${entryLabel}: PE CodeView RSDS hit ${rule} (path withheld)`);
        }
      }
    }
    const binHits = scanBinaryBufferForPrivacy(data, entryLabel, false);
    violations.push(...binHits);
    return;
  }

  if (/\.png$/i.test(entryName)) {
    const pngHits = scanBinaryBufferForPrivacy(data, entryLabel, true);
    violations.push(...pngHits);
    return;
  }

  // Non-PE text entries: check content privacy including non-placeholder emails.
  if (!data.includes(0)) {
    const text = data.toString('utf8');
    for (const [rule, re] of PUBLIC_TEXT_FORBIDDEN_RE) {
      if (re.test(text)) {
        violations.push(`${entryLabel}: text privacy hit ${rule}`);
      }
    }
    const emails = text.match(EMAIL_JS) || [];
    if (emails.some((email) => !ALLOWED_EMAIL_RE.test(email))) {
      violations.push(`${entryLabel}: text privacy hit non-placeholder email (value withheld)`);
    }
  } else {
    const binHits = scanBinaryBufferForPrivacy(data, entryLabel, false);
    violations.push(...binHits);
  }
}

export function auditPublicArchiveBytes(zipBuffer, {
  expectedExactFiles = null,
  nestedZipCheck = true,
  label = 'public.zip',
  maxZipDepth = 4,
  _zipDepth = 0,
} = {}) {
  const entries = readAndValidateZipBuffer(zipBuffer);
  const fileEntries = entries.filter((e) => !e.isDirectory);
  const violations = [];

  if (expectedExactFiles) {
    const actual = fileEntries.map((e) => e.name).sort();
    const expected = [...expectedExactFiles].sort();
    if (JSON.stringify(actual) !== JSON.stringify(expected)) {
      const extra = actual.filter((x) => !expected.includes(x));
      const missing = expected.filter((x) => !actual.includes(x));
      violations.push(`${label}: closed manifest mismatch (extra=[${extra.join(', ')}], missing=[${missing.join(', ')}])`);
    }
  }

  for (const entry of fileEntries) {
    auditPublicEntryBytes(entry.name, entry.data, `${label}!${entry.name}`, nestedZipCheck, violations, _zipDepth, maxZipDepth);
  }

  return { ok: violations.length === 0, entryCount: fileEntries.length, violations };
}

export function auditPublicDirectoryBytes(dirPath, label = 'stage', { maxZipDepth = 4 } = {}) {
  const absDir = path.resolve(dirPath);
  const violations = [];
  let entryCount = 0;
  const walk = (cur) => {
    for (const entry of fs.readdirSync(cur, { withFileTypes: true }).sort((a, b) => a.name.localeCompare(b.name))) {
      const full = path.join(cur, entry.name);
      if (entry.isDirectory()) {
        walk(full);
      } else if (entry.isFile()) {
        entryCount += 1;
        const rel = path.relative(absDir, full).replace(/\\/g, '/');
        auditPublicEntryBytes(rel, fs.readFileSync(full), `${label}/${rel}`, true, violations, 0, maxZipDepth);
      }
    }
  };
  walk(absDir);
  return { ok: violations.length === 0, entryCount, violations };
}

export function packPublicSoftwareRelease({
  repoRoot,
  product,
  outputDir,
  topLevelFolder,
  archiveFileName,
  payloadCopies,
  publicDocs,
  sourceFormFiles,
  identityBuilder,
  utcTimestamp,
}) {
  if (product !== 'Offline' && product !== 'Game17') {
    throw new Error(`Public software pack-release requires explicit product 'Offline' or 'Game17' (got '${product}').`);
  }
  if (!utcTimestamp) {
    throw new Error('Public software pack-release requires explicit UTC timestamp.');
  }
  const absRoot = path.resolve(repoRoot);
  const absOut = path.resolve(outputDir);

  const draft = new ExclusiveDraft(absRoot, `software-${product.toLowerCase()}`, { repoStyle: 'tools' });
  try {
    const pkgDir = path.join(draft.dir, topLevelFolder);
    fs.mkdirSync(pkgDir, { recursive: true });

    const exactPublicRelFiles = [];
    const payloadReceipts = [];

    for (const item of payloadCopies) {
      if (!fs.existsSync(item.sourcePath) || !fs.statSync(item.sourcePath).isFile()) {
        throw new Error(`Missing required public payload file: ${item.sourcePath}`);
      }
      const dst = path.join(pkgDir, item.relativePath);
      fs.mkdirSync(path.dirname(dst), { recursive: true });
      fs.copyFileSync(item.sourcePath, dst);
      const sha = sha256File(dst);
      const bytes = fs.statSync(dst).size;
      exactPublicRelFiles.push(`${topLevelFolder}/${item.relativePath.replace(/\\/g, '/')}`);
      payloadReceipts.push({ relativePath: item.relativePath.replace(/\\/g, '/'), sha256: sha, bytes });
    }

    for (const doc of publicDocs) {
      if (!fs.existsSync(doc.sourcePath) || !fs.statSync(doc.sourcePath).isFile()) {
        throw new Error(`Missing required public companion file: ${doc.sourcePath}`);
      }
      const dst = path.join(pkgDir, doc.relativePath);
      fs.mkdirSync(path.dirname(dst), { recursive: true });
      fs.copyFileSync(doc.sourcePath, dst);
      exactPublicRelFiles.push(`${topLevelFolder}/${doc.relativePath.replace(/\\/g, '/')}`);
    }

    // Build deterministic source-form.zip from explicit public source manifest.
    const sfEntries = sourceFormFiles.map((rel) => {
      const full = path.resolve(absRoot, rel);
      if (!fs.existsSync(full) || !fs.statSync(full).isFile()) {
        throw new Error(`Missing public source-form file: ${rel}`);
      }
      return { name: rel.replace(/\\/g, '/'), isDirectory: false, filePath: full };
    });
    const sfBuf = buildDeterministicZipBuffer(sfEntries, utcTimestamp);
    fs.writeFileSync(path.join(pkgDir, 'source-form.zip'), sfBuf);
    exactPublicRelFiles.push(`${topLevelFolder}/source-form.zip`);

    const sfList = `${sourceFormFiles.map((s) => s.replace(/\\/g, '/')).sort().join('\n')}\n`;
    fs.writeFileSync(path.join(pkgDir, 'source-files.txt'), sfList, 'utf8');
    exactPublicRelFiles.push(`${topLevelFolder}/source-files.txt`);

    const identity = identityBuilder({
      product,
      payloadReceipts,
      sourceFormSha256: sha256Buffer(sfBuf),
      sourceFormBytes: sfBuf.length,
    });
    fs.writeFileSync(path.join(pkgDir, 'identity.json'), `${JSON.stringify(identity, null, 2)}\n`, 'utf8');
    exactPublicRelFiles.push(`${topLevelFolder}/identity.json`);

    // Create final public software ZIP inside draft, then audit every byte (closed manifest + PE RSDS + nested source-form).
    const zipDraftPath = path.join(draft.dir, archiveFileName);
    const zipReceipt = createDeterministicZipFromDirectory({
      sourceDir: pkgDir,
      zipPath: zipDraftPath,
      topLevelFolder,
      includeRootEntry: false,
      utcTimestamp,
    });

    const audit = auditPublicArchiveBytes(fs.readFileSync(zipDraftPath), {
      expectedExactFiles: exactPublicRelFiles,
      nestedZipCheck: true,
      label: archiveFileName,
    });
    if (!audit.ok) {
      throw new Error(`Public software archive failed byte privacy/manifest gate:\n  - ${audit.violations.join('\n  - ')}`);
    }

    // Promote output directory immutably (Mode 3a) with both unpacked tree and verified ZIP inside it.
    const finalContainerDraft = path.join(draft.dir, 'output-container');
    fs.mkdirSync(finalContainerDraft, { recursive: false });
    fs.renameSync(pkgDir, path.join(finalContainerDraft, topLevelFolder));
    fs.renameSync(zipDraftPath, path.join(finalContainerDraft, archiveFileName));

    promoteImmutableDirectory(finalContainerDraft, absOut, { repoRoot: absRoot });
    const disposal = draft.dispose(`Completed public software release (${product})`);
    return {
      ok: true,
      outputDir: absOut,
      zipPath: path.join(absOut, archiveFileName),
      sha256: zipReceipt.sha256,
      bytes: zipReceipt.bytes,
      entryCount: audit.entryCount,
      draftDisposal: disposal,
    };
  } catch (err) {
    try { draft.dispose(`Failed public software release rollback (${product})`); } catch {}
    throw err;
  }
}
