using System;
using System.Collections.Generic;

namespace FerriteLib.UiKit.Kernel;
internal static class UiChoiceSource
{
    internal static IReadOnlyList<UiChoice<object?>> Prefix(IUiBindingAccess reader, UiElementSpec spec, IUiTranslation translation, int maximum, out int count)
    {
        if (spec.Choices.Count == 0)
        {
            IReadOnlyList<UiChoice<object?>> source = reader.Choices(ChoiceKey(spec)).Prefix(maximum, out count);
            return ResolveLabels(source, translation);
        }
        var result = new List<UiChoice<object?>>();
        count = spec.Choices.Count;
        for (int i = 0; i < Math.Min(count, maximum); i++)
        { var choice = spec.Choices[i]; result.Add(new UiChoice<object?>(Label(choice, translation), choice.Value, choice.HelpRef)); }
        return result.AsReadOnly();
    }
    internal static string Label<T>(UiChoice<T> choice,IUiTranslation translation)=>choice.TextKey.Length==0?choice.Text:translation.Translate(choice.TextKey);
    internal static string ValueKey(UiElementSpec spec) => spec.TryGetAttribute("Bind", out string key) && key.Length > 0 ? key : spec.Id;
    internal static string ChoiceKey(UiElementSpec spec) => spec.TryGetAttribute("OptionsBind", out string key) && key.Length > 0 ? key : ValueKey(spec);
    internal static void Validate(IUiBindingAccess reader, UiElementSpec spec, string path)
    {
        UiBindings.VerifyReaderKey(reader,ValueKey(spec),UiBindingRole.Value);
        if(spec.Choices.Count==0)UiBindings.VerifyReaderKey(reader,ChoiceKey(spec),UiBindingRole.Choices);
        UiValueEndpoint value = reader.Value(ValueKey(spec));
        Type type = spec.Choices.Count > 0 ? typeof(string) : reader.Choices(ChoiceKey(spec)).ValueType;
        if (type != value.ValueType)
            throw new InvalidOperationException("Choice/value type mismatch at '" + path + "': " + type.Name + " / " + value.ValueType.Name + ".");
        if (spec.Choices.Count > 0 && spec.TryGetAttribute("OptionsBind", out string key) && key.Length > 0)
            throw new InvalidOperationException("Two choice sources at '" + path + "'.");
    }

    internal static IReadOnlyList<UiChoice<object?>> Read(IUiBindingAccess reader, UiElementSpec spec,IUiTranslation translation)
    {
        if(spec.Choices.Count==0)
        {
            UiBindings.VerifyReaderKey(reader,ChoiceKey(spec),UiBindingRole.Choices);
            return ResolveLabels(reader.Choices(ChoiceKey(spec)).Read(), translation);
        }
        var result = new List<UiChoice<object?>>();
        foreach (var choice in spec.Choices)
            result.Add(new UiChoice<object?>(Label(choice,translation), choice.Value, choice.HelpRef));
        return result.AsReadOnly();
    }

    private static IReadOnlyList<UiChoice<object?>> ResolveLabels(IReadOnlyList<UiChoice<object?>> source, IUiTranslation translation)
    {
        // Keep translation calls at the original read boundary. Only a sealed, already resolved
        // choice sequence can bypass the second projection.
        if (source is IUiImmutableChoiceList immutable && immutable.LabelsResolved) return source;
        var result = new List<UiChoice<object?>>();
        foreach (var choice in source)
            result.Add(new UiChoice<object?>(Label(choice, translation), choice.Value, choice.HelpRef));
        return result.AsReadOnly();
    }
}
