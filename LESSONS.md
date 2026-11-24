# FerriteLib engineering lessons

- **Review owner:** ProjectManager, carrier and local Dev acceptance scope.
- **Reviewed at:** 2026-11-22T19:51:02+08:00 (Asia/Hong_Kong).
- **Reviewed through:** The two-target Release inputs produced at `f2de90b`, the two-step export verified at `eef4bab`, the `c259f71` and `84fd081` Dev receipts, and the original/deferred cold starts with identical consumer bytes on 1.6.4871 rev591 and 1.7.5014 rev1195; also the later decision to keep normal consumer discovery. The earlier wiring checkpoint and its evidence are preserved in `git show e320e25:TODO.md` under “FL09 dual-target carrier wiring”. This review does not cover the remote 1.6 gate, 1.7 GUI or audio, or future Embedded behavior.

## Observe input on input events and presentation on Repaint

On a backend with presentation isolation, a real release can dispatch once without painting a tracked label. The old `REACTIVE-HOST` check asked MouseUp to paint the previous label. Its correction keeps the real button, checks unchanged arranged geometry on release, and checks new text, measurement, and height on the next real Repaint. The existing same-round check still observes synchronized reads directly.

Use the [presentation-execution contract](docs/openspec/specs/contracts/presentation-execution/spec.md) and the actual backend before changing an existing observation. Do not make a shared click helper paint or bypass a real input. An early suite failure does not cover the checks it skipped; retain the original receipt and verify the fixed run reaches them. **Seen:** 2026-11-22.

## Verify the first consumer binding, not the final assembly list

In the 1.6 rev591 original case, the game requested FL while scanning a real consumer, before either protocol carrier was loaded. The ordinary Mod constructor later chose and loaded exactly one winner; the rejected consumer did not enter. With the same consumer bytes and mod order, moving the opting-in author's payload out of the normal scan let an external component register the real Mod and its Defs after release. Check the first type request and actual Assembly instance, then game package/Mod registration and entry. The same source also completed this A014 path on 1.7; its early Prepatcher/FreePatch snapshot did not include the deferred consumer. The author-facing route was not adopted: keep the main DLL in ordinary discovery and require a reliable earlier entry before promising transparent election.

The [current carrier policy](docs/openspec/specs/policies/public-authoring/spec.md#requirement-fl08-carrier-单载体与版本轴明确) is separate from experimental packaging. Distinguish the source that produced a frozen DLL from source that later exported or tested it; a docs or exporter commit does not rebuild an ordinary Release. Use [build and debug](docs/build-and-debug.md) for the existing entries. **Seen:** 2026-11-22.
