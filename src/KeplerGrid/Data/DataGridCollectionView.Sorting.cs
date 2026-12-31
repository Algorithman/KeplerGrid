using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace KeplerGrid.Data;

/// <summary>Data for <see cref="DataGridCollectionView.SortDirectionChanging"/>.</summary>
public sealed class SortDirectionChangingEventArgs(string propertyName, SortDirection current, SortDirection next) : CancelEventArgs
{
    /// <summary>The property being toggled.</summary>
    public string PropertyName { get; } = propertyName;

    /// <summary>The property's current sort direction.</summary>
    public SortDirection CurrentSortDirection { get; } = current;

    /// <summary>
    /// The direction that will be applied. A handler may change it; setting it equal to
    /// <see cref="CurrentSortDirection"/> cancels the change.
    /// </summary>
    public SortDirection NextSortDirection { get; set; } = next;
}

/// <summary>A read-only view of each sorted property's level (0 = primary). Unsorted properties report -1.</summary>
public sealed class SortIndexMap
{
    private readonly Dictionary<string, int> _levels = new(StringComparer.OrdinalIgnoreCase);

    internal SortIndexMap(IEnumerable<SortDescription> descriptions)
    {
        var level = 0;
        foreach (var d in descriptions)
        {
            _levels[d.PropertyName] = level++;
        }
    }

    public int this[string propertyName] => _levels.GetValueOrDefault(propertyName, -1);

    public bool Contains(string propertyName) => _levels.ContainsKey(propertyName);

    internal IReadOnlyDictionary<string, int> Levels => _levels;
}

public sealed partial class DataGridCollectionView
{
    private SortDescriptionCollection? _sortDescriptions;
    private SortIndexMap _sortIndex = new(Array.Empty<SortDescription>());

    /// <summary>
    /// The multi-level sort, in priority order. Changing the collection re-sorts the view.
    /// </summary>
    public SortDescriptionCollection SortDescriptions => _sortDescriptions ??= CreateSortDescriptions();

    /// <summary>Maximum number of sort levels; -1 for unlimited. Only applies when adding a new level.</summary>
    public int MaxSortLevels { get; set; } = -1;

    /// <summary>Each sorted property's level (0 = primary). Unsorted properties report -1.</summary>
    public SortIndexMap SortIndex => _sortIndex;

    /// <summary>
    /// Raised before a header click changes a property's sort direction. Set
    /// <see cref="SortDirectionChangingEventArgs.NextSortDirection"/> to override, or to the current
    /// direction to cancel.
    /// </summary>
    public event EventHandler<SortDirectionChangingEventArgs>? SortDirectionChanging;

    private SortDescriptionCollection CreateSortDescriptions()
    {
        var collection = new SortDescriptionCollection();
        collection.CollectionChanged += OnSortDescriptionsChanged;
        return collection;
    }

    /// <summary>
    /// Adopts an externally owned collection as this view's sort — the shared-ownership seam
    /// of the hierarchical group-by (a detail configuration's collection feeds every nested
    /// view). Replaces a lazily created (or previously adopted) collection; the old one's
    /// listener is unhooked.
    /// </summary>
    internal void AdoptSortDescriptions(SortDescriptionCollection collection)
    {
        if (_sortDescriptions is { } existing)
        {
            existing.CollectionChanged -= OnSortDescriptionsChanged;
        }

        _sortDescriptions = collection;
        collection.CollectionChanged += OnSortDescriptionsChanged;
        if (collection.Count > 0)
        {
            OnSortDescriptionsChanged(collection, new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
        }
    }

    private void OnSortDescriptionsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        _sortIndex = new SortIndexMap(SortDescriptions);
        if (_deferRefreshCount > 0)
        {
            return;   // the scope's refresh re-reads and re-sorts
        }

        ApplySort();
    }

    /// <summary>The current sort direction of <paramref name="propertyName"/>, or <see cref="SortDirection.None"/>.</summary>
    public SortDirection GetSortDirection(string propertyName)
    {
        foreach (var d in SortDescriptions)
        {
            if (string.Equals(d.PropertyName, propertyName, StringComparison.OrdinalIgnoreCase))
            {
                return d.Direction;
            }
        }

        return SortDirection.None;
    }

    /// <summary>
    /// Advances <paramref name="propertyName"/> through its <see cref="ItemProperty.SortDirectionCycle"/>,
    /// as a header click does. Every click is additive: an unsorted property becomes the last level,
    /// a sorted one changes direction in place, and cycling back to <see cref="SortDirection.None"/>
    /// removes its level. Other levels are never cleared.
    /// </summary>
    /// <returns><see langword="true"/> if the sort changed.</returns>
    public bool ToggleSort(string propertyName)
    {
        if (!TryResolveSortableProperty(propertyName, out var property))
        {
            return false;
        }

        var current = GetSortDirection(propertyName);
        var next = (property!.SortDirectionCycle ?? SortDirectionCycle.Default).Next(current);

        var e = new SortDirectionChangingEventArgs(propertyName, current, next);
        SortDirectionChanging?.Invoke(this, e);
        next = e.NextSortDirection;

        if (e.Cancel || next == current)
        {
            return false;
        }

        if (current == SortDirection.None && next != SortDirection.None && !CanAddSortLevel())
        {
            return false;
        }

        return SetSortDirectionCore(propertyName, next);
    }

    /// <summary>
    /// Sets the sort direction of <paramref name="propertyName"/>: adds a level, changes one in
    /// place (keeping its position), or removes it with <see cref="SortDirection.None"/>.
    /// Bypasses <see cref="SortDirectionChanging"/> and <see cref="MaxSortLevels"/>.
    /// </summary>
    public bool SetSortDirection(string propertyName, SortDirection direction)
    {
        if (!TryResolveSortableProperty(propertyName, out _))
        {
            return false;
        }

        return SetSortDirectionCore(propertyName, direction);
    }

    /// <summary>Moves the level of <paramref name="propertyName"/> to <paramref name="index"/>, shifting the others.</summary>
    /// <returns><see langword="true"/> if the property was sorted and the index was valid.</returns>
    public bool SetSortIndex(string propertyName, int index)
    {
        var current = FindSortLevel(propertyName);
        if (current < 0 || index < 0 || index >= SortDescriptions.Count)
        {
            return false;
        }

        if (current == index) return true;

        var description = SortDescriptions[current];
        SortDescriptions.RemoveAt(current);
        SortDescriptions.Insert(Math.Min(index, SortDescriptions.Count), description);
        return true;
    }

    private bool SetSortDirectionCore(string propertyName, SortDirection direction)
    {
        var level = FindSortLevel(propertyName);

        if (direction == SortDirection.None)
        {
            if (level >= 0) SortDescriptions.RemoveAt(level);
            return level >= 0;
        }

        if (level >= 0)
        {
            SortDescriptions[level] = new SortDescription(propertyName, direction, SortDescriptions[level].Comparer);
            return true;
        }

        SortDescriptions.Add(new SortDescription(propertyName, direction));
        return true;
    }

    private bool CanAddSortLevel() => MaxSortLevels < 0 || SortDescriptions.Count < MaxSortLevels;

    private int FindSortLevel(string propertyName)
    {
        for (var i = 0; i < SortDescriptions.Count; i++)
        {
            if (string.Equals(SortDescriptions[i].PropertyName, propertyName, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    private bool TryResolveSortableProperty(string propertyName, [NotNullWhen(true)] out ItemProperty? property)
    {
        property = null;
        if (string.IsNullOrWhiteSpace(propertyName)) return false;

        // Unbound (calculated) properties sort too: their values evaluate per item through
        // QueryValue, the same reads the filter machinery already relies on.
        property = ItemProperties[propertyName];
        return property is { AllowSort: true };
    }

    // ---- Applying the sort -------------------------------------------------------------------

    /// <summary>Re-sorts the current snapshot in place, then raises Reset.</summary>
    private void ApplySort()
    {
        var hasSort = SortDescriptions.Count > 0;
        if (!hasSort)
        {
            // Restore source order by re-reading.
            ResyncAll();
        }
        else
        {
            _items.Sort(CreateSnapshotComparer());
            _tracker.Reconcile(_items);
        }

        RebuildGroups();
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }

    /// <summary>Inserts <paramref name="item"/> at its sorted position (binary search) and raises Add.</summary>
    private void InsertSorted(object item)
    {
        var index = SortDescriptions.Count == 0
            ? _items.Count
            : SortedInsertionIndex(item);

        _items.Insert(index, item);
        Track(item);
        OnCountChanged();
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Add, item, index));
    }

    /// <summary>Re-positions an item whose sort key may have changed. Returns true when it moved.</summary>
    private bool EnsureSortedPosition(object item)
    {
        if (SortDescriptions.Count == 0) return false;

        var current = _items.IndexOf(item);
        if (current < 0) return false;

        var target = SortedInsertionIndex(item);
        if (target == current || target == current + 1) return false;   // already in place

        _items.RemoveAt(current);
        var insert = SortedInsertionIndex(item);
        _items.Insert(insert, item);
        return true;
    }

    private int SortedInsertionIndex(object item)
    {
        var comparer = CreateSnapshotComparer();
        var lo = 0;
        var hi = _items.Count;
        while (lo < hi)
        {
            var mid = lo + ((hi - lo) >> 1);
            if (comparer.Compare(_items[mid], item) < 0) lo = mid + 1;
            else hi = mid;
        }

        return lo;
    }

    /// <summary>
    /// Builds the multi-level comparer for the current descriptions. Values are read through the
    /// item properties; a level's own comparer wins over the property's, then the default comparison.
    /// Nulls sort first ascending (last descending). The comparison is never 0 for distinct items
    /// so the sort is stable and the binary insertion is deterministic.
    /// </summary>
    private IComparer<object> CreateSnapshotComparer()
    {
        var levels = new List<(ItemProperty Property, int Direction, IComparer Comparer)>(SortDescriptions.Count);

        foreach (var description in SortDescriptions)
        {
            if (!ItemProperties.TryGetValue(description.PropertyName, out var property)) continue;

            var comparer = description.Comparer ?? property.SortComparer ?? DefaultValueComparer.Instance;
            levels.Add((property, description.Direction == SortDirection.Ascending ? 1 : -1, comparer));
        }

        var keyCache = new Dictionary<object, object?[]>(ReferenceEqualityComparer.Instance);
        var ordinal = new Dictionary<object, int>(ReferenceEqualityComparer.Instance);
        for (var i = 0; i < _items.Count; i++) ordinal[_items[i]] = i;

        object?[] Keys(object item)
        {
            if (!keyCache.TryGetValue(item, out var keys))
            {
                keys = new object?[levels.Count];
                for (var l = 0; l < levels.Count; l++) keys[l] = levels[l].Property.GetValue(item);
                keyCache[item] = keys;
            }

            return keys;
        }

        return Comparer<object>.Create((x, y) =>
        {
            var kx = Keys(x);
            var ky = Keys(y);
            for (var l = 0; l < levels.Count; l++)
            {
                var cx = kx[l];
                var cy = ky[l];
                int c;

                if (cx is null || cy is null)
                {
                    // Nulls first ascending; reversed below for descending.
                    c = cx is null && cy is null ? 0 : (cx is null ? -1 : 1);
                }
                else
                {
                    c = levels[l].Comparer.Compare(cx, cy);
                }

                if (c != 0) return c * levels[l].Direction;
            }

            // Stable: fall back to the pre-sort order.
            return ordinal.GetValueOrDefault(x!) - ordinal.GetValueOrDefault(y!);
        });
    }
}

/// <summary>An observable list of <see cref="SortDescription"/>s that rejects duplicates per property.</summary>
public sealed class SortDescriptionCollection : ObservableCollection<SortDescription>
{
    protected override void InsertItem(int index, SortDescription item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (this.Any(d => d.EqualsPropertyName(item)))
        {
            throw new InvalidOperationException($"The property '{item.PropertyName}' is already a sort level.");
        }

        base.InsertItem(index, item);
    }

    protected override void SetItem(int index, SortDescription item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (this.Where((d, i) => i != index).Any(d => d.EqualsPropertyName(item)))
        {
            throw new InvalidOperationException($"The property '{item.PropertyName}' is already a sort level.");
        }

        base.SetItem(index, item);
    }
}

internal static class SortDescriptionExtensions
{
    public static bool EqualsPropertyName(this SortDescription description, SortDescription other) =>
        string.Equals(description.PropertyName, other.PropertyName, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// The comparison used when neither a description nor a property supplies a comparer. Strings
/// compare ordinally (culture-independent, as a grid's data should be); everything else uses its
/// <see cref="IComparable"/> implementation. Values of mixed or non-comparable types fall back
/// to their type name, then to <see cref="object.ToString"/>, so sorting never throws.
/// </summary>
internal sealed class DefaultValueComparer : IComparer
{
    public static readonly DefaultValueComparer Instance = new();

    public int Compare(object? x, object? y)
    {
        if (ReferenceEquals(x, y)) return 0;
        if (x is null) return -1;
        if (y is null) return 1;

        if (x is string sx && y is string sy) return string.CompareOrdinal(sx, sy);

        if (x.GetType() == y.GetType())
        {
            if (x is IComparable comparable) return comparable.CompareTo(y);
            return string.CompareOrdinal(x.ToString(), y.ToString());
        }

        // Mixed types: order by type name so the result is at least total and deterministic.
        var byType = string.CompareOrdinal(x.GetType().FullName, y.GetType().FullName);
        return byType != 0 ? byType : string.CompareOrdinal(x.ToString(), y.ToString());
    }
}
