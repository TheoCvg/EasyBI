using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using EasyBI.Sample.Data;

namespace EasyBI.Sample.Backend;

/// <summary>A request sent to the server and its answer, for the page of the demo that shows what travels.</summary>
public sealed record Exchange(DateTime Time, string Method, string Path, int Status, TimeSpan Duration, string Request, string Response)
{
    public int Size => Encoding.UTF8.GetByteCount(Response);
}

/// <summary>
/// The backend of the demo over HTTP (<see cref="BackendServer"/>). Only JSON comes and goes, no code. What the server adds to
/// the catalogs is offered here from its description, and computed there. The totals of a visual over several models are computed here, once their
/// results are put together: an entry written in code is then needed on this side too, and <see cref="RemoteModel"/> gets those of
/// <see cref="Reports.SampleAdditions"/>, which both sides share. A client without them (another language) leaves such entries to visuals of one model.
/// </summary>
public sealed class RemoteBackend : ISampleBackend
{
    private readonly HttpClient _http;
    private readonly IAsyncDisposable? _server;

    private RemoteBackend(Uri address, IAsyncDisposable? server)
    {
        _http = new HttpClient { BaseAddress = address, Timeout = TimeSpan.FromMinutes(5) };
        _server = server;
    }

    public Uri Address => _http.BaseAddress!;

    public IReadOnlyDictionary<string, QuerySemanticModel> Models { get; private set; } = new Dictionary<string, QuerySemanticModel>();

    public SampleCatalogs Catalogs { get; private set; } = null!;

    /// <summary>Raised after each request, on any thread.</summary>
    public event EventHandler<Exchange>? Exchanged;

    /// <summary>Connects to a server.</summary>
    /// <param name="address">Where it listens.</param>
    /// <param name="server">What stops the server when the backend is disposed; null for one that lives on its own.</param>
    /// <param name="exchanged">Told of each request, those of the connection included.</param>
    public static async Task<RemoteBackend> ConnectAsync(Uri address, IAsyncDisposable? server = null, EventHandler<Exchange>? exchanged = null, CancellationToken cancellationToken = default)
    {
        var backend = new RemoteBackend(address, server);
        backend.Exchanged += exchanged;
        try
        {
            var names = JsonSerializer.Deserialize<string[]>(await backend.GetAsync("models", cancellationToken)) ?? [];
            var models = new Dictionary<string, QuerySemanticModel>();
            foreach (var name in names) models[name] = await RemoteModel.ConnectAsync(backend, name, App.Languages, cancellationToken);
            backend.Models = models;
            backend.Sales = Enum.Parse<SalesSource>(JsonSerializer.Deserialize<string>(await backend.GetAsync("sales/source", cancellationToken)) ?? "");
            backend.Catalogs = new SampleCatalogs(
                DataSerializer.DeserializeTimeCatalog(await backend.GetAsync("catalogs/time", cancellationToken)),
                DataSerializer.DeserializeAggregations(await backend.GetAsync("catalogs/aggregations", cancellationToken)),
                DataSerializer.DeserializeShowAs(await backend.GetAsync("catalogs/show-as", cancellationToken)),
                [.. JsonNode.Parse(await backend.GetAsync("themes", cancellationToken))!.AsArray().Select(t => ReportSerializer.DeserializeTheme(t!.ToJsonString()))],
                JsonNode.Parse(await backend.GetAsync("editors", cancellationToken))!.AsObject().ToDictionary(e => e.Key, e => ReportSerializer.DeserializeEditor(e.Value!.ToJsonString())));
            return backend;
        }
        catch
        {
            await backend.DisposeAsync();
            throw;
        }
    }

    public async Task<ReportDefinition?> GetReportAsync(string id, CultureInfo culture, CancellationToken cancellationToken = default)
    {
        try
        {
            return ReportSerializer.Deserialize(await GetAsync("reports/" + Uri.EscapeDataString(id), cancellationToken, culture));
        }
        catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public Task SaveReportAsync(string id, ReportDefinition report, CancellationToken cancellationToken = default) =>
        SendAsync(HttpMethod.Put, "reports/" + Uri.EscapeDataString(id), ReportSerializer.Serialize(report), null, cancellationToken);

    public Task ResetReportAsync(string id, CancellationToken cancellationToken = default) =>
        SendAsync(HttpMethod.Delete, "reports/" + Uri.EscapeDataString(id), null, null, cancellationToken);

    public SalesSource Sales { get; private set; }

    public async Task UseSalesAsync(SalesSource source, CancellationToken cancellationToken = default)
    {
        await SendAsync(HttpMethod.Put, "sales/source/" + source, null, null, cancellationToken);
        Sales = source;
    }

    public async Task<int> AddSalesAsync(int count, CancellationToken cancellationToken = default) =>
        int.Parse(await SendAsync(HttpMethod.Post, "sales/" + count.ToString(CultureInfo.InvariantCulture), null, null, cancellationToken), CultureInfo.InvariantCulture);

    internal Task<string> GetAsync(string path, CancellationToken cancellationToken, CultureInfo? language = null) => SendAsync(HttpMethod.Get, path, null, language, cancellationToken);

    internal Task<string> PostAsync(string path, string json, CancellationToken cancellationToken) => SendAsync(HttpMethod.Post, path, json, null, cancellationToken);

    internal async Task<TAnswer> PostAsync<TRequest, TAnswer>(string path, TRequest request, CancellationToken cancellationToken) =>
        JsonSerializer.Deserialize<TAnswer>(await PostAsync(path, JsonSerializer.Serialize(request, DataSerializer.Options), cancellationToken), DataSerializer.Options)
            ?? throw new JsonException($"The server answered nothing to {path}.");

    private async Task<string> SendAsync(HttpMethod method, string path, string? json, CultureInfo? language, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, path);
        if ((language ?? EasyBILocalization.UICulture).Name is { Length: > 0 } name) request.Headers.AcceptLanguage.Add(new StringWithQualityHeaderValue(name));
        if (json is not null) request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        var watch = Stopwatch.StartNew();
        using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var answer = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        Exchanged?.Invoke(this, new Exchange(DateTime.Now, method.Method, "/" + path, (int)response.StatusCode, watch.Elapsed, json ?? "", answer));
        // A visual without a right answer: the server says why, in the user's language
        if (response.StatusCode == HttpStatusCode.UnprocessableEntity) throw new VisualQueryException(answer);
        if (response.StatusCode == HttpStatusCode.GatewayTimeout) throw new TimeoutException("The sales database did not answer the server.");
        response.EnsureSuccessStatusCode();
        return answer;
    }

    public async ValueTask DisposeAsync()
    {
        _http.Dispose();
        if (_server is not null) await _server.DisposeAsync();
    }
}
