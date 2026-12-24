using System.Windows;
using System.Windows.Controls;
using EasyBI.Wpf.Resources;
using LiveChartsCore;
using LiveChartsCore.Defaults;
using LiveChartsCore.Drawing;
using LiveChartsCore.Kernel;
using LiveChartsCore.Kernel.Events;
using LiveChartsCore.Measure;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using LiveChartsCore.SkiaSharpView.WPF;
using SkiaSharp;

namespace EasyBI.Wpf.Renderers;

/// <summary>LiveCharts2 connector: translates a <see cref="VisualDescription"/> into a CartesianChart / PieChart.</summary>
public sealed class LiveCharts2Renderer : IVisualRenderer
{
    /// <summary>Option showing a scroll bar under a cartesian chart (<see cref="RendererCapabilities.Options"/>).</summary>
    public const string ScrollableOption = "scrollable";

    /// <summary>Categories shown at first by a scrollable chart; the scroll bar and the mouse wheel show the others.</summary>
    public const int ScrollWindow = 20;

    public string Name => "LiveCharts2";

    public RendererCapabilities Capabilities { get; } = new(new HashSet<VisualType>
    {
        VisualType.Bar, VisualType.StackedBar, VisualType.Line, VisualType.Area, VisualType.Scatter, VisualType.Pie, VisualType.Donut, VisualType.Waterfall,
    })
    {
        Features = [FormatFeature.Axes, FormatFeature.DataLabels, FormatFeature.Colors],
        Options =
        [
            RendererOption.Toggle(ScrollableOption, Strings.Localized(nameof(Strings.Scrollable)), appliesTo: VisualCondition.Cartesian)
                with { Description = Strings.Localized(nameof(Strings.ScrollableHint)) },
        ],
    };

    public FrameworkElement Render(VisualDescription visual, IVisualHost host) => visual.Type switch
    {
        var type when type.IsCircular() => RenderPie(visual, host),
        var type when type == VisualType.Waterfall => RenderWaterfall(visual, host),
        // Points placed by a measure have no order to scroll along
        var type when type.IsCartesian() => visual.GetRendererOption<bool>(Name, ScrollableOption) && !IsPlacedByMeasure(visual)
            ? RenderScrollable(visual, host)
            : RenderCartesian(visual, host),
        _ => throw new NotSupportedException($"LiveCharts2Renderer does not support '{visual.Type}'."),
    };

    /// <summary>
    /// A cartesian chart showing <see cref="ScrollWindow"/> categories, above a small chart of all of them where a band
    /// marks the visible ones: dragging on it scrolls, the mouse wheel on the chart zooms.
    /// </summary>
    private static Grid RenderScrollable(VisualDescription visual, IVisualHost host)
    {
        var categories = visual.X!.Categories;
        var view = RenderCartesian(visual, host);
        var axis = (Axis)view.XAxes.Last(); // the category axis, below its group axes
        var (first, last) = Range(visual);
        view.ZoomMode = ZoomAndPanMode.X;
        if (categories.Count > ScrollWindow)
        {
            axis.MinLimit = first;
            axis.MaxLimit = first + (last - first) * ScrollWindow / categories.Count;
        }

        var thumb = new RectangularSection
        {
            Xi = axis.MinLimit ?? first,
            Xj = axis.MaxLimit ?? last,
            Fill = new SolidColorPaint(Color(host.Theme, 0).WithAlpha(0x40)),
        };
        var scrollbar = new CartesianChart
        {
            Height = 56,
            Margin = new Thickness(0, 6, 0, 0),
            Series = visual.Series.Select((s, i) => (ISeries)new LineSeries<ObservablePoint>
            {
                Values = s.Points.Select((p, c) => new ObservablePoint(p.X ?? c, p.Value)).ToArray(),
                Stroke = new SolidColorPaint(SKColor.Parse(host.Theme.ColorOf(s, i)), 1.5f),
                Fill = null,
                GeometrySize = 0,
                GeometryFill = null,
                GeometryStroke = null,
                LineSmoothness = 0,
                ScalesYAt = s.SecondaryAxis ? 1 : 0,
                IsHoverable = false,
            }).ToArray(),
            XAxes = [new Axis { IsVisible = false, MinLimit = first, MaxLimit = last }],
            YAxes = [new Axis { IsVisible = false }, new Axis { IsVisible = false }],
            Sections = [thumb],
            TooltipPosition = TooltipPosition.Hidden,
            LegendPosition = LegendPosition.Hidden,
            Cursor = System.Windows.Input.Cursors.SizeWE,
        };
        ApplyTheme(scrollbar, host.Theme);

        // Zooming or panning the chart moves the band; its labels adapt to the categories now visible
        view.UpdateStarted += _ =>
        {
            thumb.Xi = axis.MinLimit ?? first;
            thumb.Xj = axis.MaxLimit ?? last;
            view.Dispatcher.InvokeAsync(() => FitCartesian(view, axis, visual, host.LegendPager));
        };

        // Dragging on the scroll bar centers the visible categories on the pointer
        var dragging = false;
        void ScrollTo(Point position)
        {
            var center = scrollbar.ScalePixelsToData(new LvcPointD(position.X, position.Y)).X;
            var range = (axis.MaxLimit ?? last) - (axis.MinLimit ?? first);
            var start = Compat.Clamp(center - range / 2, first, Math.Max(first, last - range));
            axis.MinLimit = start;
            axis.MaxLimit = start + range;
        }
        scrollbar.PreviewMouseLeftButtonDown += (_, e) =>
        {
            dragging = scrollbar.CaptureMouse();
            ScrollTo(e.GetPosition(scrollbar));
        };
        scrollbar.PreviewMouseMove += (_, e) =>
        {
            if (dragging) ScrollTo(e.GetPosition(scrollbar));
        };
        scrollbar.PreviewMouseLeftButtonUp += (_, _) =>
        {
            dragging = false;
            scrollbar.ReleaseMouseCapture();
        };

        var grid = new Grid { RowDefinitions = { new() { Height = new GridLength(1, GridUnitType.Star) }, new() { Height = GridLength.Auto } } };
        Grid.SetRow(scrollbar, 1);
        grid.Children.Add(view);
        grid.Children.Add(scrollbar);
        // The chart and its scroll bar are dragged, rather than the page
        Dashboard.Behaviors.ZoomPanBehavior.SetKeepsInput(grid, true);
        return grid;
    }

    /// <summary>
    /// Bars, stacked bars, lines, areas and points in one chart: each series is drawn with its own
    /// <see cref="SeriesDescription.Type"/>, against the left axis or, for <see cref="SeriesDescription.SecondaryAxis"/>, the right one.
    /// </summary>
    private static CartesianChart RenderCartesian(VisualDescription visual, IVisualHost host)
    {
        var x = visual.X!;
        var labels = new DataLabels();
        var series = visual.Series.Select((_, i) => CreateSeries(visual, host, i, labels)).ToArray();

        var theme = host.Theme;
        // Several axis fields: each category labelled by its innermost field, the outer ones once under their group
        var levels = x.Levels;
        var categoryAxis = x.Kind != AxisKind.Category ? ScaleAxis(visual, theme) : Styled(new Axis
        {
            Labels = [.. levels?.Labels ?? x.Categories],
            Name = x.Caption,
            NameTextSize = 13,
            TextSize = 12,
            // Every category gets its label slot: the fit decides which ones show (LiveCharts2 would skip its own on top)
            MinStep = 1,
            ForceStepToMin = true,
        }, x, theme);
        // The labels of the outer fields go with the others
        var groupAxes = x.IsHidden ? [] : levels?.Groups.Select(groups => GroupAxis(groups, theme)).ToArray() ?? [];
        var view = new CartesianChart
        {
            Tag = labels,
            Series = [.. series, .. Outlines(visual, theme)],
            // LiveCharts2 stacks the first axis outermost: the outermost field's groups first, the categories last
            XAxes = [.. groupAxes.Reverse(), categoryAxis],
            YAxes = [.. visual.Y.Select((_, i) => ValueAxis(WithRoomForLabels(visual, i), theme, secondary: i > 0))],
            LegendPosition = visual.Series.Count > 1 ? LegendPosition.Right : LegendPosition.Hidden,
        };
        ApplyTheme(view, theme);
        // LiveCharts2 has no open section end: far beyond the data, the chart clips it to the axis
        var far = visual.Series.SelectMany(s => s.Points).Select(p => p.Value).OfType<double>()
            .Concat(visual.Bands.SelectMany(b => new[] { b.From, b.To }).OfType<double>())
            .Select(Math.Abs).DefaultIfEmpty(1).Max() * 1000 + 1;
        view.Sections = [.. visual.Bands.Select(band => Zone(band, theme, far)), .. GroupSeparators(levels, theme)];
        // Series and zones are placed along the category axis
        foreach (var scaled in view.Series.OfType<LiveChartsCore.Kernel.Sketches.ICartesianSeries>()) scaled.ScalesXAt = groupAxes.Length;
        foreach (var section in view.Sections.OfType<RectangularSection>()) section.ScalesXAt = groupAxes.Length;
        if (levels is not null)
        {
            // The group axes have no series: they follow the category axis, whose range is set for them to follow
            categoryAxis.MinLimit = -0.5;
            categoryAxis.MaxLimit = x.Categories.Count - 0.5;
            if (groupAxes.Length > 0) view.UpdateStarted += _ => FitGroups(view, categoryAxis, groupAxes, levels);
        }
        // Legend, labels and axis title adapt to the room the chart actually gets
        view.SizeChanged += (_, _) => FitCartesian(view, categoryAxis, visual, host.LegendPager);
        // The host's pager turns the pages of the legend
        if (host.LegendPager is { } pager)
            pager.Changed += (_, _) => FitCartesian(view, categoryAxis, visual, pager);

        // Points placed by a measure: the one under the pointer. Only bars: the bar under it (category + legend series).
        // With lines, areas or points: the points closest to the pointer's X position.
        view.FindingStrategy = IsPlacedByMeasure(visual) ? FindingStrategy.ExactMatchTakeClosest
            : visual.Series.All(s => s.Type == VisualType.Bar || s.Type == VisualType.StackedBar)
            ? FindingStrategy.ExactMatch
            : FindingStrategy.CompareOnlyXTakeClosest;
        view.Tooltip = new EasyBITooltip(view, host, points =>
        {
            if (Nearest(points, view.FindingStrategy, System.Windows.Input.Mouse.GetPosition(view)) is not { } nearest) return null;
            // Points placed by a measure: each one is another category. Otherwise every series of the category.
            var shown = IsPlacedByMeasure(visual) ? [nearest] : points.Where(p => p.Index == nearest.Index);
            return (nearest.Index, [.. shown.Select(p => Array.IndexOf(series, p.Context.Series)).Where(i => i >= 0)]);
        });

        Interact(view, view.FindingStrategy, host, point =>
        {
            var index = Array.IndexOf(series, point.Context.Series);
            return new CategorySelection(point.Index, index < 0 ? null : index);
        });
        return view;
    }

    // The points of a scatter chart with a measure on X: its categories are only what the points stand for
    private static bool IsPlacedByMeasure(VisualDescription visual) =>
        visual.X is { Kind: AxisKind.Number, MeasureKey: not null };

    /// <summary>The room of a category along the horizontal axis: around it, the pointer finds its points.</summary>
    private static double UnitWidth(VisualDescription visual)
    {
        if (visual.X!.Kind == AxisKind.Category) return 1;
        var positions = visual.Series.SelectMany(s => s.Points).Select(p => p.X).OfType<double>().Distinct().ToList();
        if (positions.Count < 2) return 1;
        // Bars must not overlap; points find themselves by their own size
        if (visual.Series.Any(s => s.Type == VisualType.Bar || s.Type == VisualType.StackedBar)) return ChartFitting.CategoryWidth(visual);
        var length = positions.Max() - positions.Min();
        // LiveCharts2 labels multiples of the unit: a power of ten keeps them round
        return IsPlacedByMeasure(visual) ? Math.Pow(10, Math.Floor(Math.Log10(length)) - 3) : length / (positions.Count - 1);
    }

    /// <summary>Where the horizontal axis starts and ends, the room of its first and last categories included.</summary>
    private static (double First, double Last) Range(VisualDescription visual)
    {
        if (visual.X!.Kind == AxisKind.Category) return (-0.5, visual.X.Categories.Count - 0.5);
        var positions = visual.Series.SelectMany(s => s.Points).Select(p => p.X).OfType<double>().DefaultIfEmpty(0).ToList();
        var margin = UnitWidth(visual) / 2;
        return (visual.X.Minimum ?? positions.Min() - margin, visual.X.Maximum ?? positions.Max() + margin);
    }

    /// <summary>A horizontal axis of numbers or dates. Its labels follow the size of the chart (<see cref="FitCartesian"/>).</summary>
    private static Axis ScaleAxis(VisualDescription visual, BiTheme theme)
    {
        var x = visual.X!;
        var axis = Styled(new Axis
        {
            Name = x.Caption,
            NameTextSize = 13,
            TextSize = 12,
            UnitWidth = UnitWidth(visual),
            MinLimit = x.Minimum,
            MaxLimit = x.Maximum,
        }, x, theme);
        if (IsPlacedByMeasure(visual)) axis.Labeler = value => ValueFormatter.Format(value, x.Format);
        else FitScale(axis, visual, 600);
        return axis;
    }

    // Round dates or numbers of the part of the axis that shows, as many as fit
    private static void FitScale(Axis axis, VisualDescription visual, double width)
    {
        var (first, last) = Range(visual);
        var ticks = ChartFitting.ScaleTicks(visual.X!, axis.MinLimit ?? first, axis.MaxLimit ?? last, width);
        double[] positions = [.. ticks.Select(t => t.Position)];
        if (axis.CustomSeparators is { } current && current.SequenceEqual(positions)) return;
        axis.Labeler = value => ChartFitting.LabelAt(ticks, value);
        axis.CustomSeparators = positions;
    }

    /// <summary>
    /// A waterfall: each step a candle from the running total before it to the one after it,
    /// increases in the theme's success color, decreases in its error color, the total in the first series color; a
    /// rule of the measure's format colors a step it matches, and the highlight fades the others.
    /// </summary>
    private static CartesianChart RenderWaterfall(VisualDescription visual, IVisualHost host)
    {
        var source = visual.Series[0];
        var theme = host.Theme;
        // Fill and stroke each need a paint of their own: the same one for both would only draw the outline
        (SolidColorPaint Fill, SolidColorPaint Stroke) Paints(string color) => (Paint(color), Paint(color, 1));
        SolidColorPaint Paint(string? color, float stroke = 0) =>
            stroke > 0 ? new SolidColorPaint(SKColor.Parse(color), stroke) : new SolidColorPaint(SKColor.Parse(color));
        var (up, down) = (theme.Resolve(ThemeColors.Success)!, theme.Resolve(ThemeColors.Error)!);
        var total = Paints(theme.ColorAt(0));
        var paints = new Dictionary<string, (SolidColorPaint Fill, SolidColorPaint Stroke)>();

        var series = new CandlesticksSeries<FinancialPointI>
        {
            Name = source.Name,
            Values = [.. source.Points.Select(p => (Start: p.Start ?? 0, p.End)).Select(s => new FinancialPointI(Math.Max(s.Start, s.End), s.Start, s.End, Math.Min(s.Start, s.End)))],
            UpFill = Paint(up),
            UpStroke = Paint(up, 1),
            DownFill = Paint(down),
            DownStroke = Paint(down, 1),
            MaxBarWidth = 48,
            YToolTipLabelFormatter = p => ValueFormatter.Format(p.Model is { } step ? step.Close - step.Open : 0, source.Format),
        }.OnPointMeasured(p =>
        {
            if (p.Visual is not DrawnGeometry step || source.Points.ElementAtOrDefault(p.Index) is not { } point) return;
            // The total in its own color; a step matching a rule in the rule's
            var paint = point.IsTotal ? total
                : theme.ColorOf(point.Color) is { } hex ? paints.TryGetValue(hex, out var known) ? known : paints[hex] = Paints(hex)
                : ((SolidColorPaint Fill, SolidColorPaint Stroke)?)null;
            step.Fill = paint?.Fill;
            step.Stroke = paint?.Stroke;
            if (host.Highlight is { Count: > 0 } highlight)
                step.Opacity = !point.IsTotal && highlight.IsEmphasized(p.Index, 0) ? 1f : (float)SelectionFilters.DimmedOpacity;
        });

        var categoryAxis = Styled(new Axis { Labels = [.. visual.X!.Categories], Name = visual.X.Caption, NameTextSize = 13, TextSize = 12 }, visual.X, theme);
        var labels = new DataLabels();
        var view = new CartesianChart
        {
            Tag = labels,
            // Candles have no labels: an invisible line along their tops writes them
            Series = source.LabelPosition is null ? [series] : [series, Labelled(new LineSeries<double>
            {
                Values = [.. source.Points.Select(p => Math.Max(p.Start ?? 0, p.End))],
                Stroke = null,
                Fill = null,
                GeometrySize = 0,
                GeometryFill = null,
                GeometryStroke = null,
                IsHoverable = false,
                IsVisibleAtLegend = false,
            }, source, null, theme, labels)],
            XAxes = [categoryAxis],
            YAxes = [ValueAxis(WithRoomForLabels(visual, 0), theme, secondary: false)],
            LegendPosition = LegendPosition.Hidden,
        };
        ApplyTheme(view, theme);
        view.SizeChanged += (_, _) => FitCartesian(view, categoryAxis, visual, null);
        view.FindingStrategy = FindingStrategy.CompareOnlyXTakeClosest;
        view.Tooltip = new EasyBITooltip(view, host, points => points.FirstOrDefault() is { } step ? (step.Index, [0]) : null);
        // The total is no category: nothing to filter on
        Interact(view, FindingStrategy.CompareOnlyXTakeClosest, host, point => source.Points[point.Index].IsTotal ? null : new CategorySelection(point.Index));
        return view;
    }

    private const double GroupRowHeight = 26;

    // The axis labels' font, to measure them as they are drawn
    private static SKFont LabelFont(Axis axis) => new((axis.LabelsPaint as SolidColorPaint)?.SKTypeface ?? SKTypeface.Default, (float)axis.TextSize);

    // The size of the texts of a chart, once it has its theme
    private static double FontScale(Axis axis) => axis.TextSize / ReportTheme.DefaultFontSize;

    // The width the plot gives the categories: LiveCharts2's once it has drawn, an estimate before
    private static double PlotWidth(CartesianChart view) =>
        view.CoreChart?.DrawMarginSize.Width is > 0 and var width ? width : Math.Max(1, view.ActualWidth - 80);

    /// <summary>The labels, each measured and shown where it does not overlap the previous one shown (blank otherwise).</summary>
    private static string[] Spaced(CartesianChart view, Axis categoryAxis, IReadOnlyList<string> categories)
    {
        var (min, max) = (categoryAxis.MinLimit ?? -0.5, categoryAxis.MaxLimit ?? categories.Count - 0.5);
        var pitch = PlotWidth(view) / Math.Max(1, max - min);
        var shown = new string[categories.Count];
        var end = double.NegativeInfinity;
        using var font = LabelFont(categoryAxis);
        for (var i = 0; i < categories.Count; i++)
        {
            var center = (i - min) * pitch;
            var half = font.MeasureText(categories[i]) / 2 + 4;
            shown[i] = center - half >= end ? categories[i] : "";
            if (shown[i].Length > 0) end = center + half;
        }
        return shown;
    }

    /// <summary>
    /// An axis below the category axis for an outer axis field: its value once at the center of each group of
    /// categories sharing it.
    /// </summary>
    private static Axis GroupAxis(IReadOnlyList<CategoryGroup> groups, BiTheme theme)
    {
        var axis = Themed(new Axis
        {
            CustomSeparators = groups.Select(g => g.Center).ToArray(),
            Labeler = value => groups.FirstOrDefault(g => Math.Abs(g.Center - value) < 0.01)?.Label ?? "",
            TextSize = 12,
            NameTextSize = 13,
            SeparatorsPaint = null,
            TicksPaint = null,
        }, theme);
        // The groups stand out from the category labels
        if (Parse(theme.Foreground) is { } text) axis.LabelsPaint = new SolidColorPaint(text);
        return axis;
    }

    // Lines between the groups of the outermost field, across the plot
    private static IEnumerable<RectangularSection> GroupSeparators(CategoryLevels? levels, BiTheme theme) =>
        levels?.Groups[^1].Skip(1).Select(group => new RectangularSection
        {
            Xi = group.First - 0.5,
            Xj = group.First - 0.5,
            Stroke = new SolidColorPaint(Parse(theme.GridLine) ?? new SKColor(0xD1, 0xD5, 0xDB), 1),
        }) ?? [];

    /// <summary>
    /// The group axes show the categories the category axis shows (zoom, scroll), and every n-th group label only
    /// when the groups are too narrow for their labels.
    /// </summary>
    private static void FitGroups(CartesianChart view, Axis categoryAxis, IReadOnlyList<Axis> groupAxes, CategoryLevels levels)
    {
        var (min, max) = (categoryAxis.MinLimit ?? -0.5, categoryAxis.MaxLimit ?? levels.Labels.Count - 0.5);
        var perCategory = PlotWidth(view) / Math.Max(1, max - min);
        using var font = LabelFont(categoryAxis);
        for (var level = 0; level < groupAxes.Count; level++)
        {
            var axis = groupAxes[level];
            if (axis.MinLimit != min) axis.MinLimit = min;
            if (axis.MaxLimit != max) axis.MaxLimit = max;
            var groups = levels.Groups[level];
            var widest = groups.Max(g => font.MeasureText(g.Label)) + 16;
            var narrowest = groups.Where(g => g.First + g.Count > min && g.First < max).Select(g => g.Count).DefaultIfEmpty(1).Average() * perCategory;
            var step = Math.Max(1, (int)Math.Ceiling(widest / Math.Max(1, narrowest)));
            var shown = groups.Where((_, i) => i % step == 0).Select(g => g.Center).ToArray();
            if (!shown.SequenceEqual(axis.CustomSeparators ?? [])) axis.CustomSeparators = shown;
        }
    }

    // The first series of the view are the chart's, in its order: the legend's entries
    private static void FitCartesian(CartesianChart view, Axis categoryAxis, VisualDescription visual, LegendPager? pager)
    {
        if (view.ActualWidth <= 0) return;
        var x = visual.X!;
        var levels = x.Levels;
        // By the innermost axis field when the axis has several
        var categories = levels?.Labels ?? x.Categories;
        // A zoomed or scrollable chart shows part of the categories: labels are fitted to those
        var shown = x.Kind == AxisKind.Category && categoryAxis.MaxLimit - categoryAxis.MinLimit is double range && range < categories.Count
            ? visual with { X = x with { Categories = [.. categories.Take(Math.Max(1, (int)Math.Ceiling(range)))], Levels = null } }
            : visual;
        // Each group axis below the category labels takes a row of the height
        var fit = ChartFitting.Cartesian(shown, view.ActualWidth, view.ActualHeight - (view.XAxes.Count() - 1) * GroupRowHeight * FontScale(categoryAxis),
            fontScale: FontScale(categoryAxis));
        if (view.Tag is DataLabels dataLabels) dataLabels.Step = fit.DataLabelStep;
        foreach (var (axis, i) in view.YAxes.OfType<Axis>().Select((axis, i) => (axis, i)))
        {
            var name = fit.ShowValueAxisTitles ? visual.Y.ElementAtOrDefault(i)?.Caption : null;
            if (axis.Name != name) axis.Name = name;
        }

        // Only assign what changed: every assignment redraws the chart
        var legend = Position(fit.Legend);
        if (view.LegendPosition != legend) view.LegendPosition = legend;
        ShowLegendPage(view.Series.Take(visual.Series.Count), ChartFitting.LegendEntries(fit, pager));
        if (x.Kind != AxisKind.Category)
        {
            if (!IsPlacedByMeasure(visual)) FitScale(categoryAxis, visual, fit.PlotWidth);
            var caption = fit.ShowAxisTitles ? x.Caption : null;
            if (categoryAxis.Name != caption) categoryAxis.Name = caption;
            return;
        }
        if (categoryAxis.LabelsRotation != fit.LabelRotation) categoryAxis.LabelsRotation = fit.LabelRotation;
        // Skipped labels are blanked: LiveCharts2 does not apply a step to an axis made of labels. Short labels under
        // groups that stay flat are each shown where they do not overlap the previous one (more of them than a step)
        var labels = levels is not null && fit.LabelRotation == 0
            ? Spaced(view, categoryAxis, categories)
            : categories.Select((c, i) => i % fit.LabelStep == 0 ? ChartFitting.Shorten(c, fit) : "").ToArray();
        // Under groups, fewer than two labels a group would repeat one name: the groups' labels say enough
        if (levels is not null && labels.Count(l => l.Length > 0) < Math.Min(2, (double)categories.Count / levels.Groups[0].Count) * levels.Groups[0].Count * 0.9)
            labels = [.. labels.Select(_ => "")];
        if (!labels.SequenceEqual(categoryAxis.Labels ?? [])) categoryAxis.Labels = labels;
        // The axis title goes below everything: under the outermost group axis
        var title = fit.ShowAxisTitles ? x.Caption : null;
        foreach (var axis in view.XAxes.OfType<Axis>())
        {
            var name = axis == view.XAxes.First() ? title : null;
            if (axis.Name != name) axis.Name = name;
        }
    }

    private static LegendPosition Position(ChartLegend placement) => placement switch
    {
        ChartLegend.Right => LegendPosition.Right,
        ChartLegend.Bottom => LegendPosition.Bottom,
        ChartLegend.Top => LegendPosition.Top,
        ChartLegend.Left => LegendPosition.Left,
        _ => LegendPosition.Hidden,
    };

    // The legend keeps the library's look: only the entries of the page show in it
    private static void ShowLegendPage(IEnumerable<ISeries> entries, Func<int, bool> shown)
    {
        var index = 0;
        foreach (var entry in entries)
        {
            var visible = shown(index++);
            if (entry.IsVisibleAtLegend != visible) entry.IsVisibleAtLegend = visible;
        }
    }

    private static Axis ValueAxis(AxisDescription axis, BiTheme theme, bool secondary)
    {
        return Styled(new Axis
        {
            MinLimit = axis.Minimum,
            MaxLimit = axis.Maximum,
            Labeler = value => ValueFormatter.Format(value, axis.Format),
            Name = axis.Caption,
            NameTextSize = 13,
            TextSize = 12,
            Position = secondary ? AxisPosition.End : AxisPosition.Start,
        }, axis, theme);
    }

    // An axis hidden still draws its grid lines, which LiveCharts2 would leave out with IsVisible
    private static Axis Styled(Axis axis, AxisDescription description, BiTheme theme)
    {
        Themed(axis, theme);
        axis.SeparatorsPaint = description.HasGridLines ? new SolidColorPaint(Parse(theme.GridLine) ?? new SKColor(0xE5, 0xE7, 0xEB)) : null;
        if (description.IsHidden) (axis.LabelsPaint, axis.TicksPaint) = (null, null);
        return axis;
    }

    /// <summary>Axis labels and title in the theme's colors (the library's defaults when the theme has none).</summary>
    private static Axis Themed(Axis axis, BiTheme theme)
    {
        if (Parse(theme.MutedForeground) is { } labels) axis.LabelsPaint = new SolidColorPaint(labels);
        if (Parse(theme.Foreground ?? theme.MutedForeground) is { } name) axis.NamePaint = new SolidColorPaint(name);
        return axis;
    }

    /// <summary>Legend and tooltips in the theme's colors.</summary>
    private static void ApplyTheme(Control view, BiTheme theme)
    {
        // The chart is drawn on the visual's own background
        view.Background = System.Windows.Media.Brushes.Transparent;
        if (view is not LiveChartsCore.Kernel.Sketches.IChartView chart) return;
        // The size of the axis labels: the legend's pages (ChartFitting) are measured for it
        chart.LegendTextSize = theme.Sized(LegendTextSize);
        chart.TooltipTextSize = theme.Sized(chart.TooltipTextSize);
        if (Parse(theme.Foreground) is { } text)
        {
            chart.LegendTextPaint = new SolidColorPaint(text);
            chart.TooltipTextPaint = new SolidColorPaint(text);
        }
        if (Parse(theme.Background) is { } background) chart.TooltipBackgroundPaint = new SolidColorPaint(background);
        var axes = view is CartesianChart cartesian ? cartesian.XAxes.Concat(cartesian.YAxes).OfType<Axis>().Distinct().ToArray() : [];
        foreach (var axis in axes) (axis.TextSize, axis.NameTextSize) = (theme.Sized(axis.TextSize), theme.Sized(axis.NameTextSize));
        if (TypefaceOf(theme) is not { } typeface) return;
        chart.LegendTextPaint = Written(chart.LegendTextPaint);
        chart.TooltipTextPaint = Written(chart.TooltipTextPaint);
        foreach (var axis in axes) (axis.LabelsPaint, axis.NamePaint) = (Written(axis.LabelsPaint), Written(axis.NamePaint));

        TPaint Written<TPaint>(TPaint paint)
        {
            if (paint is SolidColorPaint text) text.SKTypeface = typeface;
            return paint;
        }
    }

    // The size of the legend with plain texts at their usual size
    private const double LegendTextSize = 13;

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, SKTypeface?> Typefaces = new();

    /// <summary>The font of a theme: the first of its families that is installed; null for the library's.</summary>
    private static SKTypeface? TypefaceOf(BiTheme theme) => theme.FontFamily is not { } families ? null
        : Typefaces.GetOrAdd(families, names => names.Split(',').Select(n => n.Trim()).Where(n => n.Length > 0)
            .Select(n => SKFontManager.Default.MatchFamily(n)).FirstOrDefault(t => t is not null));

    /// <summary>What a text of a chart is written with, in the font of the theme.</summary>
    private static SolidColorPaint TextPaint(SKColor color, BiTheme theme) =>
        TypefaceOf(theme) is { } typeface ? new SolidColorPaint(color) { SKTypeface = typeface } : new SolidColorPaint(color);

    private static SKColor? Parse(string? color) => color is null ? null : SKColor.Parse(color);

    /// <summary>
    /// The frames of the stacks a rule or a scale picks out (<see cref="StackOutline"/>): one column series per color,
    /// empty inside, centered on the category like the stack (same width) and drawn over it.
    /// </summary>
    private static IEnumerable<ISeries> Outlines(VisualDescription visual, BiTheme theme) =>
        visual.Outlines
            .GroupBy(o => (Color: theme.ColorOf(o.Color), o.SecondaryAxis))
            .Select(group =>
            {
                double?[] tops = [.. Enumerable.Range(0, visual.X!.Categories.Count).Select(c => group.FirstOrDefault(o => o.Category == c)?.Top)];
                return visual.X.Kind == AxisKind.Category
                    ? Outline(theme, group.Key, tops.Select(top => new ObservableValue(top)))
                    : Outline(theme, group.Key, tops.Select((top, c) => new ObservablePoint(visual.Series[0].Points[c].X, top)));
            });

    private static ISeries Outline<TPoint>(BiTheme theme, (string? Color, bool SecondaryAxis) stack, IEnumerable<TPoint> tops) =>
        new ColumnSeries<TPoint>
        {
            Values = [.. tops],
            Fill = null,
            Stroke = new SolidColorPaint(SKColor.Parse(stack.Color), 3),
            MaxBarWidth = 48,
            IgnoresBarPosition = true,
            ScalesYAt = stack.SecondaryAxis ? 1 : 0,
            IsHoverable = false,
            IsVisibleAtLegend = false,
            ZIndex = 1000,
        };

    /// <summary>
    /// The zone of a rule shown on the chart (<see cref="ChartBand"/>): a translucent band across the chart between
    /// its values, an open end reaching the edge of the axis, with the rule's condition as label.
    /// </summary>
    private static RectangularSection Zone(ChartBand band, BiTheme theme, double far)
    {
        var color = SKColor.Parse(theme.ColorOf(band.Color));
        return new RectangularSection
        {
            Yi = band.From ?? -far,
            Yj = band.To ?? far,
            ScalesYAt = band.SecondaryAxis ? 1 : 0,
            Fill = new SolidColorPaint(color.WithAlpha(0x26)),
            Stroke = new SolidColorPaint(color.WithAlpha(0x99), 1),
            Label = band.Label,
            LabelSize = theme.Sized(11),
            LabelPaint = TextPaint(Parse(theme.MutedForeground) ?? color, theme),
            ZIndex = -1,
        };
    }

    /// <summary>
    /// The series in its color; a point whose measure's format gives a color (a rule, a scale) is drawn in it, as in
    /// LiveCharts2's conditional draw. With a highlight (cross-filtering), the points left out of it are faded, and so
    /// is the line or area of a series that has none of them.
    /// </summary>
    private static ISeries CreateSeries(VisualDescription visual, IVisualHost host, int index, DataLabels labels) => visual.X!.Kind == AxisKind.Category
        // A null value = missing point: LiveCharts2 draws it as a gap (or no bar, no point)
        ? CreateSeries(visual, host, index, visual.Series[index].Points.Select(p => new ObservableValue(p.Value)).ToArray(), labels)
        : CreateSeries(visual, host, index, visual.Series[index].Points.Select(p => new ObservablePoint(p.X, p.Value)).ToArray(), labels);

    private static ISeries CreateSeries<TPoint>(VisualDescription visual, IVisualHost host, int index, TPoint[] values, DataLabels labels)
    {
        var source = visual.Series[index];
        var color = SKColor.Parse(host.Theme.ColorOf(source, index));
        var lineColor = host.Highlight.IsEmphasized(index) ? color : Dim(color);
        var colored = source.Points.Any(p => p.Color is not null);
        var axis = source.SecondaryAxis ? 1 : 0;
        string Tooltip(double value) => ValueFormatter.Format(value, source.Format);
        var paints = new Dictionary<string, SolidColorPaint>();
        SolidColorPaint? PaintOf(string? hex) =>
            hex is null ? null : paints.TryGetValue(hex, out var known) ? known : paints[hex] = new SolidColorPaint(SKColor.Parse(hex));
        var texts = new Dictionary<string, SolidColorPaint>();
        SolidColorPaint TextOf(string hex) => texts.TryGetValue(hex, out var known) ? known : texts[hex] = TextPaint(SKColor.Parse(hex), host.Theme);
        void Fade(IDrawnElement? point, IDrawnElement? label, int category)
        {
            if (point is null) return;
            // Written in a bar of another color than its series
            if (colored && label is BaseLabelGeometry text && source.LabelPosition is not (null or DataLabelPosition.OutsideEnd)
                && (source.Type == VisualType.Bar || source.Type == VisualType.StackedBar))
                text.Paint = TextOf(BiTheme.TextOn(host.Theme.ColorOf(source.Points.ElementAtOrDefault(category)?.Color) ?? host.Theme.ColorOf(source, index)))!;
            if (host.Highlight is { Count: > 0 } highlight)
                point.Opacity = highlight.IsEmphasized(category, index) ? 1f : (float)SelectionFilters.DimmedOpacity;
            if (colored && point is DrawnGeometry geometry)
            {
                // Null gives the point back the series' paint
                var paint = PaintOf(host.Theme.ColorOf(source.Points.ElementAtOrDefault(category)?.Color));
                geometry.Fill = paint;
                if (source.Type == VisualType.Line || source.Type == VisualType.Scatter) geometry.Stroke = paint;
            }
        }

        return Labelled<ISeries>(source.Type switch
        {
            var type when type == VisualType.Line || type == VisualType.Area => new LineSeries<TPoint>
            {
                Name = source.Name,
                Values = values,
                Stroke = new SolidColorPaint(lineColor, 3),
                Fill = source.Type == VisualType.Area ? new SolidColorPaint(color.WithAlpha((byte)(lineColor.Alpha * 0x55 / 0xFF))) : null,
                GeometrySize = source.Type == VisualType.Area ? 0 : 8,
                GeometryStroke = new SolidColorPaint(color, 3),
                // Between points at very different distances, a curve would turn back
                LineSmoothness = visual.X!.Kind == AxisKind.Category || ChartFitting.CategoryWidth(visual) * 2 >= UnitWidth(visual) ? 0.3 : 0,
                ScalesYAt = axis,
                YToolTipLabelFormatter = p => Tooltip(p.Coordinate.PrimaryValue),
            }.OnPointMeasured(p => Fade(p.Visual, p.Label, p.Index)),
            // Points along a scale, or with a size
            var type when type == VisualType.Scatter && (visual.X!.Kind != AxisKind.Category || visual.Size is not null) =>
                Points(visual, source, color).OnPointMeasured(p => Fade(p.Visual, p.Label, p.Index)),
            // Points sit on the categories, without a line between them
            var type when type == VisualType.Scatter => new LineSeries<TPoint>
            {
                Name = source.Name,
                Values = values,
                Stroke = null,
                Fill = null,
                GeometrySize = 12,
                GeometryFill = new SolidColorPaint(color),
                GeometryStroke = new SolidColorPaint(color, 2),
                ScalesYAt = axis,
                YToolTipLabelFormatter = p => Tooltip(p.Coordinate.PrimaryValue),
            }.OnPointMeasured(p => Fade(p.Visual, p.Label, p.Index)),
            var type when type == VisualType.StackedBar => new StackedColumnSeries<TPoint>
            {
                Name = source.Name,
                Values = values,
                Fill = new SolidColorPaint(color),
                MaxBarWidth = 48,
                // Series on the right axis stack separately from those on the left
                StackGroup = axis,
                ScalesYAt = axis,
                YToolTipLabelFormatter = p => Tooltip(p.Coordinate.PrimaryValue),
            }.OnPointMeasured(p => Fade(p.Visual, p.Label, p.Index)),
            _ => new ColumnSeries<TPoint>
            {
                Name = source.Name,
                Values = values,
                Fill = new SolidColorPaint(color),
                MaxBarWidth = 48,
                ScalesYAt = axis,
                YToolTipLabelFormatter = p => Tooltip(p.Coordinate.PrimaryValue),
            }.OnPointMeasured(p => Fade(p.Visual, p.Label, p.Index)),
        }, source, color, host.Theme, labels);
    }

    // LiveCharts2 ends a value axis at its data and cuts the labels past it: the axis goes further, but for an end that is set
    private static AxisDescription WithRoomForLabels(VisualDescription visual, int index)
    {
        var axis = visual.Y[index];
        var series = visual.Series.Where(s => s.SecondaryAxis == (index > 0)).ToList();
        if (series.All(s => s.LabelPosition is null or DataLabelPosition.Center || s.Type == VisualType.StackedBar)) return axis;
        var stacked = series.Where(s => s.Type == VisualType.StackedBar).ToList();
        double[] ends =
        [
            .. series.Except(stacked).SelectMany(s => s.Points).Where(p => p.Value is not null).Select(p => p.End),
            // The top of a stack, and its bottom under zero
            .. Enumerable.Range(0, visual.X!.Categories.Count).SelectMany(c => new[] { 1, -1 }
                .Select(sign => stacked.Select(s => s.Points[c].Value ?? 0).Where(v => v * sign > 0).Sum())),
        ];
        if (ends.Length == 0) return axis;
        var (low, high) = (ends.Min(), ends.Max());
        var isFromZero = series.Any(s => s.Type != VisualType.Line && s.Type != VisualType.Scatter);
        if (isFromZero) (low, high) = (Math.Min(low, 0), Math.Max(high, 0));
        var room = (high - low) * 0.2;
        // Both ends: LiveCharts2 does not follow one alone
        var minimum = axis.Minimum ?? (isFromZero && low == 0 ? 0 : low - room);
        var maximum = axis.Maximum ?? (isFromZero && high == 0 ? 0 : high + room);
        // An end the user set may leave all the values out
        return minimum >= maximum ? axis : axis with { Minimum = minimum, Maximum = maximum };
    }

    /// <summary>What the size of a chart changes of its data labels (<see cref="ChartFit.DataLabelStep"/>).</summary>
    private sealed class DataLabels
    {
        public int Step { get; set; } = 1;
    }

    /// <summary>The series with the values of its points written, when the visual asks for them; <paramref name="fill"/> is what bars are drawn in.</summary>
    private static TSeries Labelled<TSeries>(TSeries series, SeriesDescription source, SKColor? fill, BiTheme theme, DataLabels labels) where TSeries : ISeries
    {
        if (source.LabelPosition is not { } position) return series;
        var isBar = source.Type == VisualType.Bar || source.Type == VisualType.StackedBar;
        string Text(ChartPoint point) => point.Index % labels.Step == 0 ? source.Points.ElementAtOrDefault(point.Index)?.Label ?? "" : "";
        var paint = isBar && position != DataLabelPosition.OutsideEnd && fill is { } color
            ? TextPaint(SKColor.Parse(BiTheme.TextOn(color.ToString())), theme)
            : TextPaint(Parse(theme.Foreground) ?? new SKColor(0x37, 0x41, 0x51), theme);
        if (series is LiveChartsCore.Kernel.Sketches.ICartesianSeries cartesian)
            cartesian.DataLabelsPosition = position switch
            {
                DataLabelPosition.OutsideEnd when isBar => DataLabelsPosition.End,
                DataLabelPosition.Center => DataLabelsPosition.Middle,
                DataLabelPosition.InsideEnd => isBar ? DataLabelsPosition.End : DataLabelsPosition.Bottom,
                DataLabelPosition.InsideBase => isBar ? DataLabelsPosition.Start : DataLabelsPosition.Bottom,
                _ => DataLabelsPosition.Top,
            };
        // LiveCharts2 writes the labels at the start and at the end of a bar out of it, half of their height away: a negative one, whatever
        // the direction of the bar, brings them in
        if (isBar && position is (DataLabelPosition.InsideEnd or DataLabelPosition.InsideBase)) series.DataLabelsPadding = new Padding(4, (float)theme.Sized(-19), 4, (float)theme.Sized(-19));
        series.DataLabelsSize = theme.Sized(12);
        series.DataLabelsPaint = paint;
        series.DataLabelsFormatter = Text;
        return series;
    }

    /// <summary>
    /// The points of a scatter chart, each as large as its size says. LiveCharts2 spreads sizes between the smallest and the
    /// largest weight of the chart: the weights are the diameters themselves.
    /// </summary>
    private static ScatterSeries<WeightedPoint> Points(VisualDescription visual, SeriesDescription source, SKColor color)
    {
        double Diameter(PointDescription point) => ChartFitting.PointSize(visual.Size, point.Size);
        var diameters = visual.Series.Where(s => s.Type == VisualType.Scatter).SelectMany(s => s.Points)
            .Where(p => p.Value is not null).Select(Diameter).DefaultIfEmpty(ChartFitting.DefaultPointSize).ToList();
        return new ScatterSeries<WeightedPoint>
        {
            Name = source.Name,
            Values = source.Points.Select((p, i) => new WeightedPoint(p.X ?? i, p.Value, Diameter(p))).ToArray(),
            GeometrySize = diameters.Max(),
            MinGeometrySize = diameters.Min(),
            StackGroup = 0,
            // Large points cover each other: they let see through
            Fill = new SolidColorPaint(visual.Size is null ? color : color.WithAlpha(0xA0)),
            Stroke = new SolidColorPaint(color, visual.Size is null ? 0 : 1.5f),
            ScalesYAt = source.SecondaryAxis ? 1 : 0,
        };
    }

    // A slice: the color of its rule or scale, else the palette's; faded when left out of the highlight
    private static SKColor SliceColor(IVisualHost host, PointDescription point, int category)
    {
        var color = host.Theme.ColorOf(point.Color) is { } hex ? SKColor.Parse(hex) : Color(host.Theme, category);
        return host.Highlight.IsEmphasized(category, 0) ? color : Dim(color);
    }

    private static SKColor Dim(SKColor color) => color.WithAlpha((byte)(color.Alpha * SelectionFilters.DimmedOpacity));

    /// <summary>A pie (a full disc), or a donut with the total in its hole.</summary>
    private static FrameworkElement RenderPie(VisualDescription visual, IVisualHost host)
    {
        var source = visual.Series[0];
        // One series per slice: keep each slice's category index for selection
        var slices = new Dictionary<ISeries, int>();
        foreach (var (category, i) in visual.X!.Categories.Select((category, i) => (category, i)))
        {
            if (source.Points[i].Value is not { } value) continue;
            var color = SliceColor(host, source.Points[i], i);
            var slice = new PieSeries<double>
            {
                Name = category,
                Values = [value],
                Fill = new SolidColorPaint(color),
                ToolTipLabelFormatter = p => ValueFormatter.Format(p.Coordinate.PrimaryValue, source.Format),
            };
            if (source.LabelPosition is { } position && source.Points[i].Label is { } text)
            {
                var isOutside = position == DataLabelPosition.OutsideEnd;
                slice.DataLabelsPosition = isOutside ? PolarLabelsPosition.Outer : PolarLabelsPosition.Middle;
                slice.DataLabelsSize = host.Theme.Sized(12);
                slice.DataLabelsPaint = TextPaint(isOutside
                    ? Parse(host.Theme.Foreground) ?? new SKColor(0x37, 0x41, 0x51)
                    : SKColor.Parse(BiTheme.TextOn(color.ToString())), host.Theme);
                slice.DataLabelsFormatter = _ => text;
            }
            slices[slice] = i;
        }

        var view = new PieChart { Series = slices.Keys.ToArray(), LegendPosition = LegendPosition.Right };
        view.Tooltip = new EasyBITooltip(view, host, points =>
            points.FirstOrDefault() is { } slice && slices.TryGetValue(slice.Context.Series, out var category) ? (category, [0]) : null);
        ApplyTheme(view, host.Theme);
        // Legend and donut hole adapt to the room the chart actually gets
        view.SizeChanged += (_, _) => FitPie(view, slices, visual, host.LegendPager);
        if (host.LegendPager is { } pager)
            pager.Changed += (_, _) => FitPie(view, slices, visual, pager);
        Interact(view, FindingStrategy.Automatic, host, point =>
            slices.TryGetValue(point.Context.Series, out var category) ? new CategorySelection(category) : null);
        if (visual.Type != VisualType.Donut) return view;

        var total = source.Points.Select(p => p.Value).OfType<double>().Sum();
        var label = new ChartCenterLabel(view, () =>
            view.CoreChart is { DrawMarginSize: { Width: > 0 } size, DrawMarginLocation: var location }
                ? new Rect(location.X, location.Y, size.Width, size.Height)
                : null,
            ValueFormatter.Format(total, source.Format), source.Name, host.Theme.FontScale);
        // LiveCharts2 measures the pie after WPF's layout
        view.UpdateFinished += _ => view.Dispatcher.InvokeAsync(label.Place);
        return label;
    }

    /// <summary>
    /// LiveCharts2's tooltip replaced by EasyBI's (<see cref="ChartTooltipHost"/>): <c>locate</c> turns the points found
    /// under the pointer into the hovered category and series, whose content the host gives.
    /// </summary>
    private sealed class EasyBITooltip(FrameworkElement view, IVisualHost host, Func<IReadOnlyList<ChartPoint>, (int Category, IReadOnlyList<int> Series)?> locate)
        : LiveChartsCore.Kernel.Sketches.IChartTooltip
    {
        private readonly ChartTooltipHost _host = new(view);

        public void Show(IEnumerable<ChartPoint> foundPoints, Chart chart) =>
            _host.Show(locate([.. foundPoints]) is { } at ? host.TooltipFor(at.Category, at.Series) : null);

        public void Hide(Chart chart) => _host.Hide();
    }

    /// <summary>
    /// Reports the clicked point. LiveCharts2 ignores a click made with a modifier key held down, so a Ctrl+click
    /// (adding to the selection) looks for the point itself.
    /// </summary>
    /// <summary>
    /// A click on a point selects its element (<see cref="IVisualHost.Select"/>), a right click opens the menu for it
    /// (<see cref="IVisualHost.OpenMenu"/>); <paramref name="locate"/> gives the element of a point (null for none).
    /// </summary>
    private static void Interact<TView>(TView view, FindingStrategy strategy, IVisualHost host, Func<ChartPoint, DataSelection?> locate)
        where TView : Control, LiveChartsCore.Kernel.Sketches.IChartView
    {
        if (host.CanSelect)
        {
            view.Cursor = System.Windows.Input.Cursors.Hand;
            OnPointClicked(view, strategy, point =>
            {
                if (locate(point) is { } element) host.Select(element);
            });
        }
        if (host.HasMenu)
        {
            view.MouseRightButtonUp += (_, e) =>
            {
                var position = e.GetPosition(view);
                var point = Nearest(view.GetPointsAt(new LvcPointD(position.X, position.Y), strategy), strategy, position);
                host.OpenMenu(point is null ? null : locate(point));
                e.Handled = true;
            };
        }
    }

    /// <summary>
    /// The point the user means among those found under the pointer, of which LiveCharts2 gives one per series, in the order
    /// of the series. Points free on both axes can cover each other: the closest one. Found by their place on the
    /// horizontal axis, those of different series can be different categories (a series without a value for a date close
    /// to others): the first one of the closest category. Otherwise the first one.
    /// </summary>
    internal static ChartPoint? Nearest(IEnumerable<ChartPoint> found, FindingStrategy strategy, Point pointer)
    {
        ChartPoint[] points = [.. found];
        if (strategy == FindingStrategy.ExactMatchTakeClosest)
            return points.OrderBy(p => p.Context.HoverArea?.DistanceTo(new LvcPoint((float)pointer.X, (float)pointer.Y), strategy) ?? double.MaxValue).FirstOrDefault();
        if (strategy != FindingStrategy.CompareOnlyXTakeClosest) return points.FirstOrDefault();
        var closest = points.OrderBy(p => p.Context.HoverArea is LiveChartsCore.Kernel.Drawing.RectangleHoverArea area ? Math.Abs(area.X + area.Width / 2 - pointer.X) : double.MaxValue).FirstOrDefault();
        return points.FirstOrDefault(p => p.Index == closest!.Index);
    }

    private static void OnPointClicked<TView>(TView view, FindingStrategy strategy, Action<ChartPoint> clicked)
        where TView : Control, LiveChartsCore.Kernel.Sketches.IChartView
    {
        view.DataPointerDown += (_, points) =>
        {
            // A right click opens the menu: it does not select
            if (System.Windows.Input.Mouse.RightButton == System.Windows.Input.MouseButtonState.Pressed) return;
            if (Nearest(points ?? [], strategy, System.Windows.Input.Mouse.GetPosition(view)) is { } point) clicked(point);
        };
        view.MouseLeftButtonDown += (_, e) =>
        {
            if (System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.None) return;
            var position = e.GetPosition(view);
            if (Nearest(view.GetPointsAt(new LvcPointD(position.X, position.Y), strategy), strategy, position) is { } point) clicked(point);
        };
    }

    // The slices and their categories: the legend's entries
    private static void FitPie(PieChart view, IReadOnlyDictionary<ISeries, int> slices, VisualDescription visual, LegendPager? pager)
    {
        if (view.ActualWidth <= 0) return;
        var fit = ChartFitting.Pie(visual, view.ActualWidth, view.ActualHeight, fontScale: view.LegendTextSize / LegendTextSize);
        var legend = Position(fit.Legend);
        if (view.LegendPosition != legend) view.LegendPosition = legend;
        var shown = ChartFitting.LegendEntries(fit, pager);
        foreach (var (slice, category) in slices)
            if (slice.IsVisibleAtLegend != shown(category)) slice.IsVisibleAtLegend = shown(category);
        foreach (var slice in slices.Keys.OfType<PieSeries<double>>())
            if (Math.Abs(slice.InnerRadius - fit.InnerRadius) > 1) slice.InnerRadius = fit.InnerRadius;
    }

    private static SKColor Color(BiTheme theme, int index) => SKColor.Parse(theme.ColorAt(index));
}
