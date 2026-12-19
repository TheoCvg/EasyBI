using System.Windows;
using System.Windows.Threading;
using EasyBI.Wpf.Designer;

namespace EasyBI.Wpf.Tests;

/// <summary>The filters of a page reach the visuals of the related models.</summary>
public class RelationUiTests
{
    private sealed record Customer(int Id, string Country);

    private sealed record Sale(int Customer, string Product, decimal Amount);

    private static EasyBIContext Context(List<Sale>? sales = null, List<Customer>? customers = null) => EasyBIContext.Create()
        .AddModel(SemanticModel.For(sales ?? [new(1, "Bike", 10m), new(2, "Helmet", 20m), new(2, "Lock", 40m)], "sales").Column(s => s.Customer, aggregation: Aggregation.None))
        .AddModel(SemanticModel.For(customers ?? [new(1, "France"), new(2, "Japan")], "customers").Column(c => c.Id));

    private static void WaitFor(RecordingRenderer renderer, params string[] categories)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!Categories().SequenceEqual(categories) && DateTime.UtcNow < deadline)
        {
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
            Thread.Sleep(5);
        }
        Assert.Equal(categories, Categories());

        IEnumerable<string> Categories() => renderer.Visual?.X?.Categories ?? [];
    }

    [Fact]
    public void A_visual_follows_the_filters_the_variables_and_the_data_of_the_related_models() => Sta.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var renderer = new RecordingRenderer();
        List<Customer> customers = [new(1, "France"), new(2, "Japan")];
        var context = Context(customers: customers).UseRenderer(renderer).Relate("sales", "Customer", "customers", "Id");
        var filters = new FilterContext();
        var view = new VisualView
        {
            Context = context,
            FilterContext = filters,
            Definition = new() { Model = "sales", Type = VisualType.Bar, Axis = [new("Product")], Values = [new("Amount")] },
        };
        var window = new Window { Content = view, Width = 300, Height = 200, Left = -10000, Top = -10000, ShowActivated = false, ShowInTaskbar = false };
        window.Show();
        try
        {
            WaitFor(renderer, "Bike", "Helmet", "Lock");
            context.Variables.Set(new() { Name = "Country", Formula = "\"France\"", Value = "France" });
            filters.SetFilter("customers", new("Country", FilterOperator.In, [VariableReferences.Reference("Country")]));
            WaitFor(renderer, "Bike");

            context.Variables.SetValue("Country", "Japan");
            WaitFor(renderer, "Helmet", "Lock");

            // The customer moved: the sales did not change, but those shown do
            customers.Add(new(1, "Japan"));
            context.RefreshData("customers");
            WaitFor(renderer, "Bike", "Helmet", "Lock");

            filters.RemoveFilter("customers", "Country");
            Assert.Empty(view.InteractionFor(null)!.Visual.Filters);
        }
        finally
        {
            window.Close();
        }
    });

    [Theory]
    [InlineData(false, FilterOperator.NotIn, "France")]
    [InlineData(true, FilterOperator.In, "Germany,Japan")]
    public void A_filter_on_a_model_that_filters_others_says_the_values_it_keeps(bool keepsListed, FilterOperator @operator, string values) => Sta.Run(() =>
    {
        var model = Context(customers: [new(1, "France"), new(2, "Germany"), new(3, "Japan")]).Models[1];
        var filter = new FilterItem(model.Metadata.GetField("Country"), model, () => { }) { KeepsListed = keepsListed };
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        _ = filter.Values;
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (filter.Values.Count < 3 && DateTime.UtcNow < deadline) Dispatcher.CurrentDispatcher.Invoke(() => Thread.Sleep(5), DispatcherPriority.ContextIdle);

        filter.Values[0].IsChecked = false;

        Assert.Equal((@operator, values), (filter.ToFilterSpec()!.Operator, string.Join(",", filter.ToFilterSpec()!.Values)));
    });

    [Fact]
    public void Models_are_related_on_columns_holding_the_same_type_of_values()
    {
        var context = Context();

        Assert.Throws<KeyNotFoundException>(() => context.Relate("sales", "Customer", "stores", "Id"));
        Assert.Throws<KeyNotFoundException>(() => context.Relate("sales", "Gone", "customers", "Id"));
        Assert.Throws<ArgumentException>(() => context.Relate("sales", "Product", "customers", "Id"));
        Assert.Empty(context.Relations.Relations);

        context.Relate("sales", "Customer", "customers", "Id", bothWays: true);
        Assert.Equal(new ModelRelation("sales", "Customer", "customers", "Id") { BothWays = true }, Assert.Single(context.Relations.Relations));
    }
}
