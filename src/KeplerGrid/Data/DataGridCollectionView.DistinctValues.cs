using System.Collections;
using System.Collections.Specialized;

namespace KeplerGrid.Data;

/// <summary>Data for <see cref="DataGridCollectionView.DistinctValuesChanged"/>: the property whose distinct-value set changed.</summary>
public sealed class DistinctValuesChangedEventArgs(string propertyName) : EventArgs
{
    /// <summary>The property whose set of distinct values changed.</summary>
    public string PropertyName { get; } = propertyName;
}

/// <summary>
/// Tracks, per property, the set of distinct values among the view's items, incrementally.
/// </summary>
/// <remarks>
/// Maintained as reference counts over the current snapshot, so an item entering, leaving or
/// changing is an O(1) update rather than a rescan. The exposed <see cref="Values"/> list is
/// sorted (using the property's comparer, nulls last) and capped at <see cref="ItemProperty.MaxDistinctValues"/>,
/// and is rebuilt lazily only when the counts changed since it was last read.
/// </remarks>
public sealed class DistinctValues
{
    // Null is a legitimate distinct value (e.g. an unpopulated city). Dictionary<TKey,...> needs a
    // non-nullable TKey, so null is stored under a private sentinel and mapped at the boundaries.
    private static readonly object NullSentinel = new();

    private readonly ItemProperty _property;
    private readonly Dictionary<object, int> _counts;
    private readonly IEqualityComparer<object?> _equality;
    private IReadOnlyList<object?>? _materialized;

    internal DistinctValues(ItemProperty property)
    {
        _property = property;
        _equality = property.DistinctValuesEqualityComparer is { } eq
            ? EqualityAdapter.For(eq)
            : EqualityComparer<object?>.Default;
        _counts = new Dictionary<object, int>(new SentinelComparer(_equality));

        // A comparer configured after a read re-sorts the list on the next one.
        property.OrderingChanged += (_, _) => _materialized = null;
    }

    private static object Key(object? value) => value ?? NullSentinel;

    private sealed class SentinelComparer(IEqualityComparer<object?> inner) : IEqualityComparer<object>
    {
        public new bool Equals(object? x, object? y) => inner.Equals(Deref(x), Deref(y));
        public int GetHashCode(object obj) => inner.GetHashCode(Deref(obj)!);
        private static object? Deref(object? o) => ReferenceEquals(o, NullSentinel) ? null : o;
    }

    /// <summary>The property these values belong to.</summary>
    public ItemProperty Property => _property;

    /// <summary>Whether any item currently contributes to the set.</summary>
    public bool IsEmpty => _counts.Count == 0;

    /// <summary>The distinct values, sorted, nulls last, capped. Rebuilt on demand.</summary>
    public IReadOnlyList<object?> Values => _materialized ??= Materialize();

    internal void Add(object? value)
    {
        var key = Key(value);
        _counts[key] = _counts.GetValueOrDefault(key) + 1;
        _materialized = null;
    }

    internal bool Remove(object? value)
    {
        var key = Key(value);
        if (!_counts.TryGetValue(key, out var count)) return false;

        if (count <= 1) _counts.Remove(key);
        else _counts[key] = count - 1;

        _materialized = null;
        return true;
    }

    internal void Clear()
    {
        if (_counts.Count == 0) return;
        _counts.Clear();
        _materialized = null;
    }

    internal bool Contains(object? value) => _counts.ContainsKey(Key(value));

    private IReadOnlyList<object?> Materialize()
    {
        var comparer = _property.DistinctValuesSortComparer ?? _property.SortComparer ?? DefaultValueComparer.Instance;
        var hasNull = _counts.ContainsKey(NullSentinel);

        var values = _counts.Keys.Where(k => !ReferenceEquals(k, NullSentinel)).ToList();
        values.Sort((a, b) => comparer.Compare(a, b));

        var max = _property.MaxDistinctValues;
        IEnumerable<object?> result = values;
        if (max > 0)
        {
            // The cap applies to real values; null is always offered when present.
            result = values.Take(max);
        }

        var list = result.ToList();
        if (hasNull) list.Add(null);
        return list;
    }

    /// <summary>Snapshot comparison used to decide whether consumers must be told the set changed.</summary>
    internal bool SameSetAs(IReadOnlyList<object?>? previous)
    {
        if (previous is null) return false;
        var current = Values;
        if (previous.Count != current.Count) return false;

        for (var i = 0; i < current.Count; i++)
        {
            if (!_equality.Equals(previous[i], current[i])) return false;
        }

        return true;
    }
}

/// <summary>Adapts a non-generic <see cref="IEqualityComparer"/> to <see cref="IEqualityComparer{T}"/> of objects.</summary>
internal static class EqualityAdapter
{
    public static IEqualityComparer<object?> For(IEqualityComparer comparer) =>
        comparer as IEqualityComparer<object?> ?? new NonGeneric(comparer);

    private sealed class NonGeneric(IEqualityComparer inner) : IEqualityComparer<object?>
    {
        // Null is a valid distinct value; many comparers (e.g. StringComparer) reject it.
        public new bool Equals(object? x, object? y) =>
            x is null || y is null ? ReferenceEquals(x, y) : inner.Equals(x, y);

        public int GetHashCode(object obj) => obj is null ? 0 : inner.GetHashCode(obj);
    }
}

public sealed partial class DataGridCollectionView
{
    private readonly Dictionary<string, DistinctValues> _distinctValues = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IReadOnlyList<object?>> _distinctValuesSnapshot = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Raised when the distinct-value set of a property changes. Raised only after the values were first read.</summary>
    public event EventHandler<DistinctValuesChangedEventArgs>? DistinctValuesChanged;

    /// <summary>
    /// The distinct values of <paramref name="propertyName"/> among the view's items, sorted with
    /// nulls last, or <see langword="null"/> for an unknown property. Computed on first access and
    /// maintained incrementally afterwards.
    /// </summary>
    public IReadOnlyList<object?>? GetDistinctValues(string propertyName)
    {
        if (!ItemProperties.TryGetValue(propertyName, out var property)) return null;

        if (!_distinctValues.TryGetValue(property.Name, out var values))
        {
            values = new DistinctValues(property);
            Rebuild(values);
            _distinctValues[property.Name] = values;
            _distinctValuesSnapshot[property.Name] = values.Values;
        }

        return values.Values;
    }

    /// <summary>Discards the cached distinct values of <paramref name="propertyName"/> (or of every property when <see langword="null"/>).</summary>
    public void InvalidateDistinctValues(string? propertyName = null)
    {
        if (propertyName is null)
        {
            _distinctValues.Clear();
            _distinctValuesSnapshot.Clear();
            return;
        }

        var key = ItemProperties[propertyName]?.Name;
        if (key is not null)
        {
            _distinctValues.Remove(key);
            _distinctValuesSnapshot.Remove(key);
        }
    }

    // ---- Incremental maintenance (called by the view's item tracking) ------------------------

    /// <summary>Whether <paramref name="item"/> contributes to <paramref name="property"/>'s distinct values under its constraint.</summary>
    private bool ContributesTo(ItemProperty property, object item)
    {
        switch (property.DistinctValuesConstraint)
        {
            case DistinctValuesConstraint.All:
                return true;
            case DistinctValuesConstraint.Filtered:
                return (_filter is null || _filter(item)) && PassesAutoFilter(item, property) && PassesCriteria(item, property);
            case DistinctValuesConstraint.FilteredWithAllFilters:
                return PassesFilter(item);
            default:
                return true;
        }
    }

    private void Rebuild(DistinctValues values)
    {
        values.Clear();
        foreach (var item in _allItems)
        {
            if (ContributesTo(values.Property, item)) values.Add(values.Property.GetValue(item));
        }
    }

    private void TrackDistinctAdd(object item)
    {
        foreach (var values in _distinctValues.Values)
        {
            if (ContributesTo(values.Property, item)) values.Add(values.Property.GetValue(item));
        }

        NotifyDistinctChangedIfNecessary();
    }

    private void TrackDistinctRemove(object item)
    {
        foreach (var values in _distinctValues.Values)
        {
            if (ContributesTo(values.Property, item)) values.Remove(values.Property.GetValue(item));
        }

        NotifyDistinctChangedIfNecessary();
    }

    private void TrackDistinctPropertyChange(object item, string? propertyName)
    {
        // Only the changed property's set can be affected — unless the name is unknown, then all.
        foreach (var values in _distinctValues.Values)
        {
            if (propertyName is not null && !string.Equals(values.Property.Name, propertyName, StringComparison.OrdinalIgnoreCase)) continue;

            // Re-read the current value; we cannot know the previous one, so rebuild that set.
            Rebuild(values);
        }

        NotifyDistinctChangedIfNecessary();
    }

    private void NotifyDistinctChangedIfNecessary()
    {
        if (_distinctValues.Count == 0) return;   // nobody has read them yet

        foreach (var (key, values) in _distinctValues)
        {
            var snapshot = _distinctValuesSnapshot.GetValueOrDefault(key);
            if (!values.SameSetAs(snapshot))
            {
                var current = values.Values;
                _distinctValuesSnapshot[key] = current;
                DistinctValuesChanged?.Invoke(this, new DistinctValuesChangedEventArgs(key));
            }
        }
    }

    private void ResetDistinctValues()
    {
        // Snapshot changed wholesale: rebuild every materialized set against the new items.
        if (_distinctValues.Count == 0) return;

        foreach (var values in _distinctValues.Values) Rebuild(values);

        NotifyDistinctChangedIfNecessary();
    }
}
