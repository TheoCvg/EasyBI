using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Threading;
using LiveChartsCore.Defaults;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.WPF;

namespace EasyBI.Wpf.Tests;

/// <summary>WPF elements need a single-threaded apartment: runs a test body on a dedicated STA thread.</summary>
internal static class Sta
{
    // WPF expects one UI thread: the static constructors of its controls take its resource lock and each other. Two tests
    // starting them at the same time wait for each other forever, so that a single thread runs them all first. Those of
    // LiveCharts2 write in a collection they share, which two threads corrupt.
    private static readonly Lazy<bool> Initialized = new(() =>
    {
        OnThread(() =>
        {
            foreach (var assembly in new[] { typeof(FrameworkElement).Assembly, typeof(VisualView).Assembly })
                foreach (var type in assembly.GetTypes().Where(t => typeof(DependencyObject).IsAssignableFrom(t) && !t.ContainsGenericParameters))
                    RuntimeHelpers.RunClassConstructor(type.TypeHandle);
            // What the renderer makes
            _ = new object[]
            {
                new CartesianChart(), new PieChart(), new Axis(), new RectangularSection(),
                new LineSeries<ObservableValue>(), new ColumnSeries<ObservableValue>(), new StackedColumnSeries<ObservableValue>(),
                new LineSeries<ObservablePoint>(), new ColumnSeries<ObservablePoint>(), new StackedColumnSeries<ObservablePoint>(),
                new ScatterSeries<WeightedPoint>(), new CandlesticksSeries<FinancialPointI>(), new PieSeries<double>(),
            };
        });
        return true;
    });

    public static void Run(Action body)
    {
        _ = Initialized.Value;
        OnThread(body);
    }

    private static void OnThread(Action body)
    {
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                // No modifier key held, whatever the person at the machine is pressing; a test simulates its own
                using var keys = ModifierKeysState.Simulate(System.Windows.Input.ModifierKeys.None);
                body();
            }
            catch (Exception ex)
            {
                failure = ExceptionDispatchInfo.Capture(ex);
            }
            finally
            {
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        failure?.Throw();
    }
}
