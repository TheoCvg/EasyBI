using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace EasyBI;

/// <summary>The columns a model finds by itself in the class of its rows.</summary>
internal static class ColumnDiscovery
{
    /// <summary>
    /// The public properties of <paramref name="rowType"/> holding a value (text, number, date, boolean, enum...): not its
    /// lists nor the objects it refers to. What only code can read, a computed property or one marked <c>[NotMapped]</c>, is a
    /// column of the rows in memory, not of a database.
    /// </summary>
    public static IEnumerable<(string Name, LambdaExpression Selector)> Find(Type rowType, bool inMemory)
    {
        if (IsValue(rowType)) yield break;
        // An anonymous type (a query's Select) is made by the query itself, although its properties have no setter
        var readsAll = inMemory || rowType.IsDefined(typeof(CompilerGeneratedAttribute), false);
        var found = new HashSet<string>();
        // An interface does not list the properties of those it extends
        var types = rowType.IsInterface ? rowType.GetInterfaces().Prepend(rowType) : [rowType];
        foreach (var property in types.SelectMany(t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance)))
        {
            if (property.GetGetMethod() is null || property.GetIndexParameters().Length > 0 || !IsValue(property.PropertyType)) continue;
            if (!readsAll && (!property.CanWrite || IsNotMapped(property))) continue;
            // A property redefined with "new" is listed before the one it hides
            if (!found.Add(property.Name)) continue;
            var row = Expression.Parameter(rowType, "x");
            yield return (property.Name, Expression.Lambda(Expression.Property(row, property), row));
        }
    }

    /// <summary>Whether a property identifies a row (Id, CustomerId, customer_id) rather than measures something: adding it up means nothing.</summary>
    public static bool IsIdentifier(string property, Type type) =>
        TypeMapping.IsInteger(type)
        && (property.Equals("id", StringComparison.OrdinalIgnoreCase) || property.EndsWith("_id", StringComparison.OrdinalIgnoreCase)
            || property.EndsWith("Id", StringComparison.Ordinal) || property.EndsWith("ID", StringComparison.Ordinal));

    /// <summary>
    /// A path through other objects (<c>s => s.Customer.Age</c>) gives no value for a row without the object: the type of the
    /// column says so, which a database needs to leave these rows out of a count, and the rows in memory are not read further.
    /// </summary>
    public static LambdaExpression Optional(LambdaExpression path, bool inMemory)
    {
        var objects = new Stack<Expression>();
        for (var owner = (path.Body as MemberExpression)?.Expression; owner is MemberExpression member; owner = member.Expression)
        {
            // Through a date or a nullable value (s.Date.Year): nothing to check
            if (member.Type.IsValueType) return path;
            objects.Push(member);
        }
        if (objects.Count == 0) return path;

        var type = path.ReturnType;
        if (type.IsValueType && Nullable.GetUnderlyingType(type) is null) type = typeof(Nullable<>).MakeGenericType(type);
        var value = type == path.ReturnType ? path.Body : Expression.Convert(path.Body, type);
        if (inMemory)
        {
            var missing = objects.Select(o => (Expression)Expression.Equal(o, Expression.Constant(null, o.Type))).Aggregate(Expression.OrElse);
            value = Expression.Condition(missing, Expression.Constant(null, type), value);
        }
        return Expression.Lambda(value, path.Parameters);
    }

    private static bool IsValue(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        return type.IsEnum || TypeMapping.IsDate(type) || TypeMapping.IsNumber(type)
            || type == typeof(string) || type == typeof(bool) || type == typeof(char) || type == typeof(Guid) || type == typeof(TimeSpan);
    }

    // By name: the attribute is in a package of its own on .NET Standard
    private static bool IsNotMapped(PropertyInfo property) =>
        Attribute.GetCustomAttributes(property, true).Any(a => a.GetType().FullName == "System.ComponentModel.DataAnnotations.Schema.NotMappedAttribute");
}
