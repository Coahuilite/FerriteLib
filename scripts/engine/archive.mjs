import fs from 'node:fs';
import path from 'node:path';
import zlib from 'node:zlib';
import { sha256Buffer } from './runtime.mjs';

const ZIP32_MAX_U16 = 0xffff;
const ZIP32_MAX_U32 = 0xffffffff;
const FLAG_UTF8 = 0x0800;

const CRC_TABLE = (() => {
  const table = new Uint32Array(256);
  for (let i = 0; i < 256; i += 1) {
    let c = i;
    for (let k = 0; k < 8; k += 1) {
      c = (c & 1) ? (0xedb88320 ^ (c >>> 1)) : (c >>> 1);
    }
    table[i] = c >>> 0;
  }
  return table;
})();

export function crc32(buf) {
  let c = 0xffffffff;
  for (let i = 0; i < buf.length; i += 1) {
    c = CRC_TABLE[(c ^ buf[i]) & 0xff] ^ (c >>> 8);
  }
  return (c ^ 0xffffffff) >>> 0;
}

export function encodeUtcDosDateTime(dateInput) {
  const d = dateInput instanceof Date ? dateInput : new Date(dateInput);
  if (Number.isNaN(d.getTime())) {
    throw new Error(`Invalid archive UTC timestamp: ${dateInput}`);
  }
  const year = d.getUTCFullYear();
  if (year < 1980 || year > 2107) {
    throw new Error(`ZIP MS-DOS timestamp year out of representable range (1980..2107): ${year}`);
  }
  const month = d.getUTCMonth() + 1;
  const day = d.getUTCDate();
  const hours = d.getUTCHours();
  const minutes = d.getUTCMinutes();
  const seconds2 = Math.floor(d.getUTCSeconds() / 2);
  const dosTime = ((hours & 0x1f) << 11) | ((minutes & 0x3f) << 5) | (seconds2 & 0x1f);
  const dosDate = (((year - 1980) & 0x7f) << 9) | ((month & 0x0f) << 5) | (day & 0x1f);
  return { dosTime, dosDate };
}

function normalizeEntryName(name, isDirectory) {
  let n = String(name).replace(/\\/g, '/').replace(/^\/+/, '');
  if (isDirectory && !n.endsWith('/')) n += '/';
  if (!isDirectory && n.endsWith('/')) throw new Error(`File entry cannot end with slash: ${name}`);
  if (!n || n.split('/').some((seg) => seg === '..' || seg === '.')) {
    throw new Error(`Unsafe ZIP entry name: ${name}`);
  }
  return n;
}

export function buildDeterministicZipBuffer(entries, utcTimestamp) {
  const { dosTime, dosDate } = encodeUtcDosDateTime(utcTimestamp);
  const prepared = [];
  const seenLower = new Set();

  for (const raw of entries) {
    const isDir = Boolean(raw.isDirectory);
    const name = normalizeEntryName(raw.name, isDir);
    const key = name.toLowerCase();
    if (seenLower.has(key)) {
      throw new Error(`Duplicate or case-colliding ZIP entry: ${name}`);
    }
    seenLower.add(key);
    const nameBuf = Buffer.from(name, 'utf8');
    if (nameBuf.length > ZIP32_MAX_U16) {
      throw new Error(`ZIP entry name exceeds ZIP32 uint16 length: ${name}`);
    }
    const rawData = isDir ? Buffer.alloc(0) : Buffer.isBuffer(raw.data) ? raw.data : fs.readFileSync(raw.filePath);
    if (rawData.length >= ZIP32_MAX_U32) {
      throw new Error(`ZIP32 uncompressed size limit exceeded for ${name}: ${rawData.length}`);
    }
    const method = isDir || rawData.length === 0 ? 0 : 8;
    const compData = method === 8 ? zlib.deflateRawSync(rawData, { level: 9 }) : rawData;
    if (compData.length >= ZIP32_MAX_U32) {
      throw new Error(`ZIP32 compressed size limit exceeded for ${name}: ${compData.length}`);
    }
    prepared.push({
      name,
      nameBuf,
      isDir,
      method,
      crc: crc32(rawData),
      uncompressedSize: rawData.length,
      compressedSize: compData.length,
      compData,
      externalAttrs: isDir ? ((0o040755 << 16) | 0x10) >>> 0 : ((0o100644 << 16) | 0x20) >>> 0,
    });
  }

  if (prepared.length >= ZIP32_MAX_U16) {
    throw new Error(`ZIP32 entry count limit exceeded: ${prepared.length}`);
  }

  // Deterministic UTF-8 raw byte order.
  prepared.sort((a, b) => Buffer.compare(a.nameBuf, b.nameBuf));

  const localParts = [];
  const centralParts = [];
  let offset = 0;

  for (const e of prepared) {
    if (offset >= ZIP32_MAX_U32) {
      throw new Error(`ZIP32 local header offset exceeded uint32 limit at ${e.name}`);
    }
    const lfh = Buffer.alloc(30);
    lfh.writeUInt32LE(0x04034b50, 0);
    lfh.writeUInt16LE(20, 4);
    lfh.writeUInt16LE(FLAG_UTF8, 6);
    lfh.writeUInt16LE(e.method, 8);
    lfh.writeUInt16LE(dosTime, 10);
    lfh.writeUInt16LE(dosDate, 12);
    lfh.writeUInt32LE(e.crc, 14);
    lfh.writeUInt32LE(e.compressedSize, 18);
    lfh.writeUInt32LE(e.uncompressedSize, 22);
    lfh.writeUInt16LE(e.nameBuf.length, 26);
    lfh.writeUInt16LE(0, 28);
    localParts.push(lfh, e.nameBuf, e.compData);

    const cdh = Buffer.alloc(46);
    cdh.writeUInt32LE(0x02014b50, 0);
    cdh.writeUInt16LE((3 << 8) | 20, 4);
    cdh.writeUInt16LE(20, 6);
    cdh.writeUInt16LE(FLAG_UTF8, 8);
    cdh.writeUInt16LE(e.method, 10);
    cdh.writeUInt16LE(dosTime, 12);
    cdh.writeUInt16LE(dosDate, 14);
    cdh.writeUInt32LE(e.crc, 16);
    cdh.writeUInt32LE(e.compressedSize, 20);
    cdh.writeUInt32LE(e.uncompressedSize, 24);
    cdh.writeUInt16LE(e.nameBuf.length, 28);
    cdh.writeUInt16LE(0, 30);
    cdh.writeUInt16LE(0, 32);
    cdh.writeUInt16LE(0, 34);
    cdh.writeUInt16LE(0, 36);
    cdh.writeUInt32LE(e.externalAttrs, 38);
    cdh.writeUInt32LE(offset, 42);
    centralParts.push(cdh, e.nameBuf);

    offset += 30 + e.nameBuf.length + e.compressedSize;
  }

  const centralBuf = Buffer.concat(centralParts);
  if (offset >= ZIP32_MAX_U32 || centralBuf.length >= ZIP32_MAX_U32) {
    throw new Error('ZIP32 central directory offset/size exceeds uint32 limit.');
  }

  const eocd = Buffer.alloc(22);
  eocd.writeUInt32LE(0x06054b50, 0);
  eocd.writeUInt16LE(0, 4);
  eocd.writeUInt16LE(0, 6);
  eocd.writeUInt16LE(prepared.length, 8);
  eocd.writeUInt16LE(prepared.length, 10);
  eocd.writeUInt32LE(centralBuf.length, 12);
  eocd.writeUInt32LE(offset, 16);
  eocd.writeUInt16LE(0, 20);

  return Buffer.concat([...localParts, centralBuf, eocd]);
}

export function createDeterministicZipFromDirectory({
  sourceDir,
  zipPath,
  topLevelFolder = '',
  includeRootEntry = false,
  utcTimestamp,
}) {
  const absSrc = path.resolve(sourceDir);
  const entries = [];
  const prefix = topLevelFolder ? `${topLevelFolder.replace(/^\/+|\/+$/g, '')}/` : '';
  if (prefix && includeRootEntry) {
    entries.push({ name: prefix, isDirectory: true });
  }
  const walk = (dir) => {
    const names = fs.readdirSync(dir).sort();
    for (const name of names) {
      const full = path.join(dir, name);
      const st = fs.lstatSync(full);
      if (st.isSymbolicLink()) throw new Error(`Refusing symlink in ZIP source: ${full}`);
      const rel = path.relative(absSrc, full).split(path.sep).join('/');
      if (st.isDirectory()) {
        entries.push({ name: `${prefix}${rel}/`, isDirectory: true });
        walk(full);
      } else if (st.isFile()) {
        entries.push({ name: `${prefix}${rel}`, isDirectory: false, filePath: full });
      }
    }
  };
  walk(absSrc);
  const buf = buildDeterministicZipBuffer(entries, utcTimestamp);
  fs.mkdirSync(path.dirname(path.resolve(zipPath)), { recursive: true });
  fs.writeFileSync(zipPath, buf);
  return {
    zipPath: path.resolve(zipPath),
    sha256: sha256Buffer(buf),
    bytes: buf.length,
    entryCount: entries.length,
  };
}

export function readAndValidateZipBuffer(buf, limits = {}) {
  const maxEntries = limits.maxEntries ?? 10000;
  const maxTotalBytes = limits.maxTotalBytes ?? 512 * 1024 * 1024;
  const maxRatio = limits.maxCompressionRatio ?? 200;

  let eocdOffset = -1;
  const minPos = Math.max(0, buf.length - 65557);
  for (let i = buf.length - 22; i >= minPos; i -= 1) {
    if (buf.readUInt32LE(i) === 0x06054b50) {
      const commentLen = buf.readUInt16LE(i + 20);
      if (i + 22 + commentLen === buf.length) {
        eocdOffset = i;
        break;
      }
    }
  }
  if (eocdOffset < 0) throw new Error('Invalid ZIP: EOCD not found.');

  const totalEntries = buf.readUInt16LE(eocdOffset + 10);
  const cdSize = buf.readUInt32LE(eocdOffset + 12);
  const cdOffset = buf.readUInt32LE(eocdOffset + 16);
  if (totalEntries === ZIP32_MAX_U16 || cdSize === ZIP32_MAX_U32 || cdOffset === ZIP32_MAX_U32) {
    throw new Error('Unsupported ZIP64 archive in bounded ZIP32 reader.');
  }
  if (totalEntries > maxEntries) {
    throw new Error(`ZIP entry count exceeds limit (${totalEntries} > ${maxEntries}).`);
  }
  if (cdOffset + cdSize > eocdOffset) {
    throw new Error('Corrupt ZIP: central directory extends past EOCD.');
  }

  const entries = [];
  const seenLower = new Set();
  let totalUncompressed = 0;
  let pos = cdOffset;

  for (let idx = 0; idx < totalEntries; idx += 1) {
    if (pos + 46 > cdOffset + cdSize || buf.readUInt32LE(pos) !== 0x02014b50) {
      throw new Error(`Corrupt ZIP central directory at entry ${idx}.`);
    }
    const versionMadeBy = buf.readUInt16LE(pos + 4);
    const method = buf.readUInt16LE(pos + 10);
    const dosTime = buf.readUInt16LE(pos + 12);
    const dosDate = buf.readUInt16LE(pos + 14);
    const expectedCrc = buf.readUInt32LE(pos + 16);
    const compSize = buf.readUInt32LE(pos + 20);
    const uncompSize = buf.readUInt32LE(pos + 24);
    const nameLen = buf.readUInt16LE(pos + 28);
    const extraLen = buf.readUInt16LE(pos + 30);
    const commentLen = buf.readUInt16LE(pos + 32);
    const extAttr = buf.readUInt32LE(pos + 38);
    const localOffset = buf.readUInt32LE(pos + 42);

    const name = buf.subarray(pos + 46, pos + 46 + nameLen).toString('utf8');
    pos += 46 + nameLen + extraLen + commentLen;

    if (name.includes('\\') || name.startsWith('/') || /^[A-Za-z]:/.test(name)) {
      throw new Error(`Unsafe ZIP entry path: ${name}`);
    }
    const segments = name.split('/').filter(Boolean);
    if (segments.some((s) => s === '.' || s === '..')) {
      throw new Error(`Path traversal in ZIP entry: ${name}`);
    }
    const unixMode = (extAttr >>> 16) & 0xf000;
    if ((versionMadeBy >>> 8) === 3 && unixMode === 0xa000) {
      throw new Error(`Refusing symlink entry in ZIP: ${name}`);
    }
    const lowerKey = name.toLowerCase();
    if (seenLower.has(lowerKey)) {
      throw new Error(`Duplicate or case-colliding ZIP entry: ${name}`);
    }
    seenLower.add(lowerKey);

    if (localOffset + 30 > cdOffset || buf.readUInt32LE(localOffset) !== 0x04034b50) {
      throw new Error(`Corrupt local header for ZIP entry: ${name}`);
    }
    const lNameLen = buf.readUInt16LE(localOffset + 26);
    const lExtraLen = buf.readUInt16LE(localOffset + 28);
    const dataStart = localOffset + 30 + lNameLen + lExtraLen;
    if (dataStart + compSize > cdOffset) {
      throw new Error(`Truncated data for ZIP entry: ${name}`);
    }

    totalUncompressed += uncompSize;
    if (totalUncompressed > maxTotalBytes) {
      throw new Error(`ZIP total uncompressed size exceeds safety limit (${totalUncompressed} > ${maxTotalBytes}).`);
    }
    if (compSize > 0 && uncompSize / compSize > maxRatio) {
      throw new Error(`ZIP compression ratio exceeds safety limit for ${name}.`);
    }

    const isDirectory = name.endsWith('/');
    let data = Buffer.alloc(0);
    if (!isDirectory) {
      const slice = buf.subarray(dataStart, dataStart + compSize);
      if (method === 0) {
        data = Buffer.from(slice);
      } else if (method === 8) {
        data = zlib.inflateRawSync(slice, { maxOutputLength: maxTotalBytes });
      } else {
        throw new Error(`Unsupported ZIP compression method ${method} for ${name}`);
      }
      if (data.length !== uncompSize) {
        throw new Error(`Uncompressed size mismatch for ${name}: expected ${uncompSize}, got ${data.length}`);
      }
      if (crc32(data) !== expectedCrc) {
        throw new Error(`CRC-32 mismatch for ${name}`);
      }
    }

    entries.push({ name, isDirectory, method, dosTime, dosDate, uncompressedSize: uncompSize, compressedSize: compSize, crc: expectedCrc, data });
  }
  return entries;
}
