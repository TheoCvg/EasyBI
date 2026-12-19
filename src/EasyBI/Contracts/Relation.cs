namespace EasyBI;

/// <summary>
/// Two models with a field in common: each row of <paramref name="Model"/> (the "many" side, the sales) belongs to the rows of
/// <paramref name="To"/> (the "one" side, the customers) holding the same value. What filters <paramref name="To"/> filters
/// <paramref name="Model"/> too, not the other way round unless <see cref="BothWays"/> says so.
/// </summary>
/// <param name="Model">The name of the model that is filtered: the sales.</param>
/// <param name="Field">Its column in common (<c>CustomerId</c>).</param>
/// <param name="To">The name of the model whose filters apply: the customers.</param>
/// <param name="ToField">Its column in common (<c>Id</c>).</param>
public sealed record ModelRelation(string Model, string Field, string To, string ToField)
{
    /// <summary>
    /// Whether what filters <see cref="Model"/> filters <see cref="To"/> as well: with a filter on the sales of March, only the
    /// customers who bought in March.
    /// </summary>
    public bool BothWays { get; init; }
}
