using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Linq;
using KeplerGrid.Data;
using Xunit;

namespace KeplerGrid.Tests.Data;

public class VItem
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
}

public class VirtualizingCollectionViewTests
{
    private static List<VItem> Source(int count = 35) =>
        Enumerable.Range(0, count).Select(i => new VItem { Id = i, Name = $"Item {i}" }).ToList();

    private static (VirtualizingDataGridCollectionView View, List<string> Log) Wired(
        List<VItem> source, int pageSize = 10, int maxRealized = int.MaxValue, double ratio = 0.25)
    {
        var log = new List<string>();
        var view = new VirtualizingDataGridCollectionView(typeof(VItem))
        {
            PageSize = pageSize,
            MaxRealizedItemCount = maxRealized,
            PreemptivePageQueryRatio = ratio
        };

        view.QueryItemCount += (_, e) => { log.Add("count"); e.Count = source.Count; };
        view.QueryItems += (_, e) =>
        {
            log.Add($"items:{e.PageIndex}");
            e.Items = source.Skip(e.Offset).Take(e.Count).ToList();
        };

        return (view, log);
    }

    [Fact]
    public void Count_comes_from_the_query()
    {
        var (view, log) = Wired(Source());

        Assert.Equal(35, view.Count);
        Assert.Equal(["count"], log);
    }

    [Fact]
    public void Accessing_an_index_fetches_only_its_page()
    {
        var (view, log) = Wired(Source());

        var item = (VItem)view[15];   // page 1 with a page size of 10

        Assert.Equal(15, item.Id);
        Assert.Equal(["count", "items:1"], log);
    }

    [Fact]
    public void Repeated_access_is_cached()
    {
        var (view, log) = Wired(Source());

        _ = view[15];
        _ = view[16];

        Assert.Equal(["count", "items:1"], log);
    }

    [Fact]
    public void Accessing_the_last_quarter_of_a_page_prefetches_the_next()
    {
        var (view, log) = Wired(Source(), ratio: 0.25);

        _ = view[9];   // index 9 is in the last 25% of page 0

        Assert.Equal(["count", "items:0", "items:1"], log);
    }

    [Fact]
    public void Accessing_mid_page_does_not_prefetch()
    {
        var (view, log) = Wired(Source(), ratio: 0.25);

        _ = view[5];

        Assert.Equal(["count", "items:0"], log);
    }

    [Fact]
    public void Exceeding_MaxRealizedItemCount_evicts_the_least_recently_used_page()
    {
        var (view, log) = Wired(Source(), maxRealized: 20);   // 2 pages of 10

        _ = view[0];    // page 0
        _ = view[15];   // page 1
        _ = view[25];   // page 2 → page 0 (LRU) must be evicted
        log.Clear();

        _ = view[5];    // page 0 again → must be re-queried

        Assert.Equal(["items:0"], log);
    }

    [Fact]
    public void Refresh_requeries_the_count_and_the_pages()
    {
        var (view, log) = Wired(Source());
        _ = view[5];
        log.Clear();

        view.Refresh();
        _ = view[6];

        Assert.Equal(["count", "items:0"], log);
    }

    [Fact]
    public void A_deferred_query_returns_placeholders_that_fill_on_End()
    {
        var source = Source();
        var view = new VirtualizingDataGridCollectionView(typeof(VItem)) { PageSize = 10 };
        AsyncQueryInfo? deferred = null;
        var actions = new List<NotifyCollectionChangedEventArgs>();
        view.QueryItemCount += (_, e) => e.Count = source.Count;
        view.QueryItems += (_, e) => deferred = e.Defer();
        view.CollectionChanged += (_, e) => actions.Add(e);

        var pending = view[5];

        Assert.IsType<PendingItem>(pending);
        Assert.Equal(ConnectionState.Loading, view.ConnectionState);
        Assert.Empty(actions);

        deferred!.End(source.Take(10).ToList());

        Assert.Equal(ConnectionState.Idle, view.ConnectionState);
        Assert.Equal(5, ((VItem)view[5]).Id);
        Assert.Equal([NotifyCollectionChangedAction.Replace], actions.Select(a => a.Action));
        Assert.IsType<PendingItem>(actions[0].OldItems![0]);          // the placeholder was replaced
        Assert.Equal(5, ((VItem)actions[0].NewItems![0]!).Id);
        Assert.Equal(5, actions[0].NewStartingIndex);
    }

    [Fact]
    public void Pending_instances_are_stable_per_index_until_filled()
    {
        var source = Source();
        var view = new VirtualizingDataGridCollectionView(typeof(VItem)) { PageSize = 10 };
        AsyncQueryInfo? deferred = null;
        view.QueryItemCount += (_, e) => e.Count = source.Count;
        view.QueryItems += (_, e) => deferred = e.Defer();

        var first = view[5];
        var second = view[5];

        Assert.Same(first, second);
        deferred!.End(source.Take(10).ToList());
        Assert.NotSame(first, view[5]);
    }

    [Fact]
    public void Cancel_leaves_the_page_unrealized()
    {
        var source = Source();
        var queries = 0;
        var view = new VirtualizingDataGridCollectionView(typeof(VItem)) { PageSize = 10 };
        AsyncQueryInfo? deferred = null;
        view.QueryItemCount += (_, e) => e.Count = source.Count;
        view.QueryItems += (_, e) => { queries++; deferred = e.Defer(); };

        _ = view[5];
        deferred!.Cancel();

        Assert.Equal(ConnectionState.Idle, view.ConnectionState);

        _ = view[5];   // retried: the page was never realized

        Assert.Equal(2, queries);
    }

    [Fact]
    public void A_handler_exception_sets_Error_and_propagates()
    {
        var view = new VirtualizingDataGridCollectionView(typeof(VItem));
        view.QueryItemCount += (_, e) => e.Count = 5;
        view.QueryItems += (_, _) => throw new InvalidOperationException("boom");

        Assert.Throws<InvalidOperationException>(() => _ = view[2]);
        Assert.Equal(ConnectionState.Error, view.ConnectionState);
        Assert.Contains("boom", view.ConnectionError!.Message);
    }

    [Fact]
    public void An_unanswered_query_is_an_error()
    {
        var view = new VirtualizingDataGridCollectionView(typeof(VItem));
        view.QueryItemCount += (_, e) => e.Count = 5;
        view.QueryItems += (_, _) => { };   // neither Items nor Defer

        Assert.Throws<InvalidOperationException>(() => _ = view[2]);
        Assert.Equal(ConnectionState.Error, view.ConnectionState);
    }

    [Fact]
    public void Item_properties_are_created_from_the_item_type()
    {
        var (view, _) = Wired(Source());

        Assert.Equal(typeof(VItem), view.ItemType);
        Assert.NotNull(view.ItemProperties["Name"]);
        Assert.Equal(["Id", "Name"], view.ItemProperties.Select(p => p.Name));
    }
}

public class QueryableCollectionViewTests
{
    private static IQueryable<VItem> Source(int count = 35) =>
        Enumerable.Range(0, count).Select(i => new VItem { Id = i, Name = $"Item {i}" }).ToList().AsQueryable();

    private static QueryableDataGridCollectionView View(IQueryable<VItem> source, int pageSize = 10)
    {
        var view = new QueryableDataGridCollectionView(source) { PageSize = pageSize };
        return view;
    }

    [Fact]
    public void ItemType_comes_from_the_queryable()
    {
        Assert.Equal(typeof(VItem), View(Source()).ItemType);
    }

    [Fact]
    public void Count_and_items_reflect_the_source()
    {
        var view = View(Source());

        Assert.Equal(35, view.Count);
        Assert.Equal(0, ((VItem)view[0]).Id);
        Assert.Equal(34, ((VItem)view[34]).Id);
    }

    [Fact]
    public void Pages_are_cached()
    {
        var view = View(Source());

        var first = view[15];
        var second = view[15];

        Assert.Same(first, second);
        Assert.Equal(1, view.PageLoads);   // one page load (the count is not a page)
    }

    [Fact]
    public void A_page_load_fetches_only_that_page()
    {
        var view = View(Source());

        _ = view[25];

        Assert.Equal(1, view.PageLoads);   // page 2 only
    }

    [Fact]
    public void GreaterThan_criterion_is_translated()
    {
        var view = View(Source());
        view.ItemProperties["Id"]!.FilterCriterion = Filter.GreaterThan(20);

        Assert.Equal(14, view.Count);                       // ids 21..34
        Assert.Equal(21, ((VItem)view[0]).Id);
    }

    [Fact]
    public void Contains_criterion_is_translated_for_strings()
    {
        var view = View(Source());
        view.ItemProperties["Name"]!.FilterCriterion = Filter.Contains("Item 3");

        // "Item 3" itself plus "Item 30".."Item 34": case-sensitive on in-memory sources.
        Assert.Equal(6, view.Count);
    }

    [Fact]
    public void And_across_properties_is_translated()
    {
        var view = View(Source());
        view.ItemProperties["Id"]!.FilterCriterion = Filter.GreaterThan(20);
        view.ItemProperties["Name"]!.FilterCriterion = Filter.Contains("Item 30");

        Assert.True(view.Count == 1, $"count was {view.Count}");
        Assert.Equal(30, ((VItem)view[0]).Id);
    }

    [Fact]
    public void Composite_or_criterion_is_translated()
    {
        var view = View(Source());
        view.ItemProperties["Id"]!.FilterCriterion = Filter.Or(Filter.EqualTo(3), Filter.EqualTo(5));

        Assert.Equal(2, view.Count);
    }

    [Fact]
    public void SortDescriptions_are_translated()
    {
        var view = View(Source());
        view.SortDescriptions.Add(new SortDescription("Id", SortDirection.Descending));

        Assert.Equal(34, ((VItem)view[0]).Id);
        Assert.Equal(25, ((VItem)view[9]).Id);
    }

    [Fact]
    public void StableSortKeys_are_translated_as_final_order()
    {
        var items = Enumerable.Range(0, 20).Select(i => new VItem { Id = i, Name = "same" }).ToList().AsQueryable();
        var view = View(items);
        view.StableSortKeys.Add("Id");

        Assert.Equal(0, ((VItem)view[0]).Id);
        Assert.Equal(19, ((VItem)view[19]).Id);
    }

    [Fact]
    public void Null_criterion_is_null_translated()
    {
        var items = new List<VItem> { new() { Id = 1, Name = null! }, new() { Id = 2, Name = "x" } }.AsQueryable();
        var view = View(items);
        view.ItemProperties["Name"]!.FilterCriterion = Filter.IsNull;

        Assert.True(view.Count == 1, $"count was {view.Count}");
        Assert.Equal(1, ((VItem)view[0]).Id);
    }

    [Fact]
    public void Refresh_reexecutes_the_query()
    {
        var list = Source().ToList();
        var view = View(list.AsQueryable());
        Assert.Equal(35, view.Count);

        list.Add(new VItem { Id = 99, Name = "Item 99" });
        view.Refresh();

        Assert.Equal(36, view.Count);
        Assert.Equal(99, ((VItem)view[35]).Id);
    }

    [Fact]
    public void An_untranslatable_criterion_throws_a_clear_error()
    {
        var view = View(Source());
        view.ItemProperties["Id"]!.FilterCriterion = Filter.Contains("4");   // Contains on an int

        var ex = Assert.Throws<InvalidOperationException>(() => _ = view.Count);
        Assert.Contains("Cannot translate", ex.Message);
        Assert.Contains("Id", ex.Message);
    }

    [Fact]
    public void A_sort_on_an_unknown_property_throws_a_clear_error()
    {
        var view = View(Source());
        view.SortDescriptions.Add(new SortDescription("Nope", SortDirection.Ascending));

        var ex = Assert.Throws<MissingMemberException>(() => _ = view.Count);
        Assert.Contains("Nope", ex.Message);
    }
}
