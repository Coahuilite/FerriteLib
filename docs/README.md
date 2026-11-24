# FerriteLib.UiKit documentation

Start with **0.9.x** for RimWorld **1.6/net472** or **1.7/net10.0**. The default build targets 1.6; select 1.7 explicitly. Each game loads only its matching FerriteLib carrier. Source documentation, a held DLL and a native observation each retain their own identity.

| Task | Read |
|---|---|
| Select the matching DLL or connect developer tools | [0.9 targets and connection](development/0.9/tools.md) |
| Author an ordinary Settings page | [Settings recipe](consumers/ordinary-settings.md) |
| Fit a native window and compact layout | [Window guide](consumers/rimworld-window-layout.md) |
| Find current requirements and responsibility | [Specification](specification.md) and [public author paths](openspec/specs/policies/public-authoring/spec.md) |
| Trace the implementation or find open deviations | [Architecture map](architecture.md) and [implementation/deviations](openspec/implementation.md) |
| Check supported members | [API tiers](api-tiers.md) and [stable signature baseline](development/0.8/stable-api.txt) |
| Build, verify or read diagnostics | [Build and debug](build-and-debug.md) |
| Trace specification lineage | [Source coverage](openspec/source-coverage.md) and [writing/change workflow](openspec/README.md) |

## Evidence and history

The pre-rebuild specification index is retained at `git show e320e25:docs/archive/specs-before-20261029/INDEX.md`; it is historical source material, not the current contract.

The separate 0.8 maintenance line's [consumer guide](consumers/consume-from-0.8.0-dev.md) and the [dated consumer comparison](handoff-ngs-uikit-delta-2026-09-25-zh.md) are historical references, not prerequisites for adopting 0.9. The [0.7](development/0.7/README.md), [0.6](development/0.6/README.md) and [0.5](development/0.5/README.md) records retain their own contracts and observations.

A source trace describes implementation; a stub run describes modeled behavior; a game pass covers its fixed candidate and observed conditions. Native checks use the [existing walkthrough](in-game-walkthrough.md); publication privacy uses its [separate procedure](push-privacy-gate.md).
