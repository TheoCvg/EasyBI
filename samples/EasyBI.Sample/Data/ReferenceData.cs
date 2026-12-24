namespace EasyBI.Sample.Data;

public sealed record Customer(string Name, string Country, string Segment, DateTime SignedUp, int Age);

public sealed record SalesRegion(string Name, string Zone, string Manager);

/// <summary>What a region has to sell in a quarter.</summary>
public sealed record Budget(string Region, DateTime Quarter, decimal Amount);

/// <summary>
/// The models next to the sales, related to them (<see cref="Relations"/>): their customers, their regions, and the budgets of these regions. They
/// stay in memory even when the sales are in a database: EasyBI puts the results of several sources together.
/// </summary>
public static class ReferenceData
{
    private static readonly string[] Countries = ["France", "France", "France", "Belgique", "Suisse", "Allemagne", "Espagne"];
    private static readonly string[] Segments = ["Particulier", "Particulier", "Entreprise", "Association"];

    public static QueryableSemanticModel<Customer> CreateCustomers()
    {
        var random = new Random(11);
        var customers = SalesData.Customers.Select(name => new Customer(
            name, Countries[random.Next(Countries.Length)], Segments[random.Next(Segments.Length)], new DateTime(2018, 1, 1).AddDays(random.Next(2500)), 18 + random.Next(60))).ToArray();
        return SemanticModel.For(customers, "customers", "Customers")
            .Column(c => c.Name, "Name")
            .Column(c => c.Country, "Country")
            .Column(c => c.Segment, "Segment")
            .Column(c => c.SignedUp, "SignedUp")
            .Column(c => c.Age, "Age", Aggregation.Average, "N0")
            .Count("CustomerCount")
            .Localize(SalesData.Captions);
    }

    public static QueryableSemanticModel<SalesRegion> CreateRegions() =>
        SemanticModel.For(new SalesRegion[]
            {
                new("Île-de-France", "Centre", "Nadia"), new("Nord", "Centre", "Hugo"), new("Est", "Centre", "Inès"), new("Sud", "Littoral", "Marc"), new("Ouest", "Littoral", "Léa"),
            }, "regions", "Regions")
            .Column(r => r.Name, "Region")
            .Column(r => r.Zone, "Zone")
            .Column(r => r.Manager, "Manager")
            .Hierarchy("Territory", "Territory", r => r.Zone, r => r.Name)
            .Localize(SalesData.Captions);

    // A little under or over the sales of the demo in memory, so that some regions reach their budget and others do not
    public static QueryableSemanticModel<Budget> CreateBudgets()
    {
        (string Region, decimal Quarter)[] regions = [("Île-de-France", 560_000m), ("Nord", 285_000m), ("Sud", 250_000m), ("Est", 200_000m), ("Ouest", 205_000m)];
        var budgets = regions.SelectMany(r => Enumerable.Range(0, 12).Select(q => new Budget(r.Region, new DateTime(2023, 1, 1).AddMonths(3 * q), Math.Round(r.Quarter * (1 + q * 0.03m) / 1000) * 1000)));
        return SemanticModel.For(budgets.ToArray(), "budgets", "Budgets")
            .Column(b => b.Region, "Region")
            .Column(b => b.Quarter, "Quarter")
            .Column(b => b.Amount, "Budget", format: "#,##0 €")
            .Localize(SalesData.Captions);
    }

    /// <summary>What the models have in common, to give to the context: the customers and the regions filter the sales, the regions also filter the budgets.</summary>
    public static IReadOnlyList<ModelRelation> Relations { get; } =
    [
        new("sales", "Customer", "customers", "Name"),
        new("sales", "Region", "regions", "Name"),
        new("budgets", "Region", "regions", "Name"),
    ];
}
