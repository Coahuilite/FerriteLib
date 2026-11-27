using System;
using System.Collections;
using System.Collections.Generic;

namespace FerriteLib.UiKit.Kernel;

// Only library-owned immutable outlets may certify that their labels need no translation.
internal interface IUiImmutableChoiceList
{
    bool LabelsResolved { get; }
}

/// <summary>
/// An explicitly immutable outer choice sequence. Values of T retain their original identity;
/// authors of detached representations must supply immutable value payloads themselves.
/// </summary>
public sealed class UiImmutableChoices<T> : IReadOnlyList<UiChoice<T>>, IUiImmutableChoiceList
{
    private readonly UiChoice<T>[] items;
    private readonly bool hasTextKeys, needsNormalization;

    private UiImmutableChoices(UiChoice<T>[] items)
    {
        this.items = items;
        foreach (UiChoice<T> choice in items)
        {
            hasTextKeys |= !string.IsNullOrEmpty(choice.TextKey);
            needsNormalization |= choice.Text == null || choice.HelpRef == null || choice.TextKey == null;
        }
    }

    public static UiImmutableChoices<T> Empty { get; } = new(Array.Empty<UiChoice<T>>());

    /// <summary>Freeze a list once. An already immutable sequence is returned unchanged.</summary>
    public static UiImmutableChoices<T> From(IReadOnlyList<UiChoice<T>> choices)
    {
        if (choices == null) throw new ArgumentNullException(nameof(choices));
        if (choices is UiImmutableChoices<T> immutable) return immutable;
        int count = choices.Count;
        if (count == 0) return Empty;
        var copy = new UiChoice<T>[count];
        for (int i = 0; i < copy.Length; i++) copy[i] = choices[i];
        return new UiImmutableChoices<T>(copy);
    }

    public static UiImmutableChoices<T> Create(params UiChoice<T>[] choices) => From(choices);
    public int Count => items.Length;
    public UiChoice<T> this[int index] => items[index];
    public IEnumerator<UiChoice<T>> GetEnumerator() => ((IEnumerable<UiChoice<T>>)items).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    bool IUiImmutableChoiceList.LabelsResolved => !hasTextKeys && !needsNormalization;

    internal IReadOnlyList<UiChoice<object?>> Erase(int maximum)
    {
        int count = Math.Min(maximum, Count);
        if (count == 0) return UiImmutableChoices<object?>.Empty;
        if (count == Count && !needsNormalization && (object)this is UiImmutableChoices<object?> direct)
            return direct;
        return new ErasedView(this, count);
    }

    // Erasure is a bounded read-only view of the already detached source, not another snapshot.
    // Construct the same normalized choice as the previous binding outlet on each access.
    private sealed class ErasedView : IReadOnlyList<UiChoice<object?>>, IUiImmutableChoiceList
    {
        private readonly UiImmutableChoices<T> source;
        internal ErasedView(UiImmutableChoices<T> source, int count) { this.source = source; Count = count; }
        public int Count { get; }
        public UiChoice<object?> this[int index]
        {
            get
            {
                if ((uint)index >= (uint)Count) throw new ArgumentOutOfRangeException(nameof(index));
                UiChoice<T> c = source.items[index];
                return new UiChoice<object?>(c.Text, c.Value, c.HelpRef, c.TextKey);
            }
        }
        bool IUiImmutableChoiceList.LabelsResolved => !source.hasTextKeys;
        public IEnumerator<UiChoice<object?>> GetEnumerator()
        {
            for (int i = 0; i < Count; i++) yield return this[i];
        }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
