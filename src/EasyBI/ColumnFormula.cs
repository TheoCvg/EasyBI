using System.Linq.Expressions;

namespace EasyBI;

/// <summary>
/// The formulas of the columns of a report (<see cref="ReportColumn.Formula"/>), in the language of the calculated measures
/// (<see cref="MeasureFormula"/>) but read row by row: <c>[Price] * [Quantity]</c>, <c>IF([Amount] &gt; 1000; "Large"; "Small")</c>,
/// <c>[First name] &amp; " " &amp; [Last name]</c>. One only reads columns, of the model or of the report, and gives a number, a text, a date or
/// a yes/no value. Like a measure's, it is stored with field names and shown with captions (<see cref="MeasureFormula.ToDisplay"/>).
/// </summary>
public static class ColumnFormula
{
    /// <summary>The functions it may use: those that do not aggregate.</summary>
    public static IReadOnlyList<FormulaFunction> Functions { get; } = [.. MeasureFormula.Functions.Where(f => !f.IsAggregation)];

    /// <summary>Checks the formula typed by the user, the columns named by caption or by name.</summary>
    /// <param name="text">The formula.</param>
    /// <param name="metadata">The model with the columns of the report that it may read: not its own, nor one made from it.</param>
    /// <param name="stored">The formula with field names when it is valid.</param>
    /// <param name="type">What the column holds when it is valid.</param>
    /// <returns>Null when it is valid, otherwise the problem and where it is written.</returns>
    public static FormulaProblem? Check(string text, ModelMetadata metadata, out string? stored, out DataType type) =>
        MeasureFormula.CheckColumn(text, metadata, byCaption: true, out stored, out type);

    /// <summary>Checks a stored formula; null when it is valid, otherwise the problem worded for the end user.</summary>
    public static string? Validate(string formula, ModelMetadata metadata) => MeasureFormula.CheckColumn(formula, metadata, byCaption: false, out _, out _)?.Message;

    /// <summary>What a stored formula gives; null when it is not valid.</summary>
    public static DataType? TypeOf(string formula, ModelMetadata metadata) =>
        MeasureFormula.CheckColumn(formula, metadata, byCaption: false, out _, out var type) is null ? type : null;

    internal static LambdaExpression Build(string formula, Func<string, LambdaExpression> selector, bool inMemory) => MeasureFormula.BuildColumn(formula, selector, inMemory);
}
