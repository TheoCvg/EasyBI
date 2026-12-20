using System.Globalization;
using System.Linq.Expressions;

namespace EasyBI;

internal static class TypeMapping
{
    public static DataType ToDataType(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (IsDate(type)) return DataType.Date;
        if (type == typeof(bool)) return DataType.Boolean;
        return IsNumber(type) ? DataType.Number : DataType.Text;
    }

    public static bool IsNumber(Type type) =>
        type == typeof(decimal)
        || (type.IsPrimitive && type != typeof(bool) && type != typeof(char) && type != typeof(IntPtr) && type != typeof(UIntPtr));

    public static bool IsInteger(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        return IsNumber(type) && type != typeof(decimal) && type != typeof(double) && type != typeof(float);
    }

    /// <summary>
    /// The selector with its numbers in a type that <c>Sum</c> and <c>Average</c> accept: LINQ has none for the small and
    /// the unsigned integers.
    /// </summary>
    public static LambdaExpression Summable(LambdaExpression selector)
    {
        var type = Nullable.GetUnderlyingType(selector.ReturnType) ?? selector.ReturnType;
        var target = type == typeof(byte) || type == typeof(sbyte) || type == typeof(short) || type == typeof(ushort) ? typeof(int)
            : type == typeof(uint) ? typeof(long)
            : type == typeof(ulong) ? typeof(decimal)
            : null;
        if (target is null) return selector;
        if (type != selector.ReturnType) target = typeof(Nullable<>).MakeGenericType(target);
        return Expression.Lambda(Expression.Convert(selector.Body, target), selector.Parameters);
    }

    public static bool IsDate(Type type) =>
        type == typeof(DateTime) || type == typeof(DateOnly) || type == typeof(DateTimeOffset);
}

/// <summary>Converts filter values to/from an invariant (serializable) text form.</summary>
public static class InvariantValue
{
    /// <returns>The invariant form, or null for a missing value.</returns>
    public static string? Format(object? value) => value switch
    {
        null => null,
        DateTime d => d.ToString("o", CultureInfo.InvariantCulture),
        DateTimeOffset d => d.ToString("o", CultureInfo.InvariantCulture),
        DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        DatePeriod p => p.Key.ToString(CultureInfo.InvariantCulture),
        // Every digit, on .NET Framework too: the value read back is the same
        double d => d.ToString("R", CultureInfo.InvariantCulture),
        float f => f.ToString("R", CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? "",
    };

    /// <summary>
    /// A text to tell values apart, whatever the type of their column: 1 and 1.0 are the same, a date and the same one at midnight
    /// as well.
    /// </summary>
    internal static string KeyOf(object? value)
    {
        return value switch
        {
            null => "\u0000",
            decimal number => number.ToString("0.############################", CultureInfo.InvariantCulture),
            double or float when Convert.ToDouble(value) is var number && number == Math.Truncate(number) && Math.Abs(number) < 1e15 =>
                ((long)number).ToString(CultureInfo.InvariantCulture),
            DateTime date => Day(date),
            DateTimeOffset date when date.TimeOfDay == TimeSpan.Zero => Day(date.DateTime),
            _ => Format(value)!,
        };

        static string Day(DateTime date) =>
            date.ToString(date.TimeOfDay == TimeSpan.Zero ? "yyyy-MM-dd" : "yyyy-MM-ddTHH:mm:ss.fffffff", CultureInfo.InvariantCulture);
    }

    /// <summary>The same, where one day at two places (a <see cref="DateTimeOffset"/>) is two values: in the groups of a model.</summary>
    internal static string GroupKeyOf(object? value) => value is DateTimeOffset date ? Format(date)! : KeyOf(value);

    /// <summary>Reads a value that the column can hold; false for another one (a text in a column of numbers), which no row has.</summary>
    internal static bool TryParse(string? text, Type type, out object? value)
    {
        try
        {
            value = Parse(text, type);
            return true;
        }
        catch (Exception e) when (e is FormatException or OverflowException or ArgumentException)
        {
            value = null;
            return false;
        }
    }

    public static object? Parse(string? text, Type type)
    {
        if (text is null) return null;
        var underlying = Nullable.GetUnderlyingType(type);
        // Compatibility: "" used to mean a missing value for non-text types
        if (text.Length == 0 && (underlying is not null || !type.IsValueType) && type != typeof(string))
            return null;
        var target = underlying ?? type;
        if (target == typeof(string)) return text;
        if (target == typeof(DateTime)) return DateTime.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
        if (target == typeof(DateTimeOffset)) return DateTimeOffset.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
        if (target == typeof(DateOnly))
        {
            // Written by a column of dates with a time, at midnight: its own, whatever the time zone of the machine
            var date = DateTimeOffset.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal).DateTime;
            return date.TimeOfDay == TimeSpan.Zero ? DateOnly.FromDateTime(date) : throw new FormatException($"'{text}' is not a date without a time.");
        }
        if (target == typeof(Guid)) return Guid.Parse(text);
        if (target == typeof(TimeSpan)) return TimeSpan.Parse(text, CultureInfo.InvariantCulture);
        if (target.IsEnum) return Enum.Parse(target, text);
        if (Type.GetTypeCode(target) is >= TypeCode.SByte and <= TypeCode.UInt64 or TypeCode.Decimal)
        {
            // Written by a column of another type of numbers: 1.0, 1E+16
            var number = decimal.Parse(text, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture);
            if (target != typeof(decimal) && number != decimal.Truncate(number)) throw new FormatException($"'{text}' is not a whole number.");
            return Convert.ChangeType(number, target, CultureInfo.InvariantCulture);
        }
        return Convert.ChangeType(text, target, CultureInfo.InvariantCulture);
    }
}
