# Carrier and packaging

- **Owner:** FerriteLib build and release maintainer.
- **Applicability:** 0.9.x ordinary carriers, local stages and channel handoff; retained 0.8 compatibility carriers keep their own identity and rules.
- **Authoritative sources:** [Build and debug](../build-and-debug.md), [0.9 target guide](../development/0.9/tools.md#select-a-game-payload-or-a-dual-target-archive), [carrier policy](../openspec/specs/policies/public-authoring/spec.md#requirement-fl08-carrier-单载体与版本轴明确), and the selected [scripts](../../scripts/).
- **Review triggers:** A target/configuration or stage layout changes, the producer or release channel changes, an integrity check disagrees, or a consumer compiles/loads different bytes.

## Pick the bytes before claiming the result

Use default RW 1.6/net472, explicit RimWorld17/net10.0 with original references, or Neutral for headless work only. Normal Release contains dormant FER_TOOLS, excludes FER_TEST and FER_DEV, and keeps the independent prerequisite and normal C# discovery. Deferred consumer registration and Embedded carrier experiments are not adopted. [LESSONS](../../LESSONS.md) describes why the first type request and actual loaded assembly matter, not just the final assembly list.

Track the compiler-input source form, target/configuration, emitted DLL identity and actual downstream reference/load together. A dirty producer needs its own complete source form; an embedded commit cannot identify the dirty delta. `AssemblyConfigurationAttribute`, TFM and emitted references identify the artifact more reliably than its folder or suffix. A stage's packaging commit and both payload producers can differ. A docs-only commit can move HEAD without changing any frozen bytes; it does not refresh a stage, and a strict HEAD attribution gate may correctly refuse it. One reproducible build at pinned inputs is relevant evidence; byte length or timestamps alone are not. The actual release or paired-delivery receipt, not live Git HEAD or a local moving file, binds the selected bytes.

## Build, stage and export are distinct operations

Builds write isolated target/configuration output under `dist/build/`; serialize writers of the canonical harness stubs or the same stage. Inspect assembly metadata in a child process or on an authorized copy so the live input is not held open. The ordinary verifier reads the root compatibility carrier; only the explicit Release `export-carrier.ps1` operation replaces it. Its default is 1.6; the 1.7 selection uses the matching artifact and path. It exports the last selected build, not necessarily current HEAD, and does not rebuild or install. Keep the published 0.8 load path and canonical stub surfaces available to existing consumers.

The stager validates a candidate before replacing a delivered stage. It reads actual configuration, TFM, required game references and source identity, enforces closed contents, licence and no content payload, and writes version receipts. Never bundle game/reference DLLs or a Workshop identity. RimWorld16, RimWorld17 and Dual select the matching metadata/load folders; Neutral is refused and Dual loads one DLL per game. Named forbidden-path checks are stronger than filtering a possibly empty enumeration. Check contents after the tree is final, not before later operations can change them.

Dev can label dirty inputs; the published GitHub route requires the applicable release identity and the CI-built asset. The explicit GitHub local dirty rehearsal is not publication; Steam requires clean source. A GitHub archive's pinned entry ordering/timestamps are part of reproducibility, not a property of every local Dev zip. Preserve linked release pages rather than repacking another product's DLL; a pending release link belongs to the consumer owner and should be handed off directly for the actual published asset. No package script installs into the game's Mods directory.
