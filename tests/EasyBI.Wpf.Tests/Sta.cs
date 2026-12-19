using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Threading;

namespace EasyBI.Wpf.Tests;

/// <summary>WPF elements need a single-threaded apartment: runs a test body on a dedicated STA thread.</summary>
internal static class Sta
{
    // WPF expects one UI thread: the static constructors of its controls take its resource lock and each other. Two tests
    // starting them at the same time wait for each other forever, so that a single thread runs them all first.
    private static readonly Lazy<bool> Initialized = new(() =>
    {
        OnThread(() =>
        {
            foreach (var assembly in new[] { typeof(FrameworkElement).Assembly, typeof(VisualView).Assembly })
                foreach (var type in assembly.GetTypes().Where(t => typeof(DependencyObject).IsAssignableFrom(t) && !t.ContainsGenericParameters))
                    RuntimeHelpers.RunClassConstructor(type.TypeHandle);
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
