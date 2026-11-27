# Spec recovery and axiomatic audit

- **Owner:** FerriteLib architecture and contract maintainer.
- **Applicability:** `0.9.x` dirty-tree convergence, multi-patch integration, repeated local fixes on the same performance or correctness hotspot, and any structural or prepublication breaking redesign across `net472` (1.6) and `net10.0` (1.7).
- **Authoritative sources:** [AGENTS](../../AGENTS.md), [specification](../specification.md), [API tiers](../api-tiers.md), [OpenSpec route](../openspec/README.md), [presentation execution](../openspec/specs/contracts/presentation-execution/spec.md), and [observation boundary](../openspec/specs/contracts/observation-boundary/spec.md).
- **Review triggers:** A third local patch attempt on the same failure mode, performance plateauing far behind native baselines, an OpenSpec governance change, or a post-refactor drift check.

## Four-step spec-recovery and drift-audit loop

1. **Recover the as-built behavior from fixed implementation.** Starting from an exact commit, patch set, or enumerated dirty tree, document real entry points, public/internal signatures, state transitions, cache bounds, target `#if` branches, and failure consequences with exact `file:line` citations. Keep pure fact-finding isolated from pre-existing refactor proposals so confirmation bias does not distort the baseline.
2. **Audit every difference against current OpenSpec using four mutually exclusive categories:**
   - **Equivalent implementation:** External contract, triggers, and failure semantics match the adopted spec; keep the spec unchanged.
   - **Beneficial consumer-observable drift:** Verifiable improvement that preserves public promises and neutrality; record it via an explicit OpenSpec `ADDED`/`MODIFIED` change.
   - **Unintended drift or defect:** Breaks a `SHALL` clause, introduces undocumented reflection/internal probing, hides an eviction cliff, or skews diagnostic metrics; **fix or revert the code—never rewrite the spec to legitimize a bug or backdoor**.
   - **Spec bottleneck (pending ruling):** Code faithfully obeys an adopted `SHALL` clause (for example mandatory per-pass resynchronization or per-event native call sequencing), yet that clause locks in structural overhead or forces coupling; escalate for an explicit maintainer OpenSpec ruling before changing behavior.
3. **Run an Axiomatic Design coupling and complexity check before structural rework.** Trigger automatically on the third fix attempt for the same defect or when local caching hits diminishing returns:
   - Separate stakeholder needs (`CA`), solution-neutral functional requirements (`FR`), design parameters (`DP`), and target/build/runtime process variables (`PV`) to prevent solution smuggling.
   - **Independence Axiom (Axiom 1):** Build `[A]` (and `[B]` / `[C]=[A][B]` when build, target, or diagnostic pipelines couple with runtime behavior). Identify irreducible coupling cycles and unilateral tears; establish a lower-triangular (`DECOUPLED`) or diagonal (`UNCOUPLED`) implementation sequence before coding. Do not stack extra caches inside an unbroken coupling cycle.
   - **Information Axiom (Axiom 2):** Compare simplicity, state footprint, and reliability only among designs that satisfy Axiom 1.
   - **Time-dependent complexity:** Replace fixed-cap clear-all caches, unbounded counters, and non-monotonic hash revisions with immutable capability snapshots, monotonic version tokens, or bounded periodic reinitialization.
4. **Change OpenSpec first, refactor cleanly, then re-run Steps 1–2.** Prepublication breaking changes authorized by the maintainer still pass through formal OpenSpec deltas before code edits. Favor explicit interface/constructor dependency inversion and dual-target-compatible modern C# features to eliminate reflection probing and hidden coupling, while respecting `public-authoring` boundaries unless explicitly amended. After dual-target (`1.6/net472` and `1.7/net10.0`) verification, recover the as-built spec again to confirm zero unintended drift.
