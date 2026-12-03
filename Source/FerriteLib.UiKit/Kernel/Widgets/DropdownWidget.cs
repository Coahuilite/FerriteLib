using System;
using System.Collections.Generic;
using System.Globalization;

namespace FerriteLib.UiKit.Kernel.Widgets;
/// <summary>
/// Dropdown/select control. The current typed value binding is keyed by
/// <c>Bind</c> (falling back to the element Id); options come from <c>BindChoices&lt;T&gt;</c>
/// or XML <c>Choice</c> children. Each choice carries Text/TextKey, the actual Value and explicit Help;
/// omitted/empty Help means no option-specific help, without Value/Text inference. The field's plane and
/// its text come from the theme's <see cref = "UiStyleTable"/>; its height and text inset from the
/// theme's <see cref = "UiGeometry"/>. Popup state lives in <see cref = "UiSession"/> and is drawn by
/// <see cref = "UiHost"/> after content.
/// <para>
/// <b>Appearance is not kind, and not colour.</b> One selection BEHAVIOUR (typed/string read-back, the
/// one session-owned popup, the option-help publication) serves every field look; only the field's own
/// painting branches. The looks are declared once here through the shared seam
/// (<see cref = "UiAppearanceResolver"/>): the default <c>field</c> is the plane this kind has always
/// drawn - old consumers keep it by omission - and <c>selector</c> is the reserved-rail plus arrow-zone
/// field, drawn through the same shared outlets a consumer composite calls
/// (<see cref = "UiThemeDraw.SelectorArrowZone"/> / <see cref = "UiThemeDraw.SelectorTextOutlet"/> /
/// <see cref = "UiThemeDraw.SelectorArrow"/>), so the core kind and the adopted composite cannot diverge.
/// Colours stay tokens (the status ladder resolved for open/current state); the rail width, arrow slot
/// and glyph are these look's shape constants. A second dropdown kind would freeze vocabulary the
/// attribute already carries; a reserved help slot is deliberately NOT part of either look.
/// </para>
/// </summary>
internal sealed partial class DropdownWidget : IUiWidget, IUiMeasureParticipant, IUiLabelledWidget, IUiPointerLayout, IUiRetainedDisplay
{
    public const string Kind = "input/dropdown";
    /// <summary>This kind's default look: the plain status-toned field, drawn exactly as before.</summary>
    internal const string FieldLook = "field";
    /// <summary>The reserved-rail selector field: accent line left, independent arrow zone right.</summary>
    internal const string SelectorLook = "selector";
    /// <summary>
    /// This kind's appearance seam: the accepted looks, the default, and the one resolver every half of
    /// this file goes through - registered with the kind, so the creation contract and the drawing
    /// resolve against the same set (see <see cref = "CheckboxWidget"/> for the pattern's origin).
    /// </summary>
    internal static readonly UiAppearanceResolver Looks = new UiAppearanceResolver(FieldLook, SelectorLook);
    private const float LabelWidth = 80f;
    private UiElementSpec spec = UiElementSpec.Empty;
    private readonly UiRetainedPaint retained = new();
    bool IUiRetainedDisplay.PaintLast(UiLayoutRect rect, UiWidgetContext ctx) => retained.Paint(rect, ctx);
    UiMeasurement? IUiRetainedDisplay.MeasureLast(UiWidgetContext ctx) => retained.Measure(ctx);
    string IUiWidget.Kind => Kind;

    public static void Register()
    {
        UiWidgetRegistry.Define(new UiWidgetDefinition(UiWidgetRegistry.CoreScope, Kind, () => new DropdownWidget(), new[] { "Id", "Kind", "Bind", "OptionsBind", "Height", "Label", "LabelKey", "Tab", "Hidden", UiAppearanceResolver.Attribute, OptionHelp.Attribute }, new[] { "Label", "LabelKey" }, null, Looks));
    }

    public void Configure(UiElementSpec spec)
    {
        this.spec = spec ?? throw new ArgumentNullException(nameof(spec));
    }

    public void Validate(IUiBindingAccess bindings, string elementPath)
    {
        if (!Looks.Resolve(spec).Declared && DeclaresAppearance(spec))
            throw new InvalidOperationException("Unknown dropdown Appearance='"+spec.Attributes[UiAppearanceResolver.Attribute]+"' at '"+elementPath+"'; accepted: "+string.Join(", ",Looks.Supported)+".");
        UiChoiceSource.Validate(bindings, spec, elementPath);
        OptionHelp.Validate(bindings, spec, elementPath, Kind);
    }

    public UiMeasurement CaptureMeasurement(UiWidgetContext ctx)
    {
        string label = ReadLabel(ctx);
        return new UiMeasurement(UiMeasureInputs.Join(AtomVocabulary.LabelMeasureInputs(ctx, label), new UiMeasureInputs(numbers: new[] { UiTextFonts.RowHeight(ctx) }, usesTextMetrics: UiTextFonts.For(ctx).Font.Size.HasValue)), () =>
        {
            float row = UiTextFonts.RowHeight(ctx);
            UiSliderLayout? shared = SharedLabelLayout(ctx, ctx.ViewWidth, label);
            return ReadHeight(shared.HasValue ? UiTextFonts.ControlHeight(ctx, shared.Value, row) : row);
        });
    }

    public float MeasureLabel(UiWidgetContext ctx)
    {
        string label = ReadLabel(ctx);
        return label.Length == 0 ? 0 : UiTextFonts.For(ctx, AtomVocabulary.TextFont(ctx)).MeasureWidth(label) + ctx.Theme.Geometry.Spacing;
    }

    public float Measure(UiWidgetContext ctx) => CaptureMeasurement(ctx).Calculate();
    public IEnumerable<UiPointerRegion> PointerRegions(UiWidgetContext ctx, UiLayoutRect bounds)
    {
        UiLayoutRect field = ResolveField(bounds, ctx);
        // FL09-CLOSED-DROPDOWN: the trigger region declares only its rectangle and a lightweight HasChoices
        // qualification. When the captured representation is available, presence is a cached count; the
        // full UiChoiceSource.Read (whole option list + every label) is no longer materialized here. Sources
        // with no cached representation fall back to the original full read for the qualification only.
        bool hasChoices;
        if (spec.Choices.Count > 0) hasChoices = true;
        else if (ctx.Bindings.BindingOwner.TryChoiceCount(UiChoiceSource.ChoiceKey(spec), out int count)) hasChoices = count > 0;
        else hasChoices = UiChoiceSource.Read(ctx.Bindings, spec, ctx.Translation).Count > 0;
        yield return new UiPointerRegion(field, hasChoices);
    }

    public void Draw(UiLayoutRect rect, UiWidgetContext ctx)
    {
        if (rect.Width <= 1 || rect.Height <= 1)
            return;
        string key = ReadBindKey();
        UiValueEndpoint endpoint = ctx.Bindings.Value(key);
        object? current = endpoint.Read();
        // FL09-CLOSED-DROPDOWN (ruling 8③): while the menu stays closed, the display comes from the
        // lightweight summary - the current selection's caption and index - over the captured (static
        // spec rows) or presentation-cached (choice bindings) representation. No option list is copied
        // and no per-option label is translated on a closed pass. Sources that cannot answer cheaply
        // take the original full read verbatim. Opening materializes the full list at the open moment.
        bool openBefore = ctx.Session.IsPopupOpen(key, ctx.Node);
        IReadOnlyList<UiChoice<object?>>? choices = null;
        string display;
        if (!openBefore && TryClosedSummary(ctx, current, out display, out UiSelectionObservation observation))
        {
            ctx.Node.Selection = observation;
        }
        else
        {
            choices = UiChoiceSource.Read(ctx.Bindings, spec,ctx.Translation);
            var values = new List<object?>(choices.Count);
            foreach (var choice in choices)
                values.Add(choice.Value);
            ctx.Node.Selection = UiValueBehavior.Observe(values, current, _ => endpoint.Writable);
            if (choices.Count == 0)
            {
                OptionHelp.Publish(ctx, OptionHelp.SinkKey(spec), "");
                if (ctx.Session.IsPopupOpen(key, ctx.Node)) ctx.Session.ClosePopup();
                return;
            }
            display = FindChoiceText(choices, current);
        }
        string label = ReadLabel(ctx);
        UiLayoutRect field = ResolveField(rect, ctx, label);
        ctx.Controls.DropdownButton(field, key, ctx, ctx.Node.Id.Key);
        if (!ctx.Session.IsActive)
            return;
        bool selected = ctx.Session.IsPopupOpen(key, ctx.Node) || ctx.Node.Selection.Value.Index >= 0;
        PaintLabelledField(rect, field, display, selected, ctx, label);
        retained.Capture(ctx, (r, c) => PaintLabelledField(r, ResolveField(r, c, label), display, selected, c, label));
        if (ctx.Session.IsPopupOpen(key, ctx.Node) && ctx.Session.OpenPopupAnchor.HasValue)
        {
            // The open state (including an open that just happened on this pass) materializes the full
            // option list once and only for the duration of the menu.
            if (choices == null)
                choices = UiChoiceSource.Read(ctx.Bindings, spec, ctx.Translation);
            var openChoices = choices;
            UiLayoutRect anchor = ctx.Session.OpenPopupAnchor.Value;
            ctx.Session.RegisterPopupDraw(() =>
            {
                int hover = UiPopup.DrawChoices(UiTextFonts.PopupRect(ctx, anchor, openChoices.Count, ctx.Session.HostViewport), key, ctx, openChoices, current, v => endpoint.TryWrite(v), endpoint.Writable);
                if(!ctx.Session.IsActive)return;
                bool hovered = hover >= 0 && hover < openChoices.Count && ctx.Session.IsPopupOpen(key, ctx.Node);
                string help = hovered ? openChoices[hover].HelpRef : "";
                OptionHelp.Publish(ctx, OptionHelp.SinkKey(spec), help, popup: true);
                string topic = help.Length > 0 ? help : hovered && spec.TryGetAttribute("HelpRef", out string general) ? general : "";
                if (topic.Length > 0) ctx.Session.PublishHelp(ctx.Node, topic);
            });
        }
        else
            OptionHelp.Publish(ctx, OptionHelp.SinkKey(spec), "");
    }

    /// <summary>Closed-state summary probe: static spec rows answer directly; choice bindings answer from
    /// the presentation-captured list. False means "no cached representation" - the caller then performs
    /// the original full read. Presence is explicit: an empty option set still answers (with -1/missing).</summary>
    private bool TryClosedSummary(UiWidgetContext ctx, object? current, out string display, out UiSelectionObservation observation)
    {
        display = "";
        observation = default;
        if (spec.Choices.Count > 0)
        {
            // PATCH1 item 5 (P2-5): selectability follows the endpoint writability exactly like the
            // binding path below and the baseline Observe(selectable: _ => endpoint.Writable) - a
            // read-only static choice list must not report selectable rows.
            bool staticWritable = ctx.Bindings.IsWritable(UiChoiceSource.ValueKey(spec));
            for (int i = 0; i < spec.Choices.Count; i++)
                if (Equals(spec.Choices[i].Value, current))
                {
                    display = UiChoiceSource.Label(spec.Choices[i], ctx.Translation);
                    observation = new UiSelectionObservation(i, staticWritable);
                    return true;
                }
            observation = new UiSelectionObservation(-1, false);
            display = current?.ToString() ?? "";
            return true;
        }
        if (!ctx.Bindings.BindingOwner.TryChoiceSummary(UiChoiceSource.ChoiceKey(spec), current, ctx.Translation, out UiChoiceSummary summary)) return false;
        if (!ctx.Bindings.BindingOwner.TryChoiceCount(UiChoiceSource.ChoiceKey(spec), out int count)) return false;
        if (count == 0) return false; // PATCH1 item 6 (P2-6): the empty list falls back to the baseline
            // full-read path, whose count==0 branch publishes the empty option help, closes this element's
            // own popup and returns BEFORE any field box is painted - an empty dropdown never shows a box.
        // The binding writability gate mirrors the original Observe(selectable: _ => endpoint.Writable).
        bool writable = ctx.Bindings.IsWritable(UiChoiceSource.ValueKey(spec));
        observation = new UiSelectionObservation(summary.Index, !summary.Missing && writable);
        display = summary.Missing ? current?.ToString() ?? "" : summary.Caption;
        return true;
    }

    private UiSliderLayout? SharedLabelLayout(UiWidgetContext ctx, float width, string? capturedLabel = null) => ctx.Node?.SharedLabelWidth > 0 ? UiSliderLayout.Measure(capturedLabel ?? ReadLabel(ctx), width, UiTextFonts.For(ctx, AtomVocabulary.TextFont(ctx)), UiElementProperties.DensityOf(ctx.Theme), ctx.Node.SharedLabelWidth) : null;
    private UiLayoutRect ResolveField(UiLayoutRect rect, UiWidgetContext ctx, string? capturedLabel = null)
    {
        UiSliderLayout? shared = SharedLabelLayout(ctx, rect.Width, capturedLabel);
        if (shared.HasValue)
        {
            UiSliderLayout layout = shared.Value;
            if (layout.LabelWidth <= 0)
                return rect;
            float gap = ctx.Theme.Geometry.Gap;
            return layout.Stacked ? new UiLayoutRect(rect.X, rect.Y + layout.LabelHeight + gap, rect.Width, Math.Max(1, rect.Height - layout.LabelHeight - gap)) : new UiLayoutRect(rect.X + layout.LabelWidth + gap, rect.Y, Math.Max(1, rect.Width - layout.LabelWidth - gap), rect.Height);
        }

        // No group opt-in keeps the established fixed-column entry geometry.
        float labelWidth = (capturedLabel ?? ReadLabel(ctx)).Length > 0 ? LabelWidth : 0;
        return new UiLayoutRect(rect.X + labelWidth, rect.Y, Math.Max(1, rect.Width - labelWidth), rect.Height);
    }

    private void PaintLabelledField(UiLayoutRect rect, UiLayoutRect field, string display, bool selected, UiWidgetContext ctx, string? capturedLabel = null)
    {
        string label = capturedLabel ?? ReadLabel(ctx);
        if (label.Length > 0)
        {
            UiSliderLayout? shared = SharedLabelLayout(ctx, rect.Width, capturedLabel);
            float width = shared?.LabelWidth ?? LabelWidth;
            float height = shared?.Stacked == true ? shared.Value.LabelHeight : rect.Height;
            UiTextFonts.Label(ctx, new UiLayoutRect(rect.X, rect.Y, width, height), label, ctx.Theme.Styles.Resolve(UiStatusTone.Neutral).Text, AtomVocabulary.TextFont(ctx), UiTextAnchor.MiddleLeft, singleLine: !shared.HasValue);
        }

        DrawField(ctx, field, display, selected, Looks.Resolve(spec).Value, AtomVocabulary.TextFont(ctx));
    }

    /// <summary>True when the resolved look is the selector field; the name is matched case-insensitively.</summary>
    private static bool IsSelector(string look)
    {
        return string.Equals(look, SelectorLook, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>True when the element declared a non-blank look at all; a blank declaration is the default.</summary>
    private static bool DeclaresAppearance(UiElementSpec spec)
    {
        return spec.TryGetAttribute(UiAppearanceResolver.Attribute, out string raw) && !string.IsNullOrWhiteSpace(raw);
    }

    /// <summary>
    /// The label the field shows for the current value: the first option whose value IS that value, by identity.
    /// There is no text pass and no raw-value fallback here - a typed value that no option carries is not a
    /// spelling to be displayed, and inventing one would be the round-trip this path removes.
    /// </summary>
    private static string FindChoiceText(IReadOnlyList<UiChoice<object?>> choices, object? current)
    {
        foreach (UiChoice<object?> choice in choices)
        {
            if (Equals(choice.Value, current))
            {
                return choice.Text;
            }
        }

        return current?.ToString() ?? "";
    }

    /// <summary>
    /// The key the element reads its options from: its declared <c>OptionsBind</c>, else its own value key. The
    /// typed path uses the same rule, so a page that binds its choices under the value key works without
    /// declaring anything extra.
    /// </summary>
    private string ReadOptionsKey(string bindKey)
    {
        return spec.TryGetAttribute("OptionsBind", out string optionsKey) && optionsKey.Length > 0 ? optionsKey : bindKey;
    }

    private static void DrawField(UiWidgetContext ctx, UiLayoutRect rect, string display, bool selected, string look, UiFont font)
    {
        UiTheme theme = ctx.Theme; IUiDrawing drawing = ctx.Drawing;
        // The mapping is a table query, not a second copy of it: this method used to re-derive the
        // three tokens the status outlet already computes, which is how the two drifted apart. The style
        // ladder below is ONE resolution for both looks - the selector changes the field's SHAPE, never
        // which state paints.
        UiResolvedStyle style = theme.Styles.Resolve(selected ? UiStatusTone.Active : UiStatusTone.Neutral);
        if (IsSelector(look))
        {
            // Keep the existing selector geometry/surface, and paint its text with the paired font.
            UiThemeDraw.SelectorField(drawing, rect, "", theme, style, font);
            UiTextFonts.Label(ctx, UiThemeDraw.SelectorTextOutlet(rect, theme), display, style.Text, font, singleLine: true);
            return;
        }

        float padding = theme.Geometry.Padding;
        UiThemeDraw.Surface(drawing, rect, style.Surface, theme.Geometry.Hairline);
        UiTextFonts.Label(ctx, new UiLayoutRect(rect.X + padding, rect.Y, rect.Width - padding * 2f, rect.Height), display, style.Text, font, UiTextAnchor.MiddleLeft, singleLine: true);
    }

    /// <summary>
    /// The selector field is the shared <see cref = "UiThemeDraw.SelectorField"/> entry itself - the core kind
    /// composes through the very method a consumer composite calls, so "the same outlets" means the same
    /// CODE, not two spellings of the same arithmetic. No question-mark slot exists in either look.
    /// </summary>
    private string ReadBindKey()
    {
        if (spec.TryGetAttribute("Bind", out string bindKey) && bindKey.Length > 0)
        {
            return bindKey;
        }

        return spec.Id;
    }

    private string ReadLabel(UiWidgetContext ctx)
    {
        if (spec.TryGetAttribute("LabelKey", out string key) && key.Length > 0)
        {
            return ctx.Translation.Translate(key);
        }

        return spec.TryGetAttribute("Label", out string label) ? label : "";
    }

    private float ReadHeight(float fallback)
    {
        if (spec.TryGetAttribute("Height", out string raw) && spec.TryGetNumber("Height", out float height) && height > 0f)
        {
            return height;
        }

        return fallback;
    }
}
