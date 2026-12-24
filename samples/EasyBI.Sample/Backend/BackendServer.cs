using System.Globalization;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace EasyBI.Sample.Backend;

/// <summary>
/// The server of the demo: a <see cref="LocalBackend"/> behind HTTP. The data stays here, the application receives the results of its visuals.
/// EasyBI only gives the JSON (<see cref="DataSerializer"/>, <see cref="ReportSerializer"/>); the routes, the transport and the security are the
/// application's. This one has none: it only listens to this computer unless it is given another address.
/// </summary>
public static class BackendServer
{
    /// <summary>Starts the server; port 0 takes a free one, which <c>Urls</c> tells.</summary>
    /// <param name="url">Where it listens.</param>
    /// <param name="isSilent">True to write nothing in the console.</param>
    public static async Task<WebApplication> StartAsync(string url = "http://127.0.0.1:0", bool isSilent = true, CancellationToken cancellationToken = default)
    {
        var builder = WebApplication.CreateSlimBuilder();
        if (isSilent) builder.Logging.ClearProviders();
        builder.WebHost.UseUrls(url);
        builder.Services.AddRequestLocalization(options => options
            .SetDefaultCulture(App.Languages[0].Name)
            .AddSupportedCultures([.. App.Languages.Select(l => l.Name)])
            .AddSupportedUICultures([.. App.Languages.Select(l => l.Name)]));
        var app = builder.Build();
        // The captions of the models follow the Accept-Language of the request
        app.UseRequestLocalization();
        app.Use(AnswerFailures);
        Map(app, new LocalBackend());
        await app.StartAsync(cancellationToken);
        return app;
    }

    private static void Map(WebApplication app, LocalBackend backend)
    {
        // --- The models: what they hold, and the results of the visuals ---
        app.MapGet("/models", () => Results.Json(backend.Models.Keys));
        app.MapGet("/models/{model}/metadata", (string model) => Find(model) is { } found ? Json(found.Metadata) : Results.NotFound());
        // A visual, with the measures and the columns of the report it uses, the user's day and their languages
        app.MapPost("/models/{model}/data", (string model, HttpRequest http) =>
            AnswerAsync<VisualDataRequest, VisualData>(model, http, (found, request) => found.GetDataAsync(request, http.HttpContext.RequestAborted)));
        // What a visual with the fields of several models asks of each one: the application puts the results together
        app.MapPost("/models/{model}/query", (string model, HttpRequest http) =>
            AnswerAsync<AnalyticQuery, ResultSet>(model, http, (found, query) => found.ExecuteAsync(query, http.HttpContext.RequestAborted)));
        // The values that a filter lists, or those containing what the user searches
        app.MapPost("/models/{model}/values", (string model, HttpRequest http) =>
            AnswerAsync<DistinctValuesRequest, DistinctValues>(model, http, (found, request) => found.GetDistinctValuesAsync(request, http.HttpContext.RequestAborted)));

        // --- What the application offers, described as data ---
        app.MapGet("/catalogs/time", () => Text(DataSerializer.Serialize(backend.Catalogs.Time)));
        app.MapGet("/catalogs/aggregations", () => Text(DataSerializer.Serialize(backend.Catalogs.Aggregations)));
        app.MapGet("/catalogs/show-as", () => Text(DataSerializer.Serialize(backend.Catalogs.ShowAs)));
        app.MapGet("/themes", () => Text($"[{string.Join(",", backend.Catalogs.Themes.Select(ReportSerializer.SerializeTheme))}]"));
        app.MapGet("/editors", () => Text($"{{{string.Join(",", backend.Catalogs.Editors.Select(e => $"{JsonSerializer.Serialize(e.Key)}:{ReportSerializer.SerializeEditor(e.Value)}"))}}}"));

        // --- The reports ---
        app.MapGet("/reports/{id}", async (string id, CancellationToken cancellationToken) =>
            await backend.GetReportAsync(id, CultureInfo.CurrentUICulture, cancellationToken) is { } report ? Text(ReportSerializer.Serialize(report)) : Results.NotFound());
        app.MapPut("/reports/{id}", async (string id, HttpRequest http, CancellationToken cancellationToken) =>
        {
            using var reader = new System.IO.StreamReader(http.Body);
            await backend.SaveReportAsync(id, ReportSerializer.Deserialize(await reader.ReadToEndAsync(cancellationToken)), cancellationToken);
            return Results.NoContent();
        });
        app.MapDelete("/reports/{id}", async (string id, CancellationToken cancellationToken) =>
        {
            await backend.ResetReportAsync(id, cancellationToken);
            return Results.NoContent();
        });

        // --- For the demo: where the sales come from, and new ones ---
        app.MapGet("/sales/source", () => Results.Json(backend.Sales.ToString()));
        app.MapPut("/sales/source/{source}", async (SalesSource source, CancellationToken cancellationToken) =>
        {
            await backend.UseSalesAsync(source, cancellationToken);
            return Results.NoContent();
        });
        app.MapPost("/sales/{count:int:range(1,10000)}", async (int count) => Results.Json(await backend.AddSalesAsync(count)));

        QuerySemanticModel? Find(string model) => backend.Models.GetValueOrDefault(model);

        async Task<IResult> AnswerAsync<TRequest, TAnswer>(string model, HttpRequest http, Func<QuerySemanticModel, TRequest, Task<TAnswer>> answer) where TRequest : class
        {
            if (Find(model) is not { } found) return Results.NotFound();
            var request = await JsonSerializer.DeserializeAsync<TRequest>(http.Body, DataSerializer.Options, http.HttpContext.RequestAborted);
            return request is null ? Results.BadRequest() : Json(await answer(found, request));
        }
    }

    private static IResult Json<T>(T value) => Results.Json(value, DataSerializer.Options);

    private static IResult Text(string json) => Results.Text(json, "application/json");

    // What the user can be told goes to the application; the rest stays here
    private static async Task AnswerFailures(HttpContext context, RequestDelegate next)
    {
        try
        {
            await next(context);
        }
        catch (Exception e) when (e is VisualQueryException or TimeoutException or JsonException or NotSupportedException && !context.Response.HasStarted)
        {
            context.Response.StatusCode = (int)(e switch
            {
                VisualQueryException => HttpStatusCode.UnprocessableEntity,
                TimeoutException => HttpStatusCode.GatewayTimeout,
                _ => HttpStatusCode.BadRequest,
            });
            await context.Response.WriteAsync(e is VisualQueryException ? e.Message : "");
        }
    }
}
