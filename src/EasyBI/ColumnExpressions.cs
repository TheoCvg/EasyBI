using System.Collections;
using System.Linq.Expressions;

namespace EasyBI;

/// <summary>The columns of a report as expressions over a row, which the engine composes like those of the model.</summary>
internal static class ColumnExpressions
{
    /// <summary>The selectors of a model with those of the <paramref name="columns"/> that <paramref name="metadata"/> has.</summary>
    public static IReadOnlyDictionary<string, LambdaExpression> Extend(IReadOnlyDictionary<string, LambdaExpression> selectors, ModelMetadata metadata,
        IReadOnlyList<ReportColumn> columns, bool inMemory)
    {
        var all = selectors.ToDictionary(s => s.Key, s => s.Value);
        var pending = columns.Where(c => c.Model == metadata.Name && !all.ContainsKey(c.Name) && metadata.Fields.Any(f => f.Name == c.Name)).ToList();
        // Each has a source (see ColumnContext.Apply), maybe another one of them
        while (pending.FirstOrDefault(c => all.ContainsKey(c.Field)) is { } column)
        {
            var source = all[column.Field];
            all[column.Name] = Expression.Lambda(column.Bins is { } bins ? Bin(source.Body, bins, inMemory) : Group(source.Body, column.Groups!, inMemory), source.Parameters);
            pending.Remove(column);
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
    private static Expression Group(Expression value, ValueGroups groups, bool inMemory) =>
        groups.Groups.Reverse().Aggregate(
            groups.Others is { } others ? Expression.Constant(others) : Text(value, inMemory),
            (otherwise, group) => Expression.Condition(
                Expression.Call(typeof(Enumerable), nameof(Enumerable.Contains), [value.Type], Expression.Constant(Values(group.Values, value.Type)), value),
                Expression.Constant(group.Name), otherwise));

    private static Expression Text(Expression value, bool inMemory)
    {
        if (value.Type == typeof(string)) return value;
        // As filters write it, whatever the culture of the thread
        if (inMemory) return Expression.Call(typeof(InvariantValue), nameof(InvariantValue.Format), null, Expression.Convert(value, typeof(object)));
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
            // 0.29 * 100 is a little less than 29
            var position = Expression.Call(typeof(Math), nameof(Math.Round), null, Expression.Divide(Expression.Multiply(number, factor), whole), Expression.Constant(9));
            return Expression.Divide(Expression.Multiply(Floor(position), whole), factor);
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
    private static Expression Present(Expression value, Func<Expression, Expression> compute)
    {
        if (value.Type.IsValueType && Nullable.GetUnderlyingType(value.Type) is null) return compute(value);
        var computed = compute(value.Type.IsValueType ? Expression.Property(value, nameof(Nullable<int>.Value)) : value);
        var type = computed.Type.IsValueType ? typeof(Nullable<>).MakeGenericType(computed.Type) : computed.Type;
        return Expression.Condition(Expression.Equal(value, Expression.Constant(null, value.Type)), Expression.Constant(null, type),
            type == computed.Type ? computed : Expression.Convert(computed, type));
    }
}
