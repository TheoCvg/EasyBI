using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace EasyBI.Wpf.Renderers;

/// <summary>Built-in renderer: shows the rows of a table in a DataGrid.</summary>
public sealed class TableRenderer : IVisualRenderer
{
    // Headers follow the theme (the system's stay light whatever the theme)
    internal static readonly Style HeaderStyle = CreateHeaderStyle();

    public string Name => "EasyBI Table";

    private static Style CreateHeaderStyle()
    {
        var style = new Style(typeof(System.Windows.Controls.Primitives.DataGridColumnHeader));
        style.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
        style.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension(EasyBITheme.MutedForegroundBrushKey)));
        style.Setters.Add(new Setter(Control.BorderBrushProperty, new DynamicResourceExtension(EasyBITheme.GridLineBrushKey)));
        style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0, 0, 0, 1)));
        style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(4)));
        style.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.SemiBold));
        // Shared by every grid, whatever its thread: a sealed style belongs to none
        style.Seal();
        return style;
    }

    /// <summary>A line of the grid: the values of a row, the texts of its dimensions and the looks of its measures.</summary>
    private sealed record Line(object?[] Values, IReadOnlyList<string?> Texts, IReadOnlyList<ValueStyle?>? Styles);

    public RendererCapabilities Capabilities { get; } = new(new HashSet<VisualType> { VisualType.Table });

    public FrameworkElement Render(VisualDescription visual, IVisualHost host)
    {
        var table = visual.Table ?? throw new ArgumentException("The description has no table.", nameof(visual));
        var data = table.Data;
        var grid = Grid(data.Rows.Select((row, r) => new Line(row, table.Texts[r], table.Styles?[r])).ToList());

        for (var i = 0; i < data.Columns.Count; i++)
        {
            var column = data.Columns[i];
            var index = i;
            if (column.Role == ResultRole.Measure && table.Styles?.Any(row => row[index] is not null) == true)
            {
                grid.Columns.Add(FormattedColumn(column.Caption, $"{nameof(Line.Values)}[{i}]", column.Format,
                    new Binding($"{nameof(Line.Styles)}[{i}]") { Converter = new ThemeConverter(host.Theme) }));
                continue;
            }
            // A dimension shows its text (the visual's labels, the periods...)
            var binding = column.Role == ResultRole.Measure
                ? new Binding($"{nameof(Line.Values)}[{i}]")
                {
                    ConverterCulture = EasyBILocalization.FormatCulture,
                    StringFormat = $"{{0:{column.Format ?? "#,##0.##"}}}",
                }
                : new Binding($"{nameof(Line.Texts)}[{i}]");

            var style = new Style(typeof(TextBlock));
            if (column.Role == ResultRole.Measure)
                style.Setters.Add(new Setter(TextBlock.TextAlignmentProperty, TextAlignment.Right));

            grid.Columns.Add(new DataGridTextColumn
            {
                Header = column.Caption,
                Binding = binding,
                ElementStyle = style,
                Width = new DataGridLength(1, DataGridLengthUnitType.Star),
            });
        }
        if (host.Highlight is { Count: > 0 } highlight)
        {
            // Rows are recycled while scrolling: their opacity is set each time one shows a row
            grid.LoadingRow += (_, e) =>
                e.Row.Opacity = highlight.IsRowEmphasized(e.Row.GetIndex()) ? 1 : SelectionFilters.DimmedOpacity;
        }
        if (host.CanSelect)
        {
            grid.Cursor = System.Windows.Input.Cursors.Hand;
            grid.PreviewMouseLeftButtonUp += (_, e) =>
            {
                if (ItemsControl.ContainerFromElement(grid, (DependencyObject)e.OriginalSource) is DataGridRow row)
                    host.Select(new RowSelection(row.GetIndex()));
            };
        }
        if (host.HasMenu)
        {
            grid.PreviewMouseRightButtonUp += (_, e) =>
            {
                var row = ItemsControl.ContainerFromElement(grid, (DependencyObject)e.OriginalSource) as DataGridRow;
                host.OpenMenu(row is null ? null : new RowSelection(row.GetIndex()));
                e.Handled = true;
            };
        }
        return grid;
    }

    /// <summary>
    /// A column of numbers drawn by <see cref="FormattedValue"/>: <paramref name="path"/> gives the value,
    /// <paramref name="style"/> its <see cref="ValueStyle"/>.
    /// </summary>
    internal static DataGridTemplateColumn FormattedColumn(string header, string path, string? format, BindingBase style, BindingBase? opacity = null)
    {
        var cell = new FrameworkElementFactory(typeof(FormattedValue));
        cell.SetBinding(FormattedValue.TextProperty, new Binding(path)
        {
            StringFormat = $"{{0:{format ?? "#,##0.##"}}}",
            ConverterCulture = EasyBILocalization.FormatCulture,
            TargetNullValue = "",
        });
        cell.SetBinding(FormattedValue.ValueStyleProperty, style);
        if (opacity is not null) cell.SetBinding(UIElement.OpacityProperty, opacity);
        return new DataGridTemplateColumn
        {
            Header = header,
            CellTemplate = new DataTemplate { VisualTree = cell },
            Width = new DataGridLength(1, DataGridLengthUnitType.Star),
        };
    }

    /// <summary>A read-only grid in the theme's colors, without columns yet (shared with <see cref="MatrixRenderer"/>).</summary>
    internal static DataGrid Grid(System.Collections.IEnumerable items)
    {
        return new DataGrid
        {
            AutoGenerateColumns = false,
            IsReadOnly = true,
            CanUserSortColumns = false,
            HeadersVisibility = DataGridHeadersVisibility.Column,
            GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
            Background = Brushes.Transparent,
            RowBackground = Brushes.Transparent,
            // A minimum, not a fixed height: control libraries give cells larger paddings
            MinRowHeight = 26,
            BorderThickness = new Thickness(0),
            ItemsSource = items,
            ColumnHeaderStyle = HeaderStyle,
        }
            .Themed(DataGrid.HorizontalGridLinesBrushProperty, EasyBITheme.GridLineBrushKey)
            .Themed(DataGrid.AlternatingRowBackgroundProperty, EasyBITheme.SurfaceAltBrushKey)
            .Themed(Control.ForegroundProperty, EasyBITheme.ForegroundBrushKey);
    }
}

/// <summary>The look of a cell, in the colors of the theme.</summary>
internal sealed class ThemeConverter(BiTheme theme) : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => (value as ValueStyle)?.In(theme);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
