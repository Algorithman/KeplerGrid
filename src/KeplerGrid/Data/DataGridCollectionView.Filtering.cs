using System.Collections.Specialized;

namespace KeplerGrid.Data;

/// <summary>How per-property criteria combine across properties.</summary>
public enum FilterCriteriaMode
{
    /// <summary>Criteria are ignored.</summary>
    None,
    /// <summary>An item must satisfy every property's criterion. Default.</summary>
    And,
    /// <summary>An item must satisfy at least one property's criterion.</summary>
    Or
}

/// <summary>How checked auto-filter values combine, within a property and across properties.</summary>
public enum AutoFilterMode
{
    /// <summary>Auto-filter values are ignored.</summary>
    None,
    /// <summary>An item must match a checked value in every auto-filtered property. Default.</summary>
    And,
    /// <summary>An item must match a checked value in at least one auto-filtered property.</summary>
    Or
}

/// <summary>Which items contribute to a property's distinct values while filters are active.</summary>
public enum DistinctValuesConstraint
{
    /// <summary>All items in the source, regardless of any filter. Default.</summary>
    All,
    /// <summary>Items passing every filter except this property's own criterion and auto-filter.</summary>
    Filtered,
    /// <summary>Items passing every filter, including this property's own.</summary>
    FilteredWithAllFilters
}

public sealed partial class DataGridCollectionView
{
    // The filtered view (_items) is a subset of _allItems, which mirrors the source 1:1 so that
    // relaxing a filter can bring items back without re-enumerating the source.
    private List<object> _allItems = new();

    private Predicate<object>? _filter;
    private FilterCriteriaMode _filterCriteriaMode = FilterCriteriaMode.And;
    private AutoFilterMode _autoFilterMode = AutoFilterMode.And;

    private bool _listeningToProperties;

    /// <summary>An arbitrary predicate every item must satisfy, in addition to criteria and auto-filters.</summary>
    public Predicate<object>? Filter
    {
        get => _filter;
        set
        {
            if (ReferenceEquals(_filter, value)) return;
            _filter = value;
            ReapplyFilter();
        }
    }

    /// <summary>How per-property <see cref="ItemProperty.FilterCriterion"/>s combine. Default <see cref="FilterCriteriaMode.And"/>.</summary>
    public FilterCriteriaMode FilterCriteriaMode
    {
        get => _filterCriteriaMode;
        set
        {
            if (_filterCriteriaMode == value) return;
            _filterCriteriaMode = value;
            ReapplyFilter();
        }
    }

    /// <summary>How <see cref="ItemProperty.AutoFilterValues"/> combine. Default <see cref="AutoFilterMode.And"/>.</summary>
    public AutoFilterMode AutoFilterMode
    {
        get => _autoFilterMode;
        set
        {
            if (_autoFilterMode == value) return;
            _autoFilterMode = value;
            ReapplyFilter();
        }
    }

    /// <summary><see langword="true"/> when any filter is active (predicate, criterion or auto-filter).</summary>
    public bool IsFiltered => _filter is not null || HasCriteria() || HasAutoFilter();

    /// <summary>All items in the source, in source order, regardless of filters. The grid never displays these directly.</summary>
    public IReadOnlyList<object> AllItems => _allItems;

    /// <summary>Sets the criterion of a property by name. Unknown properties are ignored.</summary>
    public void SetFilterCriterion(string propertyName, FilterCriterion? criterion)
    {
        if (ItemProperties.TryGetValue(propertyName, out var property))
        {
            property.FilterCriterion = criterion;
        }
    }

    /// <summary>Clears every property's criterion and auto-filter values.</summary>
    public void ClearFilters()
    {
        using var _ = DeferRefresh();
        foreach (var property in ItemProperties)
        {
            property.FilterCriterion = null;
            property.AutoFilterValues.Clear();
        }
    }

    // ---- Property wiring -------------------------------------------------------------------

    private void ListenToProperties()
    {
        if (_listeningToProperties) return;
        _listeningToProperties = true;

        ItemProperties.CollectionChanged += (_, e) =>
        {
            if (e.NewItems is not null)
            {
                foreach (ItemProperty p in e.NewItems) HookProperty(p);
            }
        };

        foreach (var p in ItemProperties) HookProperty(p);
    }

    private void HookProperty(ItemProperty property)
    {
        property.FilterCriterionChanged += (_, _) =>
        {
            InvalidateDistinctValues(property.Name);
            ReapplyFilter();
        };
        property.AutoFilterValuesChanged += (_, _) =>
        {
            InvalidateDistinctValues(property.Name);
            ReapplyFilter();
        };
    }

    private void UnhookProperties()
    {
        foreach (var p in ItemProperties)
        {
            // Handlers are anonymous; nothing to detach cleanly — properties are sealed and
            // long-lived, so leaving them attached for the view's lifetime is acceptable.
        }
    }

    // ---- Admission -------------------------------------------------------------------------

    private bool HasCriteria()
    {
        if (_filterCriteriaMode == FilterCriteriaMode.None) return false;
        foreach (var p in ItemProperties) if (p.FilterCriterion is not null) return true;
        return false;
    }

    private bool HasAutoFilter()
    {
        if (_autoFilterMode == AutoFilterMode.None) return false;
        foreach (var p in ItemProperties) if (p.AutoFilterValues.Count > 0) return true;
        return false;
    }

    /// <summary>The complete admission test: predicate, then auto-filter, then criteria.</summary>
    public bool PassesFilter(object item)
    {
        if (_filter is not null && !_filter(item)) return false;
        if (!PassesAutoFilter(item, null)) return false;
        return PassesCriteria(item, null);
    }

    /// <summary>
    /// Whether <paramref name="item"/> satisfies the auto-filters. <paramref name="excluded"/> is a
    /// property whose own auto-filter is ignored (used for <see cref="DistinctValuesConstraint.Filtered"/>).
    /// </summary>
    public bool PassesAutoFilter(object item, ItemProperty? excluded)
    {
        if (_autoFilterMode == AutoFilterMode.None) return true;

        var any = false;
        foreach (var p in ItemProperties)
        {
            if (ReferenceEquals(p, excluded) || p.AutoFilterValues.Count == 0) continue;

            var value = p.GetValue(item);
            var matches = false;
            foreach (var allowed in p.AutoFilterValues)
            {
                if (ValueEquals(p, value, allowed)) { matches = true; break; }
            }

            if (_autoFilterMode == AutoFilterMode.And)
            {
                if (!matches) return false;
            }
            else
            {
                if (matches) any = true;
            }
        }

        return _autoFilterMode == AutoFilterMode.And || any;
    }

    /// <summary>Whether <paramref name="item"/> satisfies the per-property criteria.</summary>
    public bool PassesCriteria(object item, ItemProperty? excluded)
    {
        if (_filterCriteriaMode == FilterCriteriaMode.None) return true;

        var any = false;
        foreach (var p in ItemProperties)
        {
            if (ReferenceEquals(p, excluded) || p.FilterCriterion is not { } criterion) continue;

            var value = p.GetValue(item);
            var matches = criterion.Matches(value, p.GetDisplayText);

            if (_filterCriteriaMode == FilterCriteriaMode.And)
            {
                if (!matches) return false;
            }
            else if (matches)
            {
                any = true;
            }
        }

        return _filterCriteriaMode == FilterCriteriaMode.And || any;
    }

    private static bool ValueEquals(ItemProperty property, object? a, object? b)
    {
        if (a is null || b is null) return a is null && b is null;

        var comparer = property.DistinctValuesEqualityComparer;
        if (comparer is not null)
        {
            return comparer.Equals(a, b);
        }

        return a.Equals(b);
    }

    // ---- Applying --------------------------------------------------------------------------

    /// <summary>
    /// Re-evaluates admission for every source item: admitted items enter the view, others leave.
    /// Raises one Reset (or nothing if the admitted set is unchanged).
    /// </summary>
    private void ReapplyFilter()
    {
        if (_deferRefreshCount > 0) return;   // the scope's refresh re-evaluates

        var before = _items.Count;
        var changed = ReconcileAdmission();

        if (!changed && _items.Count == before) return;

        RebuildGroups();
        RecomputeAllStats();
        OnCountChanged();
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }

    /// <summary>Rebuilds <see cref="_items"/> from <see cref="_allItems"/> through admission. Returns true when the membership changed.</summary>
    private bool ReconcileAdmission()
    {
        var admitted = new List<object>(_allItems.Count);
        foreach (var item in _allItems)
        {
            if (PassesFilter(item)) admitted.Add(item);
        }

        var changed = admitted.Count != _items.Count;
        if (!changed)
        {
            for (var i = 0; i < admitted.Count; i++)
            {
                if (!ReferenceEquals(admitted[i], _items[i])) { changed = true; break; }
            }
        }

        _items = admitted;
        if (SortDescriptions.Count > 0) _items.Sort(CreateSnapshotComparer());
        return changed;
    }

    /// <summary>Admits a newly arrived source item into the view if it passes. Returns true when it did.</summary>
    private bool TryAdmit(object item)
    {
        Track(item);
        if (!PassesFilter(item)) return false;

        InsertSorted(item);
        return true;
    }

    /// <summary>
    /// Inserts an item into the filtered view at the position it holds in the source (the item
    /// reappears "in place" when a filter is relaxed), or at its sorted position when sorted.
    /// </summary>
    private void InsertInSourceOrder(object item)
    {
        if (SortDescriptions.Count > 0)
        {
            InsertSorted(item);
            return;
        }

        // Walk the source mirror: the item goes after the nearest preceding source item that is
        // also in the view, or at the start if none precede it.
        var sourceIndex = _allItems.IndexOf(item);
        if (sourceIndex < 0)
        {
            _items.Insert(_items.Count, item);
        }
        else
        {
            // After the nearest preceding source item that is in the view; else at the start.
            var index = 0;
            for (var i = sourceIndex - 1; i >= 0; i--)
            {
                var preceding = _items.IndexOf(_allItems[i]);
                if (preceding >= 0)
                {
                    index = preceding + 1;
                    break;
                }
            }

            _items.Insert(index, item);
        }

        OnCountChanged();
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Add, item, _items.IndexOf(item)));
    }

    // ---- Item changes under a filter ---------------------------------------------------------

    /// <summary>Re-evaluates a changed item's admission. Returns true if the view's membership changed.</summary>
    private bool ReevaluateItem(object item, string? propertyName)
    {
        if (!IsFiltered) return false;

        // Only a filtered property can change admission — unless the name is unknown.
        if (propertyName is not null && !_filterAffects(propertyName)) return false;

        var wasIn = _items.IndexOf(item) >= 0;
        var passes = PassesFilter(item);

        if (wasIn && !passes)
        {
            var index = _items.IndexOf(item);
            _items.RemoveAt(index);
            OnCountChanged();
            OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Remove, item, index));
            return true;
        }

        if (!wasIn && passes)
        {
            InsertSorted(item);
            return true;
        }

        return false;
    }

    private bool _filterAffects(string propertyName)
    {
        if (_filter is not null) return true;   // the predicate may look at anything
        if (!ItemProperties.TryGetValue(propertyName, out var p)) return true;

        if (_filterCriteriaMode != FilterCriteriaMode.None && p.FilterCriterion is not null) return true;
        return _autoFilterMode != AutoFilterMode.None && p.AutoFilterValues.Count > 0;
    }
}
