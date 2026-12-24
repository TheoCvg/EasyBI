namespace EasyBI.Sample.Data;

/// <summary>
/// A data source that does not answer, to show how visuals fail: every query throws, as a database out of reach
/// would. It declares the same fields as the real sources so that the visuals stay valid.
/// </summary>
public sealed class UnavailableModel(QuerySemanticModel real) : QuerySemanticModel
{
    public override ModelMetadata Metadata => real.Metadata;

    public override async Task<ResultSet> ExecuteAsync(AnalyticQuery query, CancellationToken cancellationToken = default)
    {
        await Task.Delay(300, cancellationToken);
        throw new TimeoutException("The sales database did not answer within 30 seconds.",
            new InvalidOperationException("A network-related error occurred while establishing a connection to the server."));
    }

    // The filters offer no values rather than failing
    public override Task<DistinctValues> GetDistinctValuesAsync(DistinctValuesRequest request, CancellationToken cancellationToken = default) =>
        Task.FromResult(new DistinctValues([]));
}
