#if NET // the tests of EF Core only run on .NET
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
#endif

namespace EasyBI.Tests;

/// <summary>A model finds its columns in the class of its rows; the code names, formats, adds and hides them.</summary>
public sealed class ColumnDiscoveryTests
{
    public enum Channel { Shop, Web }

    public sealed class Product
    {
        public int Id { get; set; }
        public string Category { get; set; } = "";
    }

    public sealed class Order
    {
        public int Id { get; set; }
        public string Customer { get; set; } = "";
        public DateTime Date { get; set; }
        public bool? Paid { get; set; }
        public Channel Channel { get; set; }
        public Guid Batch { get; set; }
        public double Amount { get; set; }
        public double Cost { get; set; }
        public int Year { get; set; }
        public int ProductId { get; set; }
        public Product? Product { get; set; }
        public List<string> Tags { get; set; } = [];
        public double Margin => Amount - Cost;
#if NET
        [NotMapped]
#endif
        public string Note { get; set; } = "";
        public short Pieces { get; set; }
        public byte? Rating { get; set; }
        public string WriteOnly { set => Note = value; }
        public string this[int index] => Tags[index];
    }

    private static readonly Guid FirstBatch = new("7d8f0c0e-58c5-4d7c-9d0b-3a3a9f0c1a11");

    private static Order[] Orders() =>
    [
        new() { Id = 1, Customer = "Ada", Date = new(2024, 1, 5), Paid = true, Channel = Channel.Web, Batch = FirstBatch, Amount = 100, Cost = 60, Year = 2024, Product = new() { Id = 1, Category = "Bikes" } },
        new() { Id = 2, Customer = "Bob", Date = new(2025, 2, 1), Batch = Guid.Empty, Amount = 50, Cost = 20, Year = 2025, Product = new() { Id = 2, Category = "Gear" } },
    ];

    private static QueryableSemanticModel<Order> Model() => SemanticModel.For(Orders(), "orders");

    private static string[] Names(ISemanticModel model) => [.. model.Metadata.Fields.Select(f => f.Name)];

    [Fact]
    public async Task A_model_without_any_declaration_offers_the_values_of_its_class()
    {
        var model = Model();

        Assert.Equal(["Id", "Customer", "Date", "Paid", "Channel", "Batch", "Amount", "Cost", "Year", "ProductId", "Margin", "Note", "Pieces", "Rating"], Names(model));
        Assert.Equal(["Amount", "Cost", "Year", "Margin", "Pieces", "Rating"], model.Metadata.Columns.Where(f => f.IsAggregated).Select(f => f.Name));
        Assert.Equal([DataType.Number, DataType.Text, DataType.Date, DataType.Boolean, DataType.Text, DataType.Text],
            model.Metadata.Fields.Take(6).Select(f => f.DataType));
        var result = await model.ExecuteAsync(new([new("Customer")], [new("Margin")]));
        Assert.Equal([["Ada", 40d], ["Bob", 30d]], result.Rows);
    }

    [Fact]
    public async Task Any_discovered_column_can_be_filtered_on_its_values()
    {
        var model = Model();

        foreach (var column in model.Metadata.Columns)
        {
            var value = (await model.GetDistinctValuesAsync(new(column.Name))).Values.Last();
            var rows = (await model.ExecuteAsync(new([new("Id")], [], [new(column.Name, FilterOperator.In, [InvariantValue.Format(value)])]))).Rows;
            Assert.NotEmpty(rows);
        }
        var batch = new FilterSpec("Batch", FilterOperator.In, [FirstBatch.ToString()]);
        Assert.Equal(1, Assert.Single((await model.ExecuteAsync(new([new("Id")], [], [batch]))).Rows)[0]);
    }

    [Fact]
    public void A_declared_column_comes_first_under_its_caption_and_once()
    {
        var model = Model()
            .Column(o => o.Amount, "Revenue", format: "C0")
            .Column(o => o.Year, aggregation: Aggregation.None)
            .Column(o => o.Product!.Category)
            .Column(o => o.Customer, "Client", name: "Buyer");

        Assert.Equal(["Amount", "Year", "Product.Category", "Buyer", "Id", "Date"], Names(model).Take(6));
        Assert.DoesNotContain("Customer", Names(model));
        Assert.Equal(("Revenue", "C0", Aggregation.Sum), (model.Metadata.Fields[0].Caption, model.Metadata.Fields[0].Format, model.Metadata.Fields[0].DefaultAggregation));
        Assert.Equal(("Year", false), (model.Metadata.Fields[1].Caption, model.Metadata.Fields[1].IsAggregated));
        Assert.Equal("Category", model.Metadata.Fields[2].Caption);
    }

    [Fact]
    public async Task A_property_can_be_declared_twice_to_be_added_up_and_grouped_by()
    {
        var model = Model().Column(o => o.Amount, "Revenue").Column(o => o.Amount, "Price", Aggregation.None, name: "Price");

        var result = await model.ExecuteAsync(new([new("Price")], [new("Amount")]));

        Assert.Equal([[50d, 50d], [100d, 100d]], result.Rows);
    }

    [Fact]
    public void An_expression_is_a_column_that_needs_a_name()
    {
        Assert.Throws<ArgumentException>(() => Model().Column(o => o.Amount * 2, "Double"));
        Assert.Equal("Double", Model().Column(o => o.Amount * 2, name: "Double").Metadata.GetField("Double").Caption);
    }

    [Fact]
    public async Task A_hidden_column_cannot_be_read_by_a_report()
    {
        var model = Model().Hide(o => o.Cost, o => o.Customer);

        Assert.DoesNotContain("Cost", Names(model));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => model.ExecuteAsync(new([new("Customer")], [new("Amount")])));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => model.GetDistinctValuesAsync(new("Customer")));
        // The model's own expressions still read it
        var total = await model.Measure(g => g.Sum(o => o.Cost), "Total cost", "TotalCost").ExecuteAsync(new([], [new("TotalCost")]));
        Assert.Equal(80d, total.Rows[0][0]);
    }

    [Fact]
    public void Hiding_what_the_model_did_not_discover_is_refused()
    {
        Assert.Throws<ArgumentException>(() => Model().Hide(o => o.Product!.Category));
        Assert.Throws<ArgumentException>(() => Model().Column(o => o.Cost).Hide(o => o.Cost));
    }

    [Fact]
    public void Hiding_the_other_columns_only_leaves_those_declared()
    {
        var model = Model().Column(o => o.Date).Count("Orders").HideOtherColumns();

        Assert.Equal(["Date", "Count"], Names(model));
    }

    [Fact]
    public void A_formula_reads_discovered_columns_and_protects_them()
    {
        var model = Model().Measure("[Margin] / [Amount]", "Margin rate", "Rate");

        Assert.Contains("'Rate'", Assert.Throws<InvalidOperationException>(() => model.Hide(o => o.Margin)).Message);
        Assert.Contains("'Rate'", Assert.Throws<InvalidOperationException>(() =>
            Model().Measure("[Margin] / [Amount]", "Margin rate", "Rate").Column(o => o.Amount, name: "Revenue")).Message);
        Assert.Throws<ArgumentException>(() => Model().Measure("[Amount] * 2", "Amount", "Amount"));
    }

    [Fact]
    public void A_declaration_never_changes_what_a_formula_declared_before_reads()
    {
        static QueryableSemanticModel<Order> Doubled() => Model().Measure("[Amount] * 2", "Double", "Double");

        // It would read itself, through the measure taking the name of the column
        Assert.Throws<InvalidOperationException>(() => Doubled().Measure("[Double] / 2", "Half", "Amount"));
        Assert.Throws<InvalidOperationException>(() => Doubled().Measure(g => g.Max(o => o.Amount), "Best order", "Amount"));
        Assert.Throws<InvalidOperationException>(() => Doubled().Column(o => o.Amount, aggregation: Aggregation.Average));
        Assert.Equal(["Double", "Cost"], Names(Doubled().Column(o => o.Cost)).Take(2));
    }

    [Fact]
    public async Task Every_type_of_number_is_summed_and_averaged()
    {
        Numbers[] rows = [new(1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1), new(3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, null)];
        var model = SemanticModel.For(rows, "numbers");

        Assert.Equal(12, model.Metadata.Fields.Count(f => f.IsAggregated));
        foreach (var column in model.Metadata.Fields.ToArray())
        {
            var row = (await model.ExecuteAsync(new([], [new(column.Name), new(column.Name, Aggregation.Average), new(column.Name, Aggregation.Max)]))).Rows[0];
            Assert.Equal(column.Name == "OptionalShort" ? [1d, 1d, 1d] : [4d, 2d, 3d], row.Select(Convert.ToDouble));
        }
        var ratio = await model.Ratio(n => n.Short, n => n.Byte, "Ratio", "Ratio").ExecuteAsync(new([], [new("Ratio")]));
        Assert.Equal(1d, ratio.Rows[0][0]);
    }

    public sealed record Numbers(byte Byte, sbyte SignedByte, short Short, ushort UnsignedShort, int Int, uint UnsignedInt, long Long,
        ulong UnsignedLong, float Float, double Double, decimal Decimal, short? OptionalShort);

    public sealed record Keys(int id, long customer_id, int? CustomerID, int Paid, decimal AMOUNTPAID);

    [Fact]
    public void Whole_numbers_identifying_a_row_are_grouped_by_even_renamed()
    {
        Assert.Equal(["id", "customer_id", "CustomerID"], SemanticModel.For(Array.Empty<Keys>(), "keys").Metadata.Columns.Where(f => !f.IsAggregated).Select(f => f.Name));
        Assert.False(Model().Column(o => o.ProductId, "Product no", name: "Number").Metadata.GetField("Number").IsAggregated);
    }

    [Fact]
    public void A_cast_is_an_expression_beside_the_column()
    {
        Assert.Throws<ArgumentException>(() => Model().Column(o => (int)o.Channel));
        Assert.Contains("Channel", Names(Model().Column(o => (int)o.Channel, name: "ChannelCode")));
    }

    public interface INamed { string Name { get; } }

    public interface IPriced : INamed { decimal Price { get; } }

    [Fact]
    public void An_interface_offers_the_columns_of_those_it_extends() =>
        Assert.Equal(["Price", "Name"], Names(SemanticModel.For(Array.Empty<IPriced>(), "prices")));

    [Fact]
    public void The_names_of_discovered_columns_are_translated()
    {
        var model = SemanticModel.For(Array.Empty<Translated>(), "m").Localize(EasyBI.Resources.Strings.ResourceManager);

        Assert.Equal(EasyBI.Resources.Strings.AggregationSum, model.Metadata.GetField("AggregationSum").Caption);
    }

    public sealed record Translated(int AggregationSum);

    [Fact]
    public async Task Durations_are_filtered_on_their_values()
    {
        var rows = new[] { new { Length = TimeSpan.FromMinutes(90), Calls = 1 }, new { Length = TimeSpan.FromHours(2), Calls = 5 } };
        var filter = new FilterSpec("Length", FilterOperator.In, [InvariantValue.Format(rows[1].Length)]);

        var result = await SemanticModel.For(rows, "calls").ExecuteAsync(new([], [new("Calls")], [filter]));

        Assert.Equal(5, result.Rows[0][0]);
    }

    [Fact]
    public async Task A_measure_takes_the_name_of_a_discovered_column()
    {
        var model = Model().Measure(g => g.Max(o => o.Amount), "Best order", "Amount");

        Assert.Equal("Best order", Assert.Single(model.Metadata.Fields, f => f.Name == "Amount").Caption);
        Assert.Equal(100d, (await model.ExecuteAsync(new([], [new("Amount")]))).Rows[0][0]);
    }

#if NET
    [Fact]
    public async Task A_database_only_offers_what_it_stores()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using (var context = new Shop(connection))
        {
            context.Database.EnsureCreated();
            context.AddRange(Orders());
            context.SaveChanges();
        }
        var perQuery = SemanticModel.For(() => new Shop(connection), c => c.Orders, "orders");
        using var shared = new Shop(connection);

        Assert.Equal(["Id", "Customer", "Date", "Paid", "Channel", "Batch", "Amount", "Cost", "Year", "ProductId", "Pieces", "Rating"], Names(perQuery));
        Assert.Equal(Names(perQuery), Names(SemanticModel.For(shared.Orders, "orders")));
        // Grouped by, whatever its type
        foreach (var column in perQuery.Metadata.Columns.ToArray())
        {
            var values = (await perQuery.GetDistinctValuesAsync(new(column.Name))).Values;
            Assert.Equal(values.Count, (await perQuery.ExecuteAsync(new([new(column.Name)], [new("Amount", Aggregation.Sum)]))).Rows.Count);
        }
        foreach (var column in perQuery.Metadata.Columns.Where(c => c.IsAggregated).ToArray())
            Assert.Single((await perQuery.ExecuteAsync(new([], [new(column.Name), new(column.Name, Aggregation.Average)]))).Rows);
    }

    [Fact]
    public void The_columns_of_a_projection_are_those_it_selects()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        using var context = new Shop(connection);

        var model = SemanticModel.For(context.Orders.Select(o => new { Buyer = o.Customer, Total = o.Amount }), "orders");

        Assert.Equal(["Buyer", "Total"], Names(model));
    }

    private sealed class Shop(SqliteConnection connection) : DbContext
    {
        public DbSet<Order> Orders => Set<Order>();

        protected override void OnConfiguring(DbContextOptionsBuilder options) => options.UseSqlite(connection);
    }
#endif
}
