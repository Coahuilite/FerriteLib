using System;
using FerriteLib.UiKit.Kernel.Widgets;

namespace FerriteLib.UiKit.Kernel;
/// <summary>
/// FL09-WAVE2A ruling 7②: the closed set of built-in widgets measured (PREP map §4.3) to paint 100%
/// inside their layout box - every sub-rect is inset (captions, tracks, knobs, plots with padding ≥ the
/// largest overhang). Only these kinds take part in automatic viewport paint culling; anything else -
/// custom widgets, unknown producers, open popups drawn outside the scroll (their own pass) - keeps the
/// safe paint boundary and is never culled. Exact CLR-type match; never inferred from kind text.
/// </summary>
internal static class UiPaintProven
{
    internal static bool WithinFrame(IUiWidget? widget) =>
        widget is ButtonWidget
        || widget is CheckboxWidget
        || widget is WrappedTextWidget
        || widget is RuleWidget
        || widget is ChromeBannerWidget
        || widget is EmptyStateWidget
        || widget is ImageWidget
        || widget is InputModeRowWidget
        || widget is SectionHeaderWidget
        || widget is ProgressWidget
        || widget is TreeWidget
        || widget is SliderWidget
        || widget is StepperSliderWidget
        || widget is NumberFieldWidget
        || widget is TextFieldWidget
        || widget is DropdownWidget;
}
