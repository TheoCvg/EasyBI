using EasyBI.Wpf.Designer;

namespace EasyBI.Sample.Views;

/// <summary>A rule of the application, declared in XAML on an editor.</summary>
public sealed class MaxMeasuresBehavior : DesignerRuleBehavior
{
    public int Max { get; set; } = 3;

    protected override string? Check(VisualChange change) =>
        change.After.Values.Count > Max ? Message ?? string.Format(EasyBILocalization.FormatCulture, App.Texts["RuleMaxMeasures"], Max) : null;
}
