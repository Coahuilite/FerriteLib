using System;
using System.Collections.Generic;

namespace FerriteLib.UiKit.Kernel;

/// <summary>Which dimension of a label rect the text failed to fit into.</summary>
public enum UiOverflowAxis
{
    /// <summary>The label declared itself single-line but needs more width than the rect has.</summary>
    Width,

    /// <summary>The text wrapped into more lines than the band has height for; the tail is never drawn.</summary>
    Height
}

/// <summary>One distinct text-fitting failure, sampled from the real draw pass.</summary>
public readonly struct UiOverflowReport
{
    public UiOverflowReport(
        string elementPath,
        string text,
        UiFont font,
        UiOverflowAxis axis,
        float needed,
        float available,
        float rectWidth = 0f)
    {
        ElementPath = elementPath;
        Text = text;
        Font = font;
        Axis = axis;
        Needed = needed;
        Available = available;
        RectWidth = rectWidth;
        TextLength = (text ?? "").Length;
        ActualFont = null; ActualColour = null;
    }
    internal UiTextFont? ActualFont { get; }
    internal UiColour? ActualColour { get; }
    internal UiOverflowReport(string path, string text, UiTextFont font, UiColour? colour, UiOverflowAxis axis, float needed, float available, float width)
        : this(path, text, font.Alias, axis, needed, available, width)
    { ActualFont = font; ActualColour = colour; }

    public string ElementPath { get; }

    public string Text { get; }

    public UiFont Font { get; }

    public UiOverflowAxis Axis { get; }

    public float Needed { get; }

    public float Available { get; }

    /// <summary>
    /// Width of the rect the text was laid out in. A height finding is only explainable next to the
    /// width it wrapped at: need/have alone cannot tell a band that is too short from a column that is
    /// too narrow. Diagnostic only — the shipped usdiag record does not carry it.
    /// </summary>
    public float RectWidth { get; }

    /// <summary>
    /// Length of the overflowing text in UTF-16 code units, and the second of the two non-content
    /// discriminators this record carries (the other is <see cref="RectWidth"/>).
    /// <para>
    /// <b>Why a length instead of the text.</b> A finding outside any element scope is attributed to
    /// <c>"(unscoped)"</c>, and a caller that must not put UI text into a log — the prudent default for
    /// a record another mod's diagnostic pipeline may ship — is then left unable to say which of several
    /// on-screen strings produced it. Length plus rect width is enough to pin that down in practice: a
    /// twenty-four unit literal, a thirteen unit translation and a twenty-six unit literal are three
    /// different findings, and the width axis only fires for labels their owner declared single-line.
    /// Neither field is content, so adding them does not change what a record may safely carry.
    /// </para>
    /// </summary>
    public int TextLength { get; }
}

/// <summary>
/// One distinct appearance fallback: an authored role value that is not in the vocabulary, sampled from
/// the real draw pass. It exists because the value's own layer cannot report it usefully — the theme's
/// resolved-value table sees enumerated keys only, so the authored text and the element it was written
/// on are known here and nowhere else.
/// </summary>
public readonly struct UiStyleFallbackReport
{
    public UiStyleFallbackReport(string elementPath, string kind, string attribute, string authored, string resolved)
    {
        ElementPath = elementPath;
        Kind = kind;
        Attribute = attribute;
        Authored = authored;
        Resolved = resolved;
        UnsupportedEditorPresetRequest = null;
    }

    // Only the actual paired resolution can establish this condition. A public style report
    // with coincidentally identical text remains an ordinary warning. No run/owner is retained.
    internal UiStyleFallbackReport(string path, UiTextRun run)
        : this(string.IsNullOrEmpty(path) ? "(unscoped)" : path, run.Purpose.ToString(), "FontSize",
            run.Requested.ToString(), "effective " + run.Font + "; " + run.FallbackReason)
    {
        if (run.Purpose == UiTextPurpose.Editor && run.Requested.Size.HasValue
            && run.FallbackReason != null && run.Font == new UiTextFont(run.Requested.Alias))
            UnsupportedEditorPresetRequest = run.Requested;
    }

    internal UiTextFont? UnsupportedEditorPresetRequest { get; }

    /// <summary>Element path the declaration was found on, so the author knows where to fix it.</summary>
    public string ElementPath { get; }

    /// <summary>The kind whose schema accepted the attribute.</summary>
    public string Kind { get; }

    /// <summary>The attribute name: Tone or Emphasis.</summary>
    public string Attribute { get; }

    /// <summary>The value as authored, exactly as the manifest spelled it.</summary>
    public string Authored { get; }

    /// <summary>The declared value it resolved to instead.</summary>
    public string Resolved { get; }

    /// <summary>The one line a host logs when it wants this finding in a log rather than in a sink.</summary>
    public string Diagnostic =>
        Attribute == "FontSize" || Attribute == "TextColor" ? ElementPath + ": requested " + Authored + ", effective preset, reason: " + Resolved + "."
        : ElementPath + ": " + Kind + " " + Attribute + "=\"" + Authored + "\" is not a declared value; fell back to " + Resolved + ".";
}

/// <summary>
/// Opt-in text-fitting audit for the draw pass.
///
/// Layout can only promise a rect; it cannot know that a translated string grew past it. Rather than
/// ask every widget to check its own strings (which is how a second, half-hearted convention starts),
/// the audit sits on the single text outlet <see cref="UiThemeDraw.Label"/> and compares measured need
/// against the rect actually handed to it. The layout pass announces the owning element through
/// <see cref="BeginElement"/> so each finding is addressable by element path.
///
/// Disabled by default: every measurement costs a real text-generation pass, so the host enables it
/// only while diagnosing. Once <see cref="MaxReports"/> distinct findings are collected the audit goes
/// quiet on its own, which bounds both the log and the per-frame cost of a pathological page.
/// <para>
/// The appearance half — an authored role value outside the vocabulary — lives on this same surface and
/// carries the same lifecycle deliberately: it is bounded by <see cref="MaxReports"/>, forgotten by
/// <see cref="Reset"/>, and has its sink and last diagnostic dropped by <see cref="Detach"/>, so a host
/// that opens windows for hours accumulates nothing across them. It is not gated by
/// <see cref="Enabled"/> (resolving a name costs one comparison, and fail-soft must not mean silent) and
/// it is not a monotonic global: enable, reset and detach are the whole of its life.
/// </para>
/// </summary>
public static class UiFitAudit
{
    /// <summary>Distinct findings collected before the audit stops measuring. Bounds per-frame cost.</summary>
    public const int MaxReports = 48;

    // Absorbs sub-pixel disagreement between the measuring pass and the drawing pass.
    private const float Tolerance = 1.5f;

    // Findings are keyed by text so a page drawn at 60 fps reports each defect once, not 60 times.
    private const int TextKeyBudget = 40;

    private static readonly HashSet<string> Reported = new(StringComparer.Ordinal);

    // Appearance fallbacks are keyed like the text findings — element, kind, attribute, authored value —
    // so a page drawn at 60 fps records each typo once, not 60 times.
    private static readonly HashSet<string> StyleFallbacks = new(StringComparer.Ordinal);

    private static ITextMetrics? metrics;
    private static LegacyObserver<UiOverflowReport>? sink;
    private static LegacyObserver<UiStyleFallbackReport>? styleSink;
    private static string? lastStyleFallback;
    private static string currentPath = string.Empty;

    // The existing legacy attachment owns its failure budget, not a new process-wide registry.
    private sealed class LegacyObserver<T>
    {
        private readonly Action<T> callback;
        private bool failureReported;
        internal LegacyObserver(Action<T> callback) => this.callback = callback;
        internal void Invoke(T report) => callback(report);
        internal void Reset() => failureReported = false;
        internal void ReportFailure(Exception error)
            => UiObservationBoundary.ReportOnce(ref failureReported, "legacy fit observation failed", error);
    }

    /// <summary>Master switch. Off means the audit does not measure anything at all.</summary>
    public static bool Enabled
    {
        get => enabled;
        set
        {
            if (enabled == value) return;
            enabled = value;
            // A late enable/disable is a new audit epoch: every keyed verdict retires, the first draw
            // after the switch measures for real (ruling 8②: "后启保持实查").
            compiledGeneration++;
            compiledKeys = null;
        }
    }
    private static bool enabled;

    /// <summary>
    /// FL09-WAVE2A ruling 8②: true only while the layout engine walks its compiled entries on a modern
    /// pass. Inside that scope, a CheckText request whose COMPLETE draw parameters (element path, text,
    /// rect, font alias/size, purpose, captured environment, colour, single-line flag) already produced a
    /// verdict in this audit generation is answered from the keyed cache instead of re-measuring natively.
    /// Every independent UiTextRun.Draw, popup, draft or legacy pass measures verbatim per request.
    /// </summary>
    internal static bool CompiledEntryScope;

    private static Dictionary<CompiledTextKey, bool>? compiledKeys;
    private static int compiledGeneration;
    private const int MaxCompiledKeys = 4096;

    /// <summary>Full-parameter key of one compiled-entry fit verdict. The environment token participates
    /// by value equality; an uncapturable environment (1.7 live backend) is never cached (ruling 4).</summary>
    private readonly struct CompiledTextKey : IEquatable<CompiledTextKey>
    {
        private readonly string path;
        private readonly string text;
        private readonly int widthBits, heightBits, size, purpose, colourBits;
        private readonly int alias;
        private readonly object environment;
        private readonly bool singleLine;
        private readonly int generation;
        internal CompiledTextKey(string path, string text, UiLayoutRect rect, UiTextRun run, UiColour? colour, bool singleLine, object environment)
        {
            this.path = path; this.text = text;
            widthBits = (int)rect.Width; heightBits = (int)rect.Height;
            size = run.Font.Size ?? 0; purpose = (int)run.Purpose; alias = (int)run.Font.Alias;
            colourBits = colour is UiColour c
                ? ((int)(c.Red * 255) << 24 | (int)(c.Green * 255) << 16 | (int)(c.Blue * 255) << 8 | (int)(c.Alpha * 255))
                : -1;
            this.singleLine = singleLine; this.environment = environment; generation = compiledGeneration;
        }
        public bool Equals(CompiledTextKey other) =>
            generation == other.generation && path == other.path && text == other.text
            && widthBits == other.widthBits && heightBits == other.heightBits && size == other.size
            && purpose == other.purpose && alias == other.alias && colourBits == other.colourBits
            && singleLine == other.singleLine && this.environment.Equals(other.environment);
        public override bool Equals(object? obj) => obj is CompiledTextKey other && Equals(other);
        public override int GetHashCode()
        {
            unchecked
            {
                int hash = path.GetHashCode() * 397 ^ text.GetHashCode();
                hash = hash * 397 + widthBits; hash = hash * 397 + heightBits;
                hash = hash * 397 + size; hash = hash * 397 + purpose; hash = hash * 397 + (int)alias;
                hash = hash * 397 + colourBits; hash = hash * 397 + (singleLine ? 1 : 0);
                hash = hash * 397 + this.environment.GetHashCode(); hash = hash * 397 + generation;
                return hash;
            }
        }
    }

    /// <summary>True once the distinct-finding budget is spent; the audit then stops measuring.</summary>
    public static bool Saturated => Reported.Count >= MaxReports;

    /// <summary>Number of distinct findings collected since the last <see cref="Reset"/>.</summary>
    public static int ReportedCount => Reported.Count;

    /// <summary>
    /// Distinct appearance fallbacks recorded since the last <see cref="Reset"/>. Unlike the text half
    /// this count is live whether or not the audit is enabled: resolving an authored name costs one
    /// comparison, so "fail-soft must not mean silent" does not depend on a host opting in. It stops
    /// growing at <see cref="MaxReports"/>, which is how a caller can tell the bound was reached.
    /// </summary>
    public static int StyleFallbackCount => StyleFallbacks.Count;

    /// <summary>
    /// The diagnostic of the most recent appearance fallback, or null when nothing has fallen back.
    /// Cumulative like <see cref="StyleFallbackCount"/>: it is a report to read, not frame state.
    /// </summary>
    public static string? LastStyleFallbackDiagnostic => lastStyleFallback;

    /// <summary>
    /// Binds the measuring implementation and the reporting callback of the <b>legacy channel</b> - the
    /// process-wide path a host that never subscribed uses. Does not enable the audit.
    /// <para>
    /// A host that has subscribed is measured with its own ruler, carried by its diagnostic scope, not with
    /// this slot: two hosts with different measurement adapters used to contaminate each other's overflow
    /// verdict through this one field, because subscribing wrote it. Nothing outside this method writes it.
    /// </para>
    /// </summary>
    public static void Attach(ITextMetrics textMetrics, Action<UiOverflowReport> reportSink)
    {
        metrics = textMetrics ?? throw new ArgumentNullException(nameof(textMetrics));
        sink = new LegacyObserver<UiOverflowReport>(reportSink ?? throw new ArgumentNullException(nameof(reportSink)));
    }

    /// <summary>
    /// Binds the appearance-fallback sink. Separate from <see cref="Attach"/> on purpose: the text half
    /// costs a measurement per label and is opt-in, while an appearance fallback is already known by the
    /// time it happens, so a host may want this half without the measuring one. Both sinks are dropped by
    /// <see cref="Detach"/>.
    /// </summary>
    public static void AttachStyleFallback(Action<UiStyleFallbackReport> styleReportSink)
    {
        styleSink = new LegacyObserver<UiStyleFallbackReport>(styleReportSink ?? throw new ArgumentNullException(nameof(styleReportSink)));
    }

    /// <summary>Drops the bindings and disables the audit, so a disposed host cannot leave a dangling sink.</summary>
    public static void Detach()
    {
        Enabled = false;
        metrics = null;
        sink = null;
        styleSink = null;
        lastStyleFallback = null;
        currentPath = string.Empty;
    }

    /// <summary>Forgets collected findings. A new window session should re-report defects it can still reproduce.</summary>
    public static void Reset()
    {
        Reported.Clear();
        StyleFallbacks.Clear();
        lastStyleFallback = null;
        currentPath = string.Empty;
        // FL09-WAVE2A: a reset is a new audit epoch; the first draw after it measures for real (ruling 8②).
        compiledGeneration++;
        compiledKeys = null;
        sink?.Reset();
        styleSink?.Reset();
    }

    /// <summary>
    /// Marks the element whose draw pass is about to run. The layout pass calls it per arranged entry, and
    /// the window shell calls it for the text it draws outside the page tree — its chrome and the notice
    /// band, under <c>&lt;windowType&gt;/chrome</c> and <c>&lt;windowType&gt;/notice</c> — because those
    /// labels have no element identity of their own and an <c>"(unscoped)"</c> finding cannot say which of
    /// two open windows produced it.
    /// </summary>
    public static void BeginElement(string elementPath)
    {
        if (!Enabled) return;
        currentPath = elementPath ?? string.Empty;
    }

    /// <summary>Clears the element scope so text drawn outside the page is attributed to no element.</summary>
    public static void EndElement()
    {
        if (!Enabled) return;
        currentPath = string.Empty;
    }

    /// <summary>
    /// Compares one label's measured need against its rect.
    ///
    /// The default check is vertical, and that ordering is the substance of the audit: Verse's label
    /// drawing wraps text into the rect, so an ordinary paragraph's unwrapped width always exceeds its
    /// box. A width-first check would therefore flag every multi-line string as a defect while hiding the
    /// one that actually cuts text away — wrapped lines that no longer fit the band. Height need versus
    /// band height is the signal for real clipping. The width axis is reserved for labels whose owner
    /// declared them single-line, where wrapping is not an available answer and truncation is silent.
    /// </summary>
    public static void Check(UiLayoutRect rect, string text, UiFont font, bool singleLine)
    {
        if (!Enabled) return;

        // Routing and the ruler are decided together. One shared slot used to hold every host's findings
        // AND the one ruler every label was measured with, so subscribing a host with a different adapter
        // changed an unrelated host's overflow verdict. With a subscription live, both the destination and
        // the ruler come from that host's own scope, and the process-wide ledger - its saturation check,
        // its dedup set, its callback and its ruler - is not consulted at all. An unsubscribed host keeps
        // exactly the legacy path it had.
        UiDiagnosticSubscription? subscription = UiDiagnosticHub.ActiveSubscription;
        bool domainOutput = UiDomainDiagnostics.OwnsOutput(UiDiagnosticHub.ActiveOutput);
        if (subscription == null && Saturated) return;
        ITextMetrics? textMetrics;
        if (subscription != null || domainOutput)
        {
            textMetrics = UiDiagnosticHub.ActiveMetrics;
        }
        else
        {
            if (Saturated) return;
            textMetrics = metrics;
        }

        if (textMetrics == null) return;
        if (string.IsNullOrEmpty(text) || rect.Width <= 1f || rect.Height <= 1f) return;

        if (singleLine)
        {
            float neededWidth = textMetrics.MeasureWidth(text, font);
            if (neededWidth > rect.Width + Tolerance)
            {
                Report(rect, text, font, UiOverflowAxis.Width, neededWidth, rect.Width, subscription);
            }

            return;
        }

        float neededHeight = textMetrics.MeasureText(text, font, rect.Width);
        if (neededHeight > rect.Height + Tolerance)
        {
            Report(rect, text, font, UiOverflowAxis.Height, neededHeight, rect.Height, subscription);
        }
    }

    private static void Report(
        UiLayoutRect rect,
        string text,
        UiFont font,
        UiOverflowAxis axis,
        float needed,
        float available,
        UiDiagnosticSubscription? subscription, UiTextFont? actualFont = null, UiColour? actualColour = null, string? pathOverride = null)
    {
        string key;
        UiOverflowReport report;
        try
        {
            string scope = pathOverride ?? currentPath;
            key = scope + "|" + (int)axis + "|" + (int)font + "|" + Shorten(text);
            string path = scope.Length == 0 ? "(unscoped)" : scope;
            report = new UiOverflowReport(path, text, font, axis, needed, available, rect.Width);
            if (actualFont.HasValue)
            {
                report = new UiOverflowReport(path, text, actualFont.Value, actualColour, axis, needed, available, rect.Width);
                key += "|" + actualFont.Value + "|" + (actualColour.HasValue ? actualColour.Value.Red + "," + actualColour.Value.Green + "," + actualColour.Value.Blue + "," + actualColour.Value.Alpha : "native-preset");
            }
        }
        catch (Exception error) when (UiObservationBoundary.IsOrdinary(error))
        { sink?.ReportFailure(error); return; }

        if (subscription != null)
        {
            subscription.PublishOverflow(report, key);
            UiDomainDiagnostics.Overflow(UiDiagnosticHub.ActiveOutput, UiDiagnosticHub.ActiveSession, report);
            return;
        }

        try
        {
            if (UiDomainDiagnostics.OwnsOutput(UiDiagnosticHub.ActiveOutput))
            {
                if (Reported.Count < MaxReports) Reported.Add(key);
                UiDomainDiagnostics.Overflow(UiDiagnosticHub.ActiveOutput, UiDiagnosticHub.ActiveSession, report);
                return;
            }
            if (!Reported.Add(key)) return;
            sink?.Invoke(report);
        }
        catch (Exception error) when (UiObservationBoundary.IsOrdinary(error)) { sink?.ReportFailure(error); }
    }

    private static string Shorten(string text)
    {
        return text.Length <= TextKeyBudget ? text : text.Substring(0, TextKeyBudget);
    }

    internal static void CheckText(UiLayoutRect rect, string text, UiTextRun run, UiColour? colour, bool singleLine)
    {
        if (!Enabled || string.IsNullOrEmpty(text) || rect.Width <= 1 || rect.Height <= 1) return;
        UiDiagnosticSubscription? subscription = UiDiagnosticHub.ActiveSubscription;
        bool domainOutput = UiDomainDiagnostics.OwnsOutput(UiDiagnosticHub.ActiveOutput);
        ITextMetrics? ruler = subscription == null && !domainOutput ? metrics : UiDiagnosticHub.ActiveMetrics;
        if (ruler == null || subscription == null && Saturated) return;
        // FL09-WAVE2A ruling 8② (compiled-entry reuse): inside the engine's modern compiled walk, a
        // request whose full parameter set already produced a verdict this generation skips the native
        // re-measure. A capturable environment token is required for the key; an uncapturable one (1.7
        // live backend) always measures for real. Everything outside the walk measures per request.
        CompiledTextKey key = default;
        bool cacheable = false;
        if (CompiledEntryScope)
        {
            object? environment = run.CaptureEnvironment();
            if (environment != null)
            {
                cacheable = true;
                key = new CompiledTextKey(currentPath, text, rect, run, colour, singleLine, environment);
                if (compiledKeys != null && compiledKeys.ContainsKey(key)) return;
            }
        }
        UiTextRun measured = run.WithMetrics(ruler, UiDiagnosticHub.ActiveSession?.FontCapabilities);
        if (measured.Font != run.Font)
        {
            ReportStyleFallback(run.Path, run.Purpose.ToString(), "FontSize", run.Font.Size!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture), "fit metrics do not support " + run.Purpose);
            if (cacheable) RememberCompiled(key);
            return;
        }
        float needed = singleLine ? measured.MeasureWidth(text) : measured.MeasureText(text, rect.Width);
        float available = singleLine ? rect.Width : rect.Height;
        if (needed > available + Tolerance)
            Report(rect, text, run.Font.Alias, singleLine ? UiOverflowAxis.Width : UiOverflowAxis.Height, needed, available, subscription, run.Font, colour, run.Path);
        if (cacheable) RememberCompiled(key);
    }

    private static void RememberCompiled(CompiledTextKey key)
    {
        Dictionary<CompiledTextKey, bool> cache = compiledKeys ??= new Dictionary<CompiledTextKey, bool>();
        if (cache.Count >= MaxCompiledKeys)
        {
            // Bounded: at capacity the generation advances and the cache restarts, so a cached verdict
            // can never outlive its proof window silently.
            compiledGeneration++;
            cache.Clear();
        }
        cache[key] = true;
    }

    internal static void ReportFontFallback(string path, UiTextRun run)
        => ReportStyleFallback(new UiStyleFallbackReport(path, run));

    /// <summary>
    /// Records one appearance fallback: an authored role value outside the vocabulary, resolved to the
    /// default row. Called by the atom vocabulary as it resolves a role, which is the only layer that
    /// still knows the authored text and the element it belongs to. The counter and the last diagnostic
    /// move on every occurrence; the sink fires once per distinct finding, bounded by
    /// <see cref="MaxReports"/> so a pathological page cannot grow this without limit.
    /// </summary>
    internal static void ReportStyleFallback(string elementPath, string kind, string attribute, string authored, string resolved)
        => ReportStyleFallback(new UiStyleFallbackReport(string.IsNullOrEmpty(elementPath) ? "(unscoped)" : elementPath,
            kind ?? "", attribute ?? "", authored ?? "", resolved ?? ""));

    private static void ReportStyleFallback(UiStyleFallbackReport report)
    {
        string key;
        try
        {
            lastStyleFallback = report.Diagnostic;
            key = report.ElementPath + "|" + report.Kind + "|" + report.Attribute + "|" + (report.Attribute == "FontSize" || report.Attribute == "TextColor" ? report.Resolved : report.Authored);
        }
        catch (Exception error) when (UiObservationBoundary.IsOrdinary(error))
        { styleSink?.ReportFailure(error); return; }

        // Same routing rule as the text half: a live subscription owns the finding, and the process-wide
        // cap and dedup set stay out of it so one host's appearance noise cannot spend another's budget.
        UiDiagnosticSubscription? subscription = UiDiagnosticHub.ActiveSubscription;
        if (subscription != null)
        {
            subscription.PublishStyleFallback(report, key);
            UiDomainDiagnostics.Style(UiDiagnosticHub.ActiveOutput, UiDiagnosticHub.ActiveSession, report);
            return;
        }

        try
        {
            if (UiDomainDiagnostics.OwnsOutput(UiDiagnosticHub.ActiveOutput))
            {
                if (StyleFallbacks.Count < MaxReports) StyleFallbacks.Add(key);
                UiDomainDiagnostics.Style(UiDiagnosticHub.ActiveOutput, UiDiagnosticHub.ActiveSession, report);
                return;
            }
            if (StyleFallbacks.Count >= MaxReports) return;
            if (!StyleFallbacks.Add(key)) return;
            styleSink?.Invoke(report);
        }
        catch (Exception error) when (UiObservationBoundary.IsOrdinary(error)) { styleSink?.ReportFailure(error); }
    }
}
