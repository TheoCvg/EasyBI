namespace EasyBI;

/// <summary>Applies the look of a visual (<see cref="VisualDefinition.Format"/>) to its chart: axes, colors, data labels.</summary>
internal static class VisualFormatting
{
    public static VisualDescription Apply(VisualDescription chart, VisualDefinition visual)
    {
        if (visual.Format is not { } format) return chart;
        if (format.Colors is { Count: > 0 } colors) chart = Colored(chart, visual, colors);
        if (format.DataLabels is { IsShown: true } labels)
            chart = chart with { Series = [.. chart.Series.Select(s => Labelled(s, visual.Type, labels))] };
        return chart with
        {
            X = chart.X is { } x ? Formatted(x, format.XAxis) : null,
            Y = [.. chart.Y.Select((axis, i) => Formatted(axis, i == 0 ? format.YAxis : format.SecondaryAxis))],
        };
    }

    private static AxisDescription Formatted(AxisDescription axis, AxisFormat? format)
    {
        if (format is null) return axis;
        // Dates and categories have no number to stop at
        var (minimum, maximum) = axis.Kind == AxisKind.Number ? (format.Minimum, format.Maximum) : (null, null);
        if (minimum >= maximum) (minimum, maximum) = (null, null);
        // The end the user leaves is the axis' own, unless it is on the wrong side of the other one
        var (start, end) = (minimum ?? axis.Minimum, maximum ?? axis.Maximum);
        if (start >= end) (start, end) = (minimum, maximum);
        return axis with
        {
            Caption = format.IsHidden == true || format.HideTitle == true ? null : string.IsNullOrWhiteSpace(format.Title) ? axis.Caption : format.Title,
            IsHidden = format.IsHidden == true,
            HasGridLines = format.ShowGridLines ?? axis.HasGridLines,
            Minimum = start,
            Maximum = end,
            Format = Readable(format.NumberFormat) ?? axis.Format,
        };
    }

    private static SeriesDescription Labelled(SeriesDescription series, VisualType visual, DataLabelFormat format)
    {
        var numbers = Readable(format.NumberFormat) ?? series.Format;
        return series with
        {
            LabelPosition = PositionOf(series.Type, visual, format.Position ?? DataLabelPosition.Auto),
            Points = [.. series.Points.Select(p => p.Value is { } value ? p with { Label = ValueFormatter.Format(value, numbers) } : p)],
        };
    }

    private static DataLabelPosition PositionOf(VisualType series, VisualType visual, DataLabelPosition asked)
    {
        // A step of a waterfall goes up or down: its value stands over it
        if (visual == VisualType.Waterfall) return DataLabelPosition.OutsideEnd;
        if (visual.IsCircular()) return asked == DataLabelPosition.OutsideEnd ? asked : DataLabelPosition.Center;
        if (series == VisualType.StackedBar)
            return asked switch
            {
                DataLabelPosition.Auto => DataLabelPosition.Center,
                // The next bar of the stack starts there
                DataLabelPosition.OutsideEnd => DataLabelPosition.InsideEnd,
                _ => asked,
            };
        return asked == DataLabelPosition.Auto ? DataLabelPosition.OutsideEnd : asked;
    }

    private static VisualDescription Colored(VisualDescription chart, VisualDefinition visual, IReadOnlyList<DataColor> colors)
    {
        // The colors of a waterfall are the direction of its steps
        if (visual.Type == VisualType.Waterfall) return chart;
        chart = chart with
        {
            Series = [.. chart.Series.Select(s => ColorOf(s, visual, colors) is { } color ? s with { Color = color } : s)],
        };
        if (!DataColor.ColorsCategories(visual)) return chart;

        var field = visual.Axis[0].Key;
        var byValue = new Dictionary<string, string>();
        foreach (var color in colors)
            if (color.Field == field && color.Value is { } value) byValue[value] = color.Color;
        if (byValue.Count == 0) return chart;
        ColorRef?[] categories = [.. chart.X!.CategoryValues.Select(v => byValue.TryGetValue(TextOf(v[0]), out var color) ? (ColorRef?)color : null)];
        return chart with
        {
            // A conditional format says something of the value: it wins
            Series = [.. chart.Series.Select(s => s with { Points = [.. s.Points.Select((p, i) => p.Color is null && categories[i] is { } color ? p with { Color = color } : p)] })],
        };
    }

    private static ColorRef? ColorOf(SeriesDescription series, VisualDefinition visual, IReadOnlyList<DataColor> colors)
    {
        if (visual.Legend is not { } legend)
            return colors.FirstOrDefault(c => c.Value is null && c.Field == series.MeasureKey)?.Color;
        var value = TextOf(series.LegendValue);
        var own = colors.Where(c => c.Field == legend.Key && c.Value == value).ToList();
        return (own.FirstOrDefault(c => c.Measure == series.MeasureKey) ?? own.FirstOrDefault(c => c.Measure is null))?.Color;
    }

    // A format the end user types: ignored while it cannot be read. That of a measure still fails, for the application to know
    private static string? Readable(string? format)
    {
        if (string.IsNullOrWhiteSpace(format)) return null;
        try
        {
            _ = ValueFormatter.Format(1.5, format);
            return format;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    // A value of a dimension as DataColor.Value writes it
    private static string TextOf(object? value) => InvariantValue.Format(value) ?? "";
}
