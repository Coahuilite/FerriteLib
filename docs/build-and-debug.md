# Build inputs, diagnostics, and development slices

This is the operational guide for the existing toolchain. **0.7.x is frozen.** These commands describe
mechanisms; running a build, export, install or publication still needs task authorization. The current product contract
is [the 0.9 specification](specification.md).

## 0.9 normal carrier and explicit targets

Use [the current target/connection guide](development/0.9/tools.md#select-a-game-payload-or-a-dual-target-archive)
for default net472/1.6, Neutral/net10.0 headless and RimWorld17/net10.0 compilation against explicit original references. All compile
the same Kernel. Normal Release includes FER_TOOLS but no FER_DEV or FER_TEST; it keeps instruments
dormant until a selected compatible connection opts in. Legacy basic logging, timing, R9 and Dev calls
retain their conditions. `-p:FerriteTestHooks=true` belongs only to existing harness builds, never a
normal delivered carrier. The exact 0.9 fixed producer carries its own complete root/source/check/USE.
The 0.9 stager now selects RimWorld16, RimWorld17 or Dual; metadata and actual TFM must match, with one
carrier loaded per game. This does not replace the old 0.8 maintenance acceptance/recovery responsibility.

### Pick the entry point

| Task | Node entry | Retained PowerShell 7 entry |
| --- | --- | --- |
| Verify the local checkout | `node scripts/verify-local.mjs --evidence-footer` | `pwsh -NoProfile -File scripts/verify-local.ps1 -EvidenceFooter` |
| Check before pushing | `node scripts/privacy-audit.mjs --full-history` | `pwsh -NoProfile -File scripts/privacy-audit.ps1 -FullHistory` (requires Node) |
| Build and stage Dev | `node scripts/pack-dev.mjs` | `pwsh -NoProfile -File scripts/pack-dev.ps1` |
| Refresh the fixed compatibility DLL | `node scripts/export-carrier.mjs` | `pwsh -NoProfile -File scripts/export-carrier.ps1` |

Use Node 22 for the new entries. The licence and source scanners do not need .NET SDK or PowerShell.
Build, package-identity and native-reader lanes still use .NET and PowerShell 7. The retained
PowerShell entries other than the privacy audit do not require Node; the C# harness still uses `retire-verification-fixture.ps1`
and the metadata and stub readers keep their original contracts.

A clone with local `core.hooksPath=scripts/githooks` uses Node for the privacy hook, regardless
of any existing `coahuilite.privacyHookRuntime` setting. Check the hook path with
`node scripts/install-hooks.mjs --verify-only`. The PowerShell privacy entry is a compatibility
wrapper around the same Node implementation. The hook checks full history and changed Markdown
in the actual outgoing Git push ranges (see [the privacy gate](push-privacy-gate.md)) and exits
with the audit's status.

The 1.6 layout is the default. `--target RimWorld17` selects the matching native build and
`--target Dual` packages both if their source identities agree. `--build-root` selects the exact
input slot. Single-target `version.txt` has 10 lines; Dual records both payloads separately and
has no single-payload digest. All channels check the closed fileset and actual DLL identity.

GitHub and Steam pair a Release build with the evaluated tag base and source identity. The GitHub
packer takes a prebuilt Release by default and needs a fresh output directory and ZIP;
`--allow-dirty-tree` is for an explicit local GitHub rehearsal only. Steam requires clean source
and stages a folder without a ZIP. Dev labels dirty source and offers ZIP and local reference
NuGet output separately. The retained PowerShell packers keep their original channel parameters
and destination behavior.

The root `Directory.Build.props` owns the build version, runtime API version and supported game versions.
The payload project maps those facts to each target. Pack and export entries use the selected project's
evaluated MSBuild properties and compare them with the DLL metadata. The game-facing `About.xml` and
`LoadFolders.xml` remain checked-in manifests; update them together with the props when an axis changes.
The no-platform contract project generates the same API value without referencing game assemblies.

Staging and verification preserve superseded outputs and synthetic fixtures. An authorized local run can
set `FERRITE_RETIRE_ROOT` to its same-volume recovery directory; otherwise use the ignored
`dist/recovery`. `RESTORE-MANIFEST.json` records both paths, reason, UTC time, file count, total
bytes and per-file SHA-256 and bytes. `FERRITE_FIXTURE_ROOT` selects fixture creation, not
recovery. The complete verifier uses a fresh fixture directory inside its private log directory.
Keep these paths outside the game and out of committed source.

The Node packer can retain its exclusive distribution drafts with `SCRIPT_ENGINE_ALLOW_DRAFT_PRUNE=0`.
Package promotion and explicit carrier export are separate operations. On carrier refresh, the old
DLL moves to recovery first; the new DLL then moves into the fixed path without overwrite.
If the second move fails, use the reported candidate and recovery paths and restore only into a free destination.

## Check the affected neutral contract

For a change to this checkout's platform-neutral Kernel, this existing entry compiles and exercises the
production sources without a game or a carrier:

```powershell
dotnet run --project tools/FerriteLib.UiKit.Core.ContractTests -c Release
```

It covers neutral behavior, layout, failure/lifetime and dependency boundaries, not native input or drawing.
Exercise affected adapter, profile, consumer or package paths separately; the retained maintenance
`verify-local.ps1` below does not by itself certify the 0.9 native carrier. A documentation-only edit does
not by itself invalidate unchanged code evidence.

## Retained 0.8 maintenance mechanisms

## Build once, select the input explicitly

Ordinary builds and harnesses write `dist/build/<Configuration>/FerriteLib.UiKit.dll`.
On the retained 0.8 line, `Dev` includes `FER_DEV` instrumentation and `Release` excludes it. They no longer overwrite each other.
Harness executables and the existing canonical `tools/FerriteLib.UiKit.Tests/bin/stubs` remain in place.
Serialize harness builds because the stub outputs are still shared.

```powershell
pwsh -NoProfile -File scripts/verify-local.ps1
pwsh -NoProfile -File scripts/pack-dev.ps1
```

The second command builds Dev and stages `dist/dev/FerriteLib`. Its installable DLL is still
`1.6/Assemblies/FerriteLib.UiKit.dll` inside that folder. Existing release/steam packers read
`dist/build/Release`; NuGet output goes to `dist/package`. No additional `artifacts` directory is needed.
Staging records `payload-sha256` in `version.txt` and verifies the copied DLL before replacing the previous package.
Do not build and pack the same configuration concurrently.

The conditional RC route recorded on 2026-10-09 uses integrated main and the existing release workflow;
the earlier backup-only phase is historical. No documentation edit authorizes publication or refreshes a
held payload. For a bounded local rehearsal, select its named candidate rather than rebuilding by habit.

The repository-root `1.6/Assemblies/FerriteLib.UiKit.dll` is a compatibility delivery, independent of build
outputs. Existing consumers can continue reading it. Updating it is deliberate:

```powershell
dotnet build Source/FerriteLib.UiKit/FerriteLib.UiKit.csproj -c Release
pwsh -NoProfile -File scripts/export-carrier.ps1
```

Export validates a complete Release copy before updating the fixed path. On refresh, it moves the old DLL
itself into a unique same-volume recovery slot and checks its `RESTORE-MANIFEST.json` before installing the
new DLL without overwrite. The fixed DLL path may be absent between the two moves. For managed local runs,
set `FERRITE_RETIRE_ROOT` to the authorized same-volume recovery directory before running export.
If a move fails, export reports the current destination, the prepared candidate and any recovery slot.
Check the manifest and confirm the original path is free before restoring the retained DLL; do not overwrite
a file or directory that appeared there.

Export retires stale compatibility PDBs and prints the embedded source identity, SHA-256 and mtime. It copies
the last built Release artifact, which may not represent current HEAD or a clean tree. Build from the intended
revision first; publication packers and downstream release verification retain their stricter checks.
Ordinary builds and packers do not export a carrier; the export gate exercises only an isolated fixture.
Neither export nor staging installs anything into the game.

Consumers compiling against a staged Dev DLL must install that same FL package;
they must not ship another copy of the library in their own package.
For the current1.6 step-Dev handoff, use the [instrument guide](development/0.8/dev-step.md):
switch the complete consumer/FL Dev pair, keep cost sampling separate from geometry, and select one
live Host/session for capture, independent outline and explicit reports. A Release carrier cannot be
renamed into this capability.

## One owner for restore, then build and execute

The Node verifier owns restores for the Core, harness and adapter graphs. With `--no-restore`,
it skips all restores; builds still fail on missing assets instead of restoring them. Use .NET SDK 10
for the net10.0 Core and net472 reference builds. The retained `verify-local.ps1 -NoRestore` keeps
the same restore policy.

The runner builds and exercises the Core, Release and Dev harnesses and the adapter contracts.
Ordinary Release and Dev payloads use separate builds from the harness payloads. The verifier
checks the evaluated output paths and exercises carrier export only in an isolated fixture. The
held 1.6 carrier's SHA-256 and mtime must remain unchanged. The publication build omits the dev
suffix and uses independent output and intermediate slots.

Each invocation keeps full gate logs, Dev output and `summary.json` under a new
`dist/verification` directory or a fresh `--log-directory`. The summary records source state,
configuration, result, exit code and elapsed time. `action` describes what ran and is null
for a BLOCKED gate; `retry_hint` is separate guidance. Failed dependencies block their gates
without skipping independent content, licence and metadata checks.

In CI, `--ci-mode --ci-projection-dir dist/ci-artifacts/<run-id>` emits only structured gate
status to the console. An always-run step validates the projection before upload, including when
a gate fails. Only the verified `ci-summary.json` can leave the runner. Raw logs, fixture output,
the evidence footer and `dist/recovery` are excluded. A run without a verified projection uploads nothing.

NuGet download caching is shared CI practice; stale bin/obj output is not cached as proof.
The same method can serve a consumer's distinct project variants, but FL's Core, public-author,
native-stub, single-carrier and Dev-instrument assertions remain product-specific. Consumer audio,
configuration and UI-identity gates belong to that consumer, not a copied FL test platform.

## RC2 local input and later publication

The planned next prerelease is v0.8.0-rc2, non-latest, with RimWorld1.6 and basic1.7 compatibility.
The 1.7 native rendering/interaction acceptance limits below still apply. Its
[notes](release-notes/v0.8.0-rc2.md) preserve the accepted runtime contracts. A local fixed Release
input has a real local source commit, not a future merge SHA. Stage it into an unused dist directory
with the existing stage-package.ps1 and RequireReleaseIdentity; use a local preparation label.
Do not create a tag or relax ancestry checks just to invoke the formal cloud path.

Under later explicit cloud authorization:
1. Push/review the FL branch and PR; main CI and the full-history privacy gate must pass.
2. Resolve the actual final main SHA, then create v0.8.0-rc2 there. Release CI uses the Node tag/ancestry and rc-chain guard,
   verifies again, runs full-history privacy, builds an isolated clean base-version Release payload,
   stages it and publishes a CI-built prerelease asset with make_latest=false.
3. US selects that actual repo/tag/full SHA/asset and records its compiler/runtime input. Run US CI,
   review/main integration, then its v0.6.0-rc1 publication.
4. The workflow runs the Node post-release verification against the published asset and its server-computed digest.

The DLL's base ProductVersion and About.xml remain0.8.0; the tag/archive owns rc2 identity and the DLL
embeds source HEAD. Keeping the same suffix for rc/final tags preserves the tested-rc/final byte rule.
Neither future rc2 main SHA nor asset exists during local preparation. No rc1 or moving-branch fallback
is substituted. Publication and installation remain separate authorized operations.

## Basic 1.7 compatibility candidate

The local basic-compatibility candidate keeps the net472 payload and public API. Both 1.6 and 1.7
load the single DLL under `1.6/Assemblies`; the explicit 1.7 load-folder entry does not add a second carrier.
Its isolated fixed input and measured receipt live under `dist/rw17-basic-compat-20261030/`.
This is a local candidate whose native rendering and main interactions still await human acceptance.

The inspected 1.7.4990 rev1069 `UnityStubs` Font has no `fontNames` getter. Calling it while capturing
the metric environment threw before ordinary text measurement and caused recovery-height bands.
The adapter checks the defining assembly of its already-bound Font type once. Unity's
`UnityEngine.TextRenderingModule` keeps the original complete fingerprint; other providers return null
through the existing optional environment contract. This conservatively revokes metric reuse instead of
inventing a stable font-data revision. The Unity-only getter body is marked NoInlining so the 1.7 JIT
does not resolve its unavailable members on the common path. Normal measurement still calls Verse
CalcHeight/CalcSize, and drawing, clipping, font choice, text content and GUI-state restoration keep
their existing owners. There is no reflection-based member lookup or invocation.

The Local17 source evidence also preserves TextAnchor values and the Label/BeginGroup/EndGroup entry
points. It does not prove native rendering. Stub checks and the adapter executable remain 1.6 contract
evidence; an installed reference set from a different game version cannot stand in for 1.7 compilation.
Use the exact fixed DLL with `Private=false`, and distribute its complete FerriteLib folder separately
from a consumer. A new build from the same HEAD can include different uncommitted source, so keep the
dirty-source declaration and measured MVID with the selected package.

## What a click report establishes

The instrument remains opt-in, bounded, per-host, and observation-only. A Dev consumer enables
`host.Diagnostics.GeometryEnabled`, draws the host, and reads `DumpGeometry()` after each event pass.

- Header: pass number, input phase at host draw entry, sample counts, and dropped counts.
- Geometry: arranged, draw-local, and window-space rectangles, the coordinate offset, height mode,
  and scroll content extent.
- Input: queried element path, window-space pointer/rect, verdict, and event type before/after the query.

A `miss` with `event-before=MouseDown event-after=Used` can be native press capture before release, not a
failed command. A later `miss` with `Used` on both sides means the event was already consumed. It does not
identify an earlier consumer outside the instrumented funnel. Entry phase `Used` means the event was
consumed before host drawing; its original phase is unknown. Repaint passes must not inherit click records.
Normal overlapping content still follows native IMGUI consumption; the existing hit stack arbitrates popups.

The executable event double now uses the enum constants from the pinned game reference, changes the type
to `Used` on `Use()`, and respects group/scroll viewport clipping. The native-event lane checks consumption,
later-query visibility, and equal command counts with diagnostics on/off. These are **contract tests against
stubs**, not evidence that the real game's input stack or fonts behave identically.

Failure-sensitivity was checked by temporarily removing entry-phase sampling: the consumed-input lane
failed. Export fixtures exercise first delivery, replacement, stale-PDB removal, and refusal of Dev bytes
without changing the held delivery. These checks belong to the existing build/diagnostic gates.

## Evidence boundaries

The bounded 2026-10-09 input/popup candidate was accepted in game; see the
[0.7 verification record](development/0.7/40-verification.md). That pass is not an acceptance of every
current source path. Automated contracts, artifact identity, and real-game observations answer different
questions. Current requirements and open deviations are reached through the [0.8 specification](specification.md).
