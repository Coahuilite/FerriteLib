using System;

namespace FerriteLib.UiKit.Kernel;

// Only library-owned adapters whose Supports result is immutable for their lifetime enroll here.
internal interface IUiFixedTextFontCapabilities { }

// The nullable answer distinguishes a fixed capability from an ordinary fresh-read provider.
internal readonly struct UiFontCapabilitySnapshot
{
    private readonly ITextMetrics metrics;
    private readonly IUiDrawing? drawing;
    private readonly bool editing;
    internal readonly bool? Supported;

    internal UiFontCapabilitySnapshot(ITextMetrics metrics, IUiDrawing? drawing, bool editing, bool? supported)
    { this.metrics = metrics; this.drawing = drawing; this.editing = editing; Supported = supported; }

    internal bool Matches(ITextMetrics metrics, IUiDrawing? drawing, bool editing)
        => ReferenceEquals(this.metrics, metrics) && ReferenceEquals(this.drawing, drawing) && this.editing == editing;

    internal static bool Read(ITextMetrics metrics, IUiDrawing? drawing, UiTextPurpose purpose)
        => (metrics as IUiTextFontMetrics)?.Supports(purpose) == true
            && (drawing as IUiTextFontDrawing)?.Supports(purpose) == true
            && (purpose != UiTextPurpose.Editor || drawing is IUiTextFontEditing);
}

// One slot per purpose on the borrowing session. No global registry, growing identity table or
// diagnostic payload. The actual measurement and drawing outlets remain the caller's pair.
internal sealed class UiFontCapabilityCache
{
    private UiFontCapabilitySnapshot? label, editor;

    internal bool Resolve(ITextMetrics metrics, IUiDrawing? drawing, UiTextPurpose purpose)
    {
        if (purpose != UiTextPurpose.Label && purpose != UiTextPurpose.Editor)
            return UiFontCapabilitySnapshot.Read(metrics, drawing, purpose);

        ITextMetrics ruler = metrics;
        while (ruler is UiTextMetricsCache cache) ruler = cache.Source;
        IUiDrawing? painter = drawing;
        while (painter is UiRegionDrawing region) painter = region.CapabilitySource;
        bool editing = drawing is IUiTextFontEditing;
        UiFontCapabilitySnapshot? prior = purpose == UiTextPurpose.Label ? label : editor;
        if (prior.HasValue && prior.Value.Matches(ruler, painter, editing))
            return prior.Value.Supported ?? UiFontCapabilitySnapshot.Read(metrics, drawing, purpose);

        // Preserve the original short-circuit read, including its actual failure semantics.
        bool supported = UiFontCapabilitySnapshot.Read(metrics, drawing, purpose);
        bool fixedPair = IsFixedRuler(ruler)
            && (painter is not IUiTextFontDrawing || painter is IUiFixedTextFontCapabilities);
        var snapshot = new UiFontCapabilitySnapshot(ruler, painter, editing, fixedPair ? supported : null);
        if (purpose == UiTextPurpose.Label) label = snapshot;
        else editor = snapshot;
        return supported;
    }

    private static bool IsFixedRuler(ITextMetrics ruler)
    {
        if (ruler is not IUiTextFontMetrics || ruler is IUiFixedTextFontCapabilities) return true;
        // This existing opt-in promises exact forwarding and a constant single real source.
        // Failure to establish the optional identity grants no cache permission; Supports itself
        // is not caught and remains the actual required read.
        if (ruler is not IUiTextMetricsSource observer) return false;
        try { return observer.NativeTextMetricsSource is IUiFixedTextFontCapabilities; }
        catch (Exception error) when (UiObservationBoundary.IsOrdinary(error)) { return false; }
    }

    internal void Clear() { label = null; editor = null; }
}
