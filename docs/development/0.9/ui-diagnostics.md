# Native diagnostics in 0.9

The [existing domain-output adoption and budget guide](../0.8/ui-diagnostics.md) remains applicable to the
unchanged default. This option is an addition to the current 0.9 development line, not a change to the
frozen 0.8 carrier.

## Accept a known numeric Editor limitation

A host may deliberately request a numeric font for its content while accepting the editor backend's
preset fallback. If that is the author's actual expectation, use the existing output options at the real
Host creation and reconfiguration entries:

```csharp
var options = new UiDiagnosticLogOptions
{
    DetailEnabled = detailed,
    ExpectedEditorPresetFallback = new UiTextFont(UiFont.Small, 16)
};
// Pass options to VerseUiDiagnosticLog.CreateHost at creation; for a live binding:
log.Configure(options);
```

Use the actual font the author requests. The option must name a numeric size (1–96) and a defined
`UiFont` alias; null (the default) keeps ordinary output. A preset-only or invalid alias is rejected
when applying the new option. The binding copies options; pass the same expected font whenever
changing DetailEnabled. Attach without options still preserves the live policy.

Only an actual warning indicating the exact Editor FontSize request, unsupported Editor capability,
and resolution to the same alias's preset is eligible. The actual paired text resolution supplies this
proof; a manually constructed style report with identical display text stays on the ordinary path.
The first matching producer warning uses
ordinary detail policy and keeps its actual node and category. Later occurrences of this same
condition across all nodes consume a lifetime counter, not warning slots or per-window repeated
counters. They do not generate new warnings or an otherwise empty 60-second summary. Close/Dispose
reports `expected-editor-preset-repeated`, the total additional matching occurrences, once in the existing
`diagnostics.summary boundary=close` if there were repeats. A warning-level close summary may also
include ordinary window counts; errors still retain their highest severity.

Other requests, reasons, categories, and error/warning/detail budgets run through the original
rolling rules. The special first announcement does not occupy their key or warning allowance.
Reconfiguring to the same value or returning to a previously announced value does not reset its first
announcement. The binding remembers only explicitly accepted valid numeric descriptions which actually
occurred, bounded by three preset aliases and 96 sizes. There is still only one active expected value.
Turning the option off restores ordinary routing for subsequent facts without losing the accumulated
close count. A new binding starts a new lifetime.

This is output policy, not a style override or a capability promise. Actual requested/effective font,
measurement, drawing, native editing and IME, independent subscription facts and legacy fit state are
unchanged. It does not enable or clear fit, timing, geometry or subscriptions.
