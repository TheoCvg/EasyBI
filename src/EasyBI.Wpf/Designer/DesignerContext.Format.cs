using EasyBI.Wpf.Resources;

namespace EasyBI.Wpf.Designer;

/// <summary>The look of the visual: the cards of the Format tab.</summary>
public sealed partial class DesignerContext
{
    private VisualFormat _format = new();
    private string _formatSearch = "";
    private DataColorsSettings? _colors;

    // The number formats being typed (their cards): shown as codes even when they are a preset
    private readonly HashSet<string> _typedFormats = [];

    /// <summary>
    /// The look of the visual (<see cref="VisualDefinition.Format"/>), never null. What the current type does not use is kept for when
    /// the user comes back to another one.
    /// </summary>
    public VisualFormat Format
    {
        get => _format;
        set
        {
            if (SetProperty(ref _format, value ?? new())) Rebuild();
        }
    }

    private ReportTheme? _reportTheme;

    /// <summary>
    /// The theme of the report the visual is in: the Format tab shows what it gives to the visual, and giving a card its default settings back
    /// goes back to it. Changing it does not change the visual.
    /// </summary>
    public ReportTheme? ReportTheme
    {
        get => _reportTheme;
        set
        {
            if (EasyBI.ReportTheme.AreSame(_reportTheme, value)) return;
            _reportTheme = value;
            OnPropertyChanged();
            SyncProperties();
        }
    }

    // What the visual looks like where it chooses nothing
    private VisualFormat ThemeFormat => _reportTheme?.DefaultsOf(SelectedType) ?? new();

    // For a setting shown empty, or as "automatic": what the theme gives instead
    private static string FromTheme(double? value, Func<string>? hint = null) =>
        value is { } number ? Strings.Format(Strings.FormatFromThemeHint, number) : hint?.Invoke() ?? "";

    private static string NoColor(string? themeColor) => themeColor is null ? Strings.ColorAutomatic : Strings.ColorFromTheme;

    // The setting to keep: none when it says what the theme does
    private static T? Chosen<T>(T value, T byDefault) where T : struct => EqualityComparer<T>.Default.Equals(value, byDefault) ? null : value;

    /// <summary>What the end user searches for in the settings of the visual: only the matching ones show, their cards unfolded.</summary>
    public string FormatSearch
    {
        get => _formatSearch;
        set
        {
            if (!SetProperty(ref _formatSearch, value ?? "")) return;
            foreach (var section in Properties.Where(s => s.Scope == DesignerPropertyScope.Visual)) section.Search(_formatSearch);
            OnPropertyChanged(nameof(HasFormatResults));
        }
    }

    /// <summary>False when nothing matches the <see cref="FormatSearch"/>.</summary>
    public bool HasFormatResults => Properties.Any(s => s is { Scope: DesignerPropertyScope.Visual, IsShown: true });

    // The cards a type has: a change of type that keeps them does not build them again
    private (bool HasAxes, bool HasRightAxis, bool IsCircular, bool HasTooltips) FormatCardsOf(VisualType type) =>
        (type.IsCartesian() || type == VisualType.Waterfall, type.IsCartesian(), type.IsCircular(), Tooltips.Has(type, Context.VisualTypes));

    private List<DesignerPropertySection> FormatSections()
    {
        var (hasAxes, hasRightAxis, isCircular, hasTooltips) = FormatCardsOf(SelectedType);
        List<DesignerPropertySection> sections = [TitleSection(), VisualSection()];
        if (hasAxes)
        {
            sections.Add(XAxisSection());
            sections.Add(ValueAxisSection(DesignerPropertySections.YAxis, () => Strings.PropertiesYAxis,
                f => f.YAxis, axis => _format with { YAxis = axis }, hasGridLines: true, () => true));
        }
        if (hasRightAxis)
            sections.Add(ValueAxisSection(DesignerPropertySections.SecondaryAxis, () => Strings.PropertiesSecondaryAxis,
                f => f.SecondaryAxis, axis => _format with { SecondaryAxis = axis }, hasGridLines: false,
                () => Values.Count > 1 || Values.Any(v => v.SecondaryAxis)));
        if (hasRightAxis || isCircular)
            sections.Add(new(DesignerPropertySections.Legend, () => Strings.Legend,
            [
                DesignerProperty.Choice("LegendPosition", () => Strings.PropertyLegendPosition, LegendPositionOptions,
                    () => LegendPosition, v => LegendPosition = v, () => SelectedType.IsCartesian() || SelectedType.IsCircular(), () => Strings.LegendPositionHint),
            ])
            { IsExpanded = false, Reset = () => LegendPosition = ChartLegend.Auto, IsChanged = () => LegendPosition != ChartLegend.Auto });
        if (hasAxes || isCircular) sections.Add(DataLabelsSection());
        if (hasRightAxis || isCircular) sections.Add(ColorsSection());
        if (hasTooltips) sections.Add(TooltipsSection());
        sections.Add(FrameSection());
        if (RendererOptions.Count > 0) sections.Add(OptionsSection());
        return sections;
    }

    private DesignerPropertySection TitleSection()
    {
        TitleFormat Look() => _format.Title ?? new();
        TextAlign ThemeAlignment() => ThemeFormat.Title?.Alignment ?? TextAlign.Left;
        void Set(TitleFormat title) => Format = _format with { Title = title };
        string Variables() => Context.Variables.Variables.Count > 0 ? Strings.Format(Strings.TitleVariablesHint, "{" + Context.Variables.Variables[0].Name + "}") : "";
        return new(DesignerPropertySections.Title, () => Strings.VisualTitle,
        [
            DesignerProperty.Text("Title", () => Strings.VisualTitle, () => Title, v => Title = v, description: Variables),
            DesignerProperty.Text("Subtitle", () => Strings.PropertySubtitle, () => Look().Subtitle ?? "", v => Set(Look() with { Subtitle = TextOrNull(v) }), description: Variables),
            DesignerProperty.Number("TitleSize", () => Strings.PropertyTitleSize, () => Look().FontSize, v => Set(Look() with { FontSize = Positive(v, 200) }), description: () => FromTheme(ThemeFormat.Title?.FontSize)),
            DesignerProperty.Choice("TitleAlignment", () => Strings.FormatAlignment, AlignmentOptions, () => Look().Alignment ?? ThemeAlignment(),
                v => Set(Look() with { Alignment = Chosen(v, ThemeAlignment()) })),
            DesignerProperty.Color("TitleColor", () => Strings.PropertyTitleColor, () => Look().Color, v => Set(Look() with { Color = v }), () => NoColor(ThemeFormat.Title?.Color), ColorTheme),
        ])
        {
            // The look only: the texts are the user's
            Reset = () => Set(new TitleFormat { Subtitle = Look().Subtitle }),
            IsChanged = () => Look() with { Subtitle = null } != new TitleFormat(),
        };
    }

    private DesignerPropertySection VisualSection()
    {
        bool IsGauge() => SelectedType == VisualType.Gauge;
        return new(DesignerPropertySections.Visual, () => Strings.PropertiesVisual,
        [
            DesignerProperty.Info("Sort", () => Strings.Sort, () => SortSummary ?? Strings.NoSort),
            DesignerProperty.Choice("TopVariable", () => Strings.Top, TopVariableOptions(), () => TopVariable, v => TopVariable = v,
                () => TopVariable is not null || TopVariableOptions().Count > 1, () => Strings.TopVariableHint),
            DesignerProperty.Number("Top", () => TopVariable is null && TopVariableOptions().Count > 1 ? "" : Strings.Top, () => Top,
                v => Top = v is { } top ? (int)Math.Round(top) : null, () => TopVariable is null, () => Strings.TopHint),
            DesignerProperty.Number("GaugeMinimum", () => Strings.GaugeMinimum, () => GaugeMinimum, v => GaugeMinimum = v, IsGauge, () => Strings.GaugeScaleHint),
            DesignerProperty.Number("GaugeMaximum", () => Strings.GaugeMaximum, () => GaugeMaximum, v => GaugeMaximum = v, IsGauge),
            DesignerProperty.Number("GaugeTarget", () => Strings.GaugeTarget, () => GaugeTarget, v => GaugeTarget = v, IsGauge),
        ])
        {
            Reset = () => InOneChange(() =>
            {
                Top = null;
                TopVariable = null;
                if (IsGauge()) SetGauge(new());
            }),
            IsChanged = () => Top is not null || TopVariable is not null || (IsGauge() && _gauge is not null),
        };
    }

    private DesignerPropertySection XAxisSection()
    {
        AxisFormat Axis() => _format.XAxis ?? new();
        AxisFormat Theme() => ThemeFormat.XAxis ?? new();
        bool IsHidden() => Axis().IsHidden ?? Theme().IsHidden ?? false;
        bool HidesTitle() => Axis().HideTitle ?? Theme().HideTitle ?? false;
        void Set(AxisFormat axis) => Format = _format with { XAxis = axis };
        // Its numbers: those of a measure, or of a dimension along a scale
        bool HasNumbers() => X.Count > 0 || (HasAxisScale() && AxisScale == AxisScale.Continuous && this.Axis[0].Field.DataType == DataType.Number);
        return new(DesignerPropertySections.XAxis, () => Strings.PropertiesXAxis,
        [
            ShowAxis(Axis, Theme, Set, () => true),
            DesignerProperty.Toggle("ShowAxisTitle", () => Strings.PropertyShowAxisTitle, () => !HidesTitle(), v => Set(Axis() with { HideTitle = Chosen(!v, Theme().HideTitle ?? false) }), () => !IsHidden()),
            DesignerProperty.Text("AxisTitle", () => Strings.PropertyAxisTitle, () => Axis().Title ?? "", v => Set(Axis() with { Title = TextOrNull(v) }),
                () => !IsHidden() && !HidesTitle(), () => Strings.AxisTitleHint),
            DesignerProperty.Choice("AxisScale", () => Strings.PropertyAxisScale, AxisScaleOptions,
                () => AxisScale, v => AxisScale = v, HasAxisScale, () => Strings.AxisScaleHint),
            .. Bounds(Axis, Set, HasNumbers),
            .. NumberFormat(DesignerPropertySections.XAxis, "NumberFormat", () => Axis().NumberFormat, v => Set(Axis() with { NumberFormat = v }), () => HasNumbers() && !IsHidden()),
            GridLines(Axis, Set, () => Theme().ShowGridLines ?? false, () => true),
        ])
        {
            IsExpanded = false,
            Reset = () => InOneChange(() =>
            {
                _typedFormats.Remove(DesignerPropertySections.XAxis);
                AxisScale = AxisScale.Auto;
                Set(new());
            }),
            IsChanged = () => Axis() != new AxisFormat() || AxisScale != AxisScale.Auto,
        };
    }

    private DesignerPropertySection ValueAxisSection(string key, Func<string> header, Func<VisualFormat, AxisFormat?> get, Func<AxisFormat?, VisualFormat> with, bool hasGridLines, Func<bool> isUsed)
    {
        AxisFormat Axis() => get(_format) ?? new();
        AxisFormat Theme() => get(ThemeFormat) ?? new();
        void Set(AxisFormat axis) => Format = with(axis);
        bool IsShown() => isUsed() && !(Axis().IsHidden ?? Theme().IsHidden ?? false);
        return new(key, header,
        [
            ShowAxis(Axis, Theme, Set, isUsed),
            Drawn(DesignerProperty.Text("AxisTitle", () => Strings.PropertyAxisTitle, () => Axis().Title ?? "", v => Set(Axis() with { Title = TextOrNull(v) }), IsShown), FormatFeature.Axes),
            .. Bounds(Axis, Set, isUsed),
            .. NumberFormat(key, "NumberFormat", () => Axis().NumberFormat, v => Set(Axis() with { NumberFormat = v }), IsShown),
            GridLines(Axis, Set, () => Theme().ShowGridLines ?? hasGridLines, isUsed),
        ])
        {
            IsExpanded = false,
            Reset = () =>
            {
                _typedFormats.Remove(key);
                Format = with(null);
            },
            IsChanged = () => Axis() != new AxisFormat(),
        };
    }

    private DesignerProperty ShowAxis(Func<AxisFormat> get, Func<AxisFormat> theme, Action<AxisFormat> set, Func<bool> isAvailable) =>
        Drawn(DesignerProperty.Toggle("ShowAxis", () => Strings.PropertyShowAxis, () => !(get().IsHidden ?? theme().IsHidden ?? false),
            v => set(get() with { IsHidden = Chosen(!v, theme().IsHidden ?? false) }), isAvailable), FormatFeature.Axes);

    private DesignerProperty GridLines(Func<AxisFormat> get, Action<AxisFormat> set, Func<bool> byDefault, Func<bool> isAvailable) =>
        Drawn(DesignerProperty.Toggle("GridLines", () => Strings.PropertyGridLines, () => get().ShowGridLines ?? byDefault(),
            v => set(get() with { ShowGridLines = Chosen(v, byDefault()) }), isAvailable), FormatFeature.Axes);

    private static DesignerProperty[] Bounds(Func<AxisFormat> get, Action<AxisFormat> set, Func<bool> isAvailable) =>
    [
        DesignerProperty.Number("Minimum", () => Strings.PropertyAxisMinimum, () => get().Minimum, v => set(get() with { Minimum = v }), isAvailable, () => Strings.AxisBoundsHint),
        DesignerProperty.Number("Maximum", () => Strings.PropertyAxisMaximum, () => get().Maximum, v => set(get() with { Maximum = v }), isAvailable, () => Strings.AxisBoundsHint),
    ];

    private DesignerPropertySection DataLabelsSection()
    {
        DataLabelFormat Labels() => _format.DataLabels ?? new();
        DataLabelFormat Theme() => ThemeFormat.DataLabels ?? new();
        bool IsShown() => Labels().IsShown ?? Theme().IsShown ?? false;
        DataLabelPosition ThemePosition() => Theme().Position ?? DataLabelPosition.Auto;
        void Set(DataLabelFormat labels) => Format = _format with { DataLabels = labels };
        IEnumerable<DesignerProperty> properties =
        [
            DesignerProperty.Toggle("ShowDataLabels", () => Strings.PropertyShowDataLabels, IsShown, v => Set(Labels() with { IsShown = Chosen(v, Theme().IsShown ?? false) }), description: () => Strings.DataLabelsHint),
            // Over its steps in a waterfall: nothing to choose
            DesignerProperty.Choice("DataLabelPosition", () => Strings.PropertyDataLabelPosition, DataLabelPositionOptions, () => Labels().Position ?? ThemePosition(),
                v => Set(Labels() with { Position = Chosen(v, ThemePosition()) }), () => IsShown() && SelectedType != VisualType.Waterfall),
            .. NumberFormat(DesignerPropertySections.DataLabels, "DataLabelNumberFormat", () => Labels().NumberFormat, v => Set(Labels() with { NumberFormat = v }), IsShown),
        ];
        return new(DesignerPropertySections.DataLabels, () => Strings.PropertiesDataLabels, properties.Select(p => Drawn(p, FormatFeature.DataLabels)))
        {
            IsExpanded = false,
            Reset = () =>
            {
                _typedFormats.Remove(DesignerPropertySections.DataLabels);
                Format = _format with { DataLabels = null };
            },
            IsChanged = () => Labels() != new DataLabelFormat(),
        };
    }

    private DesignerPropertySection ColorsSection() => new(DesignerPropertySections.Colors, () => Strings.PropertiesColors,
        [Drawn(new DesignerProperty("Colors", PropertyKind.Custom, () => Strings.PropertiesColors, ColorsOfVisual, null), FormatFeature.Colors)])
    {
        IsExpanded = false,
        Reset = () => Format = _format with { Colors = null },
        IsChanged = () => _format.Colors is { Count: > 0 },
    };

    // The colors of the series and categories the visual has now: listed again once it shows other fields
    private DataColorsSettings? ColorsOfVisual()
    {
        if (Visual is not { } visual) return null;
        if (_colors?.Suits(visual) != true) _colors = new DataColorsSettings(this, visual);
        return _colors;
    }

    /// <summary>The color given to a value of a dimension or to a measure; null for none.</summary>
    internal string? ColorOf(string field, string? value, string? measure) =>
        _format.Colors?.FirstOrDefault(c => c.Field == field && c.Value == value && c.Measure == measure)?.Color;

    internal void SetColor(string field, string? value, string? measure, string? color)
    {
        IReadOnlyList<DataColor> others = [.. (_format.Colors ?? []).Where(c => c.Field != field || c.Value != value || c.Measure != measure)];
        Format = _format with { Colors = color is null ? others.Count == 0 ? null : others : [.. others, new DataColor(field, color) { Value = value, Measure = measure }] };
    }

    /// <summary>The application's own colors, for the choices to show them; null for the theme's.</summary>
    internal BiTheme? ColorTheme => ReferenceEquals(Context.Theme, BiTheme.Default) ? null : Context.Theme;

    private DesignerPropertySection TooltipsSection() => new(DesignerPropertySections.Tooltips, () => Strings.PropertiesTooltips,
    [
        DesignerProperty.Toggle("ShowTooltips", () => Strings.TooltipShow, () => ShowTooltips, v => ShowTooltips = v),
        DesignerProperty.Toggle("TooltipCategory", () => Strings.TooltipCategory, () => TooltipShowsCategory, v => TooltipShowsCategory = v, () => ShowTooltips),
        DesignerProperty.Toggle("TooltipSeries", () => Strings.TooltipSeries, () => TooltipShowsSeries, v => TooltipShowsSeries = v, () => ShowTooltips),
        DesignerProperty.Toggle("TooltipPercent", () => Strings.TooltipPercent, () => TooltipShowsPercent, v => TooltipShowsPercent = v, () => ShowTooltips),
        DesignerProperty.Text("TooltipTemplate", () => Strings.TooltipTemplate, () => TooltipTemplate, v => TooltipTemplate = v, () => ShowTooltips,
            () => Strings.Format(Strings.TooltipTemplateHint, string.Join(", ", TooltipFields.Select(f => $"{{{f}}}")))),
    ])
    {
        IsExpanded = false,
        Reset = () => SetTooltip(new()),
        IsChanged = () => _tooltip is not { IsHidden: false, HideCategory: false, HideSeries: false, ShowPercent: false, Template: null },
    };

    private DesignerPropertySection FrameSection()
    {
        FrameFormat Frame() => _format.Frame ?? new();
        void Set(FrameFormat frame) => Format = _format with { Frame = frame };
        return new(DesignerPropertySections.Frame, () => Strings.PropertiesFrame,
        [
            DesignerProperty.Color("Background", () => Strings.PropertyBackground, () => Frame().Background, v => Set(Frame() with { Background = v }), () => NoColor(ThemeFormat.Frame?.Background), ColorTheme),
            DesignerProperty.Color("BorderColor", () => Strings.PropertyBorderColor, () => Frame().BorderColor, v => Set(Frame() with { BorderColor = v }), () => NoColor(ThemeFormat.Frame?.BorderColor), ColorTheme),
            DesignerProperty.Number("BorderWidth", () => Strings.PropertyBorderWidth, () => Frame().BorderWidth, v => Set(Frame() with { BorderWidth = Positive(v, 50) }), description: () => FromTheme(ThemeFormat.Frame?.BorderWidth, () => Strings.BorderWidthHint)),
            DesignerProperty.Number("CornerRadius", () => Strings.PropertyCornerRadius, () => Frame().CornerRadius, v => Set(Frame() with { CornerRadius = Positive(v, 200) }), description: () => FromTheme(ThemeFormat.Frame?.CornerRadius)),
        ])
        {
            IsExpanded = false,
            Reset = () => Format = _format with { Frame = null },
            IsChanged = () => Frame() != new FrameFormat(),
        };
    }

    private DesignerPropertySection OptionsSection() => new(DesignerPropertySections.Options, () => Strings.RendererOptions, RendererOptions.Select(OptionProperty))
    {
        Reset = () =>
        {
            foreach (var option in RendererOptions) _extensions = RendererSettings.WithRendererOption(_extensions, option.Renderer, option.Option.Key, null);
            Rebuild();
        },
        IsChanged = () => RendererOptions.Any(o => !Equals(o.Value, o.Option.Default)),
    };

    // The presets, or a format typed as .NET writes them
    private DesignerProperty[] NumberFormat(string card, string key, Func<string?> get, Action<string?> set, Func<bool> isAvailable)
    {
        const string custom = "custom";
        bool IsPreset() => NumberFormatOptions.Any(o => o.Value == get());
        bool IsCustom() => _typedFormats.Contains(card) || !IsPreset();
        var code = DesignerProperty.Text(key + "Code", () => Strings.PropertyNumberFormatCode, () => get() ?? "",
            v =>
            {
                // The code stays shown while it is typed, also when it goes through a preset
                _typedFormats.Add(card);
                set(TextOrNull(v));
            }, () => isAvailable() && IsCustom(), () => Strings.NumberFormatCodeHint);
        return
        [
            DesignerProperty.Choice(key, () => Strings.PropertyNumberFormat, [.. NumberFormatOptions, new Option<string?>(custom, () => Strings.ColorCustom)],
                () => IsCustom() ? custom : get(),
                v =>
                {
                    // The preset stays as the text to start from
                    if (v == custom) _typedFormats.Add(card);
                    else
                    {
                        _typedFormats.Remove(card);
                        set(v);
                    }
                    code.Refresh();
                }, isAvailable),
            code,
        ];
    }

    private static IReadOnlyList<Option<string?>> NumberFormatOptions { get; } =
    [
        new(null, () => Strings.ColorAutomatic),
        new("#,##0", () => Example(1234.5, "#,##0")),
        new("#,##0.0", () => Example(1234.5, "#,##0.0")),
        new("#,##0.00", () => Example(1234.5, "#,##0.00")),
        // A comma before the point divides by a thousand
        new("#,##0,.#K", () => Strings.Format(Strings.NumberFormatThousands, Example(12300, "#,##0,.#K"))),
        new("#,##0,,.##M", () => Strings.Format(Strings.NumberFormatMillions, Example(12300000, "#,##0,,.##M"))),
        new("0%", () => Example(0.123, "0%")),
        new("0.0%", () => Example(0.123, "0.0%")),
    ];

    private static string Example(double value, string format) => ValueFormatter.Format(value, format);

    internal static IReadOnlyList<Option<TextAlign>> AlignmentOptions { get; } =
    [
        new(TextAlign.Left, () => Strings.AlignLeft),
        new(TextAlign.Center, () => Strings.AlignCenter),
        new(TextAlign.Right, () => Strings.AlignRight),
    ];

    private static IReadOnlyList<Option<DataLabelPosition>> DataLabelPositionOptions { get; } =
    [
        new(DataLabelPosition.Auto, () => Strings.ColorAutomatic),
        new(DataLabelPosition.OutsideEnd, () => Strings.LabelOutsideEnd),
        new(DataLabelPosition.InsideEnd, () => Strings.LabelInsideEnd),
        new(DataLabelPosition.Center, () => Strings.LabelCenter),
        new(DataLabelPosition.InsideBase, () => Strings.LabelInsideBase),
    ];

    // Greyed when the renderer of the visual does not draw what it sets
    private DesignerProperty Drawn(DesignerProperty property, FormatFeature feature)
    {
        property.DisabledReason = () => Visual is { } visual && Context.ResolveRenderer(visual) is { } renderer && !renderer.Capabilities.Features.Contains(feature)
            ? Strings.NotSupportedByRenderer : null;
        return property;
    }

    // Several settings, one step of the history
    private void InOneChange(Action change)
    {
        var suspended = _suspended;
        _suspended = true;
        try
        {
            change();
        }
        finally
        {
            _suspended = suspended;
        }
        Rebuild();
    }

    private static string? TextOrNull(string text) => string.IsNullOrWhiteSpace(text) ? null : text;

    private static double? Positive(double? number, double maximum) => number is { } value ? Compat.Clamp(value, 0, maximum) : null;
}
