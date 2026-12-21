using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using EasyBI.Wpf.Designer;
using EasyBI.Wpf.Editor;

namespace EasyBI.Wpf.Tests;

/// <summary>
/// The menu of a field in a well (▾ or a right click on its chip), as Power BI's. Its name is typed in a box that gives it to the field when
/// the keyboard leaves it, which the windows of other tests can cause: the tests run alone.
/// </summary>
[Collection(OpenListCollection.Name)]
public class FieldMenuTests
{
    private sealed record Sale(string Region, string Channel, DateTime Date, decimal Amount);

    private static EasyBIContext Context() => EasyBIContext.Create().AddModel(
        SemanticModel.For(new[] { new Sale("North", "Web", new(2024, 1, 1), 1m) }, "sales")
            .Column(s => s.Region, "Region")
            .Column(s => s.Channel, "Channel")
            .Column(s => s.Date, "Date")
            .Column(s => s.Amount, "Amount"));

    private static readonly VisualDefinition Visual = new()
    {
        Model = "sales",
        Axis = [new("Date", DateGrain.Month), new("Region")],
        Values = [new("Amount"), new("Channel", Aggregation.DistinctCount)],
    };

    private static DesignerContext Designer()
    {
        var designer = new DesignerContext(Context());
        designer.Load(Visual);
        return designer;
    }

    private static FieldMenuItem Entry(IEnumerable<FieldMenuItem> menu, string id) => menu.Single(i => i.Id == id);

    [Fact]
    public void The_menu_of_a_value_offers_its_aggregations_time_and_sort_and_of_a_date_its_granularity()
    {
        var designer = Designer();
        var amount = designer.Values[0].Menu;
        var date = designer.Axis[0].Menu;

        Assert.Equal([FieldMenuIds.Remove, FieldMenuIds.Rename, FieldMenuIds.Move], amount.Take(3).Select(i => i.Id));
        Assert.True(Entry(amount, FieldMenuIds.AggregationPrefix + Aggregation.Sum.Id).IsChecked);
        Assert.Contains(amount, i => i.Id == FieldMenuIds.Time);
        Assert.Contains(amount, i => i.Id == FieldMenuIds.Sort);
        Assert.Equal(FieldMenuIds.Settings, amount[^1].Id);
        Assert.DoesNotContain(date, i => i.Id.StartsWith(FieldMenuIds.AggregationPrefix));
        Assert.True(Entry(Entry(date, FieldMenuIds.Grain).Items, nameof(DateGrain.Month)).IsChecked);
    }

    [Fact]
    public void Entries_of_the_menu_change_the_visual()
    {
        var designer = Designer();
        var amount = designer.Values[0];

        Entry(amount.Menu, FieldMenuIds.AggregationPrefix + Aggregation.Average.Id).Execute();
        Assert.Equal(Aggregation.Average, designer.Visual!.Values[0].Aggregation);

        var lastYear = Entry(Entry(amount.Menu, FieldMenuIds.Time).Items, "period:" + TimeIds.LastYear);
        Entry(lastYear.Items, TimeIds.PercentChange).Execute();
        Assert.Equal(new MeasureTime { Period = TimeIds.LastYear, Show = TimeIds.PercentChange }, designer.Visual!.Values[0].Time);
        Assert.True(Entry(Entry(Entry(amount.Menu, FieldMenuIds.Time).Items, "period:" + TimeIds.LastYear).Items, TimeIds.PercentChange).IsChecked);

        Entry(Entry(amount.Menu, FieldMenuIds.Sort).Items, nameof(System.ComponentModel.ListSortDirection.Descending)).Execute();
        Assert.True(designer.Visual!.Sort!.Descending);

        Entry(Entry(designer.Axis[0].Menu, FieldMenuIds.Grain).Items, nameof(DateGrain.Quarter)).Execute();
        Assert.Equal(DateGrain.Quarter, designer.Visual!.Axis[0].Grain);

        Entry(designer.Axis[1].Menu, FieldMenuIds.Remove).Execute();
        Assert.Equal(["Date"], designer.Visual!.Axis.Select(a => a.Field));
    }

    [Fact]
    public void A_value_is_shown_against_a_total_from_its_menu_or_its_settings()
    {
        var designer = Designer();
        var amount = designer.Values[0];

        Entry(Entry(amount.Menu, FieldMenuIds.ShowAs).Items, ShowAsIds.PercentOfGrandTotal).Execute();

        Assert.Equal(ShowAsIds.PercentOfGrandTotal, designer.Visual!.Values[0].ShowAs);
        Assert.Contains("% GT", amount.Badges);
        Assert.True(Entry(Entry(amount.Menu, FieldMenuIds.ShowAs).Items, ShowAsIds.PercentOfGrandTotal).IsChecked);
        Assert.DoesNotContain(designer.Axis[1].Menu, i => i.Id == FieldMenuIds.ShowAs);

        designer.SelectedItem = amount;
        var property = designer.Properties.SelectMany(s => s.Properties).Single(p => p.Key == "ShowAs");
        Assert.True(property.IsAvailable);
        Entry(Entry(amount.Menu, FieldMenuIds.ShowAs).Items, "none").Execute();
        Assert.Null(designer.Visual!.Values[0].ShowAs);
    }

    [Fact]
    public void A_field_moves_within_its_well_from_its_menu()
    {
        var designer = Designer();
        var move = Entry(designer.Values[0].Menu, FieldMenuIds.Move).Items;

        Assert.False(Entry(move, "up").Command!.CanExecute(null));
        Entry(move, "down").Execute();

        Assert.Equal(["Channel", "Amount"], designer.Visual!.Values.Select(v => v.Measure));
        Entry(Entry(designer.Values[1].Menu, FieldMenuIds.Move).Items, "top").Execute();
        Assert.Equal(["Amount", "Channel"], designer.Visual!.Values.Select(v => v.Measure));
    }

    [Fact]
    public void A_field_renamed_for_the_visual_shows_its_new_name_until_given_back_its_own()
    {
        var designer = Designer();
        var amount = designer.Values[0];

        Entry(amount.Menu, FieldMenuIds.Rename).Execute();
        Assert.Equal((true, "Amount"), (amount.IsRenaming, amount.Draft));
        amount.Draft = " Revenue ";
        amount.CommitRenameCommand.Execute(null);

        Assert.Equal(("Revenue", "Revenue"), (amount.Caption, designer.Visual!.Values[0].Caption));
        designer.Undo();
        Assert.Null(designer.Visual!.Values[0].Caption);
        designer.Redo();
        Assert.Equal("Revenue", designer.Values[0].Caption);

        // Cancelled, then its own name or a blank one: the field's
        var renamed = designer.Values[0];
        renamed.IsRenaming = true;
        renamed.Draft = "Other";
        renamed.CancelRenameCommand.Execute(null);
        Assert.Equal("Revenue", designer.Visual!.Values[0].Caption);
        renamed.IsRenaming = true;
        renamed.Draft = "Amount";
        renamed.EndRename(true);
        Assert.Null(designer.Visual!.Values[0].Caption);
    }

    [Fact]
    public void A_name_given_to_an_axis_field_is_loaded_and_saved_with_the_visual()
    {
        var designer = new DesignerContext(Context());
        designer.Load(Visual with { Axis = [new("Region") { Caption = "Zone" }], Tooltip = new() { Values = [new("Amount") { Caption = "Sold" }] } });

        Assert.Equal("Zone", designer.Axis[0].Caption);
        Assert.Equal("Zone", designer.Visual!.Axis[0].Caption);
        Assert.Equal("Sold", designer.Visual.Tooltip!.Values[0].Caption);
    }

    [Fact]
    public void A_field_renamed_for_the_visual_keeps_its_name_when_moved_to_another_well()
    {
        var designer = Designer();
        designer.Axis[1].VisualCaption = "Zone";

        designer.Drop(designer.Axis[1], Shelf.Legend);

        Assert.Equal(("Zone", "Zone"), (designer.Legend[0].Caption, designer.Visual!.Legend!.Caption));
    }

    [Fact]
    public void How_a_value_is_shown_is_reloaded_and_kept_when_it_moves()
    {
        var designer = new DesignerContext(Context());
        designer.Load(Visual with { Values = [new("Amount") { ShowAs = ShowAsIds.PercentOfRowTotal }, new("Channel", Aggregation.DistinctCount)] });
        Assert.Equal(ShowAsIds.PercentOfRowTotal, designer.Values[0].ShowAs);

        designer.Drop(designer.Values[0], Shelf.Values, 2);
        Assert.Equal(ShowAsIds.PercentOfRowTotal, designer.Visual!.Values[1].ShowAs);

        designer.Load(Visual with { Tooltip = new() { Values = [new("Amount") { ShowAs = ShowAsIds.PercentOfGrandTotal }] } });
        Assert.Equal(ShowAsIds.PercentOfGrandTotal, designer.TooltipValues[0].ShowAs);
        Assert.Equal(ShowAsIds.PercentOfGrandTotal, designer.Visual!.Tooltip!.Values[0].ShowAs);
    }

    [Fact]
    public void A_comparison_picked_in_the_menu_keeps_what_the_menu_does_not_show()
    {
        var designer = Designer();
        var amount = designer.Values[0];
        amount.Time = new MeasureTime { Accumulation = TimeIds.YearToDate, Period = TimeIds.Offset, Count = 3, Unit = TimeUnit.Month };

        var offset = Entry(Entry(amount.Menu, FieldMenuIds.Time).Items, "period:" + TimeIds.Offset);
        Assert.True(Entry(offset.Items, TimeIds.Value).IsChecked);
        Entry(offset.Items, TimeIds.Change).Execute();

        Assert.Equal(new MeasureTime { Accumulation = TimeIds.YearToDate, Period = TimeIds.Offset, Count = 3, Unit = TimeUnit.Month, Show = TimeIds.Change },
            designer.Visual!.Values[0].Time);
    }

    [Fact]
    public void A_field_opening_a_hierarchy_is_not_renamed()
    {
        var designer = new DesignerContext(Context());
        designer.Load(Visual with { Axis = [new("Date", DateGrain.Year) { Hierarchy = "Date" }] });

        Assert.False(Entry(designer.Axis[0].Menu, FieldMenuIds.Rename).IsEnabled);
    }

    [Fact]
    public void The_application_adds_and_removes_entries_of_the_menu()
    {
        var designer = Designer();
        var picked = 0;
        designer.FieldMenuBuilding += (_, e) =>
        {
            e.Items.Remove(e.Items.Single(i => i.Id == FieldMenuIds.Rename));
            e.Items.Add(new FieldMenuItem("explain", () => $"Explain {e.Item.Caption}", () => picked++));
        };

        var menu = designer.Values[0].Menu;
        Entry(menu, "explain").Execute();

        Assert.DoesNotContain(menu, i => i.Id == FieldMenuIds.Rename);
        Assert.Equal(("Explain Amount", 1), (Entry(menu, "explain").Header, picked));
    }

    [Fact]
    public void A_chip_of_the_editor_opens_its_menu_and_is_renamed_in_place() => Sta.Run(() =>
    {
        var editor = new VisualEditor { Context = Context(), Visual = Visual };
        var window = new Window { Content = editor, Width = 1200, Height = 700, ShowActivated = false, ShowInTaskbar = false, WindowStyle = WindowStyle.None, Left = -3000 };
        window.Show();
        try
        {
            var chip = Descendants(editor).OfType<Border>().First(b => b.DataContext is ShelfItem { Field.Name: "Amount" } && ChipMenu.GetIsEnabled(b));
            Assert.True(ChipMenu.Fill(chip));
            var items = chip.ContextMenu!.Items.OfType<MenuItem>().ToArray();
            Assert.Equal(FieldMenuIds.Remove, items[0].Tag);
            Assert.True(items.Single(i => Equals(i.Tag, FieldMenuIds.AggregationPrefix + Aggregation.Sum.Id)).IsChecked);

            items.Single(i => Equals(i.Tag, FieldMenuIds.Rename)).Command.Execute(null);
            Dispatcher().Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
            var box = Descendants(chip).OfType<TextBox>().Single();
            Assert.Equal((Visibility.Visible, "Amount"), (box.Visibility, box.SelectedText));
            box.SelectedText = "Revenue";
            box.RaiseEvent(new System.Windows.Input.KeyboardFocusChangedEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, 0, box, editor)
                { RoutedEvent = System.Windows.Input.Keyboard.LostKeyboardFocusEvent });
            Assert.Equal("Revenue", editor.Visual!.Values[0].Caption);
        }
        finally
        {
            window.Close();
        }
    });

    private static System.Windows.Threading.Dispatcher Dispatcher() => System.Windows.Threading.Dispatcher.CurrentDispatcher;

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }
}
