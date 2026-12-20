using System.Windows;
using System.Windows.Controls;

namespace EasyBI.Wpf.Editor;

/// <summary>
/// The frame of a pane beside a page: a title, a button that folds the pane into a strip keeping its title, and the content. The panes of
/// the <see cref="ReportEditor"/> are in one; an application puts its own in another, in a slot of the editor
/// (<see cref="ReportEditorSlots.Panes"/>): <c>&lt;bi:EditorPane Header="Comments"&gt;...&lt;/bi:EditorPane&gt;</c>.
/// </summary>
public class EditorPane : HeaderedContentControl
{
    /// <summary>Whether the content is shown (two-way; true by default), rather than the strip with the title.</summary>
    public static readonly DependencyProperty IsOpenProperty = DependencyProperty.Register(
        nameof(IsOpen), typeof(bool), typeof(EditorPane), new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    /// <summary>The width of the pane while it is open.</summary>
    public static readonly DependencyProperty OpenWidthProperty = DependencyProperty.Register(
        nameof(OpenWidth), typeof(double), typeof(EditorPane), new PropertyMetadata(250d));

    static EditorPane() =>
        DefaultStyleKeyProperty.OverrideMetadata(typeof(EditorPane), new FrameworkPropertyMetadata(typeof(EditorPane)));

    public bool IsOpen
    {
        get => (bool)GetValue(IsOpenProperty);
        set => SetValue(IsOpenProperty, value);
    }

    public double OpenWidth
    {
        get => (double)GetValue(OpenWidthProperty);
        set => SetValue(OpenWidthProperty, value);
    }
}
