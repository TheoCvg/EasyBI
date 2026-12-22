using System.Windows;
using System.Windows.Controls;

namespace EasyBI.Wpf.Designer;

/// <summary>Chooses a color of a report. Its data context is the <see cref="ColorChoice"/>.</summary>
public class ColorEditor : Control
{
    static ColorEditor() => DefaultStyleKeyProperty.OverrideMetadata(typeof(ColorEditor), new FrameworkPropertyMetadata(typeof(ColorEditor)));
}
