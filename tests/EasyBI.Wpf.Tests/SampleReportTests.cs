using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using EasyBI.Sample;
using EasyBI.Sample.Backend;
using EasyBI.Sample.Reports;

namespace EasyBI.Wpf.Tests;

/// <summary>The reports of the sample: each visual draws, and draws the same whether its data is in the process or behind a server.</summary>
public class SampleReportTests
{
    public static IEnumerable<object[]> Reports => DemoReports.All.Select(r => r.Id).Concat(DemoReports.Linked).Select(id => new object[] { id });

    [Theory]
    [MemberData(nameof(Reports))]
    public void A_report_draws_the_same_in_memory_and_behind_a_server(string id) => Sta.Run(() =>
    {
        var session = new SampleSession();
        var local = Draw(session, id);
        // On another thread: the server must not wait for this one
        var server = Wait(Task.Run(() => BackendServer.StartAsync()));
        try
        {
            Wait(session.UseServerAsync(new Uri(server.Urls.First())));
            Assert.True(session.IsRemote);
            var remote = Draw(session, id);

            Assert.Equal(local.Keys, remote.Keys);
            foreach (var visual in local.Keys) Assert.Equal(local[visual], remote[visual]);
        }
        finally
        {
            Wait(Task.Run(() => server.DisposeAsync().AsTask()));
        }
    });

    [Theory]
    [InlineData("en-US")]
    [InlineData("fr-FR")]
    public void The_reports_are_valid_in_each_language(string language) => Sta.Run(() =>
    {
        var context = new SampleSession().NewScreen().Context;
        foreach (var id in DemoReports.All.Select(r => r.Id).Concat(DemoReports.Linked))
        {
            var report = DemoReports.Create(id, CultureInfo.GetCultureInfo(language))!;
            Assert.Empty(context.Validate(report));
            // As the server sends it
            Assert.Equal(ReportSerializer.Serialize(report), ReportSerializer.Serialize(ReportSerializer.Deserialize(ReportSerializer.Serialize(report))));
        }
    });

    [Fact]
    public void The_reports_show_every_built_in_type()
    {
        var shown = DemoReports.All.SelectMany(r => DemoReports.Create(r.Id, CultureInfo.InvariantCulture)!.Pages).SelectMany(p => p.Visuals).Select(v => v.Type).ToHashSet();

        Assert.Empty(new VisualTypeCatalog().Definitions.Select(t => t.Type).Except(shown));
        Assert.Contains(RankingRenderer.Ranking, shown);
    }

    // What the visuals of a report give their renderer, as JSON, by page and visual
    private static SortedDictionary<string, string> Draw(SampleSession session, string id)
    {
        var context = session.NewScreen().Context;
        var recorder = new Recorder(context.VisualTypes.Definitions.Select(t => t.Type));
        context.UseRenderer(recorder);
        context.ActiveRenderer = recorder;
        var failures = new List<string>();
        context.VisualFailed += (_, e) => failures.Add($"{e.Visual.Id}: {e.Exception.Message}");

        var report = Wait(session.Backend.GetReportAsync(id, CultureInfo.GetCultureInfo("en-US")))!;
        Assert.Empty(context.Validate(report));
        context.Measures.Load(report.Measures);
        context.Variables.Load(report.Variables);
        context.Columns.Load(report.Columns);
        context.Hierarchies.Load(report.Hierarchies);
        context.Comparisons.Load(report.ComparisonPeriods, report.ComparisonOutputs);
        var drawn = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var page in report.Pages)
        {
            var filters = new FilterContext();
            filters.Load(report.Filters);
            filters.LoadPage(page);
            recorder.Drawn.Clear();
            var views = new WrapPanel();
            // A variable shows its control, whatever the renderer
            var visuals = page.Visuals.Where(v => v.Type != VisualType.Variable).ToArray();
            foreach (var visual in visuals) views.Children.Add(new VisualView { Context = context, Definition = visual, FilterContext = filters, Width = 400, Height = 300 });
            var window = new Window { Content = views, Left = -20000, Top = -20000, Width = 1300, Height = 900, ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual };
            window.Show();
            try
            {
                WaitUntil(() => failures.Count > 0 || visuals.All(v => recorder.Drawn.ContainsKey(v.Id)),
                    () => $"Not drawn in {id}/{page.Id}: " + string.Join(", ", visuals.Select(v => v.Id).Except(recorder.Drawn.Keys)));
                Assert.Empty(failures);
            }
            finally
            {
                window.Close();
            }
            foreach (var visual in visuals)
            {
                var (description, points) = recorder.Drawn[visual.Id];
                if (!visual.Type.IsContent()) Assert.True(points > 0, $"{id}/{page.Id}/{visual.Id} shows nothing");
                drawn[$"{page.Id}/{visual.Id}"] = description;
            }
        }
        return drawn;
    }

    private static T Wait<T>(Task<T> task)
    {
        Wait((Task)task);
        return task.Result;
    }

    private static void Wait(Task task)
    {
        WaitUntil(() => task.IsCompleted, () => "The backend did not answer");
        task.GetAwaiter().GetResult();
    }

    // Lets the visuals go on until a condition holds
    private static void WaitUntil(Func<bool> condition, Func<string> otherwise)
    {
        var watch = Stopwatch.StartNew();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        while (!condition())
        {
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), otherwise());
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, () => frame.Continue = false);
            Dispatcher.PushFrame(frame);
            Thread.Sleep(5);
        }
    }

    // Draws nothing, and keeps what it is given
    private sealed class Recorder(IEnumerable<VisualType> types) : IVisualRenderer
    {
        public string Name => "Recorder";

        public RendererCapabilities Capabilities { get; } = new(types.ToHashSet());

        public Dictionary<string, (string Description, int Points)> Drawn { get; } = [];

        public FrameworkElement Render(VisualDescription visual, IVisualHost host)
        {
            var points = visual.Series.Sum(s => s.Points.Count) + visual.Values.Count + (visual.Gauge is null ? 0 : 1) + (visual.Table?.Texts.Count ?? 0) + (visual.Matrix is null ? 0 : 1);
            // 1.40 in memory comes back as 1.4: the numbers are the same, not their text
            var json = Regex.Replace(JsonSerializer.Serialize(visual, DataSerializer.Options), @"-?\d+\.\d+(E[+-]?\d+)?",
                n => double.Parse(n.Value, CultureInfo.InvariantCulture).ToString("G10", CultureInfo.InvariantCulture));
            Drawn[visual.Id] = (json, points);
            return new Border();
        }
    }
}
