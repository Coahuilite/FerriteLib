using System;

namespace FerriteLib.UiKit.Kernel;
/// <summary>
/// Public-unstable (FL09-CLOSED-DROPDOWN): the cheap closed-state summary of a choice source - presence,
/// and the current selection's caption/index - produced WITHOUT materializing and translating the whole
/// option list. Sources that cannot answer cheaply fall back to the full read path verbatim.
/// </summary>
public readonly struct UiChoiceSummary
{
    public UiChoiceSummary(string caption, int index, bool missing)
    {
        Caption = caption ?? "";
        Index = index;
        Missing = missing;
    }

    /// <summary>Display text of the current selection (translated when the source resolves labels lazily).</summary>
    public string Caption { get; }
    /// <summary>Position of the current selection inside the option sequence; -1 when it is not a member.</summary>
    public int Index { get; }
    /// <summary>True when the current model value matches no option: the caller keeps its existing display rule.</summary>
    public bool Missing { get; }
}
