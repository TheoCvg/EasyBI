using System.Windows;
using System.Windows.Threading;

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

    [Fact]
    public void Unchecking_a_value_in_the_filter_bar_leaves_out_the_rows_that_the_list_does_not_show() => Sta.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var context = Context(customers: [new(1, "France"), new(2, "Germany"), new(3, "Japan")]).Relate("sales", "Customer", "customers", "Id");
        var filters = new FilterContext();
        // Saved by an application, or before the models were related
        filters.Load([new("customers", new("Country", FilterOperator.NotIn, ["France"])), new("sales", new("Product", FilterOperator.NotIn, ["Bike"]))]);
        var bar = new FilterBar { Context = context, FilterContext = filters };
        // It follows the filters once shown
        var window = new Window { Content = bar, Width = 300, Height = 200, Left = -10000, Top = -10000, ShowActivated = false, ShowInTaskbar = false };
        window.Show();
        try
        {
            Wait(() => bar.Slicers.Count == 2 && bar.Slicers.All(s => s.Filter.Values.Count == 3 && !s.Filter.IsLoading));
            var (country, product) = (bar.Slicers[0], bar.Slicers[1]);
            Assert.Equal("all except France", country.Filter.Summary);

            // Another filter changes: this one is the same, in the bar and in the page
            product.Filter.Values[0].IsChecked = true;
            Wait(() => filters.Filters.Count == 1);
            Assert.Same(country, bar.Slicers[0]);
            Assert.Equal(["France"], filters.Filters[0].Filter.Values);

            country.Filter.Values[1].IsChecked = false;
            country.Filter.Values[0].IsChecked = true;
            Wait(() => filters.Filters[0].Filter.Values.FirstOrDefault() == "Germany");
            Assert.Equal((FilterOperator.NotIn, "Germany,"), (filters.Filters[0].Filter.Operator, string.Join(",", filters.Filters[0].Filter.Values)));
            Assert.Equal("all except Germany", country.Filter.Summary);
            Assert.Same(country, bar.Slicers[0]);

            // Opened again, it reads the same
            var reopened = new FilterBar { Context = context, FilterContext = filters };
            Wait(() => reopened.Slicers.Count == 1 && reopened.Slicers[0].Filter.Values.Count == 3 && !reopened.Slicers[0].Filter.IsLoading);
            Assert.Equal("all except Germany", reopened.Slicers[0].Filter.Summary);
            Assert.Equal(filters.Filters[0].Filter.Values, reopened.Slicers[0].Filter.ToFilterSpec()!.Values);

            // Nothing is filtered by the sales: their list is as it was
            product.Filter.Values[0].IsChecked = false;
            Assert.Equal(["Bike"], product.Filter.ToFilterSpec()!.Values);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public void A_filter_on_thousands_of_values_stays_the_same_in_the_filter_bar() => Sta.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var context = Context(customers: [.. Enumerable.Range(0, 12_000).Select(i => new Customer(i, $"C{i:00000}"))]).Relate("sales", "Customer", "customers", "Id");
        var filters = new FilterContext();
        filters.Load([new("customers", new("Country", FilterOperator.NotIn, ["C00010", null])), new("sales", new("Product", FilterOperator.NotIn, ["Bike"]))]);
        var bar = new FilterBar { Context = context, FilterContext = filters };
        var window = new Window { Content = bar, Width = 300, Height = 200, Left = -10000, Top = -10000, ShowActivated = false, ShowInTaskbar = false };
        window.Show();
        try
        {
            Wait(() => bar.Slicers.Count == 2 && bar.Slicers.All(s => s.Filter.Values.Count > 0 && !s.Filter.IsLoading));
            var country = bar.Slicers[0];
            Assert.True(country.Filter.IsTruncated);
            Assert.Equal("all except C00010", country.Filter.Summary);

            bar.Slicers[1].Filter.Values[0].IsChecked = true;
            Wait(() => filters.Filters.Count == 1);
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);

            Assert.Same(country, bar.Slicers[0]);
        }
        finally
        {
            window.Close();
        }
    });

    private static void Wait(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition() && DateTime.UtcNow < deadline) Dispatcher.CurrentDispatcher.Invoke(() => Thread.Sleep(5), DispatcherPriority.ContextIdle);
    }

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
