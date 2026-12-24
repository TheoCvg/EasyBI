using System.Collections.ObjectModel;
using System.Text.Json;
using System.Windows.Input;
using EasyBI.Wpf.Designer;
using EasyBI.Wpf.Resources;

namespace EasyBI.Wpf.Editor;

/// <summary>
/// The choice of the theme of a report: one of the catalog (<see cref="EasyBIContext.ReportThemes"/>), the application's look, or one the end user
/// customizes or opens from a file. <see cref="ReportThemeWindow"/> shows it.
/// </summary>
/// <remarks>Only what every visual has in common is changed here; the look of each type of visual comes from a file or from code, and is kept.</remarks>
public sealed class ReportThemeEditor : ObservableObject
{
    private const int MaxColors = 20;

    private readonly ReportThemeCatalog _catalog;
    private readonly ReportThemeOption _none;
    private ReportThemeOption _selected;
    private ReportTheme? _theme;
    private bool _isEditingDark;
    private string? _error;

    /// <param name="catalog">The themes offered.</param>
    /// <param name="theme">The theme the report has; null for the application's look.</param>
    /// <param name="isDark">Whether the application is dark: the colors it shows are those to change first.</param>
    public ReportThemeEditor(ReportThemeCatalog catalog, ReportTheme? theme, bool isDark = false)
    {
        _catalog = catalog;
        _theme = theme;
        IsApplicationDark = isDark;
        _isEditingDark = isDark && theme?.Dark is not null;
        Options.Add(_none = new(null, () => Strings.ThemeNone));
        foreach (var offered in catalog.Themes) Options.Add(new(offered, () => offered.Name?.ToString() ?? offered.Id));
        _selected = OptionOf(theme);
        AddColorCommand = new RelayCommand(() => SetPalette([.. ShownPalette, BiTheme.Default.ColorAt(ShownPalette.Count)]), () => ShownPalette.Count < MaxColors);
        UpdateCommand = new RelayCommand(() => Theme = _catalog.UpdateOf(_theme), () => HasUpdate);
        Colors =
        [
            Color("PageBackground", () => Strings.ThemePageBackground, c => c.PageBackground, (c, v) => c with { PageBackground = v }),
            Color("VisualBackground", () => Strings.ThemeVisualBackground, c => c.VisualBackground, (c, v) => c with { VisualBackground = v }),
            Color("Text", () => Strings.ThemeText, c => c.Text, (c, v) => c with { Text = v }),
            Color("MutedText", () => Strings.ThemeMutedText, c => c.MutedText, (c, v) => c with { MutedText = v }),
            Color("GridLine", () => Strings.ThemeGridLine, c => c.GridLine, (c, v) => c with { GridLine = v }),
            Color("Success", () => Strings.ColorSuccess, c => c.Success, (c, v) => c with { Success = v }),
            Color("Warning", () => Strings.ColorWarning, c => c.Warning, (c, v) => c with { Warning = v }),
            Color("Error", () => Strings.ColorError, c => c.Error, (c, v) => c with { Error = v }),
        ];
        ListPalette();
    }

    /// <summary>Raised when the <see cref="Theme"/> changes: the report shows it at once.</summary>
    public event EventHandler? Changed;

    /// <summary>Whether the application is dark.</summary>
    public bool IsApplicationDark { get; }

    /// <summary>The application's look, the themes of the catalog, then the theme of the report when it is none of them.</summary>
    public ObservableCollection<ReportThemeOption> Options { get; } = [];

    /// <summary>The theme picked, among the <see cref="Options"/>.</summary>
    public ReportThemeOption Selected
    {
        get => _selected;
        set
        {
            // A list being changed selects nothing for a while
            if (value is null || value == _selected) return;
            Theme = value.Theme;
        }
    }

    /// <summary>The theme the report takes; null for the application's look.</summary>
    public ReportTheme? Theme
    {
        get => _theme;
        // Another theme: the colors to change first are those the application shows
        set => Take(value, IsApplicationDark);
    }

    private void Take(ReportTheme? theme, bool isEditingDark)
    {
        if (ReportTheme.AreSame(_theme, theme)) return;
        _theme = theme;
        _isEditingDark = isEditingDark && theme?.Dark is not null;
        _selected = OptionOf(theme);
        Error = null;
        ListPalette();
        foreach (var color in Colors) color.Sync();
        OnPropertyChanged(string.Empty);
        CommandManager.InvalidateRequerySuggested();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Whether the catalog has a newer version of the theme the report was saved with.</summary>
    public bool HasUpdate => _catalog.UpdateOf(_theme) is not null;

    /// <summary>Gives the report the version of the catalog.</summary>
    public ICommand UpdateCommand { get; }

    /// <summary>What is wrong with the file opened last; null for nothing.</summary>
    public string? Error
    {
        get => _error;
        private set => SetProperty(ref _error, value);
    }

    // --- Customizing ---

    /// <summary>The name of the theme. Changing it, like any setting below, makes the theme the report's own.</summary>
    public string Name
    {
        get => _theme?.Name?.ToString() ?? "";
        set
        {
            if (value != Name) Customize(t => t with { Name = string.IsNullOrWhiteSpace(value) ? null : new LocalizedText(value) }, isRenamed: true);
        }
    }

    /// <summary>Whether the theme has other colors over a dark application.</summary>
    public bool HasDarkColors
    {
        get => _theme?.Dark is not null;
        set
        {
            if (value == HasDarkColors) return;
            // Those shown until then are the ones to start from
            if (value && IsApplicationDark) _isEditingDark = true;
            Customize(t => t with { Dark = value ? t.Colors ?? new() : null });
        }
    }

    /// <summary>Whether the colors listed are those over a dark application.</summary>
    public bool IsEditingDark
    {
        get => _isEditingDark;
        set
        {
            if (!SetProperty(ref _isEditingDark, value && HasDarkColors)) return;
            ListPalette();
            foreach (var color in Colors) color.Sync();
        }
    }

    /// <summary>The colors of the series, in order.</summary>
    public ObservableCollection<ReportThemeColor> Palette { get; } = [];

    public ICommand AddColorCommand { get; }

    /// <summary>The other colors, by what they are for.</summary>
    public IReadOnlyList<ReportThemeColor> Colors { get; }

    /// <summary>The fonts offered; another name can be typed.</summary>
    public static IReadOnlyList<string> FontFamilies { get; } =
        [.. System.Windows.Media.Fonts.SystemFontFamilies.Select(f => f.Source).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase)];

    /// <summary>The font of the visuals, empty for the application's.</summary>
    public string FontFamily
    {
        get => _theme?.Font?.Family ?? "";
        set
        {
            if (value is not null && value != FontFamily) SetFont((_theme?.Font ?? new()) with { Family = string.IsNullOrWhiteSpace(value) ? null : value });
        }
    }

    /// <summary>The size of the texts, the look of the titles and of the frames: what they give to every visual.</summary>
    public IReadOnlyList<DesignerProperty> Settings => _settings ??= CreateSettings();

    private IReadOnlyList<DesignerProperty>? _settings;

    private IReadOnlyList<DesignerProperty> CreateSettings()
    {
        TitleFormat Title() => _theme?.Visuals?.Title ?? new();
        FrameFormat Frame() => _theme?.Visuals?.Frame ?? new();
        void SetTitle(TitleFormat title) => SetVisuals(v => v with { Title = title });
        void SetFrame(FrameFormat frame) => SetVisuals(v => v with { Frame = frame });
        static double? Within(double? number, double minimum, double maximum) => number is { } value ? Compat.Clamp(value, minimum, maximum) : null;
        IReadOnlyList<DesignerProperty> settings =
        [
            DesignerProperty.Number("FontSize", () => Strings.ThemeFontSize, () => _theme?.Font?.Size, v => SetFont((_theme?.Font ?? new()) with { Size = Within(v, 6, 48) }), description: () => Strings.ThemeFontSizeHint),
            DesignerProperty.Number("TitleSize", () => Strings.PropertyTitleSize, () => Title().FontSize, v => SetTitle(Title() with { FontSize = Within(v, 1, 200) })),
            DesignerProperty.Choice("TitleAlignment", () => Strings.ThemeTitleAlignment, DesignerContext.AlignmentOptions, () => Title().Alignment ?? TextAlign.Left,
                v => SetTitle(Title() with { Alignment = v == TextAlign.Left ? null : v })),
            DesignerProperty.Color("TitleColor", () => Strings.PropertyTitleColor, () => Title().Color, v => SetTitle(Title() with { Color = v }), () => Strings.ColorAutomatic),
            DesignerProperty.Color("BorderColor", () => Strings.PropertyBorderColor, () => Frame().BorderColor, v => SetFrame(Frame() with { BorderColor = v }), () => Strings.ColorAutomatic),
            DesignerProperty.Number("BorderWidth", () => Strings.PropertyBorderWidth, () => Frame().BorderWidth, v => SetFrame(Frame() with { BorderWidth = Within(v, 0, 50) })),
            DesignerProperty.Number("CornerRadius", () => Strings.PropertyCornerRadius, () => Frame().CornerRadius, v => SetFrame(Frame() with { CornerRadius = Within(v, 0, 200) })),
        ];
        Changed += (_, _) =>
        {
            foreach (var setting in settings) setting.Refresh();
        };
        return settings;
    }

    // --- Files ---

    /// <summary>Takes the theme of a file; <see cref="Error"/> says why it cannot.</summary>
    /// <returns>False when the text is no theme.</returns>
    public bool Import(string json)
    {
        try
        {
            Theme = ReportSerializer.DeserializeTheme(json);
            Error = null;
            return true;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or ArgumentException)
        {
            Error = Strings.ThemeUnreadable;
            return false;
        }
    }

    /// <summary>The theme as a file (<see cref="ReportSerializer.SerializeTheme"/>); null for the application's look.</summary>
    public string? Export() => _theme is { } theme ? ReportSerializer.SerializeTheme(theme) : null;

    /// <summary>Whether there is a theme to write in a file.</summary>
    public bool CanExport => _theme is not null;

    // --- What changes the theme ---

    private void SetFont(ReportThemeFont font) => Customize(t => t with { Font = font == new ReportThemeFont() ? null : font });

    private void SetVisuals(Func<VisualFormat, VisualFormat> change) => Customize(t => t with { Visuals = change(t.Visuals ?? new()).Simplified() });

    private ReportThemeColors Current => (_isEditingDark ? _theme?.Dark : _theme?.Colors) ?? new();

    private void SetColors(ReportThemeColors colors) => Customize(t =>
    {
        ReportThemeColors? set = colors == new ReportThemeColors() ? null : colors;
        // Without colors, the dark ones are still the theme's: the application's look
        return _isEditingDark ? t with { Dark = set ?? new() } : t with { Colors = set };
    });

    private ReportThemeColor Color(string key, Func<string> label, Func<ReportThemeColors, string?> get, Func<ReportThemeColors, string?, ReportThemeColors> with) =>
        new(key, label, () => get(Current), v => SetColors(with(Current, v)));

    // The palette the colors listed are drawn with, that of the light colors where the dark ones have none
    private IReadOnlyList<string> ShownPalette => Current.Palette ?? _theme?.Colors?.Palette ?? BiTheme.Default.Palette;

    private void SetPalette(IReadOnlyList<string> palette) => SetColors(Current with { Palette = palette });

    private void ListPalette()
    {
        var count = ShownPalette.Count;
        while (Palette.Count > count) Palette.RemoveAt(Palette.Count - 1);
        while (Palette.Count < count)
        {
            var index = Palette.Count;
            Palette.Add(new(index.ToString(System.Globalization.CultureInfo.InvariantCulture), () => Strings.Format(Strings.ColorSeries, index + 1),
                () => ShownPalette.ElementAtOrDefault(index),
                v =>
                {
                    var colors = ShownPalette.ToList();
                    if (v is not null) colors[index] = v;
                    else if (colors.Count > 1) colors.RemoveAt(index);
                    SetPalette(colors);
                }, isRemovable: true));
        }
        foreach (var color in Palette) color.Sync();
    }

    // A theme changed here is no longer the one of the catalog, which an update would bring back
    private void Customize(Func<ReportTheme, ReportTheme> change, bool isRenamed = false)
    {
        var theme = _theme ?? new();
        if (!isRenamed && (theme.Id.Length > 0 || _theme is null))
            theme = theme with { Name = theme.Name is { } name ? Strings.Format(Strings.ThemeCustomizedName, name) : Strings.ThemeCustomized };
        Take(change(theme with { Id = "" }), _isEditingDark);
    }

    // The entry of a theme: the catalog's when it is that one, else its own, after the others
    private ReportThemeOption OptionOf(ReportTheme? theme)
    {
        if (theme is null) return _none;
        if (Options.FirstOrDefault(o => !o.IsOwn && ReportTheme.AreSame(o.Theme, theme)) is { } offered) return offered;
        var own = new ReportThemeOption(theme, () => theme.Name?.ToString() is { Length: > 0 } name ? name : Strings.ThemeCustomized) { IsOwn = true };
        // Kept when another one is picked, to come back to it
        if (Options[Options.Count - 1].IsOwn) Options[Options.Count - 1] = own;
        else Options.Add(own);
        return own;
    }
}

/// <summary>A theme to pick.</summary>
public sealed class ReportThemeOption : Option<ReportTheme?>
{
    internal ReportThemeOption(ReportTheme? theme, Func<string> label) : base(theme, label)
    {
    }

    /// <summary>Null for the application's look.</summary>
    public ReportTheme? Theme => Value;

    /// <summary>Whether it is the report's own rather than one of the catalog.</summary>
    public bool IsOwn { get; internal init; }
}

/// <summary>A color of a theme being customized.</summary>
public sealed class ReportThemeColor : ObservableObject
{
    private readonly Func<string> _label;
    private readonly Func<string?> _get;
    private readonly Action<string?> _set;
    private readonly bool _isRemovable;
    private string _text;

    // A color of the palette is removed by its button only: its box is empty while another color is typed
    internal ReportThemeColor(string key, Func<string> label, Func<string?> get, Action<string?> set, bool isRemovable = false)
    {
        _isRemovable = isRemovable;
        (Key, _label, _get, _set) = (key, label, get, set);
        _text = get() ?? "";
        ClearCommand = new RelayCommand(() => _set(null), () => Color is not null);
        PickCommand = new RelayCommand(() =>
        {
            if (ColorDialog.Pick(Color is { } color && ColorChoice.IsHex(color) ? color : null) is { } picked) _set(picked);
        }, () => true);
    }

    /// <summary>What it is for: <c>Text</c>, <c>PageBackground</c>... or its place in the palette.</summary>
    public string Key { get; }

    public string Label => _label();

    /// <summary>The color; null for the application's.</summary>
    public string? Color => _get();

    /// <summary>The color as typed (<c>#RRGGBB</c>), empty for the application's. The theme takes it once it can be read.</summary>
    public string Text
    {
        get => _text;
        set
        {
            if (!SetProperty(ref _text, value ?? "")) return;
            if (_text.Length == 0)
            {
                if (!_isRemovable) _set(null);
            }
            else if (ColorChoice.IsHex(_text) && _text != Color) _set(_text);
        }
    }

    /// <summary>Leaves the color to the application; removes it from the palette.</summary>
    public ICommand ClearCommand { get; }

    /// <summary>Opens the system's color picker.</summary>
    public ICommand PickCommand { get; }

    internal void Sync()
    {
        // What is being typed stays while it says the same
        if (!string.Equals(_text, Color ?? "", StringComparison.OrdinalIgnoreCase)) _text = Color ?? "";
        OnPropertyChanged(string.Empty);
    }
}
