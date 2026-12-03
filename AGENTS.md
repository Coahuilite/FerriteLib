# AGENTS.md — FerriteLib

## Work entry

Use the [Working protocol / Local map](MEMORY.md#local-map) when taking or resuming repository or review ownership. For a bounded task, follow the effective assignment, applicable AGENTS, relevant contracts and lessons; return evidence without taking over the maintainer's review. Only the authorized owner updates the protocol or map. Keep one source per fact and one writer per overlapping scope.

- [TODO](TODO.md) lists open work and acceptance, not authority. There is no separate START, STATUS or PROGRESS record.
- [Specification](docs/specification.md) and [API tiers](docs/api-tiers.md) define the promise. The selected adapter's source, configuration and actual caller establish implementation; history and examples do not change the contract.
- [LESSONS](LESSONS.md) and [build and verification](docs/build-and-debug.md) guide task-scoped checks. Claim real-page validation only for the wired caller and conditions actually observed.

### Skill timing (`work-like-a-magpie`)

| Moment | Use first |
|---|---|
| Feedback, an issue, a proposal, or an external patch needs scoping | `scope-change` |
| About to amend an authoritative spec or plugin rules, before editing | `gate-spec-merge` (seal `ΔSpec` off-repo; a dedicated delta worktree is recommended) |
| Need the real running path, or taking over someone's unfinished work | `trace-subsystem` |
| Signing off a change, or evidence was supplemented after a conditional approval | `verify-change` (return to the original or an equivalent new reviewer to re-decide) |
| Before implementing, committing, pushing, releasing, or closing out a handoff | `curate-project-memory` (match each [LESSONS](LESSONS.md) entry's applicability conditions first) |
| The same failure must be stopped mechanically on everyday commands | `build-regression-gate` |

## Identity and layers

FerriteLib (`coahuilite.ferritelib`, MPL-2.0) is a RimWorld prerequisite mod. The active `0.9.x` line supports RimWorld **1.6/net472** and **1.7/net10.0**. Each game selects one matching `<game-version>/Assemblies/FerriteLib.UiKit.dll`; Neutral is not a game payload. The 0.8/1.6 maintenance contract is independent. Use current 1.7 APIs/namespaces without pinning a game patch number.

The namespace root is `FerriteLib.UiKit`, the kernel surface is `FerriteLib.UiKit.Kernel`, and the log prefix is `[FerriteLib.UiKit]`, not a Def prefix or package ID. Consumer Defs, Patches, Languages, product textures and strings stay with their owners.

1. **Declarative page engine:** XML manifests, constrained layout, typed bindings, per-window sessions, widget registry and creation-time contract validation. It owns identity, state, invalidation, recovery and the single audit surface.
2. **Visual core:** theme tokens, drawing helpers, text measurement, fit audit and version contract; usable without adopting the page model. `KernelContractTests.VerifyVisualCoreIsPageModelFree` guards the split. The current payload is one assembly, with no `FerriteLib.Core`; a target design does not predefine physical assembly count.

Game input, drawing and resources belong to the selected adapter. The [public-authoring policy](docs/openspec/specs/policies/public-authoring/spec.md) defines non-goals: no uGUI backend, reflection, DI, codegen, manifest expressions, Def hot-reload promise or world-space rendering.

## Compatibility and retirement

Every exported type is classified in [API tiers](docs/api-tiers.md); the harness checks membership and independently pins the [stable signature baseline](docs/development/0.8/stable-api.txt).

- **stable:** protects source, already-compiled consumer DLLs, XML vocabulary, legal use conditions and documented behavior within the same supported game/adapter target and the consumer's declared `[min, max)` range.
- **public-unstable:** usable but may change shape in a later minor with explicit migration; a frozen patch does not arbitrarily break it.
- **internalize-candidate:** public by history, not a commitment to keep it public.

Provide a working replacement and deprecate before retirement. Keep the old contract through **two complete subsequent formally published minors**; RCs and patches do not count, and 1.x cannot shorten an existing window. For deprecation in 0.9, retain through 0.10 and 0.11: 0.12 is the time floor, not permission for a minor to break the contract. Breaking a published stable contract also requires a **major** release. Deprecated XML redirects rather than silently doing nothing. The controlled 0.8 prepublication line may migrate internal callers directly with old-to-new guidance; this is not a permanent bypass.

## Owners and diagnostics

Use the existing production owner for state, eligibility, commit/publication and lifetime results through the actual caller. Stored or displayed values do not prove adoption. Keep legal backends, adapters, registry composition, independent author roots and complete synchronous fallbacks. Native containment does not prohibit all native calls.

Follow the [observation boundary](docs/openspec/specs/contracts/observation-boundary/spec.md): diagnostics do not control business behavior, broadly catch business/native work or introduce caller-NoThrow conditions. If an owner cannot express a real need, use the [OpenSpec change route](docs/openspec/README.md) to describe authority, lifetime, intact guarantees and the smallest complete adoption/exit slice. Choose an extension, independent module, core or ownership migration on the merits; update real callers, cleanup/recovery and the single current contract together. For dirty-tree convergence, repeated hotspot fixes, or structural refactors, apply the four-step as-built recovery, drift ruling, and Axiomatic Design check in [Spec recovery and axiomatic audit](docs/memory/spec-recovery-and-axiomatic-audit.md) (never amend specs to legitimize a defect).

## Invariants (stop before violating)

- **Single carrier.** Only FerriteLib ships `FerriteLib.UiKit.dll`. Duplicate copies can bind by load order through the game's global `AssemblyResolve`; the losing copy cannot detect that. `FerriteLibVersion.Require` enumerates loaded copies; its collision report is the library’s detector.
- **Neutrality.** No consumer vocabulary in the library or harness: words are checked case-insensitively, identifier prefixes case-sensitively. The shared `coahuilite` namespace is allowed. The self-guard has a positive control and a path-pinned exemption.
- **Version axes.** `FerriteLibVersion.Api`, `About/About.xml` `<modVersion>` and project `VersionPrefix` agree on major.minor; the harness pins all three. Public additions after freezing require an explicit minor decision. `AssemblyInformationalVersion` embeds committed HEAD, not compatibility. The historical 0.7 lockstep exception does not carry into 0.8 or a published state.
- **Consumer API range.** Package identity and load order are not an API range check. Keep explicit runtime range checks. The retained 1.6 `ModRequirement` parses only `packageId`, `alternativePackageIds` and `displayName`; use the selected adapter's actual metadata and namespaces.
- **Platform authority.** The 1.6 host uses Verse IMGUI for native input and compositing, not a layer above the native HUD. The retained Verse 1.6 path does not define the 1.7 host's API or acceptance. Separate neutral core, host and drawing backend. Core contracts and their transitive dependencies never expose Unity, UnityStubs, Verse, RimWorld, Waylith or Harmony, even through object or reflection. Native callback counts do not define business update timing. Direct/GPU seams do not commit to a backend, RenderTexture-only composition, assembly count or completed 1.7 support.
- **Map-layer non-goal.** `GenMapUI` provides neither session nor page hit-test semantics; world-space marks are permanently outside UiKit. A policy-backed map exemption is not renegotiated per PR. Work drawn in an adopted window stays in its measured tree; authors may adopt only part of FL or own external logic.
- **API stabilization.** Define, verify and commit to a supported contract; do not gate it on consumer count. Record missing real-consumer evidence and respect existing tiers, migration and verification. Once Workshop carries the stable package ID, “breaking changes are expected” is no longer a free assumption; the maintainer, not the session, decides invited versus unsupported use.

### Mutable-static exceptions

- **Reactive dynamic context:** one `[ThreadStatic]` current-runtime marker only during dynamic tracked/pure-read calls. Restore the previous marker in nested `finally`; the outermost exit retains nothing. It may diagnose cross-runtime access and enforce pure-read, not retain business data, services, subscriptions, a static graph, queue, cache or thread scheduling authority. Unenrolled legacy calls gain no prerequisite.
- **R9 bounded discovery:** at most **512 weak references**, using existing Host/Session identity. Register after successful construction; remove on `Close`/`Dispose`; queries may discard dead entries. No strong retention, model/node copies, business state or second authority. Make capacity refusal and incomplete results explicit. No author registration prerequisite; the read surface and budgets remain Dev candidates under [observation](docs/openspec/specs/core/observation/spec.md).

## Ecosystem growth

1. **Compose on the tree:** use the registry, `UiNative` primitives and session axes for consumer-specific behavior; `UiWindowHost` owns window chrome.
2. **Propose promotion:** after a release of the real consumer code, cite the hand-rolled need, shape and tree-membership evidence. All four gates apply to **new specialized kinds only**: cited provenance; neutral shape with no consumer numbers as library defaults; no new process-wide mutable statics; a harness-drivable lane. A request or FL's own demo is not consumption.
3. **Register an exemption:** only where tree ownership is structurally impossible (currently world-space rendering). Record the allowlisted file, ruling and named closing item.

General capabilities follow the [positive change route](docs/openspec/specs/policies/public-authoring/spec.md#requirement-fl08-growth-内聚新能力有正向路线), not the specialized-kind gate. [Growth protocol](docs/memory/ecosystem-growth-protocol.md) explains evidence, decisions and owner handoff.

## Tools and consumer boundaries

FL owns reusable UI structure, Host/Session identity, binding, layout, execution eligibility and lifetime. Consumers own business state and world-to-screen projection; keep product vocabulary, pawn policy and audio out of the neutral core.

The [developer-tools contract](docs/openspec/specs/contracts/developer-tools/spec.md) exposes bounded observation and owner-mediated operations. Tools owns its panels, shortcuts, protocol service and offline host; FL does not acquire another debugger UI or layout/semantic tree. Tools is optional; ordinary consumers keep the same use conditions when it is absent or disconnected. Detach restores instrumentation state and releases resources. Keep maintenance Dev and legacy R9 conditions separate from normal-carrier tools.

## Build and verification

Use [build guidance](docs/build-and-debug.md) and the [0.9 target guide](docs/development/0.9/tools.md). Preserve default net472/1.6, explicit RimWorld17 and Neutral entries; stage the actual target or Dual. One target does not certify the other. Normal Release includes dormant FER_TOOLS, FER_TEST is for existing harness builds only, and legacy FER_DEV keeps its own conditions.

- Use the Node script entry points for new work (Node 22 in CI) and pwsh 7 for PowerShell scripts and native metadata readers, including child processes. Never invoke Windows PowerShell 5.x. The privacy audit has a single Node implementation; its retained PowerShell compatibility entry and the default pre-push hook require Node. Other retained PowerShell entries do not require Node.
- Select relevant existing checks; no new unit tests, cases or equivalent probes. Reuse valid evidence. Stub/headless success does not establish actual game lifecycle, input, drawing or end-to-end acceptance.
- When verifying an opt-in feature such as `ExperimentalModernPipeline`, enable it at the wired caller and exercise that path. Report default-off and opt-in coverage separately; neither a default-off run nor an offline harness certifies the opt-in caller.
- Before staging or publishing Markdown edits, run `node scripts/privacy-audit.mjs` (or the pwsh 7 compatibility wrapper `pwsh -NoProfile -File scripts/privacy-audit.ps1`, which invokes Node). The audit checks tracked working files; use `--candidate-list` for new files or `--staged` for index contents. The installed pre-push hook checks changed Markdown in each actual outgoing commit, including new remote refs and multiple refs. It blocks shallow clones outright and requires a named remote with a single push URL matching the hook URL and its fetch address for new refs; see the [privacy gate](docs/push-privacy-gate.md) for recovery and tracking-ref limits. Manual `--pre-push` / `-PrePush` still checks the configured upstream range when present. These document rules apply forward; the existing full-history privacy checks retain their scope.
- Keep target/configuration outputs isolated and serialize shared stub/staging writers. Never overwrite a held carrier to verify it. `scripts/export-carrier.mjs` and the retained `scripts/export-carrier.ps1` are explicit Release delivery actions, not checks. Read assembly metadata in a child process or copy to avoid locks; committed HEAD does not identify dirty input, and a docs-only commit does not rebuild a held stage.
- Use byte integrity for held deliveries, not ordinary document reads or runtime behavior. Preserve the published 0.8 load path and canonical stubs, the named closed-set and content/licence checks, measured package configuration and channel identity rules. Consumers select an explicit supported artifact and never ship a second FL DLL.

## Repository records

Keep the fixed records `AGENTS.md`, `MEMORY.md`, `TODO.md` and, when needed, `LESSONS.md` in accurate English. [Working protocol](MEMORY.md#working-protocol) is the local review authority; Knowledge is a thin index to at most five undated, nonempty cards in `docs/memory/`, not a task ledger or a dump of logs, completed matrices or release checklists. Put product promises and implementation evidence in their owning docs.

Root `HANDOFF.md` is locally ignored and only for a one-time handoff with an actual reader or recovery need. Move still-used content to its owning record and switch readers before retiring the handoff under explicit authorization. Do not extend it into a standing record; it grants no authority.

## Boundaries

- This repository stands alone. Another repository is read-only, and only when the maintainer names it for the session; writing requires explicit authorization. Local commits follow task authorization. Remote configuration, push, tag, release and registry publication also require explicit maintainer authorization.
- No personal absolute paths, tokens, private log excerpts, `PublishedFileId.txt` values or sibling-checkout references in tracked files. Transcribe checkable consumer evidence; include a public permalink where available.
- Before push, run `node scripts/privacy-audit.mjs --full-history` (or the Node-backed pwsh 7 compatibility wrapper `pwsh -NoProfile -File scripts/privacy-audit.ps1 -FullHistory`) over the complete reachable range per the [privacy gate](docs/push-privacy-gate.md). Privacy success is not build, gameplay or release acceptance.
- Scripts write inside the repository by default; an explicitly authorized same-volume `FERRITE_RETIRE_ROOT` may receive retained outputs and recovery manifests. Keep build and package artifacts under `dist/`; no script copies, links or junctions anything into `Mods/`.
