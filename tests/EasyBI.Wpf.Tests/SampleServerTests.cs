using System.Diagnostics;
using System.Globalization;
using EasyBI.Sample.Backend;

namespace EasyBI.Wpf.Tests;

/// <summary>The sample's server: what it does besides answering the visuals (see <see cref="SampleReportTests"/>).</summary>
public class SampleServerTests
{
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");

    [Fact]
    public async Task The_application_starts_its_server_and_stops_it()
    {
        var server = await ServerProcess.StartAsync();
        using var process = Process.GetProcessById(server.Id);

        await using (var backend = await RemoteBackend.ConnectAsync(server.Address, server))
        {
            Assert.Equal(["sales", "customers", "regions", "budgets"], backend.Models.Keys);
            Assert.Equal("127.0.0.1", backend.Address.Host);
        }

        Assert.True(process.HasExited);
    }

    [Fact]
    public async Task Reports_are_saved_on_the_server_until_they_are_reset()
    {
        await using var server = await BackendServer.StartAsync();
        await using var backend = await RemoteBackend.ConnectAsync(new Uri(server.Urls.First()));
        await using var other = await RemoteBackend.ConnectAsync(new Uri(server.Urls.First()));
        var report = (await backend.GetReportAsync("overview", English))!;

        await backend.SaveReportAsync("overview", report with { Title = "Mine" });
        Assert.Equal("Mine", (await other.GetReportAsync("overview", English))!.Title);

        await other.ResetReportAsync("overview");
        Assert.Equal(report.Title, (await backend.GetReportAsync("overview", English))!.Title);
        Assert.Null(await backend.GetReportAsync("unknown", English));
    }

    [Fact]
    public async Task The_texts_and_captions_come_in_the_language_asked()
    {
        await using var server = await BackendServer.StartAsync();
        await using var backend = await RemoteBackend.ConnectAsync(new Uri(server.Urls.First()));

        Assert.Equal("Types de visuels", (await backend.GetReportAsync("types", CultureInfo.GetCultureInfo("fr-FR")))!.Title);
        Assert.Equal("Visual types", (await backend.GetReportAsync("types", English))!.Title);
    }

    [Fact]
    public async Task New_sales_and_an_unavailable_source_reach_the_application()
    {
        await using var server = await BackendServer.StartAsync();
        await using var backend = await RemoteBackend.ConnectAsync(new Uri(server.Urls.First()));
        var count = new AnalyticQuery([], [new("Count")]);

        Assert.Equal(20_500, await backend.AddSalesAsync(500));
        Assert.Equal(20_500, Convert.ToInt32((await backend.Models["sales"].ExecuteAsync(count)).Rows[0][0], CultureInfo.InvariantCulture));

        await backend.UseSalesAsync(SalesSource.Unavailable);
        await Assert.ThrowsAsync<TimeoutException>(() => backend.Models["sales"].ExecuteAsync(count));
    }
}
