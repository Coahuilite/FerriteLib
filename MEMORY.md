# MEMORY

## Working protocol

### Local map

The maintainer or change owner follows the map for the FL scope they own. For a bounded assignment use the authorized brief, repository instructions, relevant contract and existing checks; return evidence to the assigning owner. Only the owner of a review keeps its checkpoint, time and Seen for that scope. One person may hold both roles.

Select by authority, effective version and scope first, then by topic. An applicable adopted contract governs the promised behavior even if implementation differs. A draft, example, archive, comment or name may locate a decision or suggest a check; it does not establish a current guarantee, observed behavior or permission on its own. Follow historical material when the task actually concerns its version or rationale.

| Entry | Scoped authority and owner |
| --- | --- |
| Task state | Use the current authorized assignment for the goal, scope and acceptance route; on a team assignment follow its effective task / work order. The responsible caller owns cross-repository coordination. Standalone work does not need a private team record. The maintainer owns repository-level decisions. [TODO](TODO.md) is the repository-scoped action/acceptance view, not a grant of work. Existing [OpenSpec changes](docs/openspec/README.md) retain their own scoped work and evidence. Implementation maps report facts, not permission. There is no separate START; this scoped adoption identifies no missing project authority and creates no STATE. |
| Standards and verification | The maintainer owns [specification](docs/specification.md), [API tiers](docs/api-tiers.md) and [build/verification guidance](docs/build-and-debug.md). Select relevant existing checks under the assigned task and [repository constraints](AGENTS.md); no new unit tests/cases/equivalent probes or automatic full-suite gate. Static, build, runtime and release evidence remain distinct. |
| Lesson promotion | The authorized repository owner maintains engineering rules in [AGENTS](AGENTS.md), behavior in the specification's existing capability/connection, and procedures in the build/usage guide. [LESSONS](LESSONS.md) holds active carrier and local Dev lessons plus their current review checkpoint. Earlier scoped reviews and their original evidence are available via `git show e320e25:TODO.md`. Merge existing equivalents at the responsible entry; never duplicate a shared rule or use a lesson as repair/task state. |
| Review timezone | Asia/Hong_Kong (local adoption: 2026-11-08). Historical Seen dates retain their original meaning. |

### Resume, update and close

Recover the authorized goal, boundaries and original acceptance, then the artifact, evidence, unmet conditions, dependencies, owner and next permitted action. Separate facts from hypotheses and plans. Keep ordering detail where safety, permission or coordination depends on it. Before a consequential retry, resolve uncertainty against the actual work: an active label does not prove a process is running, and a worker's report does not mean the result was accepted. Leave deferred work deferred. A blocker names the affected operation, its resolver and the condition for resuming; continue independent authorized work. The host or goal runner supplies activation, not polling unchanged state.

Update the responsible record when something material changes. Send a correction directly to whoever must act on it; change a live assignment through its existing owner and control. If the correction is already binding, fix the affected work now. For a repeatable rule, use the narrowest entry that can reach its next user. Repetition alone changes neither authority nor scope.

Before handoff, fill only gaps that would prevent safe continuation. At closeout, compare the result with the original contract. For a claim that changes acceptance, permission, release or the next action, ask: if it were false, would the available evidence look different? Use the relevant code, caller, artifact or permitted observation; if they cannot distinguish the two outcomes, narrow the claim and leave the unverified condition with an owner. Distinguish static, build, runtime, not run and unobservable; delivery is not acceptance or release. Reuse evidence while its inputs and conditions hold. Close satisfied scope without hiding open acceptance or breaking project routing. Retire completed activity only under retention permissions after the needed result and evidence are reachable; no session diary is required.

### Knowledge maintenance

Keep task state, defects and untested hypotheses with the work, and contracts or procedures at their owning entry. Admit a fact to Knowledge only if losing it would change a future decision or cause costly rediscovery and no better source covers it. Keep the conclusion, scope, exceptions and evidence needed to use it. Merge affected entries rather than appending a session log. Reassess on relevant version, implementation or decision changes or on counterevidence; age alone does not invalidate knowledge.

Keep Knowledge as a thin index to at most five undated topic cards under `docs/memory/`; do not open empty cards. Each card names its owner, applicability, authoritative sources and review triggers. Compact affected cards on update; review the rest at phase close or when duplication, staleness or reading cost warrants it. A size budget calls for review, not truncation. Preserve necessary identifiers, values, units, version limits, decisions and exceptions, evidence limits and recovery; route outstanding acceptance to task state. Consult original evidence when unclear. When a specification or procedure takes over, establish that source and repair direct references before removing the sole useful account. Retain history for concrete evidence, recovery or accountability, not as an overflow archive or compaction diary.

### Review and lessons

The designated review owner recovers interrupted or uncovered work at scope start/resume, including earlier workdays. Before substantive delivery, handoff or waiting, inspect uncovered changes (including uncommitted work), artifacts, corrections, rework and existing verification. Use the next natural checkpoint across midnight. No new work means no new review or marker rewrite. A bounded assignee returns findings; it does not advance someone else's checkpoint.

Keep one owner and one reviewed-through checkpoint per scope in LESSONS if present, otherwise in existing task state. Transfer it with a pointer if LESSONS is created. Start at the authorized baseline; record actual covered work/evidence, reviewed_at and any gap, not just a date or commit. Coverage is neither acceptance nor repair. No file is needed solely for a marker without a continuation need.

The review owner reads an actual clock at scope start/resume and review. At completion record reviewed_at in ISO 8601 with UTC offset in the agreed Review timezone. Count the completion's local date, even across midnight; never backdate a delayed review. Record timezone changes without reinterpreting old dates. If time or timezone is unknown, keep the findings and defer date-based counting.

Keep a lesson when a real error, correction, rework or missed check yields a reusable action: record why, evidence and scope. Apply it within authority now; an accepted requirement never waits for Seen. Merge equivalents. Seen counts distinct completed-review dates with fresh supporting evidence, once per date; duplicate reports, rereads and elapsed days do not count. On the third such date, put a valid actionable rule at the mapped work or review entry with its trigger, action and necessary evidence. If already there, check whether its intended reader reaches and understands it. Correct or retire invalid rules; if promotion lacks authority or a destination, retain an owned pending action. Keep only useful pointers and needed evidence in LESSONS. A later violation does not reset Seen or justify a duplicate. No automatic testing permission, new gate or mandatory lesson follows; lack of recurrence alone does not retire a rule. Observe retention permissions.

## Knowledge

- [Architecture and versioning](docs/memory/architecture-and-versioning.md) — layers, target authority, compatibility and version signals.
- [Carrier and packaging](docs/memory/carrier-and-packaging.md) — select, identify and protect the actual build and delivery inputs.
- [Verification and traps](docs/memory/verification-and-traps.md) — distinguish host evidence from modeled results and avoid misleading observations.
- [Ecosystem growth protocol](docs/memory/ecosystem-growth-protocol.md) — compose, promote or exempt based on real ownership and evidence.
- [Spec recovery and axiomatic audit](docs/memory/spec-recovery-and-axiomatic-audit.md) — four-step as-built spec recovery, four-category drift audit, Axiomatic Design coupling check, and OpenSpec-first refactor discipline.

Previous context and cold history are preserved in `git show e320e25:MEMORY.md` and `git show e320e25:OBLIVIONIS.md`.
