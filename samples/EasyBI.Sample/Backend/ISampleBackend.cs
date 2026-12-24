using System.Globalization;

namespace EasyBI.Sample.Backend;

/// <summary>Where the sales of the demo are.</summary>
public enum SalesSource { Memory, Database1M, Database5M, Unavailable }

/// <summary>
/// What the application gives EasyBI besides the models: its additions to what users choose from, its themes and the configurations of the
/// editor. All of it is data, so that a server can give it.
/// </summary>
public sealed record SampleCatalogs(
    TimeCatalog Time,
    AggregationCatalog Aggregations,
    ShowAsCatalog ShowAs,
    IReadOnlyList<ReportTheme> Themes,
    IReadOnlyDictionary<string, EditorConfiguration> Editors);

/// <summary>
/// What the windows of the demo need, wherever it comes from: this process (<see cref="LocalBackend"/>, everything in memory, without HTTP) or a
/// server (<see cref="RemoteBackend"/>). The rest of the application does not know which one it uses.
/// </summary>
public interface ISampleBackend : IAsyncDisposable
{
    /// <summary>The models by their name: the sales, their customers, their regions and the budgets.</summary>
    IReadOnlyDictionary<string, QuerySemanticModel> Models { get; }

    SampleCatalogs Catalogs { get; }

    /// <summary>A report as last saved; otherwise the one of the demo, its texts in a language.</summary>
    Task<ReportDefinition?> GetReportAsync(string id, CultureInfo culture, CancellationToken cancellationToken = default);

    Task SaveReportAsync(string id, ReportDefinition report, CancellationToken cancellationToken = default);

    /// <summary>Forgets what was saved of a report.</summary>
    Task ResetReportAsync(string id, CancellationToken cancellationToken = default);

    /// <summary>Where the sales are now.</summary>
    SalesSource Sales { get; }

    /// <summary>Takes the sales elsewhere. The first time, a database is generated.</summary>
    Task UseSalesAsync(SalesSource source, CancellationToken cancellationToken = default);

    /// <summary>Adds sales to those in memory, as others come in. Returns how many there are.</summary>
    Task<int> AddSalesAsync(int count, CancellationToken cancellationToken = default);
}
