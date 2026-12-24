using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using EasyBI.Sample;
using EasyBI.Sample.Backend;
using EasyBI.Sample.Views;
using EasyBI.Wpf.Dashboard;
using EasyBI.Wpf.Editor;

namespace EasyBI.Wpf.Tests;

/// <summary>Going from a screen of the sample to another, and from a backend to another: each keeps its report.</summary>
public class SampleScreenTests
{
    [Fact]
    public void A_report_keeps_its_measures_and_changes_when_other_screens_open() => Run(async () =>
    {
        var session = new SampleSession();
        var view = new ReportView(session.NewScreen());
        await view.ShowAsync("calculations");
        Rename(view, "Changed");
        var measures = Report(view).Measures.Select(m => m.Name).ToArray();
        Assert.NotEmpty(measures);

        var dashboard = new DashboardScreen(session.NewScreen());
        await view.ShowAsync("filters");
        await view.ShowAsync("calculations");

        Assert.Equal("Changed", Report(view).Pages[0].Title);
        Assert.Equal(measures, Editor(view).Dashboard.Capture().Measures.Select(m => m.Name));
        Assert.NotEmpty(((DashboardView)dashboard.FindName("Dashboard")).Capture().Variables);
    });

    [Fact]
    public void A_changed_report_is_not_kept_under_the_one_being_loaded() => Run(async () =>
    {
        await using var server = await Task.Run(() => BackendServer.StartAsync());
        var session = new SampleSession();
        await session.UseServerAsync(new Uri(server.Urls.First()));
        var view = new ReportView(session.NewScreen());
        await view.ShowAsync("look");
        Rename(view, "Changed");

        // Two clicks in the menu before the first report comes
        var first = view.ShowAsync("layout");
        var second = view.ShowAsync("filters");
        Assert.False(((Button)view.FindName("SaveButton")).IsEnabled);
        await Task.WhenAll(first, second);
        Assert.Equal(Titles("filters"), Report(view).Pages.Select(p => p.Title));

        await view.ShowAsync("layout");
        Assert.Equal(Titles("layout"), Report(view).Pages.Select(p => p.Title));
        await view.ShowAsync("look");
        Assert.Equal("Changed", Report(view).Pages[0].Title);
    });

    [Fact]
    public void Each_backend_keeps_its_own_changes_and_saved_reports() => Run(async () =>
    {
        await using var server = await Task.Run(() => BackendServer.StartAsync());
        var session = new SampleSession();
        var view = new ReportView(session.NewScreen());
        await view.ShowAsync("look");
        Rename(view, "Saved here");
        ((Button)view.FindName("SaveButton")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await view.ShowAsync("layout");
        Rename(view, "Changed here");

        await session.UseServerAsync(new Uri(server.Urls.First()));
        await view.ShowAsync("layout");
        Assert.Equal(Titles("layout"), Report(view).Pages.Select(p => p.Title));
        await view.ShowAsync("look");
        Assert.Equal(Titles("look"), Report(view).Pages.Select(p => p.Title));

        await session.UseLocalAsync();
        await view.ShowAsync("layout");
        Assert.Equal("Changed here", Report(view).Pages[0].Title);
        await view.ShowAsync("look");
        Assert.Equal("Saved here", Report(view).Pages[0].Title);
    });

    [Fact]
    public void A_server_that_stopped_is_reported_without_a_window() => Run(async () =>
    {
        var server = await Task.Run(() => BackendServer.StartAsync());
        var session = new SampleSession();
        await session.UseServerAsync(new Uri(server.Urls.First()));
        var view = new ReportView(session.NewScreen());
        await server.DisposeAsync();

        await view.ShowAsync("look");

        Assert.NotEqual("", session.Status);
    });

    // The screens answer on their thread: it goes on until the test ends
    private static void Run(Func<Task> body) => Sta.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var frame = new DispatcherFrame();
        var test = body();
        test.ContinueWith(_ => frame.Continue = false, TaskScheduler.Default);
        Dispatcher.PushFrame(frame);
        test.GetAwaiter().GetResult();
    });

    private static IEnumerable<string> Titles(string id) =>
        EasyBI.Sample.Reports.DemoReports.Create(id, CultureInfo.InvariantCulture)!.Pages.Select(p => p.Title);

    private static ReportEditor Editor(ReportView view) => (ReportEditor)view.FindName("Editor");

    private static ReportDefinition Report(ReportView view) => Editor(view).Report!;

    // As the user does: a change of the page, which the editor writes in its report
    private static void Rename(ReportView view, string title)
    {
        var editor = Editor(view);
        editor.Report = editor.Report! with { Pages = [editor.Report.Pages[0] with { Title = title }, .. editor.Report.Pages.Skip(1)] };
    }
}
