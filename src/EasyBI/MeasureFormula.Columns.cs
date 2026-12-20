using System.Linq.Expressions;
using EasyBI.Resources;

namespace EasyBI;

// The formulas of the report's columns (see ColumnFormula): those of the measures, read row by row
public static partial class MeasureFormula
{
    private static Fault? CheckColumn(string formula, ModelMetadata metadata, Scope scope, bool byCaption, out DataType type)
    {
        type = default;
        if (Parse(formula, out var tree) is { } fault) return fault;
        Resolver resolve = (string reference, out string? problem) => scope.Resolve(reference, byCaption, out problem);
        fault = new Checker(formula, metadata, resolve, _ => null, ofColumn: true).CheckColumn(tree!, out var kind);
        if (fault is not null) return fault;
        // The same on every row: nothing to group by, which databases refuse
        if (!References(tree!).Any()) return new Fault(Strings.FormulaColumnReadsNothing);
        type = kind switch { ValueKind.Number => DataType.Number, ValueKind.Date => DataType.Date, ValueKind.Boolean => DataType.Boolean, _ => DataType.Text };
        return null;
    }

    internal static FormulaProblem? CheckColumn(string text, ModelMetadata metadata, bool byCaption, out string? stored, out DataType type)
    {
        stored = null;
        var scope = new Scope(metadata, null, null);
        if (CheckColumn(text, metadata, scope, byCaption, out type) is { } fault)
            return fault.Start < 0 ? new FormulaProblem(fault.Message, 0, text.Length) : new FormulaProblem(fault.Message, fault.Start, Math.Max(fault.End - fault.Start, 0));
        stored = byCaption ? Rewrite(text, reference => scope.Resolve(reference, byCaption, out _)!.Name) : text;
        return null;
    }

    /// <summary>The checked formula of a column as an expression over a row.</summary>
    internal static LambdaExpression BuildColumn(string formula, Func<string, LambdaExpression> selector, bool inMemory)
    {
        if (Parse(formula, out var tree) is { } fault) throw new InvalidOperationException(fault.Message);
        var row = selector(References(tree!).First().Text).Parameters[0];
        var builder = new Builder(row, row.Type, _ => throw new InvalidOperationException("A column has no measure."), selector, inMemory, exact: true);
        return Expression.Lambda(builder.Row(tree!, row), row);
    }
}
