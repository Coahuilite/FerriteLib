import fs from 'node:fs';
import path from 'node:path';
import { VerifyRunner, formatEvidenceFooter } from './engine/verify-runner.mjs';
import { assertDistChildPath, assertNoReparseInAncestors, retainItemSameVolume, resolveRecoveryRoot } from './engine/dist-stage.mjs';
import { findPwsh7, isChildPath, normalizeComparePath, sha256File, spawnStreaming } from './engine/runtime.mjs';
import { ci, config, dotnet, git, main, options, pwshArgs, repoRoot, statIfPresent } from './fl-cli.mjs';
import { assertModMetadata, noContent, payloadPath, projectIdentity, projectPath } from './fl-pack.mjs';

const names = {
  restoreCore: 'restore no-platform Core',
  restoreHarness: 'restore harness including payload authors and stubs',
  restoreAdapter: 'restore adapter contract entry',
  buildCore: 'build no-platform Core',
  core: 'execute no-platform Core',
  buildRelease: 'build Release payload authors harness and stubs',
  normalRelease: 'build ordinary Release payload',
  release: 'FerriteLib.UiKit harness (kernel + version + neutrality + boundary)',
  buildAdapter: 'build adapter contract entry',
  adapter: 'execute adapter and public author contracts',
  buildDev: 'build Dev payload authors harness and stubs',
  normalDev: 'build ordinary Dev payload',
  export: 'configuration-isolated build outputs and carrier export',
  content: 'carries no game content (assemblies-only mod)',
  license: 'LICENSE present, full MPL-2.0, and the pinned series licence',
  about: 'About.xml and LoadFolders.xml identity is present and well-formed',
  traps: 'runtime-resolvability traps: net472 surface + harness stub surface',
  dependency: 'rule (c) consumer half is armed and tree-sensitive (dependency-reality)',
  dev: 'development instrument: numeric geometry and press verdicts',
  pack: 'stage optional Dev package',
  delivery: 'compatibility carrier unchanged (hash and mtime)',
  infrastructure: 'verification infrastructure',
};
const allowedNames = new Set(Object.values(names));
const configurations = new Set(['n/a', 'Release', 'Dev']);
const errorClasses = new Set(['restore-error', 'build-error', 'privacy-error', 'identity-error', 'license-error', 'check-failed']);
const relativeScript = (file) => path.join(repoRoot, 'scripts', file);
const resolveProject = (root, name) => path.join(root, 'tools', name, name + '.csproj');

function sameOrInside(parent, candidate) {
  return normalizeComparePath(parent) === normalizeComparePath(candidate) || isChildPath(parent, candidate);
}

function projectionPath(root, candidate) {
  const output = assertDistChildPath(root, path.resolve(root, candidate));
  if (!isChildPath(path.join(root, 'dist/ci-artifacts'), output)) {
    throw new Error('CI projection must be a fresh directory under dist/ci-artifacts.');
  }
  return output;
}

function exactKeys(obj, keys) {
  return obj && typeof obj === 'object' && !Array.isArray(obj) &&
    Object.keys(obj).sort().join(',') === keys.split(' ').sort().join(',');
}

const validMillis = (ms) => Number.isSafeInteger(ms) && ms >= 0;

function validateProjection(root, candidate) {
  const output = projectionPath(root, candidate);
  const expected = 'ci-summary.json';
  if (!statIfPresent(output)?.isDirectory()) throw new Error('The current run did not create a CI projection.');
  const files = fs.readdirSync(output);
  const summary = path.join(output, expected);
  if (files.length !== 1 || files[0] !== expected || !statIfPresent(summary)?.isFile()) {
    throw new Error('CI projection is not the one-file allowlist.');
  }
  const obj = JSON.parse(fs.readFileSync(summary, 'utf8'));
  if (!exactKeys(obj, 'source_head source_dirty runtime elapsed_ms failures groups') ||
      !/^[0-9a-f]{40}$/.test(obj.source_head) || obj.source_head !== git(root, ['rev-parse', 'HEAD']).trim() ||
      typeof obj.source_dirty !== 'boolean' || obj.runtime !== 'node ' + process.version ||
      !validMillis(obj.elapsed_ms) || !Array.isArray(obj.groups) || obj.groups.length === 0) {
    throw new Error('CI projection has invalid run metadata.');
  }
  const seen = new Set();
  for (const [i, g] of obj.groups.entries()) {
    if (!exactKeys(g, 'id name status exit error_class configuration elapsed_ms') ||
        g.id !== i + 1 || !allowedNames.has(g.name) || seen.has(g.name) ||
        !configurations.has(g.configuration) || !validMillis(g.elapsed_ms) ||
        !((g.status === 'PASS' && g.exit === 0 && g.error_class === null) ||
          (g.status === 'BLOCKED' && g.exit === null && g.error_class === null) ||
          (g.status === 'FAIL' && Number.isSafeInteger(g.exit) && g.exit !== 0 && errorClasses.has(g.error_class)))) {
      throw new Error('CI projection has an invalid gate result.');
    }
    seen.add(g.name);
  }
  if (obj.failures !== obj.groups.filter((g) => g.status !== 'PASS').length) {
    throw new Error('CI projection failure count does not match its gates.');
  }
  console.log('CI projection verified.');
}

function tagCommand(executable, args) {
  return [path.basename(executable), ...args.map((a) => JSON.stringify(a))].join(' ');
}

async function verify(o, root, ciMode) {
  const out = o['ci-projection-dir'] && projectionPath(root, o['ci-projection-dir']);
  const privateLogs = o['log-directory'] && assertDistChildPath(root, path.resolve(root, o['log-directory']));
  const ciRoot = path.join(root, 'dist/ci-artifacts');
  const recoveryRoot = resolveRecoveryRoot(root, 'fl');
  if (privateLogs && (sameOrInside(ciRoot, privateLogs) || sameOrInside(privateLogs, ciRoot)) ||
      sameOrInside(ciRoot, recoveryRoot) || sameOrInside(recoveryRoot, ciRoot)) {
    throw new Error('Private logs/recovery and CI projections must occupy disjoint paths.');
  }
  if (out && statIfPresent(out)) throw new Error('The CI projection directory already exists.');
  const coreProject = resolveProject(root, 'FerriteLib.UiKit.Core.ContractTests');
  const testsProject = resolveProject(root, 'FerriteLib.UiKit.Tests');
  const adapterProject = resolveProject(root, 'FerriteLib.UiKit.Adapter.ContractTests');
  const runner = new VerifyRunner({
    repoRoot: root, ciMode, style: 'fl', logDirectory: privateLogs,
    meta: { no_restore: Boolean(o['no-restore']), projects: [coreProject, testsProject, adapterProject] },
  });
  const scratch = path.join(runner.logsDir, 'fixtures');
  if (sameOrInside(recoveryRoot, runner.logsDir) || sameOrInside(runner.logsDir, recoveryRoot)) {
    throw new Error('Verification logs and recovery must occupy disjoint paths.');
  }
  fs.mkdirSync(scratch);
  const env = { ...process.env, FERRITE_FIXTURE_ROOT: scratch, FERRITE_RETIRE_ROOT: recoveryRoot, TMP: scratch, TEMP: scratch };
  const command = async (exe, args, ctx) => {
    const parts = [];
    const collect = (chunk) => parts.push(chunk);
    const result = await spawnStreaming(exe, args, {
      cwd: root, env, onStdoutChunk: collect, onStderrChunk: collect, collectStdout: false, collectStderr: false,
    });
    const output = Buffer.concat(parts).toString('utf8');
    if (output) ctx.writeLog(output);
    if (result.error) ctx.writeLog(result.error.message);
    return { exitCode: result.exitCode };
  };
  const check = (name, ready, configuration, action, fn, retryHint = action) =>
    runner.runCheck({ name, ready, configuration, actionDescription: action, retryHint, fn });
  const external = (name, ready, configuration, exe, args) =>
    check(name, ready, configuration, tagCommand(exe, args), (ctx) => command(exe, args, ctx));
  const node = (file, args, ctx) => command(process.execPath, [relativeScript(file), ...args], ctx);
  const shell = (file, args, ctx) => command(findPwsh7(), pwshArgs(file, args), ctx);
  const build = (name, ready, mode, project, more = []) => external(name, ready, mode, dotnet,
    ['build', project, '-c', mode, '--no-restore', '--no-incremental', '--nologo', '-m:1', ...more]);
  const restore = (name, project) => external(name, true, 'n/a', dotnet, ['restore', project, '--nologo']);
  const execute = (name, ready, mode, exe, args = []) => external(name, ready, mode, exe, args);

  const carrier = '1.6/Assemblies/FerriteLib.UiKit.dll';
  const held = path.join(root, carrier);
  const snapshot = () => statIfPresent(held) ? sha256File(held) + ':' + fs.statSync(held).mtimeMs : 'absent';
  const before = snapshot();
  let started = false;
  try {
    runner.writeSummary();
    started = true;
    const coreRestored = o['no-restore'] || await restore(names.restoreCore, coreProject);
    const harnessRestored = o['no-restore'] || await restore(names.restoreHarness, testsProject);
    const adapterRestored = o['no-restore'] || await restore(names.restoreAdapter, adapterProject);
    const coreBuilt = await build(names.buildCore, coreRestored, 'Release', coreProject);
    await execute(names.core, coreBuilt, 'Release', dotnet,
      [path.join(root, 'tools/FerriteLib.UiKit.Core.ContractTests/bin/Release/net10.0/FerriteLib.UiKit.Core.ContractTests.dll')]);
    const releaseBuilt = await build(names.buildRelease, harnessRestored, 'Release', testsProject);
    const normalRelease = await build(names.normalRelease, harnessRestored, 'Release', projectPath(root), ['-p:FerriteTestHooks=false']);
    await execute(names.release, releaseBuilt, 'Release',
      path.join(root, 'tools/FerriteLib.UiKit.Tests/bin/Release/net472/FerriteLib.UiKit.Tests.exe'));
    const adapterBuilt = await build(names.buildAdapter, adapterRestored && releaseBuilt && normalRelease, 'Release',
      adapterProject, ['-p:BuildProjectReferences=false']);
    await execute(names.adapter, adapterBuilt, 'Release',
      path.join(root, 'dist/build/Release/adapter-probe/net472/FerriteLib.UiKit.Adapter.ContractTests.exe'));
    const devBuilt = await build(names.buildDev, harnessRestored, 'Dev', testsProject);
    const normalDev = await build(names.normalDev, harnessRestored, 'Dev', projectPath(root), ['-p:FerriteTestHooks=false']);

    await check(names.export, normalRelease && normalDev, 'n/a',
      'evaluate TargetPath and run node scripts/verify-carrier-export.mjs', async (ctx) => {
        for (const mode of ['Dev', 'Release']) {
          const expected = payloadPath(path.join(root, 'dist/build'), mode, 'RimWorld16');
          if (!fs.statSync(expected).isFile()) throw new Error('Missing build output: ' + expected);
          let targetPath = '';
          const result = await command(dotnet, ['msbuild', projectPath(root), '-getProperty:TargetPath',
            '-p:Configuration=' + mode, '-p:FerriteTestHooks=false', '-nologo'], {
            writeLog(value) { targetPath += value; ctx.writeLog(value); },
          });
          if (result.exitCode) return result;
          if (!targetPath.trim() || normalizeComparePath(targetPath.trim().split(/\r?\n/).at(-1)) !== normalizeComparePath(expected)) {
            throw new Error('Evaluated ' + mode + ' TargetPath does not match ' + expected);
          }
        }
        return node('verify-carrier-export.mjs', ['--project-root', root], ctx);
      });
    await check(names.content, true, 'n/a', 'check named forbidden content paths', () => {
      for (const directory of [root, path.join(root, '1.6'), path.join(root, '1.7')]) {
        for (const name of noContent) {
          if (statIfPresent(path.join(directory, name))) throw new Error('Found a game content directory: ' + path.join(directory, name));
        }
      }
    });
    await check(names.license, true, 'n/a', 'node scripts/verify-license.mjs',
      (ctx) => node('verify-license.mjs', ['--project-root', root], ctx));
    await check(names.about, true, 'n/a', 'evaluate Release/RimWorld16 metadata and compare About.xml/LoadFolders.xml',
      () => assertModMetadata(root, projectIdentity(root, 'Release', 'RimWorld16')));
    await check(names.traps, releaseBuilt && normalRelease && devBuilt, 'n/a',
      'node net472-trap-scan.mjs --self-test / --path; stub-coverage-scan.ps1 -SelfTest', async (ctx) => {
        const self = await node('net472-trap-scan.mjs', ['--self-test'], ctx);
        if (self.exitCode) return self;
        // Check current inputs, not generated sources or private runs retained under dist/.
        for (const subtree of ['Source', 'tools']) {
          const scan = await node('net472-trap-scan.mjs', ['--path', path.join(root, subtree)], ctx);
          if (scan.exitCode) return scan;
        }
        return shell('scripts/stub-coverage-scan.ps1', ['-Path', root, '-SelfTest'], ctx);
      });
    await check(names.dependency, true, 'n/a', 'node scripts/dependency-reality.mjs --self-test and retained allowlist exercise',
      async (ctx) => {
        const self = await node('dependency-reality.mjs', ['--self-test'], ctx);
        if (self.exitCode) return self;
        return dependencyTree(root, scratch, recoveryRoot, node, ctx);
      });
    await check(names.dev, devBuilt, 'Dev', 'node scripts/verify-dev-instrument.mjs --no-build',
      (ctx) => node('verify-dev-instrument.mjs', ['--project-root', root, '--no-build',
        '--log-path', path.join(runner.logsDir, 'dev-harness-output.log')], ctx));
    if (o['pack-dev']) {
      await check(names.pack, normalDev && devBuilt && runner.failed === 0, 'Dev', 'node scripts/pack-dev.mjs --no-build --no-restore',
        (ctx) => node('pack-dev.mjs', ['--project-root', root, '--no-build', '--no-restore',
          ...(o['pack-zip'] ? ['--zip'] : []), ...(o['pack-nupkg'] ? ['--nupkg'] : [])], ctx));
    }
    await check(names.delivery, true, 'n/a', 'compare held carrier bytes and mtime', () => {
      if (before !== snapshot()) throw new Error('Verification changed the compatibility carrier (hash or mtime).');
    });
    const exit = runner.failed ? 1 : 0;
    if (o['evidence-footer']) {
      const footer = formatEvidenceFooter({
        repoRoot: root, generatorPath: relativeScript('engine/verify-runner.mjs'),
        configuration: 'Both', subject: 'scripts/verify-local.mjs (complete Core + Release + Dev + adapter entry)',
        command: tagCommand('node', ['scripts/verify-local.mjs', ...process.argv.slice(2)]),
        exitCode: exit, gates: runner.gateResults,
        artifactPaths: ['dist/build/Release/FerriteLib.UiKit.dll', 'dist/build/Dev/FerriteLib.UiKit.dll'],
        carrierPaths: [carrier, 'dist/dev/' + config.release.assetPrefix + '/' + carrier],
        pinPaths: ['scripts/verify-local.mjs', 'scripts/verify-license.mjs', 'scripts/verify-dev-instrument.ps1',
          'tools/FerriteLib.UiKit.Tests/StubTextWidth.cs', 'tools/FerriteLib.UiKit.Tests/KernelTextAuditTests.cs'],
      });
      fs.writeFileSync(path.join(runner.logsDir, 'evidence-footer.txt'), footer + '\n', { flag: 'wx' });
      if (!ciMode) console.log(footer);
    }
    if (!ciMode) console.log('[verify] ' + runner.groups.length + ' groups, ' + runner.failed + ' failed/blocked; complete logs: ' + runner.logsDir);
    return exit;
  } catch (error) {
    if (started) await check(names.infrastructure, true, 'n/a', 'collect the complete verification receipt', () => { throw error; });
    throw error;
  } finally {
    if (started && out && runner.groups.length) {
      runner.writeCiProjection(out);
      if (ci && process.env.GITHUB_OUTPUT) fs.appendFileSync(process.env.GITHUB_OUTPUT, 'projection-created=true\n');
    }
  }
}

async function dependencyTree(root, scratch, recoveryRoot, node, ctx) {
  const fixture = fs.mkdtempSync(path.join(scratch, 'fl-rulec-'));
  try {
    const source = path.join(fixture, 'Source');
    const allowlist = path.join(fixture, 'ui-chrome-allowlist.txt');
    fs.mkdirSync(source);
    const samples = {
      'Planted.cs': 'class Planted { void Hit(Rect r) { if (UiNative.Button(r)) { } } }',
      'Migrated.cs': 'class Migrated { void Hit(Rect r, UiWidgetContext ctx) { if (UiNative.Button(r, ctx)) { } } }',
      'Locals.cs': 'class Locals { int M(string text) { return text.Length; } }',
    };
    for (const [name, text] of Object.entries(samples)) fs.writeFileSync(path.join(source, name), text + '\n');
    fs.writeFileSync(allowlist, '# ui-chrome allowlist (fixture)\n');
    const args = ['--source-root', source, '--allowlist', allowlist];
    const logged = [];
    const verdict = await node('dependency-reality.mjs', args, {
      writeLog(value) { logged.push(value); ctx.writeLog(value); },
    });
    const text = logged.join('\n');
    if (verdict.exitCode !== 1 || !text.includes('Planted.cs') || text.includes('Migrated.cs') || text.includes('Locals.cs')) {
      throw new Error('Rule (c) did not reject only the planted, unlisted boundary file.');
    }
    fs.appendFileSync(allowlist, 'Planted.cs\n');
    return await node('dependency-reality.mjs', args, ctx);
  } finally {
    assertNoReparseInAncestors(path.parse(recoveryRoot).root, recoveryRoot);
    retainItemSameVolume({ sourcePath: fixture, repoRoot: root, recoveryRoot, reason: 'Dependency boundary fixture' });
  }
}

const requestedCiMode = ci || process.argv.slice(2).some((flag) => /^--ci-mode(?:=|$)/.test(flag));
main(() => {
  const o = options(process.argv.slice(2), ['project-root', 'log-directory', 'ci-projection-dir', 'verify-ci-projection'],
    ['pack-dev', 'pack-zip', 'pack-nupkg', 'no-restore', 'evidence-footer', 'ci-mode']);
  const root = path.resolve(o['project-root'] || repoRoot);
  if (o['verify-ci-projection']) {
    if (Object.keys(o).some((key) => !['project-root', 'verify-ci-projection'].includes(key))) {
      throw new Error('Use --verify-ci-projection on its own.');
    }
    return validateProjection(root, o['verify-ci-projection']);
  }
  const ciMode = ci || Boolean(o['ci-mode']);
  if (o['ci-projection-dir'] && !ciMode) throw new Error('--ci-projection-dir requires --ci-mode.');
  return verify(o, root, ciMode);
}, 1, { redact: requestedCiMode });
