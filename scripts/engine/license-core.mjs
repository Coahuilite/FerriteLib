import fs from 'node:fs';
import path from 'node:path';
import { sha256File } from './runtime.mjs';

export function verifyLicense({
  repoRoot,
  expectedSha256,
  compareAgainstFile = null,
}) {
  const absRoot = path.resolve(repoRoot);
  const licensePath = path.join(absRoot, 'LICENSE');
  if (!fs.existsSync(licensePath) || !fs.statSync(licensePath).isFile()) {
    throw new Error(`LICENSE file is missing at ${licensePath}`);
  }
  const text = fs.readFileSync(licensePath, 'utf8');
  if (!/Mozilla Public License Version 2\.0/.test(text)) {
    throw new Error('LICENSE is not the MPL-2.0 text.');
  }
  if (!/Exhibit B/.test(text)) {
    throw new Error('LICENSE is missing Exhibit B; the text is truncated.');
  }
  if (!/10\.4\. Distributing Source Code Form/.test(text)) {
    throw new Error('LICENSE is missing section 10.4; the text is truncated.');
  }
  const sep = text.indexOf('-----');
  const header = sep > 0 ? text.slice(0, sep) : text;
  if (/Incompatible With Secondary Licenses., as defined/.test(header)) {
    throw new Error('Applied notice declares incompatibility with secondary licenses; secondary licenses must remain allowed.');
  }

  const actual = sha256File(licensePath).toLowerCase();
  const expected = String(expectedSha256 || '').toLowerCase();
  if (!/^[0-9a-f]{64}$/.test(expected)) {
    throw new Error(`Invalid pinned expectedSha256 in repo config: '${expectedSha256}'`);
  }
  if (actual !== expected) {
    throw new Error(`LICENSE SHA-256 mismatch: actual=${actual} expected=${expected}`);
  }

  if (compareAgainstFile) {
    const peerPath = path.resolve(compareAgainstFile);
    if (!fs.existsSync(peerPath)) {
      throw new Error(`Peer LICENSE missing for byte comparison: ${peerPath}`);
    }
    const peerSha = sha256File(peerPath).toLowerCase();
    if (peerSha !== actual) {
      throw new Error(`LICENSE differs from peer ${peerPath}: local=${actual} peer=${peerSha}`);
    }
  }

  return {
    ok: true,
    licensePath,
    sha256: actual,
    bytes: fs.statSync(licensePath).size,
  };
}
