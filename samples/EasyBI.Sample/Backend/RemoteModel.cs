using System.Globalization;
using EasyBI.Sample.Reports;

namespace EasyBI.Sample.Backend;

/// <summary>
/// A model of the server: each visual sends its request and draws the result it receives, aggregated there. It answers for a whole
/// visual in one trip. It also runs queries (<see cref="ExecuteAsync"/>): a visual with the fields of several models asks each one for its part,
/// and EasyBI puts them together here.
/// </summary>
/// <param name="server">Sends requests to the server.</param>
/// <param name="metadata">What the model holds, in each language: it is read at once, and its captions follow the language of the user.</param>
public sealed class RemoteModel(RemoteBackend server, IReadOnlyDictionary<string, ModelMetadata> metadata) : QuerySemanticModel
{
    public override ModelMetadata Metadata =>
        metadata.TryGetValue(EasyBILocalization.UICulture.Name, out var known) ? known : metadata.Values.First();

    private string Route(string action) => $"models/{Metadata.Name}/{action}";

    public static async Task<RemoteModel> ConnectAsync(RemoteBackend server, string model, IEnumerable<CultureInfo> languages, CancellationToken cancellationToken)
    {
        var metadata = new Dictionary<string, ModelMetadata>();
        foreach (var language in languages)
            metadata[language.Name] = DataSerializer.DeserializeMetadata(await server.GetAsync($"models/{model}/metadata", cancellationToken, language));
        var code = SampleAdditions.Create();
        return new RemoteModel(server, metadata) { Time = code.Time, Aggregations = code.Aggregations, ShowAs = code.ShowAs };
    }

    public override async Task<VisualData> GetDataAsync(VisualDataRequest request, CancellationToken cancellationToken = default) =>
        DataSerializer.DeserializeData(await server.PostAsync(Route("data"), DataSerializer.Serialize(request), cancellationToken));

    public override Task<ResultSet> ExecuteAsync(AnalyticQuery query, CancellationToken cancellationToken = default) =>
        server.PostAsync<AnalyticQuery, ResultSet>(Route("query"), query, cancellationToken);

    // The JSON tells a number from a text, the type of the field a date from a text
    public override async Task<DistinctValues> GetDistinctValuesAsync(DistinctValuesRequest request, CancellationToken cancellationToken = default) =>
        DataSerializer.DeserializeValues(await server.PostAsync(Route("values"), DataSerializer.Serialize(request), cancellationToken),
            ColumnContext.Apply(Metadata, request.Columns).GetField(request.Field).DataType);
}
