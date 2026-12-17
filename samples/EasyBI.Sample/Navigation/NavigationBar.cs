using System.Windows.Controls;
using System.Windows;
using EasyBI.Core;
using EasyBI.Wpf;

namespace EasyBI.Sample.Navigation;

/// <summary>
/// The path of a <see cref="DashboardNavigation"/>: a Back button, then the reports followed, each one a button going
/// back to it, the current one last. Collapsed while the user has not followed a link.
/// </summary>
public sealed class NavigationBar : ContentControl
{
    public static readonly DependencyProperty NavigationProperty = DependencyProperty.Register(
        nameof(Navigation), typeof(DashboardNavigation), typeof(NavigationBar), new PropertyMetadata(null, OnNavigationChanged));

    public NavigationBar()
    {
        Focusable = false;
        SetResourceReference(ForegroundProperty, EasyBITheme.ForegroundBrushKey);
        // Listens only while shown, so that a navigation living longer does not hold the bar; rebuilt when shown again
        Loaded += (_, _) =>
        {
            EasyBILocalization.CultureChanged += OnCultureChanged;
            Listen(Navigation, true);
            Build();
        };
        Unloaded += (_, _) =>
        {
            EasyBILocalization.CultureChanged -= OnCultureChanged;
            Listen(Navigation, false);
        };
        Build();
    }

    public DashboardNavigation? Navigation
    {
        get => (DashboardNavigation?)GetValue(NavigationProperty);
        set => SetValue(NavigationProperty, value);
    }

    private static void OnNavigationChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var bar = (NavigationBar)d;
        if (bar.IsLoaded)
        {
            bar.Listen(e.OldValue as DashboardNavigation, false);
            bar.Listen(e.NewValue as DashboardNavigation, true);
        }
        bar.Build();
    }

    private void Listen(DashboardNavigation? navigation, bool listen)
    {
        if (navigation is null) return;
        navigation.History.Changed -= OnHistoryChanged;
        if (listen) navigation.History.Changed += OnHistoryChanged;
    }

    private void OnHistoryChanged(object? sender, EventArgs e) => Build();

    private void OnCultureChanged(object? sender, EventArgs e) => Dispatcher.InvokeAsync(Build);

    private void Build()
    {
        var path = Navigation?.History.Path ?? [];
        Visibility = path.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        var panel = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        if (path.Count > 1)
        {
            var back = new Button { Content = "← " + App.Texts["NavigationBack"], Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 12, 0) };
            back.ToolTip = string.Format(EasyBILocalization.FormatCulture, App.Texts["NavigationBackTooltip"], path[^2].Caption);
            back.Click += (_, _) => Navigation?.GoBack();
            panel.Children.Add(back);
            for (var i = 0; i < path.Count; i++)
            {
                if (i > 0) panel.Children.Add(Muted(" › "));
                if (i == path.Count - 1)
                {
                    panel.Children.Add(new TextBlock { Text = path[i].Caption, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
                    continue;
                }
                var index = i;
                var step = new Button { Content = path[i].Caption, Padding = new Thickness(6, 1, 6, 1) };
                step.Click += (_, _) => Navigation?.GoBack(index);
                panel.Children.Add(step);
            }
        }
        Content = panel;
    }

    private static TextBlock Muted(string text)
    {
        var block = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center };
        block.SetResourceReference(TextBlock.ForegroundProperty, EasyBITheme.MutedForegroundBrushKey);
        return block;
    }
}
