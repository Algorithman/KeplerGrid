namespace KeplerGrid.Data;

/// <summary>The state of a virtualizing view's connection to its (possibly remote) data source.</summary>
public enum ConnectionState
{
    /// <summary>No query is in flight.</summary>
    Idle,
    /// <summary>A deferred query is in flight.</summary>
    Loading,
    /// <summary>A query failed. See <see cref="VirtualizingDataGridCollectionView.ConnectionError"/>.</summary>
    Error
}

/// <summary>When uncommitted edits are pushed back for virtualizing sources.</summary>
public enum CommitMode
{
    /// <summary>Edits stay local until the grid commits them (the default). The grid owns the timing.</summary>
    OnEditCommitted,
    /// <summary>When a page containing an uncommitted edit is evicted, the edit is committed first so the page can go.</summary>
    OnPageEvicted
}

/// <summary>
/// A placeholder returned by a virtualizing view for an index whose data has not arrived yet.
/// Instances are stable per index until the page fills (consumers can rely on identity while
/// waiting; the fill raises Replace notifications per index).
/// </summary>
public sealed class PendingItem
{
    internal PendingItem(int index) => Index = index;

    /// <summary>The view position this placeholder stands in for.</summary>
    public int Index { get; internal set; }

    public override string ToString() => $"(pending {Index})";
}

/// <summary>
/// A query the <see cref="VirtualizingDataGridCollectionView.QueryItems"/> handler deferred. The
/// handler performs its (possibly asynchronous) work and completes the query later — from any
/// thread the view marshals from — by calling <see cref="End"/>; or abandons it with <see cref="Cancel"/>.
/// </summary>
public sealed class AsyncQueryInfo
{
    private readonly Action<IReadOnlyList<object>> _end;
    private readonly Action _cancel;

    internal AsyncQueryInfo(Action<IReadOnlyList<object>> end, Action cancel)
    {
        _end = end;
        _cancel = cancel;
    }

    /// <summary><see langword="true"/> once the query was ended or cancelled.</summary>
    public bool IsCompleted { get; private set; }

    /// <summary>
    /// Completes the query with the page's items. The last page may be shorter than the page size;
    /// extra items beyond the known count are dropped.
    /// </summary>
    public void End(IReadOnlyList<object> items) => _end(items);

    /// <summary>Abandons the query. The page stays unrealized and is queried again on next access.</summary>
    public void Cancel() => _cancel();
}

/// <summary>Asks for the total number of items. The handler sets <see cref="Count"/>.</summary>
public sealed class QueryItemCountEventArgs : EventArgs
{
    internal QueryItemCountEventArgs() => Count = 0;

    /// <summary>The total item count across all pages. The handler sets this.</summary>
    public int Count { get; set; }
}

/// <summary>Asks for one page of items. The handler sets <see cref="Items"/>, or defers via <see cref="Defer"/>.</summary>
public sealed class QueryItemsEventArgs : EventArgs
{
    internal QueryItemsEventArgs(int pageIndex, int offset, int count, Func<AsyncQueryInfo> defer)
    {
        PageIndex = pageIndex;
        Offset = offset;
        Count = count;
        _defer = defer;
    }

    private readonly Func<AsyncQueryInfo> _defer;

    /// <summary>The page being requested (index divided by the page size).</summary>
    public int PageIndex { get; }

    /// <summary>The absolute index of the first item requested (page index × page size).</summary>
    public int Offset { get; }

    /// <summary>The number of items requested (the page size; the last page may return fewer).</summary>
    public int Count { get; }

    /// <summary>The page's items. Set synchronously by the handler, or the query is deferred.</summary>
    public IReadOnlyList<object>? Items { get; set; }

    /// <summary>Defers the query: the handler completes it later through the returned <see cref="AsyncQueryInfo"/>.</summary>
    public AsyncQueryInfo Defer()
    {
        WasDeferred = true;
        return _defer();
    }

    /// <summary><see langword="true"/> once the handler called <see cref="Defer"/> (so silence is distinguishable from deferral).</summary>
    internal bool WasDeferred { get; private set; }
}

/// <summary>
/// A page cache with LRU bookkeeping for virtualizing views: stores realized pages, hands out
/// stable <see cref="PendingItem"/> placeholders for unrealized indexes, and tracks which page to
/// evict when the realized budget is exceeded.
/// </summary>
internal sealed class PagedItemStore
{
    private readonly Dictionary<int, object?[]> _pages = new();
    private readonly Dictionary<int, long> _touched = new();
    private readonly Dictionary<int, PendingItem> _pending = new();
    private long _clock;

    public int Count { get; set; }

    public int PageSize { get; set; } = 200;

    public int MaxRealizedItemCount { get; set; } = 1000;

    public int RealizedItemCount => _pages.Values.Sum(p => p.Length);

    public bool IsPageRealized(int page) => _pages.ContainsKey(page);

    public bool TryGetRealized(int index, out object? item)
    {
        item = null;
        if (!_pages.TryGetValue(index / PageSize, out var page)) return false;

        var within = index % PageSize;
        if (within >= page.Length) return false;

        item = page[within];
        return true;
    }

    public PendingItem Pending(int index)
    {
        if (!_pending.TryGetValue(index, out var pending))
        {
            pending = new PendingItem(index);
            _pending[index] = pending;
        }

        return pending;
    }

    /// <summary>The placeholder for an unrealized index (without creating one).</summary>
    public bool IsPending(int index, out PendingItem? pending)
    {
        if (_pending.TryGetValue(index, out var found))
        {
            pending = found;
            return true;
        }

        pending = null;
        return false;
    }

    /// <summary>Forgets the placeholder of an unrealized index (a cancelled query must be retryable).</summary>
    public void DropPending(int index) => _pending.Remove(index);

    /// <summary>Fills a page. The page length is capped at the known count; pending placeholders for the page are dropped.</summary>
    public void Fill(int page, IReadOnlyList<object> items)
    {
        var length = Math.Min(PageSize, Math.Max(0, Count - page * PageSize));
        length = Math.Max(length, items.Count);

        var array = new object?[length];
        for (var i = 0; i < items.Count && i < array.Length; i++) array[i] = items[i];

        _pages[page] = array;
        _touched[page] = ++_clock;

        var start = page * PageSize;
        for (var i = 0; i < length; i++) _pending.Remove(start + i);
    }

    public void Touch(int index)
    {
        _touched[index / PageSize] = ++_clock;
    }

    /// <summary>The page least recently touched, excluding <paramref name="exclude"/>; <see langword="null"/> when nothing else is realized.</summary>
    public int? LeastRecentlyUsedPage(int exclude)
    {
        int? best = null;
        long bestClock = long.MaxValue;
        foreach (var (page, clock) in _touched)
        {
            if (page == exclude || !_pages.ContainsKey(page)) continue;
            if (clock < bestClock)
            {
                best = page;
                bestClock = clock;
            }
        }

        return best;
    }

    public void Evict(int page)
    {
        if (!_pages.Remove(page)) return;

        _touched.Remove(page);
        var start = page * PageSize;
        for (var i = 0; i < PageSize; i++) _pending.Remove(start + i);
    }

    public void Clear()
    {
        _pages.Clear();
        _touched.Clear();
        _pending.Clear();
    }
}
