
namespace EasyBI.Wpf.Tests;

/// <summary>A model whose data can change behind the same query: it counts the queries it receives.</summary>
internal sealed class CountingModel(string name) : ISemanticModel
{
    public int Queries { get; private set; }

    public ModelMetadata Metadata { get; } = new(name, name,
    [
        new FieldDescriptor("Region", "Region", FieldKind.Column, DataType.Text),
        new FieldDescriptor("Amount", "Amount", FieldKind.Column, DataType.Number, Aggregation.Sum),
    ]);

    public Task<VisualData> GetDataAsync(VisualDataRequest request, CancellationToken cancellationToken = default)
    {
        Queries++;
        return Task.FromResult(new VisualData(new ResultSet(
            [new ResultColumn("Region", "Region", ResultRole.Dimension, DataType.Text), new ResultColumn("Amount", "Amount", ResultRole.Measure, DataType.Number)],
            [["North", (object?)(double)Queries]])));
    }

    public Task<DistinctValues> GetDistinctValuesAsync(DistinctValuesRequest request, CancellationToken cancellationToken = default) =>
        Task.FromResult(new DistinctValues([]));
}
