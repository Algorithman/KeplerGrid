using System.Collections.Specialized;
using KeplerGrid.Data;
using Xunit;

namespace KeplerGrid.Tests.Data;

public class AdoptedPerson
{
    public string Name { get; set; } = "";
    public string City { get; set; } = "";
    public int Age { get; set; }
}

/// <summary>
/// The shared-ownership seam of the hierarchical group-by: a view can adopt externally owned
/// grouping/sort collections (a detail configuration shares its collections with every nested
/// view), edits on the outside regroup or re-sort the view, and disposal unhooks the listener
/// so a disposed view is never driven by a shared collection.
/// </summary>
public class AdoptedGroupingTests
{
    private static List<AdoptedPerson> People() =>
    [
        new() { Name = "Anna", City = "Berlin", Age = 30 },
        new() { Name = "Bob", City = "Amsterdam", Age = 40 },
        new() { Name = "Chen", City = "Berlin", Age = 50 },
    ];

    [Fact]
    public void An_adopted_group_collection_is_the_views_own()
    {
        var groups = new GroupDescriptionCollection();
        using var view = new DataGridCollectionView(People(), groupDescriptions: groups);

        Assert.Same(groups, view.GroupDescriptions);
    }

    [Fact]
    public void An_edit_on_the_adopted_collection_regroups_the_view()
    {
        var groups = new GroupDescriptionCollection();
        using var view = new DataGridCollectionView(People(), groupDescriptions: groups);

        var regrouped = 0;
        view.GroupsChanged += (_, _) => regrouped++;

        groups.Add(new GroupDescription("City"));

        Assert.Equal(1, regrouped);
        Assert.Equal(2, view.RootGroup.Children.Count);   // Amsterdam, Berlin
        Assert.True(view.IsGrouped);
    }

    [Fact]
    public void A_level_for_a_missing_property_yields_one_null_key_group()
    {
        var groups = new GroupDescriptionCollection();
        using var view = new DataGridCollectionView(People(), groupDescriptions: groups);

        groups.Add(new GroupDescription("Nope"));   // no such property on the items

        var root = Assert.Single(view.RootGroup.Children);
        Assert.Null(root.Key);
        Assert.Equal(3, root.ItemCount);
    }

    [Fact]
    public void The_adopted_collections_level_cap_applies()
    {
        var groups = new GroupDescriptionCollection { MaxLevels = 1 };
        using var view = new DataGridCollectionView(People(), groupDescriptions: groups);

        groups.Add(new GroupDescription("City"));
        groups.Add(new GroupDescription("Age"));   // beyond the cap: silently refused

        Assert.Single(view.GroupDescriptions);
        Assert.Equal(1, view.MaxGroupLevels);   // the view forwards to the adopted collection
    }

    [Fact]
    public void A_disposed_view_is_not_driven_by_the_shared_collection()
    {
        var groups = new GroupDescriptionCollection();
        var view = new DataGridCollectionView(People(), groupDescriptions: groups);
        var regrouped = 0;
        view.GroupsChanged += (_, _) => regrouped++;
        groups.Add(new GroupDescription("City"));
        Assert.Equal(1, regrouped);

        view.Dispose();
        groups.Add(new GroupDescription("Age"));
        groups.Remove(groups[0]);

        Assert.Equal(1, regrouped);   // the disposed view stayed out of it
    }

    [Fact]
    public void An_adopted_sort_collection_is_the_views_own_and_sorts()
    {
        var sorts = new SortDescriptionCollection();
        using var view = new DataGridCollectionView(People(), sortDescriptions: sorts);

        Assert.Same(sorts, view.SortDescriptions);

        sorts.Add(new SortDescription("Name", SortDirection.Ascending));

        Assert.Equal(["Anna", "Bob", "Chen"], view.Select(p => ((AdoptedPerson)p).Name));
        Assert.Equal(0, view.SortIndex["Name"]);
    }

    [Fact]
    public void A_disposed_view_is_not_re_sorted_by_the_shared_collection()
    {
        var sorts = new SortDescriptionCollection();
        var view = new DataGridCollectionView(People(), sortDescriptions: sorts);
        view.Dispose();

        sorts.Add(new SortDescription("Name", SortDirection.Ascending));   // must not throw or sort

        Assert.Single(sorts);
    }

    [Fact]
    public void Adopting_replaces_an_earlier_collection_and_unhooks_it()
    {
        var first = new GroupDescriptionCollection();
        using var view = new DataGridCollectionView(People(), groupDescriptions: first);
        var second = new GroupDescriptionCollection();
        second.Add(new GroupDescription("City"));

        view.AdoptGroupDescriptions(second);

        Assert.Same(second, view.GroupDescriptions);
        Assert.Equal(2, view.RootGroup.Children.Count);   // the adopted levels took effect

        first.Add(new GroupDescription("Age"));   // the replaced collection no longer drives the view
        Assert.Single(view.GroupDescriptions);
    }
}

/// <summary>The detail configuration's relation-scoped grouping and sort collections.</summary>
public class DetailConfigurationGroupingTests
{
    [Fact]
    public void The_grouping_and_sort_collections_default_empty_and_per_instance()
    {
        var a = new DetailConfiguration("Lines");
        var b = new DetailConfiguration("Lines");

        Assert.Empty(a.GroupDescriptions);
        Assert.Empty(a.SortDescriptions);
        Assert.NotSame(a.GroupDescriptions, b.GroupDescriptions);
        Assert.NotSame(a.SortDescriptions, b.SortDescriptions);
    }

    [Fact]
    public void The_group_collection_caps_levels_its_own_way()
    {
        var configuration = new DetailConfiguration("Lines");
        configuration.GroupDescriptions.MaxLevels = 1;

        configuration.GroupDescriptions.Add(new GroupDescription("Product"));
        configuration.GroupDescriptions.Add(new GroupDescription("Quantity"));

        Assert.Single(configuration.GroupDescriptions);
    }
}
