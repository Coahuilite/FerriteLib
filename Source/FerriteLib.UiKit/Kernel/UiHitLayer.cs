
using System;
using System.Collections.Generic;

namespace FerriteLib.UiKit.Kernel;

// Mounted-node owner of an already projected, callback-free pointer segment. A display is
// detached by the existing region contract; ordinary dynamic producers never use this proof.
internal sealed class UiPointerProjection
{
    internal readonly object Source;
    internal readonly UiLayoutRect Rect;
    internal readonly UiLayoutRect? Clip;
    internal readonly bool Eligible;
    internal readonly UiPointerLayer[] Layers;
    internal UiPointerProjection(object source, UiLayoutRect rect, UiLayoutRect? clip, bool eligible, UiPointerLayer[] layers)
    { Source = source; Rect = rect; Clip = clip; Eligible = eligible; Layers = layers; }
    internal bool Matches(object source, UiLayoutRect rect, UiLayoutRect? clip, bool eligible)
        => ReferenceEquals(Source, source) && Rect.Equals(rect) && Nullable.Equals(Clip, clip) && Eligible == eligible;
}

/// <summary>
/// One layer of the owned hit stack (0.4.0): the element whose paint covers <see cref="Rect"/> in Host
/// window space, plus whether that layer is a popup. The stack is stored bottom-to-top in paint order, and
/// input dispatch walks it topmost-first (<see cref="UiSession.IsPointerOverHigherLayer"/>) - that single
/// rule decides whether an element may take a click, in place of the per-element yield branch the funnel
/// used to carry. Precise content input regions are prepared separately from the same current layout through
/// IUiPointerLayout and the neutral UiPointerLayers decision; this record remains the paint/popup audit.
/// </summary>
public readonly struct UiHitLayer
{
    public UiHitLayer(UiNode element, UiLayoutRect rect, bool isPopup)
        : this(element, rect, isPopup, null)
    {
    }

    /// <summary>
    /// A popup-aware layer. <paramref name="popupOwnerId"/> is the id of the dropdown that owns a popup
    /// layer, so dispatch can tell "my own popup" from "somebody else's popup". Node identity cannot decide
    /// that: every control a composite widget draws shares one <see cref="UiNode"/>.
    /// </summary>
    public UiHitLayer(UiNode element, UiLayoutRect rect, bool isPopup, string? popupOwnerId)
    {
        Element = element;
        Rect = rect;
        IsPopup = isPopup;
        PopupOwnerId = popupOwnerId;
    }

    /// <summary>The element this layer belongs to; dispatch compares node identity, never a path.</summary>
    public UiNode Element { get; }

    /// <summary>
    /// The owning dropdown's element id for a popup layer, null for a content layer. A popup never makes its
    /// own owner yield; it makes every other control yield - including that owner element's own siblings.
    /// </summary>
    public string? PopupOwnerId { get; }

    /// <summary>The layer's rect in Host window space.</summary>
    public UiLayoutRect Rect { get; }

    /// <summary>True for a popup layer, which always sits above content.</summary>
    public bool IsPopup { get; }
}
