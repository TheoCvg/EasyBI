using System.Windows;
using System.Windows.Controls;
using EasyBI.Wpf;

namespace EasyBI.Sample.Views;

/// <summary>Shows a text (some JSON) in a window.</summary>
internal static class TextWindow
{
    public static void Show(DependencyObject from, string title, string text)
    {
        var window = new Window
        {
            Title = title,
            Owner = Window.GetWindow(from),
            Width = 800,
            Height = 700,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new TextBox
            {
                Text = text,
                IsReadOnly = true,
                FontFamily = new("Consolas"),
                VerticalContentAlignment = VerticalAlignment.Top,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            },
        };
        window.SetResourceReference(Control.BackgroundProperty, EasyBITheme.BackgroundBrushKey);
        window.Show();
    }
}
