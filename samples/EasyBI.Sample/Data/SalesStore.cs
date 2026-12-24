using System.Collections;

namespace EasyBI.Sample.Data;

/// <summary>The sales in memory, to which others are added while the visuals read them: each query reads those there were when it started.</summary>
public sealed class SalesStore : IEnumerable<Sale>
{
    private volatile Sale[] _sales = [.. SalesData.Generate()];
    private int _seed = 1000;

    /// <summary>Adds sales as others come in; the application then tells its visuals (<c>EasyBIContext.RefreshData</c>).</summary>
    public int Add(int count)
    {
        lock (this)
        {
            _sales = [.. _sales, .. SalesData.Generate(count, _seed++)];
            return _sales.Length;
        }
    }

    public IEnumerator<Sale> GetEnumerator() => ((IEnumerable<Sale>)_sales).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
