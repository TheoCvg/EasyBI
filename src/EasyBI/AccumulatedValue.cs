using System.Linq.Expressions;

namespace EasyBI;

/// <summary>How a part of a value combines over several groups of rows.</summary>
internal enum PartKind { Sum, Min, Max, Any }

/// <summary>
/// A value that can be computed over several groups put together (the months since January) without reading their rows
/// again: the parts a query gives for each group, how they combine, and the value they make. The average of two months is
/// the sum of both over the count of both, not the sum of their averages.
/// </summary>
internal sealed class AccumulatedValue(IReadOnlyList<PartKind> kinds, Func<object?[], bool[], double?> read)
{
    public AccumulatedValue(IReadOnlyList<PartKind> kinds, Func<object?[], double?> read) : this(kinds, (parts, _) => read(parts))
    {
    }

    private readonly IReadOnlyList<PartKind> _kinds = kinds;

    public int PartCount => _kinds.Count;

    /// <summary>A value computed from others, whose parts follow each other.</summary>
    public static AccumulatedValue Of(IReadOnlyList<AccumulatedValue> values, Func<double?[], double?> compute) =>
        new([.. values.SelectMany(v => v._kinds)], parts =>
        {
            var read = new double?[values.Count];
            for (var (i, start) = (0, 0); i < read.Length; start += values[i++].PartCount)
                read[i] = values[i].Read([.. parts.Skip(start).Take(values[i].PartCount)]);
            return compute(read);
        });

    /// <summary>The parts of one more group added to those of the groups before it (null before the first one).</summary>
    public object?[] Add(object?[]? before, IEnumerable<object?> parts) =>
        parts.Select((part, i) => Combine(_kinds[i], before?[i], Wide(part))).ToArray();

    /// <summary>The value the parts make; null when it needs one that no group had, as in SQL.</summary>
    public double? Read(object?[] parts)
    {
        bool[] missing = [false];
        try
        {
            var value = read(parts, missing);
            return missing[0] ? null : value;
        }
        // The zero or the first day read in place of a missing part may be refused further on. Without any part, the group is one of
        // another model only
        catch (Exception) when (missing[0] || parts.All(p => p is null))
        {
            return null;
        }
    }

    /// <summary>A part read as a value that cannot be null: when it is, <paramref name="missing"/> says that the result is not one.</summary>
    internal static T Required<T>(T? value, bool[] missing) where T : struct
    {
        if (value is null) missing[0] = true;
        return value.GetValueOrDefault();
    }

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
    private readonly ParameterExpression _missing = Expression.Parameter(typeof(bool[]), "missing");
    private readonly List<(Expression Cell, PartKind Kind)> _cells = [];
    // A combined part brought back to the type the expression expects
    private readonly HashSet<Expression> _narrowed = [];
    // A value read as one that cannot be null, and the one it comes from
    private readonly Dictionary<Expression, Expression> _required = [];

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
        var read = Expression.Lambda<Func<object?[], bool[], double?>>(body, splitter._parts, splitter._missing).Compile();
        return (splitter._cells.Select(c => c.Cell).ToArray(), new AccumulatedValue(splitter._cells.Select(c => c.Kind).ToArray(), read));
    }

    protected override Expression VisitMethodCall(MethodCallExpression node)
    {
        if (node.Method.DeclaringType != typeof(Enumerable) || node.Arguments.Count == 0 || node.Arguments.Skip(1).Any(a => Uses(a, _group))) return base.VisitMethodCall(node);
        var rows = node.Arguments[0];
        // Without rows, the default value of a sum is zero: it adds nothing. It would count in a minimum or an average
        if (node.Method.Name == nameof(Enumerable.Sum) && node.Arguments.Count == 1 && rows is MethodCallExpression { Method.Name: nameof(Enumerable.DefaultIfEmpty), Arguments.Count: 1 } or)
            rows = or.Arguments[0];
        if (!IsRows(rows)) return base.VisitMethodCall(node);
        return node.Method.Name switch
        {
            nameof(Enumerable.Sum) or nameof(Enumerable.Count) or nameof(Enumerable.LongCount) => Part(node, PartKind.Sum),
            nameof(Enumerable.Any) => Part(node, PartKind.Any),
            nameof(Enumerable.Min) when SelectorOf(node) is { } selector => Extreme(node, rows, selector, PartKind.Min),
            nameof(Enumerable.Max) when SelectorOf(node) is { } selector => Extreme(node, rows, selector, PartKind.Max),
            nameof(Enumerable.Average) when SelectorOf(node) is { } selector => Average(node, rows, selector),
            _ => base.VisitMethodCall(node),
        };
    }

    // g.Max(x => x.Amount), or g.Select(x => x.Amount).Max() which reads its rows as they are; null with a comparer, whose order
    // is not the one of the values
    private static LambdaExpression? SelectorOf(MethodCallExpression node)
    {
        if (node.Arguments.Count > 1) return node.Arguments.Count == 2 ? node.Arguments[1] as LambdaExpression : null;
        var value = Expression.Parameter(node.Arguments[0].Type.GetInterfaces().Append(node.Arguments[0].Type)
            .First(t => t.IsGenericType && t.GetGenericTypeDefinition() == typeof(IEnumerable<>)).GetGenericArguments()[0], "v");
        return Expression.Lambda(value, value);
    }

    // --- Whole numbers: what is computed from the combined parts is computed with longs, the total of years not fitting where
    //     the one of a month does. A result that does not fit either is an error, never another number.

    // value.Value, like a cast to the type that cannot be null
    protected override Expression VisitMember(MemberExpression node) =>
        node is { Expression: { } owner, Member.Name: nameof(Nullable<int>.Value) } && Nullable.GetUnderlyingType(owner.Type) is not null
            ? Required(Visit(owner))
            : base.VisitMember(node);

    protected override Expression VisitUnary(UnaryExpression node)
    {
        var operand = Visit(node.Operand);
        if (node.NodeType is ExpressionType.Convert or ExpressionType.ConvertChecked && node.Type.IsValueType)
        {
            if (Nullable.GetUnderlyingType(node.Type) is null)
            {
                if (Nullable.GetUnderlyingType(operand.Type) is not null) operand = Required(operand);
            }
            // Null again: the expression may test it
            else if (_required.TryGetValue(operand, out var optional)) operand = optional;
        }
        if (node.NodeType is ExpressionType.Negate or ExpressionType.NegateChecked && IsWhole(node.Type))
            return Narrow(Expression.NegateChecked(Widen(operand)), node.Type);
        if (node.NodeType is ExpressionType.Convert or ExpressionType.ConvertChecked && (node.Method is null || node.Method.DeclaringType == typeof(decimal)))
        {
            if (IsWhole(node.Type))
            {
                if (IsWhole(operand.Type)) return Narrow(Widen(operand), node.Type);
                if (Underlying(operand.Type) is var source && (source == typeof(double) || source == typeof(float) || source == typeof(decimal)))
                    return Narrow(Expression.ConvertChecked(operand, Underlying(operand.Type) == operand.Type ? typeof(long) : typeof(long?)), node.Type);
            }
            // Read at its full width rather than through the narrower type of one group's value
            if (_narrowed.Contains(operand) && Underlying(node.Type) is var target && (target == typeof(double) || target == typeof(decimal)))
                return Expression.Convert(((UnaryExpression)operand).Operand, node.Type);
        }
        return operand.Type == node.Operand.Type ? node.Update(operand) : operand.Type == node.Type ? operand : Expression.Convert(operand, node.Type);
    }

    protected override Expression VisitBinary(BinaryExpression node)
    {
        var (left, right) = (Visit(node.Left), Visit(node.Right));
        if (node.Method is null && node.Conversion is null && IsWhole(left.Type) && IsWhole(right.Type))
        {
            if (node.NodeType == ExpressionType.Coalesce) return Narrow(Expression.Coalesce(Widen(left), Widen(right)), node.Type);
            ExpressionType? arithmetic = node.NodeType switch
            {
                ExpressionType.Add or ExpressionType.AddChecked => ExpressionType.AddChecked,
                ExpressionType.Subtract or ExpressionType.SubtractChecked => ExpressionType.SubtractChecked,
                ExpressionType.Multiply or ExpressionType.MultiplyChecked => ExpressionType.MultiplyChecked,
                ExpressionType.Divide or ExpressionType.Modulo => node.NodeType,
                _ => null,
            };
            if (arithmetic is { } checkedType) return Narrow(Expression.MakeBinary(checkedType, Widen(left), Widen(right)), node.Type);
            if (node.NodeType is ExpressionType.Equal or ExpressionType.NotEqual or ExpressionType.LessThan or ExpressionType.LessThanOrEqual
                or ExpressionType.GreaterThan or ExpressionType.GreaterThanOrEqual)
                return Expression.MakeBinary(node.NodeType, Widen(left), Widen(right), node.IsLiftedToNull, null);
        }
        return node.Update(left, node.Conversion, right);
    }

    protected override Expression VisitConditional(ConditionalExpression node)
    {
        var (test, then, otherwise) = (Visit(node.Test), Visit(node.IfTrue), Visit(node.IfFalse));
        return IsWhole(node.Type)
            ? Narrow(Expression.Condition(test, Widen(then), Widen(otherwise)), node.Type)
            : node.Update(test, then, otherwise);
    }

    private static Type Underlying(Type type) => Nullable.GetUnderlyingType(type) ?? type;

    private static bool IsWhole(Type type) => Underlying(type) == typeof(int) || Underlying(type) == typeof(long);

    private Expression Widen(Expression value)
    {
        var type = Underlying(value.Type) == value.Type ? typeof(long) : typeof(long?);
        var wide = _narrowed.Contains(value) ? ((UnaryExpression)value).Operand : value;
        return wide.Type == type ? wide : Expression.Convert(wide, type);
    }

    private Expression Narrow(Expression wide, Type type)
    {
        if (wide.Type == type) return wide;
        var narrowed = Expression.ConvertChecked(wide, type);
        _narrowed.Add(narrowed);
        return narrowed;
    }

    private Expression Part(Expression cell, PartKind kind)
    {
        _cells.Add((cell, kind));
        var type = Underlying(cell.Type);
        var wide = type == typeof(int) ? typeof(long) : type == typeof(float) ? typeof(double) : type;
        if (cell.Type != type) wide = typeof(Nullable<>).MakeGenericType(wide);
        return Narrow(Expression.Convert(Expression.ArrayIndex(_parts, Expression.Constant(_cells.Count - 1)), wide), cell.Type);
    }

    // Without rows in a group, the part is missing: an expression that tests it first reads it when there are some
    private Expression Extreme(MethodCallExpression node, Expression rows, LambdaExpression selector, PartKind kind)
    {
        if (!node.Type.IsValueType || Nullable.GetUnderlyingType(node.Type) is not null) return Part(node, kind);
        var (row, type) = (selector.Parameters[0], typeof(Nullable<>).MakeGenericType(node.Type));
        var lambda = Expression.Lambda(Expression.Convert(selector.Body, type), row);
        var isSpecialized = Underlying(type) is var number
            && (number == typeof(int) || number == typeof(long) || number == typeof(float) || number == typeof(double) || number == typeof(decimal));
        return Required(Part(Expression.Call(typeof(Enumerable), node.Method.Name, isSpecialized ? [row.Type] : [row.Type, type], rows, lambda), kind));
    }

    private Expression Required(Expression value)
    {
        Expression Read(Expression optional) =>
            Expression.Call(typeof(AccumulatedValue), nameof(AccumulatedValue.Required), [Underlying(optional.Type)], optional, _missing);
        var required = IsWhole(value.Type) ? Narrow(Read(Widen(value)), Underlying(value.Type)) : Read(value);
        _required[required] = value;
        return required;
    }

    private Expression Average(MethodCallExpression node, Expression rows, LambdaExpression selector)
    {
        var (row, value) = (selector.Parameters[0], selector.Body);
        var type = Underlying(value.Type) == typeof(decimal) ? typeof(decimal?) : typeof(double?);
        var sum = Part(Expression.Call(typeof(Enumerable), nameof(Enumerable.Sum), [row.Type], rows, Expression.Lambda(Expression.Convert(value, type), row)), PartKind.Sum);
        // The missing values are not averaged
        var counted = value.Type.IsValueType && Nullable.GetUnderlyingType(value.Type) is null
            ? rows
            : Expression.Call(typeof(Enumerable), nameof(Enumerable.Where), [row.Type], rows,
                Expression.Lambda(Expression.NotEqual(value, Expression.Constant(null, value.Type)), row));
        var count = Widen(Part(Expression.Call(typeof(Enumerable), nameof(Enumerable.Count), [row.Type], counted), PartKind.Sum));
        var average = Expression.Condition(
            Expression.Equal(count, Expression.Constant(0L)),
            Expression.Constant(null, type),
            Expression.Divide(sum, Expression.Convert(count, type)));
        return Nullable.GetUnderlyingType(node.Type) is null
            ? Required(Expression.Convert(average, typeof(Nullable<>).MakeGenericType(node.Type)))
            : Expression.Convert(average, node.Type);
    }

    // The rows of the group, filtered or read one by one: those of two groups together are those of one, then of the other
    private bool IsRows(Expression expression) => expression == _group
        || expression is MethodCallExpression
            {
                Method.Name: nameof(Enumerable.Where) or nameof(Enumerable.Select) or nameof(Enumerable.SelectMany), Arguments.Count: 2,
            } call
            && call.Method.DeclaringType == typeof(Enumerable)
            && call.Arguments[1] is LambdaExpression { Parameters.Count: 1 } lambda
            && !Uses(lambda, _group)
            && IsRows(call.Arguments[0]);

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
