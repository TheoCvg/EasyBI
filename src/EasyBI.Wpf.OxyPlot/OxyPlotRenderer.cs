using System.Windows;
using OxyPlot;
using OxyPlot.Annotations;
using OxyPlot.Axes;
using OxyPlot.Legends;
using OxyPlot.Series;
using OxyPlot.Wpf;

namespace EasyBI.Wpf.Renderers;

/// <summary>OxyPlot connector: translates a <see cref="VisualDescription"/> into a PlotModel.</summary>
public sealed class OxyPlotRenderer : IVisualRenderer
{
    public string Name => "OxyPlot";

    public RendererCapabilities Capabilities { get; } = new(new HashSet<VisualType>
    {
        VisualType.Bar, VisualType.StackedBar, VisualType.Line, VisualType.Area, VisualType.Scatter, VisualType.Pie, VisualType.Donut, VisualType.Waterfall,
    })
    {
        Features = [FormatFeature.Axes, FormatFeature.DataLabels, FormatFeature.Colors],
    };

    public FrameworkElement Render(VisualDescription visual, IVisualHost host)
    {
        var model = visual.Type switch
        {
            var type when type.IsCircular() => BuildPie(visual, host),
            var type when type == VisualType.Waterfall => BuildWaterfall(visual, host),
            var type when type.IsCartesian() => BuildCartesian(visual, host),
            _ => throw new NotSupportedException($"OxyPlotRenderer does not support '{visual.Type}'."),
        };
        model.PlotAreaBorderThickness = new OxyThickness(0);
        ApplyTheme(model, host.Theme);
        var view = new PlotView { Model = model, Background = System.Windows.Media.Brushes.Transparent };
        // Legend, labels and axis title adapt to the room the chart actually gets
        view.SizeChanged += (_, _) => Fit(view, model, visual, host.LegendPager);
        // The host's pager turns the pages of the legend
        if (host.LegendPager is { } pager) pager.Changed += (_, _) => Fit(view, model, visual, pager);
        view.Controller = Controller(visual, model, host);
        // A right click opens the menu for the element under the pointer
        if (host.HasMenu)
            view.PreviewMouseRightButtonUp += (_, e) =>
            {
                var pointer = e.GetPosition(view);
                host.OpenMenu(HitTest(visual, model, new ScreenPoint(pointer.X, pointer.Y)));
                e.Handled = true;
            };
        // EasyBI's tooltip over the element under the pointer, instead of OxyPlot's tracker
        var tooltip = new ChartTooltipHost(view);
        view.MouseMove += (_, e) =>
        {
            var pointer = e.GetPosition(view);
            tooltip.Show(HitTest(visual, model, new ScreenPoint(pointer.X, pointer.Y), withTotal: true) is CategorySelection hovered
                ? host.TooltipFor(hovered.Category, [hovered.Series ?? 0])
                : null);
        };
        if (visual.Type != VisualType.Donut) return view;

        // A donut shows its total in its hole, the middle of the plot area
        var source = visual.Series[0];
        return new ChartCenterLabel(view, () => model.PlotArea is { Width: > 0, Height: > 0 } area
                ? new Rect(area.Left, area.Top, area.Width, area.Height)
                : null,
            ValueFormatter.Format(source.Points.Select(p => p.Value).OfType<double>().Sum(), source.Format), source.Name, host.Theme.FontScale);
    }

    private static void Fit(PlotView view, PlotModel model, VisualDescription visual, LegendPager? pager)
    {
        if (view.ActualWidth <= 0) return;
        var changed = visual.Type.IsCircular()
            ? FitPie(model, ChartFitting.Pie(visual, view.ActualWidth, view.ActualHeight, fontScale: FontScale(model)))
            : FitCartesian(model, visual, view.ActualWidth, view.ActualHeight, pager);
        // Only redraw when something changed: SizeChanged fires continuously while a dashboard cell is resized
        if (changed) model.InvalidatePlot(false);
    }

    /// <summary>The size of OxyPlot's legend entries (its default font), for the pages of a legend.</summary>
    private static readonly LegendMetrics LegendSize = new(EntryHeight: 20, CharWidth: 7, EntryWidth: 40);

    private const double GroupRowHeight = 24;

    // The size of the texts of a chart, once it has its theme (12 is OxyPlot's own)
    private static double FontScale(PlotModel model) => model.DefaultFontSize / 12;

    private static bool FitCartesian(PlotModel model, VisualDescription visual, double width, double height, LegendPager? pager)
    {
        // Several axis fields: the category labels are the innermost field's, each group axis below takes a row
        var groupAxes = model.Axes.OfType<GroupAxis>().OrderBy(a => a.PositionTier).ToArray();
        var x = visual.X!;
        var levels = x.Levels;
        var fit = ChartFitting.Cartesian(visual, width, height - groupAxes.Length * GroupRowHeight * FontScale(model), LegendSize, FontScale(model));

        var changed = FitLegend(model, visual, fit, pager);
        foreach (var label in model.Annotations.OfType<DataLabel>()) changed |= label.Fit(fit.DataLabelStep);
        for (var i = 0; i < visual.Y.Count; i++)
        {
            var values = model.Axes.First(a => a.Key == (i == 0 ? PrimaryAxisKey : SecondaryAxisKey));
            var name = fit.ShowValueAxisTitles ? visual.Y[i].Caption : null;
            if (values.Title != name) (values.Title, changed) = (name, true);
        }
        if (model.Axes.First(a => a.Key == CategoryAxisKey) is ScaleAxis scale)
        {
            // Its labels are dates or numbers of the scale, as many as fit
            if (scale.PlotWidth != fit.PlotWidth) (scale.PlotWidth, changed) = (fit.PlotWidth, true);
            var caption = fit.ShowAxisTitles ? x.Caption : null;
            if (scale.Title != caption) (scale.Title, changed) = (caption, true);
            return changed;
        }
        var axis = (CategoryAxis)model.Axes.First(a => a.Key == CategoryAxisKey);
        if (axis.Angle != fit.LabelRotation) (axis.Angle, changed) = (fit.LabelRotation, true);
        if (axis.MajorStep != fit.LabelStep) (axis.MajorStep, changed) = (fit.LabelStep, true);
        // Long labels shortened to their room (tooltips keep the whole category)
        var texts = (levels?.Labels ?? x.Categories).Select(c => ChartFitting.Shorten(c, fit)).ToList();
        if (!axis.Labels.SequenceEqual(texts))
        {
            axis.Labels.Clear();
            axis.Labels.AddRange(texts);
            changed = true;
        }
        if (levels is not null)
        {
            // Fewer than two labels a group would repeat one name: the groups' labels say enough
            var hidden = x.IsHidden || (double)levels.Labels.Count / levels.Groups[0].Count / fit.LabelStep < 2;
            if ((axis.LabelFormatter is not null) != hidden) (axis.LabelFormatter, changed) = (hidden ? _ => "" : null, true);
            // Every n-th group label when the groups are too narrow for them
            var perCategory = Math.Max(1, width - 80) / Math.Max(1, x.Categories.Count);
            foreach (var groups in groupAxes)
                changed |= groups.Fit(perCategory);
        }
        // The axis title goes below everything: under the outermost group axis
        var title = fit.ShowAxisTitles ? x.Caption : null;
        var titled = groupAxes.LastOrDefault() ?? (Axis)axis;
        foreach (var bottom in groupAxes.Cast<Axis>().Append(axis))
        {
            var name = bottom == titled ? title : null;
            if (bottom.Title != name) (bottom.Title, changed) = (name, true);
        }
        return changed;
    }

    private static bool FitLegend(PlotModel model, VisualDescription visual, ChartFit fit, LegendPager? pager)
    {
        var changed = false;
        var visible = fit.Legend != ChartLegend.Hidden;
        if (model.IsLegendVisible != visible) (model.IsLegendVisible, changed) = (visible, true);
        if (visible && model.Legends.FirstOrDefault() is { } legend)
        {
            var position = fit.Legend switch
            {
                ChartLegend.Bottom => LegendPosition.BottomCenter,
                ChartLegend.Top => LegendPosition.TopCenter,
                ChartLegend.Left => LegendPosition.LeftTop,
                _ => LegendPosition.RightTop,
            };
            if (legend.LegendPosition != position)
            {
                legend.LegendPosition = position;
                legend.LegendOrientation = fit.Legend is ChartLegend.Bottom or ChartLegend.Top ? LegendOrientation.Horizontal : LegendOrientation.Vertical;
                changed = true;
            }
        }
        // The legend keeps OxyPlot's look: only the series of the page show in it (the model's first series are the chart's)
        var shown = ChartFitting.LegendEntries(fit, pager);
        for (var i = 0; i < visual.Series.Count && i < model.Series.Count; i++)
            if (model.Series[i].RenderInLegend != shown(i)) (model.Series[i].RenderInLegend, changed) = (shown(i), true);
        return changed;
    }

    /// <summary>
    /// OxyPlot draws the category names around the pie instead of in a legend: they are dropped when the fit has no
    /// room for a legend. The donut hole is relative to the pie, so it already keeps its proportions.
    /// </summary>
    private static bool FitPie(PlotModel model, ChartFit fit)
    {
        var pie = (PieSeries)model.Series[0];
        var format = fit.Legend == ChartLegend.Hidden ? null : PieOutsideLabelFormat;
        if (pie.OutsideLabelFormat == format) return false;
        pie.OutsideLabelFormat = format;
        (pie.TickHorizontalLength, pie.TickRadialLength) = format is null ? (0, 0) : (8, 6);
        return true;
    }

    /// <summary>
    /// Left click selects the element that was hit (OxyPlot's tracker gives way to EasyBI's tooltip). A binding only
    /// applies to its own modifier keys: Ctrl+click (adding to the selection) is bound too.
    /// </summary>
    private static PlotController Controller(VisualDescription visual, PlotModel model, IVisualHost host)
    {
        var controller = new PlotController();
        controller.UnbindMouseDown(OxyMouseButton.Left);
        // The right button opens the menu rather than panning
        if (host.HasMenu) controller.UnbindMouseDown(OxyMouseButton.Right);
        if (!host.CanSelect) return controller;
        var click = new DelegatePlotCommand<OxyMouseDownEventArgs>((_, _, args) =>
        {
            if (HitTest(visual, model, args.Position) is { } selection) host.Select(selection);
        });
        controller.BindMouseDown(OxyMouseButton.Left, click);
        controller.BindMouseDown(OxyMouseButton.Left, OxyModifierKeys.Control, click);
        return controller;
    }

    // The element under the pointer; a waterfall's total (its last item) is no category to select, but has a tooltip
    private static DataSelection? HitTest(VisualDescription visual, PlotModel model, ScreenPoint position, bool withTotal = false)
    {
        const double tolerance = 12;
        // Points can be close to each other, whatever their series: the closest one to the pointer
        (DataSelection Point, double Distance)? closest = null;
        for (var s = 0; s < model.Series.Count; s++)
        {
            if (model.Series[s] is ScatterSeries { XAxis: not null, YAxis: not null } scatter)
            {
                // Each point with its own size: a large one is still under the pointer when the center of a small one is closer
                foreach (var point in scatter.Points)
                    if (point.Tag is int category)
                        Closer(category, Math.Max(tolerance, double.IsNaN(point.Size) ? 0 : point.Size), scatter.Transform(point.X, point.Y));
                continue;
            }
            var hit = model.Series[s].GetNearestPoint(position, false);
            if (hit is null) continue;
            switch (model.Series[s])
            {
                case PieSeries pie when hit.Item is PieSlice slice && pie.Tag is int[] categories:
                    return new CategorySelection(categories[pie.Slices.IndexOf(slice)]);
                case BarSeries or RectangleBarSeries:
                    return closest?.Point ?? new CategorySelection((int)hit.Index, s);
                // A step of a waterfall; its total (the last item) is no category
                case IntervalBarSeries steps when withTotal || (int)hit.Index < steps.Items.Count - 1:
                    return new CategorySelection((int)hit.Index);
                case LineSeries:
                    Closer(CategoryAt(visual.Series[s], hit.DataPoint.X), tolerance, hit.Position);
                    break;
            }

            void Closer(int category, double reach, ScreenPoint center)
            {
                var distance = center.DistanceTo(position);
                if (distance <= reach && !(distance >= closest?.Distance)) closest = (new CategorySelection(category, s), distance);
            }
        }
        return closest?.Point;

        static int CategoryAt(SeriesDescription source, double x)
        {
            var index = source.Points.Select((p, i) => (p.X, i)).Where(p => p.X == x).Select(p => p.i).DefaultIfEmpty(-1).First();
            return index >= 0 ? index : (int)Math.Round(x);
        }
    }

    /// <summary>The part of an axis left free at its ends for points with a size.</summary>
    private const double PointPadding = 0.12;

    private const string CategoryAxisKey = "categories";
    private const string PrimaryAxisKey = "values";
    private const string SecondaryAxisKey = "values2";

    /// <summary>
    /// Bars, stacked bars, lines, areas and points in one chart: each series is drawn with its own
    /// <see cref="SeriesDescription.Type"/>, against the left axis or, for <see cref="SeriesDescription.SecondaryAxis"/>, the right one.
    /// </summary>
    private static PlotModel BuildCartesian(VisualDescription visual, IVisualHost host)
    {
        var x = visual.X!;
        var model = new PlotModel();

        var bars = new BarLayout(visual);
        if (x.Kind != AxisKind.Category)
        {
            model.Axes.Add(Styled(new ScaleAxis(visual, bars.Width) { Title = x.Caption, AxisTitleDistance = 10, Key = CategoryAxisKey }, x));
            Draw(model, visual, host, bars);
            return model;
        }

        var categoryAxis = new CategoryAxis
        {
            Position = AxisPosition.Bottom,
            Title = x.Caption,
            AxisTitleDistance = 10,
            Key = CategoryAxisKey,
        };
        if (visual.Size is not null && x.Levels is null)
            (categoryAxis.Minimum, categoryAxis.Maximum) = (-0.5 - x.Categories.Count * PointPadding / 2, x.Categories.Count - 0.5 + x.Categories.Count * PointPadding / 2);
        // Several axis fields: the innermost one's values under the categories, each outer one once under its groups
        var levels = x.Levels;
        categoryAxis.Labels.AddRange(levels?.Labels ?? x.Categories);
        model.Axes.Add(Styled(categoryAxis, x));
        if (levels is not null)
        {
            // The labels of the outer fields go with the others
            for (var level = 0; level < levels.Groups.Count && !x.IsHidden; level++)
                model.Axes.Add(new GroupAxis(levels.Groups[level], x.Categories.Count) { PositionTier = level + 1, Key = $"groups{level}" });
            foreach (var group in levels.Groups[^1].Skip(1))
                model.Annotations.Add(new LineAnnotation
                {
                    Type = LineAnnotationType.Vertical,
                    X = group.First - 0.5,
                    XAxisKey = CategoryAxisKey,
                    Color = OxyColor.Parse(host.Theme.GridLine ?? "#D1D5DB"),
                    LineStyle = LineStyle.Solid,
                    StrokeThickness = 1,
                    Layer = AnnotationLayer.BelowSeries,
                });
        }
        Draw(model, visual, host, bars);
        return model;
    }

    // What stands on the horizontal axis, whatever its kind
    private static void Draw(PlotModel model, VisualDescription visual, IVisualHost host, BarLayout bars)
    {
        for (var i = 0; i < visual.Y.Count; i++)
        {
            var axis = ValueAxis(visual.Y[i], secondary: i > 0);
            if (visual.Series.Any(s => s.LabelPosition is not null and not DataLabelPosition.Center)) MakeRoomForLabels(axis);
            // OxyPlot cuts the points at the edges of the plot: the large ones need room
            if (visual.Size is not null) axis.MinimumPadding = axis.MaximumPadding = PointPadding;
            model.Axes.Add(axis);
        }

        for (var i = 0; i < visual.Series.Count; i++)
        {
            model.Series.Add(CreateSeries(visual, host, i, bars));
            AddLabels(model, visual, host, i, bars);
        }
        foreach (var band in visual.Bands)
            model.Annotations.Add(Zone(band, host.Theme));
        foreach (var outline in visual.Outlines)
            model.Annotations.Add(Frame(outline, bars, host.Theme));

        // Shown or not by the fit: a visual can ask for the legend of a single series
        model.Legends.Add(new Legend { LegendPosition = LegendPosition.RightTop, LegendPlacement = LegendPlacement.Outside });
    }

    /// <summary>
    /// Where the bars of a chart stand: each category shares its room between its bar groups (each stack is one group, each
    /// other bar series one too), as OxyPlot does on a category axis, a gap as wide as one bar on each side.
    /// </summary>
    private sealed class BarLayout(VisualDescription visual)
    {
        private readonly List<string> _groups = [.. visual.Series
            .Select((s, i) => (Series: s, Index: i))
            .Where(s => s.Series.Type == VisualType.Bar || s.Series.Type == VisualType.StackedBar).Select(s => GroupOf(s.Series, s.Index)).Distinct()];

        /// <summary>The room of a category along the axis: 1 on categories.</summary>
        public double Width { get; } = ChartFitting.CategoryWidth(visual);

        /// <summary>Whether bars stand against each of the two value axes.</summary>
        public bool HasBothAxes { get; } = visual.Series
            .Where(s => s.Type == VisualType.Bar || s.Type == VisualType.StackedBar).Select(s => s.SecondaryAxis).Distinct().Count() == 2;

        // By its place: two series may have the same name
        public static string GroupOf(SeriesDescription series, int index) =>
            series.Type == VisualType.StackedBar ? StackOf(series.SecondaryAxis) : $"bar{index}";

        public static string StackOf(bool secondary) => secondary ? "stack2" : "stack";

        public (double Left, double Right) Of(string group, int category)
        {
            const double gapWidth = 1; // of OxyPlot's category axis
            var center = visual.Series[0].Points[category].X ?? category;
            var width = Width / (1 + gapWidth) / Math.Max(1, _groups.Count);
            var left = center - Width * 0.5 / (1 + gapWidth) + _groups.IndexOf(group) * width;
            return (left, left + width);
        }
    }

    /// <summary>
    /// A horizontal axis of numbers or dates: dates have their labels at round ones (the first of a month, of a year...), as
    /// many as fit.
    /// </summary>
    private sealed class ScaleAxis : LinearAxis
    {
        private readonly AxisDescription _axis;
        private IReadOnlyList<AxisTick> _ticks = [];

        public ScaleAxis(VisualDescription visual, double categoryWidth)
        {
            _axis = visual.X!;
            Position = AxisPosition.Bottom;
            var hasBars = visual.Series.Any(s => s.Type == VisualType.Bar || s.Type == VisualType.StackedBar);
            var positions = visual.Series.SelectMany(s => s.Points).Select(p => p.X).OfType<double>().ToList();
            // The bars at both ends show whole
            if (hasBars && positions.Count > 0) (Minimum, Maximum) = (positions.Min() - categoryWidth / 2, positions.Max() + categoryWidth / 2);
            else MinimumPadding = MaximumPadding = visual.Size is null ? 0.03 : PointPadding;
            if (_axis.Minimum is { } first) Minimum = first;
            if (_axis.Maximum is { } last) Maximum = last;
            // The numbers of a measure keep OxyPlot's own places
            LabelFormatter = value => _axis.MeasureKey is null
                ? ChartFitting.LabelAt(_ticks, value)
                : ValueFormatter.Format(value, _axis.Format);
        }

        public double PlotWidth { get; set; } = 600;

        public override void GetTickValues(out IList<double> majorLabelValues, out IList<double> majorTickValues, out IList<double> minorTickValues)
        {
            base.GetTickValues(out majorLabelValues, out majorTickValues, out minorTickValues);
            if (_axis.MeasureKey is not null) return;
            _ticks = ChartFitting.ScaleTicks(_axis, ActualMinimum, ActualMaximum, PlotWidth);
            majorLabelValues = [.. _ticks.Select(t => t.Position)];
            majorTickValues = [.. majorLabelValues];
            minorTickValues = [];
        }
    }

    /// <summary>
    /// An axis below the category axis for an outer axis field: its value once at the center of each group of categories
    /// sharing it (every n-th group when they are too narrow for their labels), on the category axis' scale.
    /// </summary>
    private sealed class GroupAxis : LinearAxis
    {
        private readonly IReadOnlyList<CategoryGroup> _groups;
        private int _step = 1;

        public GroupAxis(IReadOnlyList<CategoryGroup> groups, int categories)
        {
            _groups = groups;
            Position = AxisPosition.Bottom;
            Minimum = -0.5;
            Maximum = categories - 0.5;
            IsZoomEnabled = false;
            IsPanEnabled = false;
            TickStyle = TickStyle.None;
            AxislineStyle = LineStyle.None;
            LabelFormatter = value => _groups.FirstOrDefault(g => Math.Abs(g.Center - value) < 0.01)?.Label ?? "";
        }

        /// <summary>Shows every n-th group label so that they do not overlap; true when that changed.</summary>
        public bool Fit(double perCategory)
        {
            var widest = _groups.Max(g => g.Label.Length) * 7.0 + 16;
            var narrowest = _groups.Average(g => g.Count) * perCategory;
            var step = Math.Max(1, (int)Math.Ceiling(widest / Math.Max(1, narrowest)));
            if (step == _step) return false;
            _step = step;
            return true;
        }

        public override void GetTickValues(out IList<double> majorLabelValues, out IList<double> majorTickValues, out IList<double> minorTickValues)
        {
            majorLabelValues = [.. _groups.Where((_, i) => i % _step == 0).Select(g => g.Center)];
            majorTickValues = [];
            minorTickValues = [];
        }
    }

    private static LinearAxis ValueAxis(AxisDescription axis, bool secondary)
    {
        var (minimum, maximum, format) = (axis.Minimum, axis.Maximum, axis.Format);
        return Styled(new LinearAxis
        {
            Position = secondary ? AxisPosition.Right : AxisPosition.Left,
            Key = secondary ? SecondaryAxisKey : PrimaryAxisKey,
            LabelFormatter = value => ValueFormatter.Format(value, format),
            Title = axis.Caption,
            AxisTitleDistance = 10,
            Minimum = minimum ?? double.NaN,
            Maximum = maximum ?? double.NaN,
            MinimumPadding = minimum is null ? 0.05 : 0,
            MaximumPadding = maximum is null ? 0.08 : 0,
        }, axis);
    }

    // Past the ends of the data, but for an end that is set
    private static void MakeRoomForLabels(LinearAxis axis)
    {
        if (double.IsNaN(axis.Minimum)) axis.MinimumPadding = Math.Max(axis.MinimumPadding, 0.15);
        if (double.IsNaN(axis.Maximum)) axis.MaximumPadding = Math.Max(axis.MaximumPadding, 0.15);
    }

    // An axis hidden still draws its grid lines, which OxyPlot would leave out with IsAxisVisible
    private static TAxis Styled<TAxis>(TAxis axis, AxisDescription description) where TAxis : Axis
    {
        axis.MajorGridlineStyle = description.HasGridLines ? LineStyle.Solid : LineStyle.None;
        if (!description.IsHidden) return axis;
        axis.LabelFormatter = _ => "";
        axis.TickStyle = TickStyle.None;
        axis.AxisTickToLabelDistance = 0;
        axis.AxisTitleDistance = 0;
        return axis;
    }

    /// <summary>
    /// The value of a point as the visual writes it, the same way on every series: OxyPlot's own labels know one format for a whole
    /// series, and have none for some of them.
    /// </summary>
    private sealed class DataLabel(string label, int category) : TextAnnotation
    {
        /// <summary>Writes the labels of every n-th category only; true when that changed.</summary>
        public bool Fit(int step)
        {
            var text = category % step == 0 ? label : "";
            if (Text == text) return false;
            Text = text;
            return true;
        }
    }

    private static void AddLabels(PlotModel model, VisualDescription visual, IVisualHost host, int index, BarLayout layout)
    {
        var source = visual.Series[index];
        if (source.LabelPosition is not { } position) return;
        var isBar = source.Type == VisualType.Bar || source.Type == VisualType.StackedBar;
        for (var category = 0; category < source.Points.Count; category++)
        {
            var point = source.Points[category];
            if (point is not { Label: { } label, Value: { } value }) continue;
            var x = point.X ?? category;
            var start = 0d;
            if (isBar)
            {
                var (left, right) = layout.Of(BarLayout.GroupOf(source, index), category);
                x = (left + right) / 2;
                if (source.Type == VisualType.StackedBar) start = StackStart(visual, index, category);
            }
            var fill = host.Theme.ColorOf(point.Color) ?? host.Theme.ColorOf(source, index);
            model.Annotations.Add(Label(label, category, x, (start, start + value), isBar ? position : PointPosition(position), isBar ? 3 : 6,
                isBar && position != DataLabelPosition.OutsideEnd ? OxyColor.Parse(BiTheme.TextOn(fill)) : TextColor(host.Theme),
                source.SecondaryAxis ? SecondaryAxisKey : PrimaryAxisKey, isBar));
        }
    }

    // A point has no inside: what a bar writes there goes under it
    private static DataLabelPosition PointPosition(DataLabelPosition position) =>
        position == DataLabelPosition.InsideBase ? DataLabelPosition.InsideEnd : position;

    // span is where the bar starts and ends, hasDirection whether it goes up or down: a point does not, whatever its sign
    private static DataLabel Label(string text, int category, double x, (double Start, double End) span, DataLabelPosition position, double distance,
        OxyColor color, string axis, bool hasDirection)
    {
        var isUp = !hasDirection || span.End >= span.Start;
        // Over the place it is written at, or under it
        var isOver = position == DataLabelPosition.InsideEnd ? !isUp : isUp;
        var isCentered = position == DataLabelPosition.Center;
        return new DataLabel(text, category)
        {
            Text = text,
            TextPosition = new DataPoint(x, position switch
            {
                DataLabelPosition.Center when hasDirection => (span.Start + span.End) / 2,
                DataLabelPosition.InsideBase => span.Start,
                _ => span.End,
            }),
            TextVerticalAlignment = isCentered ? global::OxyPlot.VerticalAlignment.Middle : isOver ? global::OxyPlot.VerticalAlignment.Bottom : global::OxyPlot.VerticalAlignment.Top,
            TextHorizontalAlignment = global::OxyPlot.HorizontalAlignment.Center,
            Offset = new ScreenVector(0, isCentered ? 0 : isOver ? -distance : distance),
            TextColor = color,
            Stroke = OxyColors.Transparent,
            StrokeThickness = 0,
            Padding = new OxyThickness(0),
            XAxisKey = CategoryAxisKey,
            YAxisKey = axis,
        };
    }

    private static OxyColor TextColor(BiTheme theme) => Parse(theme.Foreground) ?? OxyColor.FromRgb(0x37, 0x41, 0x51);

    /// <summary>
    /// The series in its color. With a highlight (cross-filtering), the bars left out of it are faded; OxyPlot has
    /// no color per point for lines and points, so a series is faded when none of its points is highlighted.
    /// </summary>
    /// <summary>
    /// The zone of a rule shown on the chart (<see cref="ChartBand"/>): a translucent band across the chart between
    /// its values, an open end reaching the edge of the value axis, with the rule's condition as text.
    /// </summary>
    private static RectangleAnnotation Zone(ChartBand band, BiTheme theme)
    {
        var color = OxyColor.Parse(theme.ColorOf(band.Color));
        var zone = new RectangleAnnotation
        {
            XAxisKey = CategoryAxisKey,
            YAxisKey = band.SecondaryAxis ? SecondaryAxisKey : PrimaryAxisKey,
            Fill = OxyColor.FromAColor(0x26, color),
            Stroke = OxyColor.FromAColor(0x99, color),
            StrokeThickness = 1,
            Text = band.Label,
            TextColor = Parse(theme.MutedForeground) ?? color,
            TextHorizontalAlignment = global::OxyPlot.HorizontalAlignment.Left,
            Layer = AnnotationLayer.BelowSeries,
        };
        if (band.From is { } from) zone.MinimumY = from;
        if (band.To is { } to) zone.MaximumY = to;
        return zone;
    }

    /// <summary>
    /// The frame of a stack a rule or a scale picks out (<see cref="StackOutline"/>), over the stack's bar.
    /// </summary>
    private static RectangleAnnotation Frame(StackOutline outline, BarLayout bars, BiTheme theme)
    {
        var (left, right) = bars.Of(BarLayout.StackOf(outline.SecondaryAxis), outline.Category);
        return new RectangleAnnotation
        {
            XAxisKey = CategoryAxisKey,
            YAxisKey = outline.SecondaryAxis ? SecondaryAxisKey : PrimaryAxisKey,
            MinimumX = left,
            MaximumX = right,
            MinimumY = 0,
            MaximumY = outline.Top,
            Fill = OxyColors.Transparent,
            Stroke = OxyColor.Parse(theme.ColorOf(outline.Color)),
            StrokeThickness = 3,
            Layer = AnnotationLayer.AboveSeries,
        };
    }

    private static Series CreateSeries(VisualDescription visual, IVisualHost host, int index, BarLayout layout)
    {
        var source = visual.Series[index];
        var own = OxyColor.Parse(host.Theme.ColorOf(source, index));
        var color = host.Highlight.IsEmphasized(index) ? own : Dim(own);
        var valueAxis = source.SecondaryAxis ? SecondaryAxisKey : PrimaryAxisKey;
        var valueFormat = "{4:" + (source.Format ?? "#,##0.##") + "}";
        switch (source.Type)
        {
            case var type when type == VisualType.Line || type == VisualType.Area:
                var line = source.Type == VisualType.Area
                    ? new AreaSeries { Fill = OxyColor.FromAColor(0x55, color), Color2 = OxyColors.Transparent, ConstantY2 = 0 }
                    : new LineSeries { MarkerType = MarkerType.Circle, MarkerSize = 4, MarkerFill = color };
                line.Title = source.Name;
                line.Color = color;
                line.StrokeThickness = 3;
                line.XAxisKey = CategoryAxisKey;
                line.YAxisKey = valueAxis;
                line.TrackerFormatString = "{0}\n{2}: " + valueFormat;
                // DataPoint.Undefined = missing point: OxyPlot breaks the line.
                line.Points.AddRange(source.Points.Select((p, x) => p.Value is { } value ? new DataPoint(p.X ?? x, value) : DataPoint.Undefined));
                return line;

            case var type when type == VisualType.Scatter:
                var points = new ScatterSeries
                {
                    Title = source.Name,
                    MarkerType = MarkerType.Circle,
                    MarkerSize = 6,
                    // Large points cover each other: they let see through
                    MarkerFill = visual.Size is null ? color : OxyColor.FromAColor((byte)(color.A * 0xA0 / 0xFF), color),
                    XAxisKey = CategoryAxisKey,
                    YAxisKey = valueAxis,
                    TrackerFormatString = "{0}\n{2}: " + valueFormat,
                };
                points.Points.AddRange(source.Points
                    .Select((p, category) => (Point: p, Category: category))
                    .Where(p => p.Point.Value is not null)
                    .Select(p => new ScatterPoint(p.Point.X ?? p.Category, p.Point.Value!.Value,
                        ChartFitting.PointSize(visual.Size, p.Point.Size) / 2, tag: p.Category)));
                return points;

            // OxyPlot's bars only stand on categories, and those of one value axis cover those of the other: along a scale or against
            // both axes, they are rectangles
            case var _ when visual.X!.Kind != AxisKind.Category || layout.HasBothAxes:
                var columns = new RectangleBarSeries { Title = source.Name, FillColor = color, StrokeThickness = 0, XAxisKey = CategoryAxisKey, YAxisKey = valueAxis };
                for (var category = 0; category < source.Points.Count; category++)
                {
                    var bar = source.Points[category];
                    var (left, right) = layout.Of(BarLayout.GroupOf(source, index), category);
                    var start = source.Type == VisualType.StackedBar ? StackStart(visual, index, category) : 0;
                    columns.Items.Add(new RectangleBarItem(left, start, right, start + (bar.Value ?? 0)) { Color = BarColor(host, own, bar, index, category) });
                }
                return columns;

            default:
                // Since OxyPlot 2.1, BarSeries follows its axes: categories at the bottom = columns.
                var bars = new BarSeries
                {
                    Title = source.Name,
                    FillColor = color,
                    XAxisKey = valueAxis,
                    YAxisKey = CategoryAxisKey,
                    IsStacked = source.Type == VisualType.StackedBar,
                    // Series on the right axis stack separately from those on the left
                    StackGroup = source.SecondaryAxis ? SecondaryAxisKey : PrimaryAxisKey,
                    TrackerFormatString = "{0}\n{1}: {2:" + (source.Format ?? "#,##0.##") + "}",
                };
                bars.Items.AddRange(source.Points.Select((p, category) => new BarItem(p.Value ?? 0)
                {
                    Color = BarColor(host, own, p, index, category),
                }));
                return bars;
        }
    }

    // Where a segment of a stack starts: on the previous ones of its sign
    private static double StackStart(VisualDescription visual, int index, int category)
    {
        var source = visual.Series[index];
        var isNegative = source.Points[category].Value < 0;
        return visual.Series.Take(index)
            .Where(s => s.Type == VisualType.StackedBar && s.SecondaryAxis == source.SecondaryAxis)
            .Select(s => s.Points[category].Value ?? 0)
            .Where(v => v < 0 == isNegative)
            .Sum();
    }

    /// <summary>
    /// A waterfall: each step a bar from the running total before it to the one after it,
    /// increases in the theme's success color, decreases in its error color, the total in the first series color; a
    /// rule of the measure's format colors a step it matches, and the highlight fades the others.
    /// </summary>
    private static PlotModel BuildWaterfall(VisualDescription visual, IVisualHost host)
    {
        var source = visual.Series[0];
        var theme = host.Theme;
        var model = new PlotModel();
        var categoryAxis = new CategoryAxis { Position = AxisPosition.Bottom, Title = visual.X!.Caption, AxisTitleDistance = 10, Key = CategoryAxisKey };
        categoryAxis.Labels.AddRange(visual.X.Categories);
        model.Axes.Add(Styled(categoryAxis, visual.X));
        var values = ValueAxis(visual.Y[0], secondary: false);
        if (source.LabelPosition is not null) MakeRoomForLabels(values);
        model.Axes.Add(values);
        var bars = new IntervalBarSeries
        {
            Title = source.Name,
            XAxisKey = PrimaryAxisKey,
            YAxisKey = CategoryAxisKey,
            // OxyPlot's default label ("{2}") points past the values it gives a label: no labels
            LabelFormatString = null,
            StrokeThickness = 0,
        };
        for (var i = 0; i < source.Points.Count; i++)
        {
            var step = source.Points[i];
            var (start, end) = (step.Start ?? 0, step.End);
            var color = step.IsTotal ? Color(theme, 0)
                : theme.ColorOf(step.Color) is { } hex ? OxyColor.Parse(hex)
                : OxyColor.Parse(theme.Resolve(end < start ? ThemeColors.Error : ThemeColors.Success));
            if (!step.IsTotal && !host.Highlight.IsEmphasized(i, 0)) color = Dim(color);
            bars.Items.Add(new IntervalBarItem(Math.Min(start, end), Math.Max(start, end)) { Color = color });
            if (step.Label is { } label)
                model.Annotations.Add(Label(label, i, i, (Math.Min(start, end), Math.Max(start, end)), DataLabelPosition.OutsideEnd, 3, TextColor(theme), PrimaryAxisKey, hasDirection: true));
        }
        model.Series.Add(bars);
        return model;
    }

    private const string PieOutsideLabelFormat = "{1}";

    private static PlotModel BuildPie(VisualDescription visual, IVisualHost host)
    {
        var labels = visual.X!.Categories;
        var source = visual.Series[0];
        var pie = new LabelledPie
        {
            // A donut's hole; a pie is a full disc
            InnerDiameter = visual.Type == VisualType.Donut ? 0.5 : 0,
            StrokeThickness = 2,
            Stroke = OxyColors.White,
            InsideLabelPosition = 0.75,
            InsideLabelColor = OxyColors.White,
            InsideLabelFormat = "{2:0}%",
            OutsideLabelFormat = PieOutsideLabelFormat,
            AngleSpan = 360,
            StartAngle = -90,
            TrackerFormatString = "{1}: {2:" + (source.Format ?? "#,##0.##") + "}",
        };
        // The values the visual asks for replace the percentages
        if (source.LabelPosition is not null) pie.InsideLabelFormat = null;
        var isLabelledOutside = source.LabelPosition == DataLabelPosition.OutsideEnd;
        var categories = new List<int>();
        for (var i = 0; i < labels.Count; i++)
        {
            if (source.Points[i].Value is not { } value) continue;
            var fill = host.Theme.ColorOf(source.Points[i].Color) is { } formatted ? OxyColor.Parse(formatted) : Color(host.Theme, i);
            pie.Slices.Add(new PieSlice(isLabelledOutside ? $"{labels[i]}\n{source.Points[i].Label}" : labels[i], value) { Fill = host.Highlight.IsEmphasized(i, 0) ? fill : Dim(fill) });
            if (source is { LabelPosition: DataLabelPosition.Center }) pie.Labels.Add(source.Points[i].Label ?? "");
            categories.Add(i);
        }
        // Categories without a value have no slice: slice index → category index
        pie.Tag = categories.ToArray();
        var model = new PlotModel();
        model.Series.Add(pie);
        return model;
    }

    /// <summary>A pie writing a text in each slice: OxyPlot only knows one format for all of them, in the culture of the thread.</summary>
    private sealed class LabelledPie : PieSeries
    {
        /// <summary>The text of each slice; none for no text.</summary>
        public List<string> Labels { get; } = [];

        public override void Render(IRenderContext rc)
        {
            base.Render(rc);
            var total = Slices.Sum(s => s.Value);
            if (Labels.Count == 0 || total <= 0) return;
            var area = PlotModel.PlotArea;
            // As OxyPlot places its own
            var radius = Math.Min(area.Width, area.Height) / 2 * (InnerDiameter * (1 - InsideLabelPosition) + Diameter * InsideLabelPosition);
            var angle = StartAngle;
            foreach (var (slice, label) in Slices.Zip(Labels, (slice, label) => (slice, label)))
            {
                var span = slice.Value / total * AngleSpan;
                var middle = (angle + span / 2) * Math.PI / 180;
                angle += span;
                var size = rc.MeasureText(label, ActualFont, ActualFontSize, ActualFontWeight);
                // A thin slice has no room for it
                if (span < 180 && 2 * radius * Math.Sin(span * Math.PI / 360) < Math.Min(size.Width, size.Height * 1.5)) continue;
                rc.DrawText(new ScreenPoint(area.Center.X + radius * Math.Cos(middle), area.Center.Y + radius * Math.Sin(middle)), label,
                    OxyColor.Parse(BiTheme.TextOn(Hex(slice.ActualFillColor))), ActualFont, ActualFontSize, ActualFontWeight,
                    0, global::OxyPlot.HorizontalAlignment.Center, global::OxyPlot.VerticalAlignment.Middle);
            }
        }

        private static string Hex(OxyColor color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";
    }

    private static OxyColor Color(BiTheme theme, int index) => OxyColor.Parse(theme.ColorAt(index));

    // A bar: the color of its rule or scale (as LiveCharts2's conditional draw), else the series'; faded when left out of the highlight
    private static OxyColor BarColor(IVisualHost host, OxyColor own, PointDescription point, int series, int category)
    {
        var formatted = host.Theme.ColorOf(point.Color) is { } hex ? OxyColor.Parse(hex) : (OxyColor?)null;
        if (host.Highlight.IsEmphasized(category, series)) return formatted ?? OxyColors.Automatic;
        return Dim(formatted ?? own);
    }

    private static OxyColor Dim(OxyColor color) => OxyColor.FromAColor((byte)(color.A * SelectionFilters.DimmedOpacity), color);

    /// <summary>Text, axes, grid lines and slice borders in the theme's colors (EasyBI's light colors when it has none).</summary>
    private static void ApplyTheme(PlotModel model, BiTheme theme)
    {
        model.TextColor = TextColor(theme);
        if (!string.IsNullOrWhiteSpace(theme.FontFamily)) model.DefaultFont = theme.FontFamily;
        model.DefaultFontSize = theme.Sized(model.DefaultFontSize);
        foreach (var legend in model.Legends) legend.LegendFontSize = theme.Sized(double.IsNaN(legend.LegendFontSize) ? 12 : legend.LegendFontSize);
        var grid = Parse(theme.GridLine) ?? OxyColor.FromRgb(0xE5, 0xE7, 0xEB);
        foreach (var axis in model.Axes)
        {
            axis.MajorGridlineColor = grid;
            axis.TicklineColor = grid;
            axis.AxislineColor = grid;
            if (Parse(theme.MutedForeground) is { } labels) axis.TextColor = labels;
        }
        // Slices are separated by the color they are drawn on
        foreach (var pie in model.Series.OfType<PieSeries>())
            pie.Stroke = Parse(theme.Background) ?? OxyColors.White;
    }

    private static OxyColor? Parse(string? color) => color is null ? null : OxyColor.Parse(color);
}
