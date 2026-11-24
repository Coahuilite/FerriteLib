# Architecture and versioning

- **Owner:** FerriteLib maintainer.
- **Applicability:** Active 0.9.x architecture and compatibility; 0.8 is a separate maintenance line.
- **Authoritative sources:** [Specification](../specification.md), [architecture map](../architecture.md), [API tiers](../api-tiers.md), [repository rules](../../AGENTS.md), and [public-authoring policy](../openspec/specs/policies/public-authoring/spec.md).
- **Review triggers:** A layer or owner moves, the supported target or adapter changes, a public member changes tier or meaning, or a real caller contradicts the documented boundary.

## Keep one page authority

The declarative engine owns its XML and typed bindings, identity, invalidation, constrained layout, native eligibility and failure recovery through a per-window Host/Session. Dispose the Host with the window; don't move interaction state, popups, or a second layout or semantic tree into a process-wide service. The visual core (theme, drawing, text metrics, fit audit and version surface) remains callable without a page. `KernelContractTests.VerifyVisualCoreIsPageModelFree` is a name-level guard, not a transitive dependency proof; a newly introduced intermediate type can bypass a stale reject list. Check the actual path and the neutral dependency closure.

The selected adapter owns native input, compositing and text resources. Retained 1.6 Verse IMGUI does not set 1.7 API or acceptance. Keep neutral contracts and transitive dependencies free of platform types, even through object or reflection, and do not infer business timing from native callback counts. Direct/GPU seams are design choices, not delivery or backend commitments. The runtime contract here adds no consumer save data. The stable/legal ordinary author routes, owner-mediated optional Tools, and two narrow mutable-static exceptions are in [AGENTS](../../AGENTS.md).

## Read version and compatibility from their owners

The version axes are runtime `FerriteLibVersion.Api`, the release manifest `About/About.xml` `<modVersion>`, and build `VersionPrefix`. They agree on major.minor; the [build guide](../build-and-debug.md#09-normal-carrier-and-explicit-targets) locates the evaluated MSBuild authority. A compatible package ID and load order are not a runtime API check; keep the explicit consumer range. On the retained 1.6 adapter, `ModRequirement` only parses package ID, alternatives and display name. Duplicate carriers can bind by load order; only FerriteLib ships the DLL and `Require` checks the loaded copies. The informational version binds a committed source revision, not an API value or dirty inputs.

The [stable signature baseline](../development/0.8/stable-api.txt) and `FerriteLibApiTierTests` complement the tier table. The lane checks classified membership and stable names, not the reason prose or whether a minor decision was made. Inspect actual callers before changing a tier. A source census here does not prove absence of downstream users: the old Warning/Danger collapse broke a real consumer at compile time even though this tree used neither name. Interface additions can break hand-written implementations. The 0.7 lockstep exception is historical; neither it nor controlled prepublication 0.8 migration waives the published stable replacement, two subsequent minors and major-release rules.
