using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;
using Verse;
#if FER_RW17
using UnityStubs.Gui;
#endif

namespace FerriteLib.UiKit.Kernel;

/// <summary>
/// The production <see cref="ITextMetrics"/>.
/// It lives in the library, not in a consumer, because it is the only real implementation of the
/// library's own interface: shipping the interface without it would force every consumer to re-derive
/// the same save/restore dance around Verse's process-global text state, and that dance is precisely
/// where a previous round of measurement defects came from. The font mapping is the library's
/// <see cref="UiKitFonts"/>, so measurement and drawing cannot disagree about a font size.
/// </summary>
public sealed class VerseFerriteTextMetrics : ITextMetrics, IUiTextMetricsEnvironment
{
    /// <summary>
    /// Shared instance; the type retains no UI state. A host and its text-fit audit must be handed the same
    /// metrics *model* - a wrap-aware one like this - or layout and audit measure against two different
    /// rulers and the audit goes quietly vacuous.
    /// </summary>
    public static readonly VerseFerriteTextMetrics Instance = new();

    // The 1.7 host resolves Font to UnityStubs, which has no fontNames or complete font-data revision.
    // Unknown backends revoke optional measurement reuse rather than publish an incomplete stamp.
    private static readonly bool HasUnityFontEnvironment =
        string.Equals(typeof(Font).Assembly.GetName().Name, "UnityEngine.TextRenderingModule", StringComparison.Ordinal);
    private static readonly bool Has17FontProvider = string.Equals(typeof(Font).Assembly.GetName().Name, "UnityStubs", StringComparison.Ordinal);
    private const bool NumericLabels17 = true;
    internal static bool SupportsTextPurpose(UiTextPurpose purpose) => purpose == UiTextPurpose.Label
        ? HasUnityFontEnvironment || Has17FontProvider && NumericLabels17 : purpose == UiTextPurpose.Editor && HasUnityFontEnvironment;

#if FER_RW17
    // The selected native label style is shared with the ruler. Getter applies the owner’s
    // current alignment and wrap fields; callers isolate these mutable label values.
    internal static GUIStyle CurrentLabelStyle() => Verse.Text.CurFontStyle;
#endif

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static T WithFontSize<T>(UiTextFont font, bool wrap, Func<T> action)
    {
        GameFont previousFont = Text.Font; TextAnchor previousAnchor = Text.Anchor; bool previousWrap = Text.WordWrap;
        try
        {
            Text.Font = UiKitFonts.ToGameFont(font.Alias); Text.Anchor = TextAnchor.UpperLeft; Text.WordWrap = wrap;
            GUIStyle style = Text.CurFontStyle;
            int previousSize = style.fontSize;
            try { if (font.Size.HasValue) style.fontSize = font.Size.Value; return action(); }
            finally { style.fontSize = previousSize; }
        }
        finally { Text.Font = previousFont; Text.Anchor = previousAnchor; Text.WordWrap = previousWrap; }
    }
    // Owned by the composed, window-local ruler, never by the shared legacy singleton. Scratch arrays
    // are not published: changed snapshots detach them before becoming measurement-cache inputs.
    internal sealed class EnvironmentCapture
    {
        internal readonly List<string> Identity = new();
        internal readonly float[] Numbers = new float[22];
        private UiMeasureInputs? last;
        internal UiMeasureInputs Snapshot()
        {
            if (last != null && last.Matches(Identity, Numbers)) return last;
            return last = new UiMeasureInputs(Identity.ToArray(), (float[])Numbers.Clone());
        }
    }
    internal UiMeasureInputs? NumericEnvironment(UiTextFont font, EnvironmentCapture? capture = null)
        => HasUnityFontEnvironment ? WithFontSize(font, true, () => CaptureUnityEnvironment(font.Alias, capture))
#if FER_RW17
            : CaptureStubFallbackEnvironment(font, capture);
#else
            : null;
#endif

    internal UiMeasureInputs? CaptureEnvironment(UiFont font, EnvironmentCapture capture)
        => CapturePresetEnvironment(font, capture);

    UiMeasureInputs? IUiTextMetricsEnvironment.CaptureEnvironment(UiFont font)
        => CapturePresetEnvironment(font, null);

    private static UiMeasureInputs? CapturePresetEnvironment(UiFont font, EnvironmentCapture? capture)
        => HasUnityFontEnvironment ? CaptureUnityEnvironment(font, capture)
#if FER_RW17
            : CaptureStubFallbackEnvironment(new UiTextFont(font), capture);
#else
            : null;
#endif

#if FER_RW17
    // GUIStyle's no-backend FallbackMeasure is a closed function of the selected font index,
    // effective size, text/wrap and padding/image position. An actual backend also depends on
    // the private host's font generation and text-layout scale; no public complete stamp exists.
    private static UiMeasureInputs? CaptureStubFallbackEnvironment(UiTextFont font, EnvironmentCapture? capture)
    {
        if (!Has17FontProvider || GuiBackend.Current != null) return null;
        GameFont previous = Text.Font;
        try
        {
            Text.Font = UiKitFonts.ToGameFont(font.Alias);
            // Use the existing ruler's public style entry; the native getter applies the
            // current alignment and wrapping, as in the retained Unity environment capture.
            GUIStyle style = CurrentLabelStyle();
            if (style == null || style.padding == null) return null;
            List<string> identity = capture?.Identity ?? new List<string>();
            identity.Clear();
            identity.Add("Verse1.7/UnityStubs/fallback");
            identity.Add(LanguageDatabase.activeLanguage?.folderName ?? "");
            identity.Add(style.font == null ? "" : style.font.GetInstanceID().ToString(CultureInfo.InvariantCulture));
            identity.Add(style.FontIndex.ToString(CultureInfo.InvariantCulture));
            float[] values = capture?.Numbers ?? new float[22];
            Array.Clear(values, 0, values.Length);
            values[0] = (float)Text.Font;
            values[1] = font.Size ?? style.fontSize;
            values[2] = (float)style.fontStyle;
            values[3] = style.richText ? 1f : 0f;
            values[4] = style.fixedWidth; values[5] = style.fixedHeight;
            values[6] = style.stretchWidth ? 1f : 0f; values[7] = style.stretchHeight ? 1f : 0f;
            values[8] = (float)style.imagePosition; values[9] = (float)style.clipping;
            values[10] = style.contentOffset.x; values[11] = style.contentOffset.y;
            values[12] = style.padding.left; values[13] = style.padding.right;
            values[14] = style.padding.top; values[15] = style.padding.bottom;
            values[16] = style.padding.horizontal; values[17] = style.padding.vertical;
            foreach (float value in values)
                if (float.IsNaN(value) || float.IsInfinity(value)) return null;
            if (GuiBackend.Current != null) return null;
            return capture?.Snapshot() ?? new UiMeasureInputs(identity.ToArray(), values);
        }
        finally { Text.Font = previous; }
    }
#endif

    // Keep unavailable Unity members out of the 1.7 caller's JIT body, including under inlining.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static UiMeasureInputs? CaptureUnityEnvironment(UiFont font, EnvironmentCapture? capture = null)
    {
#if FER_RW17
        // UnityStubs has no complete native font revision. Revoke reuse instead of inventing a stamp.
        return null;
#else
        GameFont previous = Text.Font;
        try
        {
            Text.Font = UiKitFonts.ToGameFont(font); // Includes Verse's real Tiny-to-Small fallback.
            GUIStyle style = Text.CurFontStyle;
            Font resource = style.font;
            if (resource == null) return null;
            List<string> identity = capture?.Identity ?? new List<string>();
            identity.Clear();
            identity.Add("Verse1.6/IMGUI");
            identity.Add(resource.GetInstanceID().ToString(CultureInfo.InvariantCulture));
            identity.AddRange(resource.fontNames);
            float[] values = capture?.Numbers ?? new float[22];
            values[0] = (float)Text.Font; values[1] = resource.fontSize; values[2] = resource.dynamic ? 1f : 0f;
            values[3] = style.fontSize; values[4] = (float)style.fontStyle; values[5] = style.richText ? 1f : 0f;
            values[6] = style.fixedWidth; values[7] = style.fixedHeight;
            values[8] = style.stretchWidth ? 1f : 0f; values[9] = style.stretchHeight ? 1f : 0f;
            values[10] = (float)style.imagePosition; values[11] = (float)style.clipping;
            values[12] = style.contentOffset.x; values[13] = style.contentOffset.y;
            values[14] = style.padding.left; values[15] = style.padding.right;
            values[16] = style.padding.top; values[17] = style.padding.bottom;
            values[18] = style.border.left; values[19] = style.border.right;
            values[20] = style.border.top; values[21] = style.border.bottom;
            return capture?.Snapshot() ?? new UiMeasureInputs(identity.ToArray(), values);
        }
        finally { Text.Font = previous; }
#endif
    }

    public float MeasureText(string text, UiFont font, float width)
    {
        GameFont oldFont = Text.Font;
        TextAnchor oldAnchor = Text.Anchor;
        bool oldWrap = Text.WordWrap;
        Text.Font = UiKitFonts.ToGameFont(font);
        Text.Anchor = TextAnchor.UpperLeft;
        Text.WordWrap = true;
        try
        {
            return Text.CalcHeight(text ?? "", Mathf.Max(1f, width));
        }
        finally
        {
            Text.Font = oldFont;
            Text.Anchor = oldAnchor;
            Text.WordWrap = oldWrap;
        }
    }

    public float MeasureWidth(string text, UiFont font)
    {
        GameFont oldFont = Text.Font;
        TextAnchor oldAnchor = Text.Anchor;
        bool oldWrap = Text.WordWrap;
        Text.Font = UiKitFonts.ToGameFont(font);
        Text.Anchor = TextAnchor.UpperLeft;
        // Wrapping would cap the reported width at the wrap point and hide exactly the overflow the
        // caller is looking for; the unwrapped extent is the number that must be compared to a rect.
        Text.WordWrap = false;
        try
        {
            return Text.CalcSize(text ?? "").x;
        }
        finally
        {
            Text.Font = oldFont;
            Text.Anchor = oldAnchor;
            Text.WordWrap = oldWrap;
        }
    }
}
