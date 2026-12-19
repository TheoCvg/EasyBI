namespace EasyBI;

/// <summary>The columns of the result of a query: their captions and formats, as the model and the report say.</summary>
internal static class ResultColumns
{
    /// <summary>The column of a field the query groups by.</summary>
    public static ResultColumn Group(ModelMetadata metadata, IReadOnlyList<CalculatedMeasure>? calculations, FieldRef group)
    {
        var field = metadata.GetField(group.Field);
        var dataType = (group.Set, group.Grain) switch
        {
            ({ }, _) => DataType.Boolean,
            (_, DateGrain.None) => field.DataType,
            (_, DateGrain.Day) => DataType.Date,
            _ => DataType.Text,
        };
        // The name the report gives a column applies wherever the column is
        var renamed = MeasureContext.FieldOf(metadata, calculations, field.Name) is { Kind: FieldKind.Column } own ? own.Caption : field.Caption;
        return new ResultColumn(group.Key, DateGrains.Caption(renamed, group.Grain), ResultRole.Dimension, dataType);
    }

    /// <summary>The column of a measure.</summary>
    public static ResultColumn Measure(ModelMetadata metadata, AggregationCatalog aggregations, IReadOnlyList<CalculatedMeasure>? calculations,
        IReadOnlyList<FieldRef> groupBy, MeasureRef measure)
    {
        var calculation = calculations?.FirstOrDefault(c => c.Name == measure.Measure);
        var declared = metadata.Fields.FirstOrDefault(f => f.Name == measure.Measure);
        if (calculation is not null && IsFormula(calculation, declared))
        {
            var named = calculation.Caption is { Length: > 0 } caption ? caption : declared?.Caption ?? calculation.Name;
            return new ResultColumn(measure.Key, named, ResultRole.Measure, DataType.Number, calculation.Format);
        }
        // A measure or an aggregated column of the model, possibly renamed and reformatted by the report
        var field = declared ?? metadata.GetField(measure.Measure);
        if (calculation is not null)
            field = field with { Caption = calculation.Caption is { Length: > 0 } own ? own : field.Caption, Format = calculation.Format };
        var aggregation = AggregationOf(field, measure);
        // Said when it is not the one expected, or to tell the value from the column the visual also groups by
        var isExpected = aggregation == field.DefaultAggregation && groupBy.All(g => g.Field != field.Name);
        // A number of sales is not an amount: the format of the column is not the one of its count
        var format = field.Format;
        if (aggregation is not null && (format is null || aggregation != field.DefaultAggregation))
            format = aggregations.Describe(aggregation)?.Format ?? format;
        return new ResultColumn(measure.Key, aggregation is null || isExpected ? field.Caption : $"{field.Caption} ({aggregations.Caption(aggregation)})",
            ResultRole.Measure, DataType.Number, format);
    }

    /// <summary>Whether the report computes the measure from a formula, rather than renaming the one of the model.</summary>
    public static bool IsFormula(CalculatedMeasure calculation, FieldDescriptor? declared) =>
        // A formula names the fields as its own model does
        declared is null || !MeasureFormula.IsOnly(calculation.Formula, declared.Model is { } model ? declared.Name.Substring(model.Length + 1) : declared.Name);

    /// <summary>A calculated measure is computed from the group's rows by the model: an aggregation saved with the visual does not apply.</summary>
    public static Aggregation? AggregationOf(FieldDescriptor field, MeasureRef measure) =>
        field.IsCalculated ? null : measure.Aggregation ?? field.ValueAggregation;
}
