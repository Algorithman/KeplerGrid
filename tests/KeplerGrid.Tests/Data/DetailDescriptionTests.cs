using System.ComponentModel;
using KeplerGrid.Data;
using Xunit;

namespace KeplerGrid.Tests.Data;

public class DetailOrder
{
    public int Id { get; set; }
    public string Product { get; set; } = "";
    public List<string> Tags { get; set; } = new();      // a nested enumerable, NOT a sub-relationship of the order level
    public byte[] Payload { get; set; } = [];            // excluded by the rule
}

public class DetailCustomer
{
    public string Name { get; set; } = "";
    public List<DetailOrder> Orders { get; set; } = new();
    public string Email { get; set; } = "";              // excluded
    public DetailCustomer? Partner { get; set; }         // excluded (not enumerable)
}

public class DetailListSource : IListSource
{
    public bool ContainsListCollection => true;

    public System.Collections.IList GetList() => new System.Collections.ArrayList { "a", "b" };
}

/// <summary>
/// The detail description model: built-in kinds return their child enumerables, the lazy
/// QueryDetails hook fires only when asked, the collection is keyed by relation name, and the
/// view's auto-scan describes sub-relationship properties only.
/// </summary>
public class DetailDescriptionTests
{
    // ---- Built-in kinds -------------------------------------------------------------------------

    [Fact]
    public void A_property_description_returns_the_property_value()
    {
        var customer = new DetailCustomer { Orders = { new DetailOrder { Id = 1 }, new DetailOrder { Id = 2 } } };
        var description = new PropertyDetailDescription(nameof(DetailCustomer.Orders));

        var details = description.GetDetailsForParentItem(customer)!.OfType<DetailOrder>().ToList();
        Assert.Equal(new[] { 1, 2 }, details.Select(o => o.Id));
    }

    [Fact]
    public void A_null_property_yields_null_details()
    {
        var description = new PropertyDetailDescription(nameof(DetailCustomer.Partner));
        var customer = new DetailCustomer { Partner = null };

        Assert.Null(description.GetDetailsForParentItem(customer));
    }

    [Fact]
    public void The_property_description_resolves_the_child_item_type()
    {
        var description = new PropertyDetailDescription(nameof(DetailCustomer.Orders));

        Assert.Equal(typeof(DetailOrder), description.TryResolveDetailItemType(typeof(DetailCustomer)));
        Assert.Null(description.TryResolveDetailItemType(typeof(string)));   // no such property
    }

    [Fact]
    public void The_enumerable_description_treats_the_item_as_the_children()
    {
        var children = new List<int> { 1, 2, 3 };
        var description = new EnumerableDetailDescription();

        Assert.Equal("Children", description.RelationName);
        Assert.Same(children, description.GetDetailsForParentItem(children));
    }

    [Fact]
    public void The_list_source_description_reads_the_list()
    {
        var description = new ListSourceDetailDescription();
        var details = description.GetDetailsForParentItem(new DetailListSource())!.OfType<string>().ToList();

        Assert.Equal(new[] { "a", "b" }, details);
        Assert.Null(description.GetDetailsForParentItem("not a list source"));
    }

    // ---- The lazy hook -------------------------------------------------------------------------

    [Fact]
    public void The_query_details_hook_fires_only_when_asked_and_exactly_once()
    {
        var fires = 0;
        var description = new QueryDetailsDetailDescription("Lines");
        description.QueryDetails += (_, e) =>
        {
            fires++;
            e.Details = new List<string> { "x" };
        };

        Assert.Equal(0, fires);   // nothing happens until the parent's detail expands

        var details = description.GetDetailsForParentItem(new object())!.OfType<string>().ToList();
        Assert.Equal(1, fires);
        Assert.Equal(new[] { "x" }, details);

        description.GetDetailsForParentItem(new object());
        Assert.Equal(2, fires);   // once per call: the grid asks once per expand
    }

    // ---- The collection ------------------------------------------------------------------------

    [Fact]
    public void The_collection_looks_up_by_relation_name_case_insensitively()
    {
        var collection = new DetailDescriptionCollection
        {
            new PropertyDetailDescription("Orders"),
            new EnumerableDetailDescription("Children"),
        };

        Assert.Same(collection[0], collection["orders"]);
        Assert.Equal(1, collection.IndexOf("CHILDREN"));
        Assert.Null(collection["missing"]);
        Assert.Equal(0, collection.IndexOf("Orders"));
    }

    [Fact]
    public void Duplicate_relation_names_are_refused()
    {
        var collection = new DetailDescriptionCollection { new PropertyDetailDescription("Orders") };

        Assert.Throws<InvalidOperationException>(() => collection.Add(new PropertyDetailDescription("orders")));
    }

    [Fact]
    public void Recursion_holds_nested_descriptions()
    {
        var orders = new PropertyDetailDescription("Orders");
        var lines = new EnumerableDetailDescription("Lines");
        orders.DetailDescriptions.Add(lines);

        Assert.Same(lines, orders.DetailDescriptions["Lines"]);
    }

    // ---- The view's auto-scan ------------------------------------------------------------------

    private class Mixed
    {
        public string Name { get; set; } = "";
        public int Count { get; set; }
        public List<DetailOrder> Orders { get; set; } = new();
        public byte[] Blob { get; set; } = [];
        public DetailCustomer? Partner { get; set; }
        public System.Collections.IList RawItems { get; set; } = new System.Collections.ArrayList();
    }

    [Fact]
    public void The_auto_scan_describes_only_sub_relationship_properties()
    {
        var view = new DataGridCollectionView(new[] { new Mixed() });

        var names = view.DetailDescriptions.Select(d => d.RelationName).OrderBy(n => n).ToList();
        Assert.Equal(new[] { "Orders", "RawItems" }, names);   // string/byte[]/non-enumerable excluded
        Assert.All(view.DetailDescriptions, d => Assert.True(d.IsAutoCreated));
    }

    [Fact]
    public void Turning_auto_create_off_removes_nothing_hand_added_but_stops_the_scan()
    {
        var view = new DataGridCollectionView(new[] { new Mixed() });
        view.AutoCreateDetailDescriptions = false;

        Assert.Empty(view.DetailDescriptions);
    }

    [Fact]
    public void A_hand_added_description_shadows_the_auto_created_one()
    {
        var view = new DataGridCollectionView(new[] { new Mixed() });
        var handAdded = new PropertyDetailDescription("Orders");
        view.DetailDescriptions.Add(handAdded);

        Assert.Same(handAdded, view.DetailDescriptions["Orders"]);   // the hand-added one wins
        Assert.False(handAdded.IsAutoCreated);
        Assert.Contains("RawItems", view.DetailDescriptions.Select(d => d.RelationName));   // the rest still auto-created
    }

    [Fact]
    public void Toggling_the_flag_drops_and_restores_the_auto_created_descriptions()
    {
        var view = new DataGridCollectionView(new[] { new Mixed() });
        Assert.Equal(2, view.DetailDescriptions.Count);

        view.AutoCreateDetailDescriptions = false;
        Assert.Empty(view.DetailDescriptions);   // auto-created dropped

        view.AutoCreateDetailDescriptions = true;
        Assert.Equal(2, view.DetailDescriptions.Count);   // the rescan re-adds them
    }
}
