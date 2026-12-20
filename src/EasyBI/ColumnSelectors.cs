using System.Collections;
using System.Linq.Expressions;
using EasyBI.Resources;

namespace EasyBI;

/// <summary>
/// The expressions of the columns of a model, with those of a report. In a database, one computed from a related model becomes the conditions
/// on the keys of each of its values, written when a query reads it: too many of them are refused, although what is made from them (bins) or
/// filters them may be fine.
/// </summary>
internal sealed class ColumnSelectors(IReadOnlyDictionary<string, LambdaExpression> own) : IReadOnlyDictionary<string, LambdaExpression>
{
    private readonly Dictionary<string, LambdaExpression> _selectors = own.ToDictionary(s => s.Key, s => s.Value);
    private readonly Dictionary<string, (ColumnLookup Values, string Caption)> _lookups = [];

    public LambdaExpression this[string key]
    {
        get
        {
            if (_selectors.TryGetValue(key, out var known)) return known;
            return _lookups.TryGetValue(key, out var lookup) ? _selectors[key] = Choose(lookup.Values, lookup.Caption) : throw new KeyNotFoundException($"Unknown column '{key}'.");
        }
        set => _selectors[key] = value;
    }

    /// <summary>The values of a column by the key of each row, in a database; null for another column.</summary>
    public ColumnLookup? LookupOf(string name) => _lookups.TryGetValue(name, out var lookup) ? lookup.Values : null;

    public void Add(string name, string caption, ColumnLookup values) => _lookups[name] = (values, caption);

    // key in (1, 5, 8) ? 100 : key in (2, 3) ? 200 : ... The keys are written in the query: the groups of a database must read the same text
    // where they are made and where they are shown, which two parameters are not
    private LambdaExpression Choose(ColumnLookup lookup, string caption)
    {
        var key = lookup.Keys;
        var values = lookup.Values.Where(v => !Equals(v.Value, lookup.Blank)).GroupBy(v => v.Value, v => v.Key).ToArray();
        if (values.Length > ColumnLookup.MaxValues) throw new VisualQueryException(Strings.Format(Strings.RelatedColumnManyValues, caption));
        return Expression.Lambda(values.Aggregate((Expression)Expression.Constant(lookup.Blank, lookup.Type), (otherwise, value) =>
        {
            var keys = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(key.ReturnType))!;
            foreach (var one in value) keys.Add(one);
            return Expression.Condition(Expression.Call(typeof(Enumerable), nameof(Enumerable.Contains), [key.ReturnType], Expression.Constant(keys), key.Body),
                Expression.Constant(value.Key, lookup.Type), otherwise);
        }), key.Parameters);
    }

    public bool ContainsKey(string key) => _selectors.ContainsKey(key) || _lookups.ContainsKey(key);

    public bool TryGetValue(string key, out LambdaExpression value)
    {
        value = ContainsKey(key) ? this[key] : null!;
        return value is not null;
    }

    public IEnumerable<string> Keys => _selectors.Keys.Union(_lookups.Keys);

    public IEnumerable<LambdaExpression> Values => Keys.Select(k => this[k]);

    public int Count => Keys.Count();

    public IEnumerator<KeyValuePair<string, LambdaExpression>> GetEnumerator() => Keys.Select(k => new KeyValuePair<string, LambdaExpression>(k, this[k])).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
