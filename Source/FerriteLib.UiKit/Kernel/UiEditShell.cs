using System;

namespace FerriteLib.UiKit.Kernel;
/// <summary>
/// Public-unstable (FL09-SINGLE-TEXT-PROXY, PATCH2 item 2). The one shared inactive-field shell painter,
/// exposed so a consumer that paints an input box from its own pure region Paint path draws EXACTLY what
/// the FL funnel paints on the modern track: background/border, the current value or retained draft with
/// the SAME effective Editor-purpose text run, the REAL editor-style insets (padding + content offset,
/// horizontal and vertical; theme-spacing fallback records one style note), committed through the
/// isolated paint outlet on RW 1.7. Sharing this entry is what keeps a consumer's Paint shell and FL's
/// Operate-side shell pixel-identical, so hover/leave never shifts the text by a couple of pixels.
/// Pure display: no bindings read, no input, no native editor, no focus claim.
/// </summary>
public static class UiEditShell
{
    public static void PaintInactive(UiLayoutRect rect, UiWidgetContext ctx, string shown, bool multiline = false)
    {
        if (ctx == null) throw new ArgumentNullException(nameof(ctx));
        ctx.Controls.PaintPassiveShell(ctx, rect, shown ?? "", multiline);
    }
}
