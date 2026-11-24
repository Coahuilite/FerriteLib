import fs from 'node:fs';
import path from 'node:path';
import { runGitSync, runSync, sha256File } from './runtime.mjs';

export const SEMVER_TAG_RE = /^v(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(?:-rc([1-9]\d*))?$/;

export function parseReleaseTag(tag) {
  const m = SEMVER_TAG_RE.exec(String(tag || '').trim());
  if (!m) {
    throw new Error(`Version tag must be vMAJOR.MINOR.PATCH or vMAJOR.MINOR.PATCH-rcN (N >= 1): ${tag}`);
  }
  return {
    tag: m[0],
    base: `${m[1]}.${m[2]}.${m[3]}`,
    rc: m[4] ? Number.parseInt(m[4], 10) : null,
    isPrerelease: Boolean(m[4]),
  };
}

export function checkReleaseTagContract({
  repoRoot,
  tag,
  expectedBaseVersion,
  enforceRcChain = false,
  requireOriginMainAncestry = true,
}) {
  const parsed = parseReleaseTag(tag);
  if (expectedBaseVersion && parsed.base !== expectedBaseVersion) {
    throw new Error(`Release tag ${parsed.tag} does not match evaluated version ${expectedBaseVersion}.`);
  }

  const headRes = runGitSync(repoRoot, ['rev-parse', 'HEAD^{commit}']);
  if (headRes.exitCode !== 0) throw new Error('Cannot resolve HEAD commit.');
  const commit = String(headRes.stdout).trim();

  if (requireOriginMainAncestry) {
    const fetchRes = runGitSync(repoRoot, ['fetch', '--no-tags', 'origin', '+refs/heads/main:refs/remotes/origin/main']);
    if (fetchRes.exitCode !== 0) throw new Error(`Could not fetch origin/main: ${fetchRes.stderr}`);
    const ancRes = runGitSync(repoRoot, ['merge-base', '--is-ancestor', commit, 'refs/remotes/origin/main']);
    if (ancRes.exitCode !== 0) {
      throw new Error(`Tag commit ${commit} is not in origin/main history. Merge to main before tagging.`);
    }
  }

  if (enforceRcChain) {
    const listRes = runGitSync(repoRoot, ['tag', '--list', `v${parsed.base}-rc*`]);
    if (listRes.exitCode !== 0) throw new Error('Failed to list local rc tags.');
    let maxRc = 0;
    for (const t of String(listRes.stdout).split(/\r?\n/).map((s) => s.trim()).filter(Boolean)) {
      if (t === parsed.tag) continue;
      const rm = /-rc([1-9]\d*)$/.exec(t);
      if (rm) {
        const n = Number.parseInt(rm[1], 10);
        if (n > maxRc) maxRc = n;
      }
    }
    if (parsed.rc !== null) {
      if (parsed.rc !== maxRc + 1) {
        throw new Error(`Tag ${parsed.tag} is out of order: highest existing rc is rc${maxRc}, next must be v${parsed.base}-rc${maxRc + 1}.`);
      }
    } else if (maxRc > 0) {
      const lastRcTag = `v${parsed.base}-rc${maxRc}`;
      const rcCommitRes = runGitSync(repoRoot, ['rev-list', '-n', '1', lastRcTag]);
      if (rcCommitRes.exitCode !== 0 || !String(rcCommitRes.stdout).trim()) {
        throw new Error(`Cannot resolve ${lastRcTag} locally; checkout must carry full tags (fetch-depth: 0).`);
      }
      const lastRcCommit = String(rcCommitRes.stdout).trim();
      if (commit !== lastRcCommit) {
        throw new Error(`Final release v${parsed.base} must tag the exact commit of ${lastRcTag} (${lastRcCommit}), found ${commit}.`);
      }
    }
  }

  return { ok: true, ...parsed, commit };
}

function ghApiJson(endpoint, { paginate = false } = {}) {
  const gh = process.env.SCRIPT_ENGINE_GH_EXE || (process.platform === 'win32' ? 'gh.exe' : 'gh');
  const args = ['api', endpoint];
  if (paginate) args.push('--paginate', '--slurp');
  const res = runSync(gh, args, { timeoutMs: 30000 });
  if (res.exitCode !== 0) {
    const errText = String(res.stderr || res.stdout || '').trim();
    const is404 = /HTTP 404|Not Found/i.test(errText);
    return { ok: false, is404, error: errText || `gh api exited ${res.exitCode}` };
  }
  try {
    const data = JSON.parse(String(res.stdout));
    return { ok: true, is404: false, data };
  } catch (err) {
    return { ok: false, is404: false, error: `Invalid JSON from gh api ${endpoint}: ${err.message}` };
  }
}

export function verifyGitHubRelease({
  tag,
  repo,
  expectedAssets,
  allowNoStableLatestDuringRc = true,
}) {
  const parsed = parseReleaseTag(tag);
  const failures = [];
  const passes = [];
  const fail = (m) => failures.push(m);
  const pass = (m) => passes.push(m);

  const relRes = ghApiJson(`repos/${repo}/releases/tags/${parsed.tag}`);
  if (!relRes.ok) {
    throw new Error(`Cannot read GitHub Release for ${repo} ${parsed.tag}: ${relRes.error}`);
  }
  const rel = relRes.data;
  if (rel.draft) fail(`${parsed.tag} is still a DRAFT release.`);
  else pass('release exists and is published');

  if (Boolean(rel.prerelease) !== parsed.isPrerelease) {
    fail(`prerelease flag is ${rel.prerelease}, expected ${parsed.isPrerelease}.`);
  } else {
    pass(`prerelease flag = ${rel.prerelease}`);
  }

  // Exact declarative asset set verification (supports both 1-asset mods and multi-asset Tools releases).
  const remoteAssets = Array.isArray(rel.assets) ? rel.assets : [];
  const expectedList = Array.isArray(expectedAssets) ? expectedAssets : [];
  const expectedNames = expectedList.map((a) => a.name).sort();
  const actualNames = remoteAssets.map((a) => a.name).sort();
  if (JSON.stringify(actualNames) !== JSON.stringify(expectedNames)) {
    fail(`release asset set mismatch: expected [${expectedNames.join(', ')}], found [${actualNames.join(', ')}]`);
  } else {
    pass(`exact release asset set verified (${actualNames.length} asset(s))`);
    const remoteMap = new Map(remoteAssets.map((a) => [a.name, a]));
    for (const exp of expectedList) {
      if (!exp.localPath) continue;
      const localAbs = path.resolve(exp.localPath);
      if (!fs.existsSync(localAbs)) {
        fail(`local asset missing for digest check: ${localAbs}`);
        continue;
      }
      const localSha = sha256File(localAbs).toLowerCase();
      const remoteDigest = String(remoteMap.get(exp.name)?.digest || '').replace(/^sha256:/, '').toLowerCase();
      if (!remoteDigest) {
        fail(`remote asset '${exp.name}' has no server digest yet (unverified).`);
      } else if (remoteDigest !== localSha) {
        fail(`digest mismatch for '${exp.name}': remote=${remoteDigest} local=${localSha}`);
      } else {
        pass(`server digest == local SHA-256 for ${exp.name} (${localSha})`);
      }
    }
  }

  // Latest pointer sanity: strictly distinguish 404 from auth/rate-limit/network errors!
  const latestRes = ghApiJson(`repos/${repo}/releases/latest`);
  if (latestRes.ok) {
    const latest = latestRes.data;
    if (latest.prerelease) {
      fail(`/releases/latest returned a prerelease (${latest.tag_name}).`);
    } else if (parsed.isPrerelease && latest.tag_name === parsed.tag) {
      fail(`prerelease ${parsed.tag} is reported as /releases/latest.`);
    } else {
      pass(`latest stable release = ${latest.tag_name}`);
    }
  } else if (latestRes.is404 && allowNoStableLatestDuringRc && parsed.isPrerelease) {
    pass('/releases/latest returned 404 (valid during prerelease-only window)');
  } else {
    fail(`could not verify /releases/latest (error treated as unverified failure): ${latestRes.error}`);
  }

  // Full pagination for tags and releases before asserting zero dangling v* tags.
  const tagsRes = ghApiJson(`repos/${repo}/tags?per_page=100`, { paginate: true });
  const relsRes = ghApiJson(`repos/${repo}/releases?per_page=100`, { paginate: true });
  if (!tagsRes.ok || !relsRes.ok) {
    fail(`could not fetch paginated tags/releases: ${tagsRes.error || relsRes.error}`);
  } else {
    const allTags = tagsRes.data.flat().map((t) => t.name);
    const allRelTags = new Set(relsRes.data.flat().map((r) => r.tag_name));
    const dangling = allTags.filter((t) => t.startsWith('v') && !allRelTags.has(t));
    if (dangling.length > 0) {
      fail(`dangling v* tag(s) without release: ${dangling.join(', ')}`);
    } else {
      pass(`every v* tag (${allTags.filter((t) => t.startsWith('v')).length}) has a release`);
    }
  }

  return { ok: failures.length === 0, passes, failures };
}
