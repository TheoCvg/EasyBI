using System.Windows;

namespace EasyBI.Wpf;

/// <summary>
/// Makes EasyBI follow WPF UI: merge it after WPF UI's dictionaries. EasyBI's surfaces, text, accent and charts take
/// WPF UI's colors, and follow its theme when WPF UI's <c>ApplicationThemeManager</c> switches it; standard controls
/// inside EasyBI take WPF UI's styles. EasyBI.Wpf does not depend on WPF UI: the application references it.
/// <code>
/// &lt;ResourceDictionary.MergedDictionaries&gt;
///     &lt;ui:ThemesDictionary Theme="Dark" /&gt;
///     &lt;ui:ControlsDictionary /&gt;
///     &lt;bi:WpfUiTheme /&gt;
/// &lt;/ResourceDictionary.MergedDictionaries&gt;
/// </code>
/// </summary>
public sealed class WpfUiTheme : EasyBIThemeMapping
{
    public WpfUiTheme() : base(Map) => FollowThemeChanges();

    /// <summary>True once WPF UI's theme switches are followed (WPF UI is loaded).</summary>
    internal bool FollowsThemeChanges { get; private set; }

    protected override object? FindResource(object key)
    {
        FollowThemeChanges();
        return base.FindResource(key);
    }

    // WPF UI swaps its theme dictionaries: the mapped brushes are new objects. WPF UI may be loaded after this
    // dictionary is created.
    private void FollowThemeChanges()
    {
        if (FollowsThemeChanges || LibraryEvent.FindType("Wpf.Ui", "Wpf.Ui.Appearance.ApplicationThemeManager") is not { } manager) return;
        FollowsThemeChanges = LibraryEvent.TryAdd(manager, null, "Changed", Refresh);
    }

    /// <summary>WPF UI has no colors for the parts of a formula: EasyBI's light or dark ones apply.</summary>
    public static IReadOnlyCollection<ComponentResourceKey> KeptKeys { get; } = new HashSet<ComponentResourceKey>
    {
        EasyBITheme.FormulaFunctionBrushKey,
        EasyBITheme.FormulaDimensionBrushKey,
        EasyBITheme.FormulaTextBrushKey,
        EasyBITheme.FormulaNumberBrushKey,
    };

    protected override IEnumerable<ComponentResourceKey> Kept => KeptKeys;

    /// <summary>The WPF UI resource each EasyBI key takes its value from.</summary>
    public static IReadOnlyDictionary<ComponentResourceKey, object> Map { get; } = new Dictionary<ComponentResourceKey, object>
    {
        [EasyBITheme.BackgroundBrushKey] = "ApplicationBackgroundBrush",
        [EasyBITheme.SurfaceBrushKey] = "SolidBackgroundFillColorQuarternaryBrush",
        [EasyBITheme.SurfaceAltBrushKey] = "SolidBackgroundFillColorSecondaryBrush",
        [EasyBITheme.BorderBrushKey] = "CardStrokeColorDefaultBrush",
        [EasyBITheme.BorderStrongBrushKey] = "ControlStrokeColorSecondaryBrush",
        [EasyBITheme.ForegroundBrushKey] = "TextFillColorPrimaryBrush",
        [EasyBITheme.MutedForegroundBrushKey] = "TextFillColorSecondaryBrush",
        [EasyBITheme.DisabledForegroundBrushKey] = "TextFillColorDisabledBrush",
        [EasyBITheme.AccentBrushKey] = "AccentFillColorDefaultBrush",
        [EasyBITheme.AccentHoverBrushKey] = "AccentFillColorSecondaryBrush",
        [EasyBITheme.AccentForegroundBrushKey] = "TextOnAccentFillColorPrimaryBrush",
        [EasyBITheme.AccentSoftBrushKey] = "ControlFillColorSecondaryBrush",
        [EasyBITheme.AccentSoftBorderBrushKey] = "ControlStrokeColorDefaultBrush",
        [EasyBITheme.SecondarySoftBrushKey] = "SystemFillColorCautionBackgroundBrush",
        [EasyBITheme.SecondarySoftBorderBrushKey] = "ControlStrokeColorDefaultBrush",
        [EasyBITheme.HoverBrushKey] = "SubtleFillColorSecondaryBrush",
        [EasyBITheme.ErrorBrushKey] = "SystemFillColorCriticalBrush",
        [EasyBITheme.MeasureBrushKey] = "SystemFillColorSuccessBrush",
        [EasyBITheme.SuccessBrushKey] = "SystemFillColorSuccessBrush",
        [EasyBITheme.WarningBrushKey] = "SystemFillColorCautionBrush",
        [EasyBITheme.GridLineBrushKey] = "DividerStrokeColorDefaultBrush",
    };
}
