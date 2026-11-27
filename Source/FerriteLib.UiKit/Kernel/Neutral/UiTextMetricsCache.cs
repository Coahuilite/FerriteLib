using System;
using System.Collections.Generic;
namespace FerriteLib.UiKit.Kernel;

// A null environment never earns reuse of a measurement. Explicit pure regions may record
// its actual question and answer and ask the real ruler again before reusing derived geometry.
internal readonly struct UiMetricReceipt
{
    internal readonly UiTextFont Font;
    internal readonly UiTextPurpose Purpose;
    internal readonly string Text;
    internal readonly float? WrapWidth;
    internal readonly float Result;
    internal UiMetricReceipt(UiTextFont font, UiTextPurpose purpose, string text, float? wrapWidth, float result)
    { Font = font; Purpose = purpose; Text = text; WrapWidth = wrapWidth; Result = result; }
    // Seal a validation-only view of one original receipt. Preserve the full captured sequence
    // for parent proof merges and their original capacity/refusal semantics. First occurrence
    // order is retained. Conflicting or non-finite observations must keep the original path.
    internal static List<UiMetricReceipt>? CompactValidation(List<UiMetricReceipt> captured)
    {
        if (captured.Count < 2) return null;
        var seen = new Dictionary<(UiTextFont Font, UiTextPurpose Purpose, string Text, float? Width), float>();
        List<UiMetricReceipt>? compact = null;
        for (int i = 0; i < captured.Count; i++)
        {
            UiMetricReceipt receipt = captured[i];
            if (float.IsNaN(receipt.Result) || float.IsInfinity(receipt.Result)
                || (receipt.WrapWidth.HasValue && (float.IsNaN(receipt.WrapWidth.Value) || float.IsInfinity(receipt.WrapWidth.Value))))
                return null;
            var key = (receipt.Font, receipt.Purpose, receipt.Text, receipt.WrapWidth);
            if (seen.TryGetValue(key, out float prior))
            {
                if (prior != receipt.Result) return null;
                if (compact == null) compact = captured.GetRange(0, i);
                continue;
            }
            seen.Add(key, receipt.Result);
            compact?.Add(receipt);
        }
        return compact;
    }

    internal bool Matches(ITextMetrics ruler)
    {
        if (float.IsNaN(Result) || float.IsInfinity(Result)) return false;
        float current = WrapWidth.HasValue
            ? Font.Size.HasValue ? ((IUiTextFontMetrics)ruler).MeasureText(Text, Font, WrapWidth.Value, Purpose) : ruler.MeasureText(Text, Font.Alias, WrapWidth.Value)
            : Font.Size.HasValue ? ((IUiTextFontMetrics)ruler).MeasureWidth(Text, Font, Purpose) : ruler.MeasureWidth(Text, Font.Alias);
        return current == Result;
    }
}

// Host-owned cache; effective font and purpose are keys.
internal sealed class UiTextMetricsCache : ITextMetrics, IUiTextMetricsEnvironment, IUiTextFontMetrics
{
    private readonly struct Question : IEquatable<Question>
    {
        internal readonly string Text;
        internal readonly float? Width;
        internal Question(string text, float? width) { Text = text; Width = width; }
        public bool Equals(Question other) => string.Equals(Text, other.Text, StringComparison.Ordinal) && Nullable.Equals(Width, other.Width);
        public override bool Equals(object? obj) => obj is Question question && Equals(question);
        public override int GetHashCode() => (StringComparer.Ordinal.GetHashCode(Text) * 397) ^ Width.GetHashCode();
    }

    // Two generations, bounded together. New questions enter probation; a second read protects
    // the question from a stream of one-off measurements. Only one cold entry is evicted per insert.
    // Protected hits do not mutate recency, so an already hot shared bucket needs no candidate copy.
    private sealed class FontCache
    {
        private const int Capacity = 512, ProtectedCapacity = Capacity / 2;
        internal UiMeasureInputs? Environment;
        private readonly Dictionary<Question, (float Value, LinkedListNode<Question> Position)> values = new();
        private readonly LinkedList<Question> probation = new(), hot = new();

        internal bool TryGet(Question question, out float value, out bool promote)
        {
            if (values.TryGetValue(question, out var entry))
            {
                value = entry.Value;
                promote = ReferenceEquals(entry.Position.List, probation);
                return true;
            }
            value = default; promote = false; return false;
        }

        internal void Promote(Question question)
        {
            LinkedListNode<Question> position = values[question].Position;
            if (!ReferenceEquals(position.List, probation)) return;
            probation.Remove(position);
            if (hot.Count == ProtectedCapacity)
            {
                LinkedListNode<Question> oldest = hot.First!;
                hot.RemoveFirst();
                probation.AddLast(oldest);
            }
            hot.AddLast(position);
        }

        internal void Add(Question question, float value)
        {
            if (values.TryGetValue(question, out var prior))
            {
                values[question] = (value, prior.Position);
                return;
            }
            if (values.Count == Capacity)
            {
                Question oldest = probation.First!.Value;
                probation.RemoveFirst();
                values.Remove(oldest);
            }
            values.Add(question, (value, probation.AddLast(question)));
        }

        internal FontCache Copy()
        {
            var copy = new FontCache { Environment = Environment };
            foreach (Question question in probation)
                copy.values.Add(question, (values[question].Value, copy.probation.AddLast(question)));
            foreach (Question question in hot)
                copy.values.Add(question, (values[question].Value, copy.hot.AddLast(question)));
            return copy;
        }
    }

    internal ITextMetrics Source { get; }
    internal Action<UiTextFont, UiTextPurpose, UiMeasureInputs?>? RegionEnvironmentRead;
    internal Action<UiMetricReceipt>? RegionUnknownMeasurement;
    private readonly Dictionary<(UiTextFont, UiTextPurpose), FontCache> fonts = new();
    private readonly HashSet<(UiTextFont, UiTextPurpose)> owned = new();
    internal UiTextMetricsCache(ITextMetrics source) { Source = source; }
    internal UiTextMetricsCache Copy()
    {
        owned.Clear();
        var copy = new UiTextMetricsCache(Source);
        foreach (var pair in fonts) copy.fonts.Add(pair.Key, pair.Value);
        return copy;
    }
    public bool Supports(UiTextPurpose purpose) => (Source as IUiTextFontMetrics)?.Supports(purpose) == true;
    public UiMeasureInputs? CaptureEnvironment(UiFont font) => CaptureEnvironment(new UiTextFont(font), UiTextPurpose.Label);
    public UiMeasureInputs? CaptureEnvironment(UiTextFont font, UiTextPurpose purpose)
    {
        UiMeasureInputs? value = font.Size.HasValue ? (Source as IUiTextFontMetrics)?.CaptureEnvironment(font, purpose)
            : (Source as IUiTextMetricsEnvironment)?.CaptureEnvironment(font.Alias);
        RegionEnvironmentRead?.Invoke(font, purpose, value);
        return value;
    }
    private FontCache Writable((UiTextFont, UiTextPurpose) key, FontCache cache)
    {
        if (owned.Add(key))
            fonts[key] = cache = cache.Copy();
        return cache;
    }
    private FontCache? Current(UiTextFont font, UiTextPurpose purpose)
    {
        var key = (font, purpose);
        UiMeasureInputs? environment = CaptureEnvironment(font, purpose);
        if (environment == null) { fonts.Remove(key); owned.Remove(key); return null; }
        if (!fonts.TryGetValue(key, out FontCache? cache) || !environment.Equals(cache.Environment))
        { fonts[key] = cache = new FontCache { Environment = environment }; owned.Add(key); }
        return cache;
    }
    public float MeasureWidth(string text, UiFont font) => MeasureWidth(text, new UiTextFont(font), UiTextPurpose.Label);
    public float MeasureText(string text, UiFont font, float width) => MeasureText(text, new UiTextFont(font), width, UiTextPurpose.Label);
    public float MeasureWidth(string text, UiTextFont font, UiTextPurpose purpose)
        => Measure(text, font, null, purpose);
    public float MeasureText(string text, UiTextFont font, float width, UiTextPurpose purpose)
        => Measure(text, font, width, purpose);

    private float Measure(string text, UiTextFont font, float? width, UiTextPurpose purpose)
    {
        FontCache? cache = Current(font, purpose);
        var question = new Question(text, width);
        if (cache != null && cache.TryGet(question, out float prior, out bool promote))
        {
            if (promote) Writable((font, purpose), cache).Promote(question);
            return prior;
        }
        float result = width.HasValue
            ? font.Size.HasValue ? ((IUiTextFontMetrics)Source).MeasureText(text, font, width.Value, purpose) : Source.MeasureText(text, font.Alias, width.Value)
            : font.Size.HasValue ? ((IUiTextFontMetrics)Source).MeasureWidth(text, font, purpose) : Source.MeasureWidth(text, font.Alias);
        if (cache != null) Writable((font, purpose), cache).Add(question, result);
        else RegionUnknownMeasurement?.Invoke(new UiMetricReceipt(font, purpose, text, width, result));
        return result;
    }
}
