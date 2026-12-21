namespace EasyBI;

/// <summary>The names a visual gives its fields (<see cref="FieldRef.Caption"/>, <see cref="MeasureRef.Caption"/>), put on its data.</summary>
internal static class FieldCaptions
{
    public static VisualData Apply(VisualDefinition visual, VisualData data)
    {
        var captions = new Dictionary<string, string>();
        foreach (var group in visual.Axis.Append(visual.Legend).OfType<FieldRef>())
            if (group.Caption is { Length: > 0 } caption) captions[group.Key] = caption;
        foreach (var value in visual.Measures)
            if (value.Caption is { Length: > 0 } caption) captions[value.Key] = caption;
        // A value drawn and also in the tooltip keeps the name of the one drawn
        foreach (var value in visual.Tooltip?.Values ?? [])
            if (value.Caption is { Length: > 0 } caption && !visual.Measures.Any(m => m.Key == value.Key)) captions[value.Key] = caption;
        if (captions.Count == 0) return data;

        string Named(string key, string caption) => captions.TryGetValue(key, out var own) ? own : caption;
        return data with
        {
            Result = new ResultSet([.. data.Result.Columns.Select(c => c with { Caption = Named(c.Key, c.Caption) })], data.Result.Rows),
            Matrix = data.Matrix is { } matrix
                ? matrix with
                {
                    RowCaptions = [.. matrix.RowCaptions.Select((c, i) => i < visual.Axis.Count ? Named(visual.Axis[i].Key, c) : c)],
                    ColumnCaption = matrix.ColumnCaption is { } column && visual.Legend is { } legend ? Named(legend.Key, column) : null,
                    Measures = [.. matrix.Measures.Select(m => m with { Caption = Named(m.Key, m.Caption) })],
                }
                : null,
        };
    }
}
