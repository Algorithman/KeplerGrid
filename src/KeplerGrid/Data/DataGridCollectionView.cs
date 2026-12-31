using System.Collections;
using System.Collections.Specialized;
using System.ComponentModel;

namespace KeplerGrid.Data;

/// <summary>
/// Supplies the item properties for sources whose shape cannot be discovered by reflection —
/// dynamic objects, tables, remote payloads, or any model with a runtime-defined schema.
/// </summary>
/// <remarks>
/// The default source discovers public properties via reflection. A custom source is selected
/// by <see cref="ItemPropertySourceRegistry"/> and asked to describe the item type; return
/// <see langword="null"/> to decline and let the next source try.
/// </remarks>
public interface IItemPropertySource
{
    /// <summary>
    /// Returns the properties for <paramref name="itemType"/>, or <see langword="null"/> when this
    /// source does not understand the type.
    /// </summary>
    /// <param name="itemType">The resolved item type.</param>
    /// <param name="source">The items source, for sources whose schema depends on the instance.</param>
    IReadOnlyList<ItemProperty>? GetProperties(Type itemType, IEnumerable? source);
}

/// <summary>
/// The registry of <see cref="IItemPropertySource"/>s consulted when a view describes its items.
/// Reflection is always the final fallback.
/// </summary>
public static class ItemPropertySourceRegistry
{
    private static readonly List<IItemPropertySource> Sources = new();

    /// <summary>Adds a source consulted before previously registered ones and before reflection.</summary>
    public static void Register(IItemPropertySource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        lock (Sources) Sources.Insert(0, source);
    }

    /// <summary>Removes a previously registered source.</summary>
    public static void Unregister(IItemPropertySource source)
    {
        lock (Sources) Sources.Remove(source);
    }

    internal static IReadOnlyList<ItemProperty> Resolve(Type itemType, IEnumerable? source)
    {
        IItemPropertySource[] snapshot;
        lock (Sources) snapshot = Sources.ToArray();

        foreach (var candidate in snapshot)
        {
            if (candidate.GetProperties(itemType, source) is { } properties)
            {
                return properties;
            }
        }

        // Reflection fallback.
        return PropertyDiscovery.Discover(itemType)
            .Select(d => ItemProperty.Bound(itemType, d.Name))
            .ToArray();
    }
}

/// <summary>
/// The grid's view over an items source: enumerates items, describes their properties, tracks
/// source changes and coalesces refreshes. Sorting, filtering and grouping build on this.
/// </summary>
/// <remarks>
/// <para>
/// The view is deliberately not tied to a UI framework. It is consumed by the grid control as
/// its sole <c>ItemsSource</c> (an <see cref="IReadOnlyList{T}"/> of <see cref="object"/> with
/// <see cref="INotifyCollectionChanged"/>), and is equally usable headlessly — in view models,
/// services and tests.
/// </para>
/// <para>
/// Sources that implement <see cref="INotifyCollectionChanged"/> are tracked live: adds,
/// removes, replaces and resets are mirrored as view-level changes so positional state
/// (selection, currency) can be maintained. Any other <see cref="IEnumerable"/> is snapshotted
/// on <see cref="Refresh"/>; call <see cref="Refresh"/> after mutating such a source.
/// </para>
/// </remarks>
public sealed partial class DataGridCollectionView :
    IReadOnlyList<object>,
    INotifyCollectionChanged,
    INotifyPropertyChanged,
    IDisposable
{
    private List<object> _items = new();
    private int _deferRefreshCount;

    private INotifyCollectionChanged? _notifyingSource;
    private readonly ItemChangeTracker _tracker;

    /// <summary>Creates a view over <paramref name="source"/>.</summary>
    /// <param name="source">The items source; may be <see langword="null"/> (an empty view).</param>
    /// <param name="itemType">Pins the item type when the source's own type is too weak to infer it.</param>
    /// <param name="autoCreateItemProperties">Whether to describe the items automatically. Pass <see langword="false"/> to declare <see cref="ItemProperties"/> by hand.</param>
    /// <param name="groupDescriptions">Adopts an externally owned grouping-level collection in place of the view's own; edits on it regroup this view. The shared-ownership seam of the hierarchical group-by.</param>
    /// <param name="sortDescriptions">Adopts an externally owned sort collection in place of the view's own.</param>
    public DataGridCollectionView(IEnumerable? source, Type? itemType = null, bool autoCreateItemProperties = true,
        GroupDescriptionCollection? groupDescriptions = null, SortDescriptionCollection? sortDescriptions = null)
    {
        _tracker = new ItemChangeTracker(OnTrackedItemPropertyChanged);
        Source = source;
        AutoCreateItemProperties = autoCreateItemProperties;
        ItemProperties.ItemType = ItemType = ItemTypeResolver.Resolve(source, itemType);
        RebuildItemProperties();
        RebuildDetailDescriptions();
        _allItems = EnumerateSource();
        _items = new List<object>(_allItems);
        ListenToProperties();
        EnsureStatsWired();
        _tracker.Reconcile(_allItems);
        if (groupDescriptions is not null)
        {
            AdoptGroupDescriptions(groupDescriptions);   // wires the collection before any consumer touches it
        }
        else
        {
            _ = GroupDescriptions;
        }

        if (sortDescriptions is not null)
        {
            AdoptSortDescriptions(sortDescriptions);
        }

        AttachSource();
    }

    // ---- Source ----------------------------------------------------------------------------

    /// <summary>The underlying source, as supplied. <see langword="null"/> for an empty view.</summary>
    public IEnumerable? Source { get; private set; }

    /// <summary>The type of items in the view. <see cref="object"/> when nothing more specific is known.</summary>
    public Type ItemType { get; private set; }

    /// <summary>
    /// Replaces the source. Raises <see cref="NotifyCollectionChangedAction.Reset"/> once the new
    /// source is loaded, and rebuilds <see cref="ItemProperties"/> when the item type changes.
    /// </summary>
    public void SetSource(IEnumerable? source, Type? itemType = null)
    {
        if (ReferenceEquals(Source, source) && itemType is null)
        {
            return;
        }

        DetachSource();
        EndTransactions();

        Source = source;
        var newType = ItemTypeResolver.Resolve(source, itemType);
        var shapeChanged = newType != ItemType;
        ItemType = newType;

        if (shapeChanged)
        {
            ItemProperties.ItemType = ItemType;
            RebuildItemProperties();
            RebuildDetailDescriptions();
        }

        _items = EnumerateSource();
        _tracker.Clear();
        _tracker.Reconcile(_items);
        AttachSource();

        OnCountChanged();
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }

    /// <summary>
    /// Re-reads the source. Required after mutating a source that does not raise
    /// <see cref="INotifyCollectionChanged"/>; otherwise optional.
    /// </summary>
    public void Refresh()
    {
        // Inside a deferred scope the scope's end performs the refresh.
        if (_deferRefreshCount > 0) return;

        RefreshCore();
    }

    private void RefreshCore()
    {
        EndTransactions();
        _allItems = EnumerateSource();
        ReconcileAdmission();
        _tracker.Reconcile(_allItems);
        ResetDistinctValues();
        RebuildGroups();
        RecomputeAllStats();
        OnCountChanged();
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }

    /// <summary>
    /// Defers refreshes until the returned scope is disposed. Source changes and explicit
    /// <see cref="Refresh"/> calls inside the scope are coalesced, and the view is refreshed
    /// exactly once — with a single <see cref="NotifyCollectionChangedAction.Reset"/> — when
    /// the outermost scope ends, whether or not anything changed.
    /// </summary>
    public IDisposable DeferRefresh()
    {
        _deferRefreshCount++;
        return new DeferRefreshScope(this);
    }

    private sealed class DeferRefreshScope(DataGridCollectionView view) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;

            if (--view._deferRefreshCount == 0)
            {
                view.RefreshCore();
            }
        }
    }

    // ---- Items -----------------------------------------------------------------------------

    /// <summary>The items currently in view, in view order.</summary>
    public IReadOnlyList<object> Items => this;

    public int Count => _items.Count;

    public object this[int index] => _items[index];

    public IEnumerator<object> GetEnumerator() => _items.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>The view position of <paramref name="item"/>, or -1.</summary>
    public int IndexOf(object? item) => _items.IndexOf(item!);

    // ---- Item properties -------------------------------------------------------------------

    /// <summary>Whether <see cref="ItemProperties"/> are created from <see cref="ItemType"/> automatically. Set at construction.</summary>
    public bool AutoCreateItemProperties { get; private set; }

    /// <summary>The properties of the view's items. Column definitions are derived from these.</summary>
    public ItemPropertyCollection ItemProperties { get; } = new();

    private void RebuildItemProperties()
    {
        if (!AutoCreateItemProperties || ItemType == typeof(object))
        {
            return;
        }

        foreach (var property in ItemPropertySourceRegistry.Resolve(ItemType, Source))
        {
            ItemProperties.Add(property);
        }
    }

    /// <summary>The view's detail relations. Add built-in or custom descriptions; recursive nesting lives on each description's own collection.</summary>
    public DetailDescriptionCollection DetailDescriptions { get; } = new();

    private bool _autoCreateDetailDescriptions = true;

    /// <summary>
    /// Whether sub-relationship properties of the item type are discovered as detail
    /// descriptions automatically. Default <see langword="true"/>. Turning it off removes the
    /// auto-created descriptions (hand-added ones stay); a hand-added description replaces an
    /// auto-created one with the same relation name.
    /// </summary>
    public bool AutoCreateDetailDescriptions
    {
        get => _autoCreateDetailDescriptions;
        set
        {
            if (_autoCreateDetailDescriptions == value)
            {
                return;
            }

            _autoCreateDetailDescriptions = value;
            RebuildDetailDescriptions();   // off: auto-created descriptions drop; on: the scan re-adds
        }
    }

    /// <summary>Raised when the auto-scan adds or removes descriptions (the item type's shape changed).</summary>
    public event EventHandler? DetailDescriptionsChanged;

    /// <summary>
    /// Scans the item type for sub-relationship properties and describes them (a property whose
    /// type is an enumerable — except string and byte[] — or an <see cref="IListSource"/>).
    /// Hand-added descriptions win by relation name; auto-created ones are marked so the grid's
    /// configuration sync can drop them when their relation disappears.
    /// </summary>
    private void RebuildDetailDescriptions()
    {
        if (ItemType == typeof(object) || ItemType is null)
        {
            return;
        }

        var subRelationships = ItemType.GetProperties()
            .Where(p => IsASubRelationship(p.PropertyType))
            .Select(p => p.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var changed = false;

        // Auto-created descriptions whose relation is gone from the shape — or all of them when
        // auto-create is off — are dropped; hand-added ones survive.
        for (var i = DetailDescriptions.Count - 1; i >= 0; i--)
        {
            if (DetailDescriptions[i].IsAutoCreated
                && (!AutoCreateDetailDescriptions || !subRelationships.Contains(DetailDescriptions[i].RelationName)))
            {
                DetailDescriptions.RemoveAt(i);
                changed = true;
            }
        }

        if (AutoCreateDetailDescriptions)
        {
            foreach (var name in subRelationships)
            {
                if (DetailDescriptions[name] is null)
                {
                    DetailDescriptions.Add(new PropertyDetailDescription(name) { IsAutoCreated = true });
                    changed = true;
                }
            }
        }

        if (changed)
        {
            DetailDescriptionsChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private static bool IsASubRelationship(Type type)
    {
        var underlying = Nullable.GetUnderlyingType(type) ?? type;
        if (underlying == typeof(string) || underlying == typeof(byte[]))
        {
            return false;
        }

        return typeof(IEnumerable).IsAssignableFrom(underlying) || typeof(IListSource).IsAssignableFrom(underlying);
    }

    // ---- Source tracking -------------------------------------------------------------------

    private void AttachSource()
    {
        if (Source is INotifyCollectionChanged notifying)
        {
            _notifyingSource = notifying;
            notifying.CollectionChanged += OnSourceCollectionChanged;
        }
    }

    private void DetachSource()
    {
        if (_notifyingSource is not null)
        {
            _notifyingSource.CollectionChanged -= OnSourceCollectionChanged;
            _notifyingSource = null;
        }
    }

    private void OnSourceCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_deferRefreshCount > 0)
        {
            return;   // batched into the scope's single Reset
        }

        // Source indices index the SOURCE. When no filter is active the view mirrors the source
        // 1:1 so index-based fast paths apply; otherwise admission decides membership.
        var mirrored = !IsFiltered;

        switch (e.Action)
        {
            case NotifyCollectionChangedAction.Add:
                // Our own CommitNew echo: the pending item is already mirrored, tracked and
                // grouped — its source add is ours, and re-admitting it would duplicate the row.
                // (Only CommitNew adds the pending item to the source, one item at a time.)
                if (e.NewItems is { Count: 1 } && ReferenceEquals(e.NewItems[0], _pendingNew))
                {
                    break;
                }

                if (e.NewStartingIndex >= 0 && e.NewItems is { Count: > 0 })
                {
                    _allItems.InsertRange(Math.Min(e.NewStartingIndex, _allItems.Count), e.NewItems.Cast<object>());
                }
                else
                {
                    _allItems = EnumerateSource();
                }

                foreach (var newItem in e.NewItems!.Cast<object>())
                {
                    if (mirrored && SortDescriptions.Count == 0 && e.NewStartingIndex >= 0)
                    {
                        _items.Insert(e.NewStartingIndex + e.NewItems!.IndexOf(newItem), newItem);
                        Track(newItem);
                        GroupsAdd(newItem);
                        OnCountChanged();
                        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Add, newItem, e.NewStartingIndex + e.NewItems!.IndexOf(newItem)));
                    }
                    else
                    {
                        TryAdmit(newItem);
                    }
                    GroupsAdd(newItem);
                }

                break;

            case NotifyCollectionChangedAction.Remove:
                if (e.OldStartingIndex >= 0 && e.OldItems is { Count: > 0 })
                {
                    foreach (var oldItem in e.OldItems!.Cast<object>())
                    {
                        var allIndex = _allItems.IndexOf(oldItem);
                        if (allIndex >= 0) _allItems.RemoveAt(allIndex);

                        var index = _items.IndexOf(oldItem);
                        if (index >= 0)
                        {
                            _items.RemoveAt(index);
                            GroupsRemove(oldItem);
                            OnCountChanged();
                            OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Remove, oldItem, index));
                        }

                        Untrack(oldItem);
                        CancelEditIfLeaving(oldItem, null);
                    }
                }
                else
                {
                    ResyncAll();
                    OnCountChanged();
                    OnCollectionChanged(e);
                }

                break;

            case NotifyCollectionChangedAction.Replace:
                if (e.NewStartingIndex >= 0 && e.NewItems is { Count: > 0 } && mirrored && SortDescriptions.Count == 0)
                {
                    for (var i = 0; i < e.NewItems.Count; i++)
                    {
                        var oldItem = _items[e.NewStartingIndex + i];
                        var newItem = e.NewItems[i]!;
                        Untrack(oldItem);
                        GroupsRemove(oldItem);
                        _allItems[e.NewStartingIndex + i] = newItem;
                        _items[e.NewStartingIndex + i] = newItem;
                        Track(newItem);
                        GroupsAdd(newItem);
                        CancelEditIfLeaving(oldItem, newItem);
                    }

                    OnCollectionChanged(e);
                }
                else
                {
                    // Sorted or filtered: update the source mirror, then re-derive.
                    if (e.NewStartingIndex >= 0 && e.NewItems is { Count: > 0 })
                    {
                        for (var i = 0; i < e.NewItems.Count; i++)
                        {
                            var at = e.NewStartingIndex + i;
                            if (at < _allItems.Count)
                            {
                                var oldItem = _allItems[at];
                                Untrack(oldItem);
                                _allItems[at] = e.NewItems[i]!;
                                CancelEditIfLeaving(oldItem, e.NewItems[i]);
                            }
                            else
                            {
                                _allItems.Add(e.NewItems[i]!);
                            }

                            Track(e.NewItems[i]!);
                        }
                    }
                    else
                    {
                        _allItems = EnumerateSource();
                    }

                    ReconcileAdmission();
                    _tracker.Reconcile(_allItems);
                    ResetDistinctValues();
                    RebuildGroups();
                    OnCountChanged();
                    OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
                }

                break;

            default:
                // Move and Reset both need a full re-read to stay coherent.
                ResyncAll();
                OnCountChanged();
                OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
                break;
        }
    }

    private void Track(object? item)
    {
        _tracker.Track(item);
        if (item is not null)
        {
            TrackDistinctAdd(item);
            TrackStatsAdd(item);
        }
    }

    private void Untrack(object? item)
    {
        _tracker.Untrack(item);
        if (item is not null)
        {
            TrackDistinctRemove(item);
            TrackStatsRemove(item);
        }
    }

    /// <summary>Re-reads the source and reconciles item tracking without raising notifications.</summary>
    private void ResyncAll()
    {
        EndTransactions();
        _allItems = EnumerateSource();
        ReconcileAdmission();
        _tracker.Reconcile(_allItems);
        ResetDistinctValues();
        RebuildGroups();
        RecomputeAllStats();
    }

    private void OnTrackedItemPropertyChanged(ItemPropertyChangedEventArgs e)
    {
        if (_deferRefreshCount > 0)
        {
            return;   // the scope's Reset supersedes per-item relays
        }

        // Under a filter, a changed property may move the item in or out of the view.
        if (IsFiltered && (e.PropertyName is null || _filterAffects(e.PropertyName)))
        {
            var wasIn = _items.Contains(e.Item);
            var passes = PassesFilter(e.Item);
            if (wasIn != passes)
            {
                if (wasIn)
                {
                    var at = _items.IndexOf(e.Item);
                    _items.RemoveAt(at);
                    GroupsRemove(e.Item);
                    OnCountChanged();
                    OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Remove, e.Item, at));
                }
                else
                {
                    InsertInSourceOrder(e.Item);
                    GroupsAdd(e.Item);
                }

                TrackDistinctPropertyChange(e.Item, e.PropertyName);
                TrackStatsPropertyChange(e.Item, e.PropertyName);
                GroupsItemChanged(e.Item, e.PropertyName);
                return;
            }
        }

        var index = _items.IndexOf(e.Item);
        if (index < 0)
        {
            return;   // filtered out and stays out
        }

        ItemPropertyChanged?.Invoke(this, e with { Index = index });
        TrackDistinctPropertyChange(e.Item, e.PropertyName);
        TrackStatsPropertyChange(e.Item, e.PropertyName);

        // If a sort key changed, the item may belong elsewhere now.
        if (SortDescriptions.Count > 0 && (e.PropertyName is null || SortIndex.Contains(e.PropertyName)))
        {
            if (EnsureSortedPosition(e.Item))
            {
                // It moved: consumers learn through the Reset-style relay below.
                OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
                return;
            }
        }

        GroupsItemChanged(e.Item, e.PropertyName);

        // Relay to CollectionChanged-only consumers as a Replace at the item's position, so a
        // plain rebinder re-reads the row. Only properties the view knows about are relayed.
        if (e.PropertyName is null || ItemProperties.TryGetValue(e.PropertyName, out _))
        {
            OnCollectionChanged(new NotifyCollectionChangedEventArgs(
                NotifyCollectionChangedAction.Replace,
                new List<object> { e.Item },
                new List<object> { e.Item },
                index));
        }
    }

    private List<object> EnumerateSource()
    {
        var list = new List<object>();
        if (Source is null) return list;

        foreach (var item in Source)
        {
            list.Add(item!);
        }

        return list;
    }

    // ---- Notifications ---------------------------------------------------------------------

    public event NotifyCollectionChangedEventHandler? CollectionChanged;

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>
    /// Raised when a property of an item in view changes (for items implementing
    /// <see cref="INotifyPropertyChanged"/>). Lets sorting, filtering and distinct-value
    /// tracking react to in-place edits instead of going stale.
    /// </summary>
    public event EventHandler<ItemPropertyChangedEventArgs>? ItemPropertyChanged;

    private void OnCollectionChanged(NotifyCollectionChangedEventArgs args) =>
        CollectionChanged?.Invoke(this, args);

    private void OnCountChanged() =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Count)));

    public void Dispose()
    {
        DetachSource();

        // Adopted (shared) collections outlive this view: the listeners must not regroup or
        // re-sort a disposed view — and the delegates must not keep it alive.
        if (_groupDescriptions is { } groups)
        {
            groups.CollectionChanged -= OnGroupDescriptionsChanged;
        }

        if (_sortDescriptions is { } sorts)
        {
            sorts.CollectionChanged -= OnSortDescriptionsChanged;
        }

        _tracker.Dispose();
    }

    // ---- Helpers ---------------------------------------------------------------------------

    /// <summary>Creates a view over <paramref name="source"/>, reusing an existing view when one is passed.</summary>
    public static DataGridCollectionView GetView(IEnumerable? source) =>
        source as DataGridCollectionView ?? new DataGridCollectionView(source);
}
