using System;
using FerriteLib.UiKit.Kernel;
using Verse;

namespace FerriteLib.UiKit.Kernel;
/// <summary>
/// Public-unstable (FL09-STATE-SIGNAL). One-line RimWorld save bridge for a <see cref="UiState{T}"/>:
/// call it from a ModSettings/section ExposeData and the state participates in the save with no
/// hand-written NotifyChanged. It stays entirely in the game adapter layer; the neutral core never
/// sees a Scribe dependency.
///
/// Contract (ruling 6): Saving is read-only - it writes the current value and never mutates the state.
/// During LoadingVars the loaded scalar is published through the state's OWN runtime, so dependents are
/// dirtied exactly as if the author had written the value; a value equal to the current one stays quiet.
/// Only the explicitly declared scalar types are offered (int, float, bool, string, and an enum via the
/// generic struct overload that scribes it by its int backing); no reflection, no deep compare.
/// </summary>
public static class VerseUiScribe
{
    public static void Look(UiState<int> state, string label, int defaultValue = 0)
    {
        if (state == null) throw new ArgumentNullException(nameof(state));
        if (Scribe.mode == LoadSaveMode.Saving) { int write = state.Value; Scribe_Values.Look(ref write, label, defaultValue); return; }
        if (Scribe.mode != LoadSaveMode.LoadingVars) return;
        int value = state.Value;
        Scribe_Values.Look(ref value, label, defaultValue);
        state.Value = value; // Published on the owner's runtime; equal values never dirty.
    }

    public static void Look(UiState<float> state, string label, float defaultValue = 0f)
    {
        if (state == null) throw new ArgumentNullException(nameof(state));
        if (Scribe.mode == LoadSaveMode.Saving) { float write = state.Value; Scribe_Values.Look(ref write, label, defaultValue); return; }
        if (Scribe.mode != LoadSaveMode.LoadingVars) return;
        float value = state.Value;
        Scribe_Values.Look(ref value, label, defaultValue);
        state.Value = value;
    }

    public static void Look(UiState<bool> state, string label, bool defaultValue = false)
    {
        if (state == null) throw new ArgumentNullException(nameof(state));
        if (Scribe.mode == LoadSaveMode.Saving) { bool write = state.Value; Scribe_Values.Look(ref write, label, defaultValue); return; }
        if (Scribe.mode != LoadSaveMode.LoadingVars) return;
        bool value = state.Value;
        Scribe_Values.Look(ref value, label, defaultValue);
        state.Value = value;
    }

    public static void Look(UiState<string> state, string label, string defaultValue = "")
    {
        if (state == null) throw new ArgumentNullException(nameof(state));
        if (Scribe.mode == LoadSaveMode.Saving) { string write = state.Value; Scribe_Values.Look(ref write, label, defaultValue); return; }
        if (Scribe.mode != LoadSaveMode.LoadingVars) return;
        string value = state.Value ?? defaultValue;
        Scribe_Values.Look(ref value, label, defaultValue);
        state.Value = value;
    }

    /// <summary>Enumerated state is scribed by its int backing so no consumer must add a formatter.</summary>
    public static void Look<T>(UiState<T> state, string label, T defaultValue = default) where T : struct, Enum
    {
        if (state == null) throw new ArgumentNullException(nameof(state));
        if (Scribe.mode == LoadSaveMode.Saving) { int write = Convert.ToInt32(state.Value, System.Globalization.CultureInfo.InvariantCulture); Scribe_Values.Look(ref write, label, Convert.ToInt32(defaultValue, System.Globalization.CultureInfo.InvariantCulture)); return; }
        if (Scribe.mode != LoadSaveMode.LoadingVars) return;
        int value = Convert.ToInt32(state.Value, System.Globalization.CultureInfo.InvariantCulture);
        Scribe_Values.Look(ref value, label, Convert.ToInt32(defaultValue, System.Globalization.CultureInfo.InvariantCulture));
        state.Value = (T)Enum.ToObject(typeof(T), value);
    }
}
