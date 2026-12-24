using System.ComponentModel;
using System.Windows.Controls;
using EasyBI.Wpf.Designer;

namespace EasyBI.Sample.Views;

/// <summary>An editor of the application, composed with EasyBI's panes around a <see cref="DesignerContext"/>.</summary>
public partial class PanesScreen : UserControl, INotifyPropertyChanged
{
    public PanesScreen(SampleScreen screen)
    {
        Screen = screen;
        Designer = CreateDesigner(new VisualDefinition { Title = App.Texts["RevenueByCategory"], Model = "sales", Type = VisualType.Bar, Axis = [new("Product.Category")], Values = [new("Amount")] });
        InitializeComponent();
        DataContext = this;
        screen.PropertyChanged += (_, _) =>
        {
            // The same visual, in the context of the other backend
            Designer = CreateDesigner(Designer.Visual!);
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
        };
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public SampleScreen Screen { get; }

    /// <summary>The visual being changed.</summary>
    public DesignerContext Designer { get; private set; }

    private DesignerContext CreateDesigner(VisualDefinition visual)
    {
        var designer = new DesignerContext(Screen.Context);
        designer.Load(visual);
        return designer;
    }
}
