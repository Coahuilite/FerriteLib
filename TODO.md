# TODO

This is the open work and acceptance view, not authorization. Select work under the current assignment. Historical reviews and earlier line records are preserved in `git show e320e25:TODO.md`.

## 0.9 current integration and acceptance

- [ ] Complete integration and acceptance of the [dual-target carrier](docs/openspec/changes/fl09-dual-target-carriers/tasks.md): default RimWorld 1.6/net472, explicit 1.7/net10.0 and target-selected staging. Use fixed ordinary Release inputs; a local trial archive is not a published release. Keep the **real RimWorld 1.6 GitHub CI gate** open until it passes for the actual candidate; a local build or prior CI run cannot close it.
- [ ] Verify the actual game Window/Settings entry, physical input/IME and original-window cost under the applicable native target and workload. The isolated 1.7 window stage is implemented and has downstream consumption evidence; use the [stage-evidence map](docs/openspec/implementation.md#stage-evidence) rather than reopening it. Keep native 1.6 and 1.7 results separate. The TEMP positive controls for PageLifecycle and containment remain unresolved; preserve their failures separately from unaffected valid checks.

## 0.9 execution, explicit regions and Repeat

- [ ] **Event tiering:** continue the compatibility/consumer ports, total-FPS investigation and native acceptance tracked by the [event-tiering change](docs/openspec/changes/fl09-event-tiering/tasks.md). `UiLayoutManifest.WithTieredEvents(bool)` is Stable; PAGE-ATTRIBUTE is delivered and IDLE-SYNC follows the 1.6 owner's `ce0028d`/`a3d4616` mechanism without changing the 0.9 reader/budget/legacy conditions or the tiered-only allocation boundary. The original native idle/low-speed regression was not accepted.
- [ ] **Explicit retained regions:** finish real consumption, matched native acceptance and full-frame/first-open/warm performance for the [Public-unstable closure](docs/openspec/changes/fl09-retained-regions/tasks.md). The delivered implementation keeps independent choices, complete paint-footprint proof and avoids shifting per-field work into `CaptureCurrent`. Do not conflate historical 144 Hz data with later independent 60 Hz IMGUI evidence or treat either as native 1.7 acceptance.
- [ ] **Repeat declarations:** continue fixed-carrier consumption and warm-open/native performance for the [adopted supplement](docs/openspec/changes/fl09-repeat-declarations/tasks.md). The ordinary carrier and later 1.6 r5 warm-open engineering receipts are separate; **165 FPS remains unmet**. The existing lifetime transaction remains the contract, and the saved editor experiment was not adopted.

## 0.9 adopted capability work

Use the [development order](docs/development/0.9/extension-plan.md) for dependencies and exit conditions. These are adopted targets, not authority to start implementation.

- [ ] **R1 acceptance:** source repair, isolated builds, existing checks and the original broad-notification caller's exact-carrier after-success are complete; CO/PM acceptance remains pending. The original failure's pending key was not uniquely established. See [repair and evidence](docs/openspec/implementation.md#fl09-reliability).
- [ ] **I0/S1:** FL interaction and the 1.7 adapter deliver input/cancel with explicit dual-axis ranges, axis handoff, complete geometry and one real caller. Preserve old vertical behavior.
- [ ] **V1:** the FL viewport/input owner delivers finite positive proportional zoom/pan with one geometry authority and pointer/keyboard/resize anchors. Native editing stays outside transformed content in the first slice.
- [ ] **D1/G1:** the real consumer composes inline details; the adapter/consumer owns runtime InfoCard/Def adoption. Keep research, business behavior and shaders out of the core.
- [ ] **I1/D2:** transformed native editing/caret, interactive popup/modal, complete K1 and the OS bridge remain later ADDED work with their own scope and evidence. Current K1 deferral stands.

Tools owns its feedback, budget, viewport and self-created resources through the [existing FL semantics](docs/openspec/implementation.md#fl09-tools-semantics).

## Frozen 0.8 maintenance and RC2 external gate

- [ ] Preserve independent 0.8/1.6 native coverage against its selected fixed producer, not moving outputs. Carry [measurement/hover/domain](docs/development/0.8/ui-diagnostics.md) and appearance gaps (1.6 numeric label/editor and 1.7 label; the 1.7 editor uses the reported preset fallback). The selected c3-dev replaced r6 and inherited its open checklist; r6 is a recovery input. Complete the [contract-repair](docs/openspec/implementation.md#2026-11-01-release-gate-narrow-repairs) paired receipt and bounded native menu/input pass where separately authorized.
- [ ] **v0.8.0-rc2 is not published.** The accepted internal trial permits preparation, not publication; rc1 is the published non-latest prerelease. Under separate cloud authorization, land reviewed preparation through PR/main CI and full-history privacy, identify the actual main SHA and publish via release CI. See the [release procedure](docs/build-and-debug.md#rc2-local-input-and-later-publication) and [RC2 notes](docs/release-notes/v0.8.0-rc2.md).
- [ ] The consumer owner verifies the actual published RC2 by repository, tag, full SHA and asset identity before the consumer's main/RC1 publication. Keep local delivery and published-asset consumption separate. Unrecorded 1.6 native details remain RC limitations; new 1.7 adapter/window capabilities are not RC2 blockers. Do not install or start the game automatically.
