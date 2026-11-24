import fs from 'node:fs';
import path from 'node:path';
import { evaluateMsBuildProperties, extractUniqueMetadataValue, readFileIdentity } from './engine/identity-bridge.mjs';
import { stageModPackage } from './engine/mod-pack.mjs';
import { parseReleaseTag } from './engine/release-guard.mjs';
import { assertDistChildPath, assertNoReparseInAncestors, assertNoReparseInTree, ExclusiveDraft, resolveRecoveryRoot } from './engine/dist-stage.mjs';
import { findPwsh7, isChildPath, normalizeComparePath, runSync, sha256Buffer, sha256File } from './engine/runtime.mjs';
import { checked, config, dotnet, git, moveWithoutOverwrite, options, repoRoot, required, statIfPresent } from './fl-cli.mjs';

export const projectPath = (root) => path.join(root, 'Source/FerriteLib.UiKit/FerriteLib.UiKit.csproj');
export const noContent = ['Defs', 'Patches', 'Languages', 'Sounds', 'Textures', 'ThingSets'];
const targets = { RimWorld16: '1.6', RimWorld17: '1.7' };
const payloadName = 'FerriteLib.UiKit.dll';

export function selectTargets(target = 'RimWorld16', allowDual = true) {
  if (allowDual && target === 'Dual') return Object.keys(targets);
  if (Object.hasOwn(targets, target)) return [target];
  throw new Error('Expected target RimWorld16 or RimWorld17' + (allowDual ? ' or Dual.' : '.'));
}

export function targetSelector(target) {
  return target === 'RimWorld16' ? '' : target;
}

export function payloadPath(buildRoot, configuration, target) {
  return path.join(buildRoot, configuration, targetSelector(target), payloadName);
}

export function projectIdentity(root, configuration, target) {
  const names = ['VersionPrefix', 'FerriteApiVersion', 'FerriteSupportedGameVersions', 'TargetFramework',
    'FerriteCarrierTarget', 'FerriteGameVersion', 'AssemblyVersion', 'Configuration'];
  const identity = evaluateMsBuildProperties(projectPath(root), names, {
    Configuration: configuration, UiKitTarget: targetSelector(target),
  });
  for (const name of names) {
    if (!identity[name]?.trim() && !(name === 'FerriteGameVersion' && target === 'Neutral')) {
      throw new Error('Empty evaluated MSBuild property: ' + name);
    }
  }
  if (identity.Configuration !== configuration || identity.FerriteCarrierTarget !== target ||
      (target !== 'Neutral' && identity.FerriteGameVersion !== targets[target])) {
    throw new Error('MSBuild did not evaluate the requested configuration/game target.');
  }
  return identity;
}

export function readPayload(file, identity) {
  const metadata = readFileIdentity(file);
  if (metadata.configuration !== identity.Configuration) {
    throw new Error('The export source must be a ' + identity.Configuration + ' assembly.');
  }
  assertPayload(metadata, identity);
  return metadata;
}

export function assertPayload(m, i) {
  const stamp = (key) => extractUniqueMetadataValue(m.assemblyMetadata, key, { required: true });
  const target = i.FerriteCarrierTarget;
  const framework = { 'net472': '.NETFramework,Version=v4.7.2', 'net10.0': '.NETCoreApp,Version=v10.0' }[i.TargetFramework];
  if (m.simpleName !== 'FerriteLib.UiKit' || m.assemblyVersion !== i.AssemblyVersion ||
      stamp('FerriteApiVersion') !== i.FerriteApiVersion || stamp('FerriteCarrierTarget') !== target ||
      stamp('FerriteGameVersion') !== i.FerriteGameVersion || m.configuration !== i.Configuration ||
      !framework || m.framework !== framework ||
      m.informationalVersion?.split(/[-+]/)[0] !== i.VersionPrefix ||
      !/\+[0-9a-f]{40}(?:$|[-.])/i.test(m.informationalVersion) ||
      !/^[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i.test(m.mvid)) {
    throw new Error('Payload metadata does not match the evaluated ' + i.Configuration + ' / ' + target + ' build.');
  }
  if (!m.references.includes('Assembly-CSharp') || m.references.includes('UnityStubs') !== (target === 'RimWorld17')) {
    throw new Error('Payload game references do not match ' + target + '.');
  }
}

// Use the existing XML reader/contract: do not accept a text match in a malformed or commented-out document.
export function assertModMetadata(root, identity) {
  const data = Buffer.from(JSON.stringify({ root, identity, packageId: config.packageId,
    module: path.join(repoRoot, 'scripts/Release.Identity.psm1') })).toString('base64');
  const script = [
    "$ErrorActionPreference = 'Stop'",
    "$c = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('" + data + "')) | ConvertFrom-Json -AsHashtable",
    "Import-Module -Name $c.module",
    "$about = [xml][IO.File]::ReadAllText((Join-Path $c.root 'About/About.xml'))",
    "$load = [xml][IO.File]::ReadAllText((Join-Path $c.root 'LoadFolders.xml'))",
    "$id = $about.SelectSingleNode('/ModMetaData/packageId')",
    "if (-not $id -or $id.InnerText.Trim() -cne $c.packageId) { throw 'About.xml packageId does not match repo config.' }",
    "Assert-FerriteModMetadata -About $about -LoadFolders $load -Identity $c.identity",
  ].join('\n');
  checked(runSync(findPwsh7(), ['-NoProfile', '-NonInteractive', '-Command', script]), 'About/LoadFolders contract');
}

const stageValues = ['project-root', 'stage-dir', 'version-label', 'commit-label', 'build-flavor', 'target', 'build-root'];
export const stageSwitches = ['require-release-identity', 'create-zip'];

function disjoint(a, b) {
  return normalizeComparePath(a) !== normalizeComparePath(b) && !isChildPath(a, b) && !isChildPath(b, a);
}

function stagePaths(root, requested, prefix, version, zip) {
  if (!/^[A-Za-z0-9][A-Za-z0-9.+-]*$/.test(version)) throw new Error('Invalid package version label.');
  const delivery = assertDistChildPath(root, path.resolve(root, requested));
  const archive = zip ? assertDistChildPath(root, path.join(path.dirname(delivery), prefix + '-' + version + '.zip')) : null;
  const recovery = resolveRecoveryRoot(root, 'fl');
  assertNoReparseInAncestors(path.parse(recovery).root, recovery);
  for (const output of [delivery, archive].filter(Boolean)) {
    if (!disjoint(output, recovery) || !disjoint(output, path.join(root, 'dist/ci-artifacts'))) {
      throw new Error('Package output and recovery/CI projection paths must be disjoint.');
    }
  }
  if (archive && !disjoint(delivery, archive)) throw new Error('Package directory collides with the ZIP path.');
  return { delivery, archive };
}

function immutableRelease(root, delivery, archive, args) {
  if (process.platform !== 'win32') {
    throw new Error('This host has no configured atomic no-replace directory move for release outputs.');
  }
  if (!archive) throw new Error('The GitHub release requires its ZIP.');
  if (statIfPresent(delivery) || statIfPresent(archive)) {
    throw new Error('Release output already exists; choose a new stage directory and ZIP location.');
  }
  const draft = new ExclusiveDraft(root, 'github-release', { repoStyle: 'fl' });
  try {
    const candidate = path.join(draft.dir, args.topLevelFolder);
    const candidateZip = path.join(draft.dir, path.basename(archive));
    const packaged = stageModPackage({ ...args, deliveryDir: candidate, zipTargetPath: candidateZip });
    fs.mkdirSync(path.dirname(delivery), { recursive: true });
    // Windows Directory.Move refuses an existing target, even if it appeared after preflight.
    moveWithoutOverwrite(candidate, delivery, true);
    try {
      moveWithoutOverwrite(candidateZip, archive);
    } catch (error) {
      // Do not touch an archive which may belong to a concurrent writer. Leave the published
      // directory and the backup ZIP available for diagnosis rather than guessing who owns either.
      throw new Error('Validated directory is at ' + delivery + '; ZIP install failed: ' + error.message +
        '. The candidate ZIP remains at ' + candidateZip + '.');
    }
    draft.dispose('Completed immutable GitHub release draft');
    return { ...packaged, deliveryDir: delivery, zip: { ...packaged.zip, zipPath: archive } };
  } catch (error) {
    throw new Error(error.message + '\nRelease candidate location: ' + draft.dir);
  }
}

export function stageOptions(argv) {
  const o = options(argv, stageValues, stageSwitches);
  required(o, 'stage-dir');
  required(o, 'version-label');
  return o;
}

export function stagePackage(o, { immutable = false, expectedCommit = null } = {}) {
  const root = path.resolve(o['project-root'] || repoRoot);
  const flavor = o['build-flavor'] || 'dev';
  if (!['dev', 'github', 'steam'].includes(flavor)) throw new Error('Expected build flavor dev, github or steam.');
  const selection = o.target || 'RimWorld16';
  const buildRoot = path.resolve(root, o['build-root'] || 'dist/build');
  const configuration = flavor === 'dev' ? 'Dev' : 'Release';
  const commit = o['commit-label'] || 'unknown';
  if (!/^[A-Za-z0-9][A-Za-z0-9.-]*$/.test(commit)) throw new Error('Invalid commit label.');
  const version = o['version-label'];
  const prefix = config.release.assetPrefix;
  const createZip = Boolean(o['create-zip']);
  const { delivery, archive } = stagePaths(root, o['stage-dir'], prefix, version, createZip);

  const selected = selectTargets(selection);
  const payloads = selected.map((target) => {
    const identity = projectIdentity(root, configuration, target);
    const sourcePath = payloadPath(buildRoot, configuration, target);
    for (const output of [delivery, archive].filter(Boolean)) {
      if (!disjoint(output, sourcePath)) throw new Error('Distribution output overlaps its build input.');
    }
    const bytesBefore = sha256File(sourcePath);
    const metadata = readFileIdentity(sourcePath);
    assertPayload(metadata, identity);
    if (sha256File(sourcePath) !== bytesBefore) throw new Error('Build payload changed during identity measurement.');
    if (o['require-release-identity'] &&
        (/-dev/i.test(metadata.informationalVersion) ||
         metadata.informationalVersion.split(/[-+]/)[0] !== version.replace(/^v/, '').split(/[-+]/)[0])) {
      throw new Error('A release payload must match the version and omit the dev suffix. Build with -p:VersionSuffix=.');
    }
    if (expectedCommit && (configuration === 'Dev'
      ? !metadata.productVersion?.endsWith('+' + expectedCommit)
      : !metadata.productVersion?.includes(expectedCommit))) {
      throw new Error('Build payload does not identify current HEAD: ' + target);
    }
    const game = identity.FerriteGameVersion;
    return { identity, game, sourcePath, metadata, sha: bytesBefore, relativePath: game + '/Assemblies/' + payloadName };
  });
  assertModMetadata(root, payloads[0].identity);
  if (new Set(payloads.map((p) => p.metadata.informationalVersion)).size !== 1) {
    throw new Error('Dual payloads must share the same actual informational/source identity.');
  }

  const source = process.env.GITHUB_REPOSITORY
    ? new URL('/' + process.env.GITHUB_REPOSITORY, process.env.GITHUB_SERVER_URL).href
    : 'https://github.com/' + config.repository;
  const lines = [prefix + ' ' + version, 'build=' + flavor, 'commit=' + commit, 'target=' + selection];
  for (const p of payloads) {
    lines.push('payload-' + p.game + '-sha256=' + p.sha, 'framework-' + p.game + '=' + p.metadata.framework,
      'mvid-' + p.game + '=' + p.metadata.mvid, 'identity-' + p.game + '=' + p.metadata.informationalVersion);
  }
  if (payloads.length === 1) lines.push('payload-sha256=' + payloads[0].sha);
  lines.push('source ' + source);

  const slotName = 'fl-mod-' + sha256Buffer(Buffer.from(normalizeComparePath(delivery))).slice(0, 20);
  // Freeze the measured source bytes in a private input before the shared staging transaction.
  // The shared packer compares what it copies to its input; this also ties it to the recorded stamp.
  const inputs = new ExclusiveDraft(root, 'fl-measured-input', { repoStyle: 'fl' });
  try {
    for (const p of payloads) {
      const measured = path.join(inputs.dir, p.game + '-' + payloadName);
      fs.copyFileSync(p.sourcePath, measured, fs.constants.COPYFILE_EXCL);
      if (sha256File(measured) !== p.sha) throw new Error('Build payload changed before packaging.');
      p.sourcePath = measured;
    }
    const args = {
      repoRoot: root, repoStyle: 'fl', slotName, deliveryDir: delivery, topLevelFolder: prefix,
      versions: payloads.map((p) => p.game), payloadFiles: payloads, versionTxtLines: lines,
      forbiddenTopDirs: noContent, forbiddenFileNames: ['PublishedFileId.txt'],
      expectedExactFiles: ['About/About.xml', 'LoadFolders.xml', 'LICENSE', 'version.txt', ...payloads.map((p) => p.relativePath)],
      createZip, zipTargetPath: archive,
      excludeRecoveryInside: [path.join(root, 'dist/ci-artifacts')],
      auditReleaseBytes: flavor !== 'dev',
    };
    if (statIfPresent(delivery)) {
      if (!fs.lstatSync(delivery).isDirectory()) throw new Error('Package delivery slot is not a directory.');
      assertNoReparseInTree(delivery);
    }
    if (archive && statIfPresent(archive) && !fs.lstatSync(archive).isFile()) throw new Error('ZIP slot is not a regular file.');
    return immutable ? immutableRelease(root, delivery, archive, args) : stageModPackage(args);
  } finally {
    inputs.dispose('Completed measured package input staging');
  }
}

export function reportPackage(result) {
  console.log('[stage-package] ' + result.stagedFiles.length + ' files -> ' + result.deliveryDir);
  if (result.zip) {
    console.log('[stage-package] asset  -> ' + result.zip.zipPath);
    console.log('[stage-package] sha256 -> ' + result.zip.sha256);
    console.log('[stage-package] bytes  -> ' + result.zip.bytes);
  }
}

export function pack(flavor, argv) {
  const o = options(argv, ['project-root', 'version', 'stage-dir', 'target', 'build-root'],
    ['allow-dirty-tree', 'zip', 'nupkg', 'no-build', 'no-restore']);
  const root = path.resolve(o['project-root'] || repoRoot);
  const selection = o.target || 'RimWorld16';
  const selected = selectTargets(selection);
  const dev = flavor === 'dev';
  const configuration = dev ? 'Dev' : 'Release';
  if (!dev && o.nupkg) throw new Error('Reference NuGet packages are opt-in on the Dev channel only.');
  if (flavor === 'github' && o.zip === false) throw new Error('GitHub releases always include the ZIP.');
  if (flavor === 'steam' && (o.zip || o['allow-dirty-tree'])) throw new Error('Steam requires clean source and a directory without an archive.');
  let version = dev ? o.version : parseReleaseTag(required(o, 'version')).tag;
  const stageDir = o['stage-dir'] || 'dist/' + flavor + '/' + config.release.assetPrefix;
  const zip = flavor === 'github' || Boolean(o.zip);
  const buildRoot = path.resolve(root, o['build-root'] || 'dist/build');
  const noBuild = o['no-build'] ?? !dev;
  const commit = git(root, ['rev-parse', 'HEAD']).trim();
  if (!/^[0-9a-f]{40}$/i.test(commit)) throw new Error('Cannot resolve the current commit.');
  const dirty = Boolean(git(root, ['status', '--porcelain=v1']).trim());
  if (dirty && !dev && !o['allow-dirty-tree']) throw new Error('Working tree is dirty; clean source is required for this channel.');
  for (const target of selected) {
    const base = projectIdentity(root, configuration, target).VersionPrefix;
    if (dev) version ||= base + '-dev';
    else if (parseReleaseTag(version).base !== base) throw new Error('Release tag does not match evaluated VersionPrefix (' + base + ').');
  }
  const { delivery, archive } = stagePaths(root, stageDir, config.release.assetPrefix, version, zip);
  for (const p of [delivery, archive].filter(Boolean)) {
    for (const target of selected) {
      if (!disjoint(p, payloadPath(buildRoot, configuration, target))) throw new Error('Distribution output overlaps its build input.');
    }
  }
  if (flavor === 'github' && (statIfPresent(delivery) || statIfPresent(archive))) throw new Error('Release directory or ZIP already exists.');
  const restore = o['no-restore'] ? ['--no-restore'] : [];
  if (!noBuild) {
    assertDistChildPath(root, buildRoot);
    for (const target of selected) {
      // Custom output slots also isolate compiler intermediates and restore state.
      const custom = normalizeComparePath(buildRoot) !== normalizeComparePath(path.join(root, 'dist/build'));
      const obj = path.join(buildRoot, 'obj', configuration, target) + '/';
      const buildProps = custom ? [
        '-p:OutputPath=' + path.dirname(payloadPath(buildRoot, configuration, target)) + '/',
        '-p:IntermediateOutputPath=' + obj, '-p:MSBuildProjectExtensionsPath=' + obj,
      ] : [];
      checked(runSync(dotnet, ['build', projectPath(root), '-c', configuration, '-p:UiKitTarget=' + targetSelector(target),
        '-p:FerriteTestHooks=false', ...(dev ? [] : ['-p:VersionSuffix=']), ...buildProps,
        '--no-incremental', '--nologo', ...restore], { cwd: root, timeoutMs: 600000 }), configuration + ' build ' + target);
    }
  }
  const result = stagePackage({
    'project-root': root, 'stage-dir': delivery, 'version-label': version, 'build-flavor': flavor,
    'build-root': buildRoot, 'require-release-identity': !dev, 'create-zip': zip,
    'commit-label': commit.slice(0, 12) + (dev && dirty ? '-dirty' : ''), target: selection,
  }, { immutable: flavor === 'github', expectedCommit: (dev ? noBuild : !o['allow-dirty-tree']) ? commit : null });
  reportPackage(result);
  if (o.nupkg) {
    checked(runSync(dotnet, ['pack', projectPath(root), '-c', 'Release', '--nologo', ...restore], { cwd: root, timeoutMs: 600000 }),
      'Dev reference NuGet pack');
    console.log('[pack-dev] reference package -> dist/package (not published)');
  }
}
