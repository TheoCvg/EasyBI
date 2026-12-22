using System.Text.Json.Serialization;

namespace EasyBI;

/// <summary>
/// The total a value is shown against (<see cref="ShowAsDefinition.Total"/>). In a matrix, the rows are the axis and the columns the legend;
/// in a chart, a row is a category of the axis and a column a value of the legend.
/// </summary>
public enum ShowAsTotal
{
    /// <summary>The value of everything the filters keep.</summary>
    Grand,

    /// <summary>The value of the same row (category), all the columns (legend values) together.</summary>
    Row,

    /// <summary>The value of the same column (legend value), all the rows (categories) together.</summary>
    Column,
}

/// <summary>
/// A way of showing a value against a total (<see cref="MeasureRef.ShowAs"/>), such as Power BI's "Show value as": a percentage of the grand
/// total, of its row's or of its column's. The total is the measure computed over everything the filters keep, ignoring the Top and the
/// filters on measures, so that an average stays an average.
/// </summary>
/// <param name="Id">What the visual saves: EasyBI's ids (<see cref="ShowAsIds"/>), or an application's with a prefix (<c>acme.index</c>).</param>
/// <param name="Caption">Shown in the designer, and after the name of the value ("Amount (% of grand total)").</param>
[method: JsonConstructor]
public sealed record ShowAsDefinition(string Id, LocalizedText Caption)
{
    /// <param name="id"><see cref="Id"/></param>
    /// <param name="caption"><see cref="Caption"/></param>
    /// <param name="total"><see cref="Total"/></param>
    /// <param name="compute"><see cref="Compute"/></param>
    public ShowAsDefinition(string id, LocalizedText caption, ShowAsTotal total, Func<double, double, double?> compute)
        : this(id, caption) => (Total, Compute) = (total, compute);

    /// <summary>The total the value is shown against.</summary>
    public ShowAsTotal Total { get; init; }

    /// <summary>
    /// The number shown from the value and its total, both known: <c>(value, total) => value / total</c>. It runs on the results of the
    /// queries. Null for EasyBI's own, and for one received from a server, which computes it: without code, the value is divided by the
    /// total (none when the total is zero).
    /// </summary>
    [JsonIgnore]
    public Func<double, double, double?>? Compute { get; init; }

    /// <summary>.NET format of its results: "P1" (a percentage) unless it says otherwise.</summary>
    public string? Format { get; init; } = "P1";

    /// <summary>What stands for it on a chip of the designer ("% GT"); the caption when null.</summary>
    public LocalizedText? Badge { get; init; }
}

/// <summary>The ids of EasyBI's ways of showing a value against a total (<see cref="ShowAsDefinition"/>).</summary>
public static class ShowAsIds
{
    public const string PercentOfGrandTotal = "PercentOfGrandTotal";
    public const string PercentOfRowTotal = "PercentOfRowTotal";
    public const string PercentOfColumnTotal = "PercentOfColumnTotal";
}
