using System.Linq.Expressions;

namespace EasyBI;

/// <summary>How a part of a value combines over several groups of rows.</summary>
internal enum PartKind { Sum, Min, Max, Any }

/// <summary>
/// A value that can be computed over several groups put together (the months since January) without reading their rows
/// again: the parts a query gives for each group, how they combine, and the value they make. The average of two months is
/// the sum of both over the count of both, not the sum of their averages.
/// </summary>
internal sealed class AccumulatedValue(IReadOnlyList<PartKind> kinds, Func<object?[], double?> read)
{
    public int PartCount => kinds.Count;

    /// <summary>The parts of one more group added to those of the groups before it (null before the first one).</summary>
    public object?[] Add(object?[]? before, IEnumerable<object?> parts) =>
        parts.Select((part, i) => Combine(kinds[i], before?[i], Wide(part))).ToArray();

    public double? Read(object?[] parts) => read(parts);

    // Whole numbers are added up as longs: the total of years does not fit where the one of a month does
    private static object? Wide(object? part) => part switch
    {
        int number => (long)number,
        float number => (double)number,
        _ => part,
    };

    private static object? Combine(PartKind kind, object? before, object? part) => (before, part) switch
    {
        (null, _) => part,
        (_, null) => before,
        (long a, long b) when kind == PartKind.Sum => checked(a + b),
        (double a, double b) when kind == PartKind.Sum => a + b,
        (decimal a, decimal b) when kind == PartKind.Sum => a + b,
        (bool a, bool b) when kind == PartKind.Any => a || b,
        _ when kind is PartKind.Min or PartKind.Max =>
            Comparer<object>.Default.Compare(part, before) < 0 == (kind == PartKind.Min) ? part : before,
        _ => throw new NotSupportedException($"Values of type '{part.GetType()}' do not add up."),
    };
}

/// <summary>
/// Splits the value of a measure for a group, as an expression over its rows, into parts that combine over several groups:
/// its sums, counts, minimums and maximums, an average being a sum over a count. What is computed from them (a ratio, a
/// formula, a condition on a total) is computed again from the combined parts.
/// </summary>
internal sealed class ValueParts : ExpressionVisitor
{
    private readonly ParameterExpression _group;
    private readonly ParameterExpression _parts = Expression.Parameter(typeof(object?[]), "parts");
    private readonly List<(Expression Cell, PartKind Kind)> _cells = [];
    // A combined part brought back to the type the expression expects
    private readonly HashSet<Expression> _narrowed = [];

    private ValueParts(ParameterExpression group) => _group = group;

    /// <returns>
    /// The parts to query for each group and the value they make; null when the groups do not tell the value of several of them
    /// together, such as a distinct count: the same customer may be in two months.
    /// </returns>
    public static (IReadOnlyList<Expression> Cells, AccumulatedValue Value)? Of(Expression value, ParameterExpression group)
    {
        if (TypeMapping.ToDataType(value.Type) != DataType.Number) return null;
        var splitter = new ValueParts(group);
        var body = splitter.Visit(Expression.Convert(value, typeof(double?)));
        if (Uses(body, group)) return null;
        var read = Expression.Lambda<Func<object?[], double?>>(body, splitter._parts).Compile();
        return (splitter._cells.Select(c => c.Cell).ToArray(), new AccumulatedValue(splitter._cells.Select(c => c.Kind).ToArray(), read));
    }

    protected override Expression VisitMethodCall(MethodCallExpression node)
    {
        if (node.Method.DeclaringType != typeof(Enumerable) || !IsRows(node.Arguments[0]) || node.Arguments.Skip(1).Any(a => Uses(a, _group)))
            return base.VisitMethodCall(node);
        return node.Method.Name switch
        {
            nameof(Enumerable.Sum) or nameof(Enumerable.Count) or nameof(Enumerable.LongCount) => Part(node, PartKind.Sum),
            // With a comparer, the order is not the one of the values
            nameof(Enumerable.Min) when IsPlain(node) => Part(node, PartKind.Min),
            nameof(Enumerable.Max) when IsPlain(node) => Part(node, PartKind.Max),
            nameof(Enumerable.Any) => Part(node, PartKind.Any),
            nameof(Enumerable.Average) => Average(node),
            _ => base.VisitMethodCall(node),
        };
    }

    protected override Expression VisitUnary(UnaryExpression node)
    {
        var operand = Visit(node.Operand);
        // Read at its full width rather than through the narrower type of one group's value
        return node.NodeType == ExpressionType.Convert && (node.Method is null || node.Method.DeclaringType == typeof(decimal)) && _narrowed.Contains(operand)
            ? Expression.Convert(((UnaryExpression)operand).Operand, node.Type)
            : node.Update(operand);
    }

    private Expression Part(Expression cell, PartKind kind)
    {
        _cells.Add((cell, kind));
        var type = Nullable.GetUnderlyingType(cell.Type) ?? cell.Type;
        var wide = type == typeof(int) ? typeof(long) : type == typeof(float) ? typeof(double) : type;
        if (wide != cell.Type && cell.Type != type) wide = typeof(Nullable<>).MakeGenericType(wide);
        var read = Expression.Convert(Expression.ArrayIndex(_parts, Expression.Constant(_cells.Count - 1)), wide);
        if (wide == cell.Type) return read;
        var narrowed = Expression.ConvertChecked(read, cell.Type);
        _narrowed.Add(narrowed);
        return narrowed;
    }

    private Expression Average(MethodCallExpression node)
    {
        // g.Average(x => x.Amount), or g.Select(x => x.Amount).Average()
        var (rows, selector) = node.Arguments.Count > 1 ? (node.Arguments[0], node.Arguments[1] as LambdaExpression)
            : node.Arguments[0] is MethodCallExpression { Method.Name: nameof(Enumerable.Select) } select ? (select.Arguments[0], select.Arguments[1] as LambdaExpression)
            : (node.Arguments[0], null);
        if (selector is null) return base.VisitMethodCall(node);

        var (row, value) = (selector.Parameters[0], selector.Body);
        var type = (Nullable.GetUnderlyingType(value.Type) ?? value.Type) == typeof(decimal) ? typeof(decimal?) : typeof(double?);
        var sum = Part(Expression.Call(typeof(Enumerable), nameof(Enumerable.Sum), [row.Type], rows, Expression.Lambda(Expression.Convert(value, type), row)), PartKind.Sum);
        // The missing values are not averaged
        var counted = value.Type.IsValueType && Nullable.GetUnderlyingType(value.Type) is null
            ? rows
            : Expression.Call(typeof(Enumerable), nameof(Enumerable.Where), [row.Type], rows,
                Expression.Lambda(Expression.NotEqual(value, Expression.Constant(null, value.Type)), row));
        var count = Part(Expression.Call(typeof(Enumerable), nameof(Enumerable.Count), [row.Type], counted), PartKind.Sum);
        return Expression.Condition(
            Expression.Equal(count, Expression.Constant(0)),
            Expression.Default(node.Type),
            Expression.Convert(Expression.Divide(sum, Expression.Convert(count, type)), node.Type));
    }

    // The rows of the group, filtered or read one by one: those of two groups together are those of one, then of the other
    private bool IsRows(Expression expression) => expression == _group
        || expression is MethodCallExpression { Method.Name: nameof(Enumerable.Where) or nameof(Enumerable.Select) } call
            && call.Method.DeclaringType == typeof(Enumerable)
            && call.Arguments[1] is LambdaExpression { Parameters.Count: 1 } lambda
            && !Uses(lambda, _group)
            && IsRows(call.Arguments[0]);

    private static bool IsPlain(MethodCallExpression node) => node.Arguments.Skip(1).All(a => a is LambdaExpression);

    private static bool Uses(Expression expression, ParameterExpression parameter)
    {
        var finder = new Finder(parameter);
        finder.Visit(expression);
        return finder.Found;
    }

    private sealed class Finder(ParameterExpression parameter) : ExpressionVisitor
    {
        public bool Found { get; private set; }

        protected override Expression VisitParameter(ParameterExpression node)
        {
            Found |= node == parameter;
            return node;
        }
    }
}

/// <summary>
/// The parts of the measures of a query for each of its groups: <paramref name="Rows"/> hold the groups, then the parts of
/// each measure. The value of a measure that does not combine is null.
/// </summary>
internal sealed record MeasureParts(IReadOnlyList<object?[]> Rows, IReadOnlyList<AccumulatedValue?> Measures);
