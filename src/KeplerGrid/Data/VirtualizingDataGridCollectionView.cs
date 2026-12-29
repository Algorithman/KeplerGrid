using System.Collections;
using System.Collections.Specialized;
using System.ComponentModel;

namespace KeplerGrid.Data;

/// <summary>
/// A collection view over a source that is queried on demand: the total count is asked for once
/// (and on refresh), and items arrive page by page as indexes are accessed. For remote feeds,
/// server-side collections, or any source too large or too slow to materialize.
/// </summary>
/// <remarks>
/// <para>
/// The view owns no data: handlers answer <see cref="QueryItemCount"/> and <see cref="QueryItems"/> —
/// synchronously by setting <see cref="QueryItemsEventArgs.Items"/>, or asynchronously by calling
/// <see cref="QueryItemsEventArgs.Defer"/> and completing the returned <see cref="AsyncQueryInfo"/>
/// later. Deferred queries surface as <see cref="PendingItem"/> placeholders that are replaced
/// (with Replace notifications) when the query completes.
/// </para>
/// <para>
/// Pages are cached and evicted least-recently-used once <see cref="MaxRealizedItemCount"/> is
/// exceeded; accessing the last quarter of a page preemptively fetches the next one
/// (<see cref="PreemptivePageQueryRatio"/>). The last page queried is never evicted immediately.
/// </para>
/// <para>
/// Sorting, filtering and grouping are not applied by this view: the source is authoritative, so
/// a virtualizing consumer orders and filters its own queries (the queryable flavor does the
/// translation for <see cref="QueryableDataGridCollectionView"/>). Item properties are created
/// from the item type as usual, giving the grid its columns.
/// </para>
/// </remarks>
public sealed class VirtualizingDataGridCollectionView :
    IReadOnlyList<object>,
    INotifyCollectionChanged,
    INotifyPropertyChanged,
    IDisposable
{
    private readonly PagedItemStore _store = new();
    private readonly HashSet<int> _loadingPages = new();
    private int _deferredQueries;
    private bool _countKnown;

    /// <summary>Creates a virtualizing view. The item type gives the view its item properties.</summary>
    public VirtualizingDataGridCollectionView(Type? itemType = null)
    {
        ItemType = itemType ?? typeof(object);
        ItemProperties.ItemType = ItemType;

        if (ItemType != typeof(object))
        {
            foreach (var discovered in ItemPropertySourceRegistry.Resolve(ItemType, null))
            {
                ItemProperties.Add(discovered);
            }
        }
    }

    /// <summary>The type of items in the view.</summary>
    public Type ItemType { get; }

    /// <summary>The properties of the view's items, created from the item type.</summary>
    public ItemPropertyCollection ItemProperties { get; } = new();

    /// <summary>Items per page. Changing it flushes the cache.</summary>
    public int PageSize
    {
        get => _store.PageSize;
        set
        {
            var clamped = Math.Max(1, value);
            if (_store.PageSize == clamped) return;
            _store.PageSize = clamped;
            _store.Clear();
        }
    }

    /// <summary>How many realized items may be cached before least-recently-used pages are evicted.</summary>
    public int MaxRealizedItemCount
    {
        get => _store.MaxRealizedItemCount;
        set => _store.MaxRealizedItemCount = Math.Max(1, value);
    }

    /// <summary>
    /// The fraction of a page's end that triggers a preemptive fetch of the next page
    /// (0.25 = accessing the last quarter prefetches; 0 disables prefetching).
    /// </summary>
    public double PreemptivePageQueryRatio { get; set; } = 0.25;

    /// <summary>When uncommitted edits are pushed back as pages are evicted (honoured by the grid's editing layer).</summary>
    public CommitMode CommitMode { get; set; } = CommitMode.OnEditCommitted;

    /// <summary>The connection state: <see cref="ConnectionState.Loading"/> while a deferred query is in flight.</summary>
    public ConnectionState ConnectionState { get; private set; } = ConnectionState.Idle;

    /// <summary>The exception that last put the view into <see cref="ConnectionState.Error"/>.</summary>
    public Exception? ConnectionError { get; private set; }

    /// <summary>Raised to ask for the total item count (once, and again on <see cref="Refresh"/>).</summary>
    public event EventHandler<QueryItemCountEventArgs>? QueryItemCount;

    /// <summary>Raised to ask for one page of items.</summary>
    public event EventHandler<QueryItemsEventArgs>? QueryItems;

    public event NotifyCollectionChangedEventHandler? CollectionChanged;

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Raised when <see cref="ConnectionState"/> changes.</summary>
    public event EventHandler? ConnectionStateChanged;

    // ---- Items ------------------------------------------------------------------------------

    public int Count
    {
        get
        {
            EnsureCount();
            return _store.Count;
        }
    }

    public object this[int index]
    {
        get
        {
            EnsureCount();
            if (index < 0 || index >= _store.Count)
            {
                throw new ArgumentOutOfRangeException(nameof(index), index, $"The view has {_store.Count} items.");
            }

            if (_store.TryGetRealized(index, out var item))
            {
                Touch(index);
                return item!;
            }

            if (_store.IsPending(index, out var pending))
            {
                Touch(index);
                return pending!;
            }

            return LoadPage(index / _store.PageSize, index, allowDefer: true);
        }
    }

    public IEnumerator<object> GetEnumerator()
    {
        // Enumerating realizes everything up front: discourage it, but make it correct.
        var count = Count;
        for (var i = 0; i < count; i++) yield return this[i];
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>Re-queries the count and drops every cached page.</summary>
    public void Refresh()
    {
        _countKnown = false;
        _store.Clear();
        EnsureCount();
        OnCountChanged();
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }

    /// <summary>Discards the cache and detaches from query events.</summary>
    public void Dispose()
    {
        _store.Clear();
        QueryItemCount = null;
        QueryItems = null;
    }

    // ---- Count ------------------------------------------------------------------------------

    private void EnsureCount()
    {
        if (_countKnown) return;

        var args = new QueryItemCountEventArgs();
        QueryItemCount?.Invoke(this, args);
        _store.Count = args.Count;
        _countKnown = true;
    }

    // ---- Page loading -------------------------------------------------------------------------

    private object LoadPage(int page, int requestedIndex, bool allowDefer)
    {
        if (!_loadingPages.Add(page)) return _store.Pending(requestedIndex);

        try
        {
            var offset = page * _store.PageSize;
            var args = new QueryItemsEventArgs(page, offset, _store.PageSize, () => new AsyncQueryInfo(
                items => EndDeferred(page, items),
                () => CancelDeferred(page)));

            try
            {
                QueryItems?.Invoke(this, args);
            }
            catch (Exception ex)
            {
                EnterError(ex);
                throw;
            }

            if (args.Items is not null)
            {
                CompletePage(args);
                Touch(requestedIndex);
                return _store.TryGetRealized(requestedIndex, out var item) ? item! : _store.Pending(requestedIndex);
            }

            if (!args.WasDeferred)
            {
                var unhandled = new InvalidOperationException(
                    $"QueryItems for page {page} was not answered (no Items and no deferred query).");
                EnterError(unhandled);
                throw unhandled;
            }

            // Deferred: placeholders stand in until the query completes.
            EnterLoading();
            Touch(requestedIndex);
            return _store.Pending(requestedIndex);
        }
        finally
        {
            _loadingPages.Remove(page);
        }
    }

    private void CompletePage(QueryItemsEventArgs args)
    {
        if (args.Items is { } items) FillPage(args.PageIndex, items);
    }

    private void EndDeferred(int page, IReadOnlyList<object> items)
    {
        LeaveLoading();
        FillPage(page, items);
    }

    private void CancelDeferred(int page)
    {
        LeaveLoading();

        // The page stays unrealized, so its placeholders must go too: the next access re-queries.
        var start = page * _store.PageSize;
        for (var i = 0; i < _store.PageSize; i++) _store.DropPending(start + i);
    }

    private void FillPage(int page, IReadOnlyList<object> items)
    {
        var knownCount = Math.Min(_store.Count, items.Count);
        if (knownCount <= 0 && page * _store.PageSize >= _store.Count)
        {
            // Nothing to fill (an empty tail page): nothing to notify either.
            return;
        }

        var start = page * _store.PageSize;
        var replaced = new List<(int Index, PendingItem Pending, object Item)>();

        // Snapshot the placeholders before filling, so we can raise Replace per index.
        for (var i = 0; i < items.Count && start + i < _store.Count; i++)
        {
            if (_store.IsPending(start + i, out var pending) && pending is not null)
            {
                replaced.Add((start + i, pending, items[i]));
            }
        }

        _store.Fill(page, items);
        EvictAsNeeded(page);

        foreach (var (index, oldPending, newItem) in replaced)
        {
            OnCollectionChanged(new NotifyCollectionChangedEventArgs(
                NotifyCollectionChangedAction.Replace, newItem, oldPending, index));
        }
    }

    // ---- LRU and prefetch -----------------------------------------------------------------------

    private void Touch(int index)
    {
        _store.Touch(index);

        if (PreemptivePageQueryRatio <= 0) return;

        var pageSize = _store.PageSize;
        var withinPage = index % pageSize;
        if (withinPage < pageSize * (1 - PreemptivePageQueryRatio)) return;

        var nextPage = (index / pageSize) + 1;
        var nextPageStart = nextPage * pageSize;
        if (nextPageStart >= _store.Count) return;
        if (_store.IsPageRealized(nextPage) || _loadingPages.Contains(nextPage)) return;

        try
        {
            _ = LoadPage(nextPage, nextPageStart, allowDefer: true);
        }
        catch
        {
            // A failed prefetch must not break the access that triggered it.
        }
    }

    private void EvictAsNeeded(int justFilledPage)
    {
        while (_store.RealizedItemCount > _store.MaxRealizedItemCount)
        {
            var victim = _store.LeastRecentlyUsedPage(justFilledPage);
            if (victim is null || victim == justFilledPage) break;
            _store.Evict(victim.Value);
        }
    }

    // ---- Connection state -------------------------------------------------------------------------

    private void EnterLoading()
    {
        _deferredQueries++;
        if (ConnectionState != ConnectionState.Loading)
        {
            ConnectionState = ConnectionState.Loading;
            ConnectionStateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void LeaveLoading()
    {
        _deferredQueries = Math.Max(0, _deferredQueries - 1);
        if (_deferredQueries == 0 && ConnectionState != ConnectionState.Idle)
        {
            ConnectionState = ConnectionState.Idle;
            ConnectionError = null;
            ConnectionStateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void EnterError(Exception error)
    {
        _deferredQueries = 0;
        ConnectionState = ConnectionState.Error;
        ConnectionError = error;
        ConnectionStateChanged?.Invoke(this, EventArgs.Empty);
    }

    // ---- Notifications -----------------------------------------------------------------------------

    private void OnCountChanged() =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Count)));

    private void OnCollectionChanged(NotifyCollectionChangedEventArgs args) =>
        CollectionChanged?.Invoke(this, args);
}
