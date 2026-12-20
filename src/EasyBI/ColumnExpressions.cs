using System.Collections;
using System.Linq.Expressions;
using EasyBI.Resources;

namespace EasyBI;

/// <summary>The columns of a report as expressions over a row, which the engine composes like those of the model.</summary>
internal static class ColumnExpressions
{
    /// <summary>The selectors of a model with those of the <paramref name="columns"/> that <paramref name="metadata"/> has.</summary>
    public static IReadOnlyDictionary<string, LambdaExpression> Extend(IReadOnlyDictionary<string, LambdaExpression> selectors, ModelMetadata metadata,
        IReadOnlyList<ReportColumn> columns, bool inMemory)
    {
        var all = new ColumnSelectors(selectors);
        var whole = new HashSet<string>();
        var pending = columns.Where(c => c.Model == metadata.Name && !all.ContainsKey(c.Name) && metadata.Fields.Any(f => f.Name == c.Name)).ToList();
        // Each has its sources (see ColumnContext.Apply), maybe another one of them
        while (pending.FirstOrDefault(c => ColumnContext.SourcesOf(c).All(all.ContainsKey)) is { } column)
        {
            pending.Remove(column);
            // Of two with the same name, the one that the metadata has
            if (all.ContainsKey(column.Name) || ColumnContext.TypeOf(column, metadata) is null) continue;
            if (column.From is { } from)
            {
                if (column.Values is null) throw new VisualQueryException(Strings.Format(Strings.RelatedColumnUnavailable, column.Caption));
                if (!inMemory && (Nullable.GetUnderlyingType(all[column.Values.Key].ReturnType) ?? all[column.Values.Key].ReturnType) == typeof(DateTimeOffset))
                    throw new VisualQueryException(Strings.Format(Strings.RelatedColumnTimeZone, column.Caption));
                var values = ColumnLookup.Read(column.Values, from.Type, all[column.Values.Key]);
                if (inMemory)
                    all[column.Name] = Expression.Lambda(Expression.Call(Expression.Constant(values), nameof(ColumnLookup.Find), [values.Type], Expression.Convert(values.Keys.Body, typeof(object))), values.Keys.Parameters);
                else all.Add(column.Name, column.Caption, values);
                continue;
            }
            // Made from such columns only, its values are known too
            var known = inMemory ? [] : ColumnContext.SourcesOf(column).Distinct().ToDictionary(s => s, all.LookupOf);
            if (known.Count > 0 && known.Values.All(v => v is not null) && known.Values.Select(v => v!.Key).Distinct().Count() == 1)
            {
                all.Add(column.Name, column.Caption, ColumnLookup.Make(known.ToDictionary(k => k.Key, k => k.Value!), selector =>
                {
                    if (column.Formula is { } text) return ColumnFormula.Build(text, selector, inMemory: true);
                    var one = selector(column.Field);
                    return Expression.Lambda(column.Bins is { } cuts ? Bin(one.Body, cuts, inMemory: true) : Group(one.Body, column, inMemory: true, isWhole: false), one.Parameters);
                }));
                continue;
            }
            if (column.Formula is { } formula)
            {
                var computed = ColumnFormula.Build(formula, name => all[name], inMemory);
                // 240, not the 240.0 that 480 * 0.5 gives: divided by such a one, a decimal loses the zeros that end it
                all[column.Name] = inMemory && computed.ReturnType == typeof(decimal?)
                    ? Expression.Lambda(Expression.Divide(computed.Body, Expression.Constant(1.0000000000000000000000000000m, typeof(decimal?))), computed.Parameters)
                    : computed;
                continue;
            }
            var source = all[column.Field];
            all[column.Name] = Expression.Lambda(column.Bins is { } bins ? Bin(source.Body, bins, inMemory) : Group(source.Body, column, inMemory, whole.Contains(column.Field)), source.Parameters);
            if (column.Bins is { } cut && cut.Width == decimal.Truncate(cut.Width)) whole.Add(column.Name);
        }
        return all;
    }

    /// <summary>The texts of values that a column can hold, read as its own type; the others, which no row has, are left out.</summary>
    public static IList Values(IEnumerable<string?> texts, Type type)
    {
        var acceptsNull = !type.IsValueType || Nullable.GetUnderlyingType(type) is not null;
        var values = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(type))!;
        foreach (var text in texts)
            if (InvariantValue.TryParse(text, type, out var value) && (value is not null || acceptsNull)) values.Add(value);
        return values;
    }

    // value in (France, Belgium) ? "French-speaking" : value in (...) ? ... : value
    private static Expression Group(Expression value, ReportColumn column, bool inMemory, bool isWhole) =>
        column.Groups!.Groups.Reverse().Aggregate(
            column.Groups.Others is { } others ? Expression.Constant(others) : Text(value, column, inMemory, isWhole),
            (otherwise, group) => Expression.Condition(
                Expression.Call(typeof(Enumerable), nameof(Enumerable.Contains), [value.Type], Expression.Constant(Values(group.Values, value.Type)), value),
                Expression.Constant(group.Name), otherwise));

    private static Expression Text(Expression value, ReportColumn column, bool inMemory, bool isWhole)
    {
        if (inMemory || value.Type == typeof(string)) return TextOf(value, inMemory);
        var type = Nullable.GetUnderlyingType(value.Type) ?? value.Type;
        // The bounds of bins, which the database computes as such numbers
        if (isWhole) return Present(value, v => Expression.Call(Expression.Convert(v, typeof(long)), typeof(long).GetMethod(nameof(ToString), Type.EmptyTypes)!));
        // SQL Server writes them with 6 digits: 1234567 and 1234568 would be one value
        if (type == typeof(double) || type == typeof(float)) throw new VisualQueryException(Strings.Format(Strings.ReportColumnKeepsNumbers, column.Caption));
        return TextOf(value, inMemory);
    }

    /// <summary>A value as the text that filters have (<see cref="InvariantValue.Format"/>); numbers are only so in memory.</summary>
    internal static Expression TextOf(Expression value, bool inMemory)
    {
        var type = Nullable.GetUnderlyingType(value.Type) ?? value.Type;
        if (type == typeof(string)) return value;
        // Whatever the culture of the thread
        if (inMemory) return Expression.Call(typeof(InvariantValue), nameof(InvariantValue.Format), null, Expression.Convert(value, typeof(object)));
        // Providers do not all write the names of an enum, which the database may hold as numbers
        if (type.IsEnum)
            return Present(value, v => Enum.GetValues(type).Cast<object>().Distinct().Aggregate((Expression)Expression.Constant(null, typeof(string)),
                (otherwise, named) => Expression.Condition(Expression.Equal(v, Expression.Constant(named, type)), Expression.Constant(InvariantValue.Format(named)), otherwise)));
        return Present(value, v => Expression.Call(v, v.Type.GetMethod(nameof(ToString), Type.EmptyTypes) ?? typeof(object).GetMethod(nameof(ToString))!));
    }

    // The lower bound of the bin: floor(value / width) * width
    private static Expression Bin(Expression value, NumberBins bins, bool inMemory)
    {
        var width = WithoutZeros(bins.Width);
        if (inMemory && (Nullable.GetUnderlyingType(value.Type) ?? value.Type) == typeof(decimal))
            return Present(value, v => Expression.Call(typeof(ColumnExpressions), nameof(WithoutZeros), null,
                Expression.Multiply(Floor(Expression.Divide(v, Expression.Constant(width))), Expression.Constant(width))));

        // Of whole numbers, so that the bound is the nearest one to what the user reads: 3 / 10 rather than 3 * 0.1
        var scale = 1d;
        while (width != decimal.Truncate(width) && scale < 1e12) (width, scale) = (width * 10, scale * 10);
        var whole = Expression.Constant((double)width);
        return Present(value, v =>
        {
            Expression number = v.Type == typeof(double) ? v : Expression.Convert(v, typeof(double));
            if (scale == 1) return Expression.Multiply(Floor(Expression.Divide(number, whole)), whole);
            var factor = Expression.Constant(scale);
            var position = Expression.Divide(Expression.Multiply(number, factor), whole);
            // 0.29 * 100 is a little less than 29, and 0.7 read as a float a little less than 0.7
            var error = Expression.Add(Expression.Multiply(Expression.Call(typeof(Math), nameof(Math.Abs), null, position), Expression.Constant(v.Type == typeof(float) ? 6e-8 : 1e-15)),
                Expression.Constant(1e-9));
            return Expression.Divide(Expression.Multiply(Floor(Expression.Add(position, error)), whole), factor);
        });

        static Expression Floor(Expression number) => Expression.Call(typeof(Math), nameof(Math.Floor), null, number);
    }

    /// <summary>The number without the zeros that end its decimals: 0.50 is 0.5, as the user reads it and as a filter writes it.</summary>
    internal static decimal WithoutZeros(decimal number)
    {
        for (var digits = 0; digits < 28; digits++)
            if (decimal.Round(number, digits) is var rounded && rounded == number) return rounded;
        return number;
    }

    // Missing as the value is
    internal static Expression Present(Expression value, Func<Expression, Expression> compute)
    {
        if (value.Type.IsValueType && Nullable.GetUnderlyingType(value.Type) is null) return compute(value);
        var computed = compute(value.Type.IsValueType ? Expression.Property(value, nameof(Nullable<int>.Value)) : value);
        var type = computed.Type.IsValueType ? typeof(Nullable<>).MakeGenericType(computed.Type) : computed.Type;
        return Expression.Condition(Expression.Equal(value, Expression.Constant(null, value.Type)), Expression.Constant(null, type),
            type == computed.Type ? computed : Expression.Convert(computed, type));
    }
}
