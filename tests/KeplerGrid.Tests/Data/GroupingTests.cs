using System.Collections.ObjectModel;
using System.Collections.Specialized;
using KeplerGrid.Data;
using Xunit;

namespace KeplerGrid.Tests.Data;

public class GroupItem
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string? City { get; set; }
    public string? Country { get; set; }
    public int Age { get; set; }
}

public class ObservableGroupItem : System.ComponentModel.INotifyPropertyChanged
{
    private string? _city;
    public int Id { get; set; }
    public string? City
    {
        get => _city;
        set { if (_city != value) { _city = value; PropertyChanged?.Invoke(this, new(nameof(City))); } }
    }
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
}

public class GroupingTests
{
    private static ObservableCollection<GroupItem> Source() =>
    [
        new() { Id = 1, Name = "Ada", City = "London", Country = "UK", Age = 36 },
        new() { Id = 2, Name = "Grace", City = "New York", Country = "USA", Age = 45 },
        new() { Id = 3, Name = "Alan", City = "London", Country = "UK", Age = 41 },
        new() { Id = 4, Name = "Barbara", City = null, Country = "USA", Age = 45 },
        new() { Id = 5, Name = "Edsger", City = "Rotterdam", Country = "NL", Age = 60 },
    ];

    private static DataGridCollectionView View() => new(Source());

    // ---- Tree construction -----------------------------------------------------------------

    [Fact]
    public void Grouping_by_a_property_builds_groups_sorted_by_key_with_nulls_first()
    {
        var view = View();
        view.GroupDescriptions.Add(new GroupDescription("City"));

        Assert.Equal([null, "London", "New York", "Rotterdam"], view.RootGroup.Children.Select(g => g.Key));
    }

    [Fact]
    public void Each_group_holds_its_items_in_view_order()
    {
        var view = View();
        view.GroupDescriptions.Add(new GroupDescription("City"));

        var london = view.RootGroup.Children.First(g => Equals(g.Key, "London"));
        Assert.Equal([1, 3], london.LeafItems.Select(i => ((GroupItem)i).Id));
    }

    [Fact]
    public void Group_items_follow_the_active_sort_within_the_group()
    {
        var view = View();
        view.GroupDescriptions.Add(new GroupDescription("Country"));
        view.SortDescriptions.Add(new SortDescription("Age", SortDirection.Descending));

        var uk = view.RootGroup.Children.First(g => Equals(g.Key, "UK"));
        Assert.Equal([3, 1], uk.LeafItems.Select(i => ((GroupItem)i).Id));
    }

    [Fact]
    public void Descending_group_direction_reverses_group_order_and_puts_nulls_last()
    {
        var view = View();
        view.GroupDescriptions.Add(new GroupDescription("City", SortDirection.Descending));

        Assert.Equal(["Rotterdam", "New York", "London", null], view.RootGroup.Children.Select(g => g.Key));
    }

    [Fact]
    public void A_group_comparer_orders_the_groups()
    {
        var view = View();
        view.GroupDescriptions.Add(new GroupDescription("Name", comparer: StringComparer.OrdinalIgnoreCase));

        Assert.Equal(["Ada", "Alan", "Barbara", "Edsger", "Grace"], view.RootGroup.Children.Select(g => g.Key));
    }

    [Fact]
    public void Multi_level_groups_nest_in_description_order()
    {
        var view = View();
        view.GroupDescriptions.Add(new GroupDescription("Country"));
        view.GroupDescriptions.Add(new GroupDescription("City"));

        var usa = view.RootGroup.Children.First(g => Equals(g.Key, "USA"));
        Assert.Equal([null, "New York"], usa.Children.Select(g => g.Key));
        Assert.Equal(0, usa.Level);                      // top-level groups are level 0 (root is -1)
        Assert.Equal(1, usa.Children[0].Level);
    }

    [Fact]
    public void Group_count_is_the_number_of_leaf_items_under_it()
    {
        var view = View();
        view.GroupDescriptions.Add(new GroupDescription("Country"));
        view.GroupDescriptions.Add(new GroupDescription("City"));

        var uk = view.RootGroup.Children.First(g => Equals(g.Key, "UK"));
        Assert.Single(uk.Children);           // one city group (London)...
        Assert.Equal(2, uk.ItemCount);        // ...holding both UK items
        Assert.Equal(5, view.RootGroup.ItemCount);
        Assert.Empty(uk.LeafItems);           // everything is nested one level deeper
    }

    [Fact]
    public void Group_key_uses_the_property_value_not_display_text()
    {
        var view = View();
        view.GroupDescriptions.Add(new GroupDescription("Age"));

        Assert.Equal(new object?[] { 36, 41, 45, 60 }, view.RootGroup.Children.Select(g => g.Key).ToArray());
        Assert.Equal(2, view.RootGroup.Children.First(g => Equals(g.Key, 45)).LeafItems.Count);
    }

    [Fact]
    public void Grouping_by_an_unknown_property_yields_a_single_root_with_all_items()
    {
        var view = View();
        view.GroupDescriptions.Add(new GroupDescription("Nope"));

        var only = Assert.Single(view.RootGroup.Children);
        Assert.Equal(5, only.LeafItems.Count);
    }

    [Fact]
    public void Removing_all_group_descriptions_clears_the_tree()
    {
        var view = View();
        view.GroupDescriptions.Add(new GroupDescription("City"));
        view.GroupDescriptions.Clear();

        Assert.Empty(view.RootGroup.Children);
        Assert.Equal(5, view.RootGroup.LeafItems.Count);
    }

    // ---- Interaction with filter and sort ---------------------------------------------------

    [Fact]
    public void Groups_are_built_from_the_filtered_set_only()
    {
        var view = View();
        view.GroupDescriptions.Add(new GroupDescription("City"));
        view.ItemProperties["Country"]!.FilterCriterion = Filter.EqualTo("UK");

        Assert.Equal(["London"], view.RootGroup.Children.Select(g => g.Key));
        Assert.Equal(2, view.RootGroup.ItemCount);
    }

    [Fact]
    public void Groups_are_rebuilt_when_the_filter_changes()
    {
        var view = View();
        view.GroupDescriptions.Add(new GroupDescription("City"));
        Assert.Equal(4, view.RootGroup.Children.Count);

        view.ItemProperties["Country"]!.FilterCriterion = Filter.EqualTo("USA");

        Assert.Equal([null, "New York"], view.RootGroup.Children.Select(g => g.Key));
    }

    [Fact]
    public void Grouping_does_not_require_or_impose_a_sort()
    {
        var view = View();
        view.GroupDescriptions.Add(new GroupDescription("Country"));

        Assert.Empty(view.SortDescriptions);   // grouping never silently sorts the view
        Assert.Equal([1, 2, 3, 4, 5], view.Select(i => ((GroupItem)i).Id));   // view order untouched
    }

    [Fact]
    public void Adding_a_group_description_raises_GroupsChanged()
    {
        var view = View();
        var raised = 0;
        view.GroupsChanged += (_, _) => raised++;

        view.GroupDescriptions.Add(new GroupDescription("City"));

        Assert.Equal(1, raised);
    }

    // ---- Source changes ------------------------------------------------------------------------

    [Fact]
    public void An_added_item_joins_its_group_and_creates_it_if_needed()
    {
        var source = Source();
        var view = new DataGridCollectionView(source);
        view.GroupDescriptions.Add(new GroupDescription("City"));

        source.Add(new GroupItem { Id = 6, City = "Paris" });

        Assert.Equal([null, "London", "New York", "Paris", "Rotterdam"], view.RootGroup.Children.Select(g => g.Key));
    }

    [Fact]
    public void A_removed_item_leaves_its_group_and_empties_groups_vanish()
    {
        var source = Source();
        var view = new DataGridCollectionView(source);
        view.GroupDescriptions.Add(new GroupDescription("City"));

        source.Remove(source.First(i => i.City == "Rotterdam"));

        Assert.DoesNotContain(view.RootGroup.Children, g => Equals(g.Key, "Rotterdam"));
    }

    [Fact]
    public void A_property_change_moves_the_item_between_groups()
    {
        var a = new ObservableGroupItem { Id = 1, City = "Oslo" };
        var b = new ObservableGroupItem { Id = 2, City = "Rome" };
        var view = new DataGridCollectionView(new ObservableCollection<ObservableGroupItem> { a, b });
        view.GroupDescriptions.Add(new GroupDescription("City"));
        Assert.Equal(["Oslo", "Rome"], view.RootGroup.Children.Select(g => g.Key));

        a.City = "Bern";

        Assert.Equal(["Bern", "Rome"], view.RootGroup.Children.Select(g => g.Key));
    }

    // ---- Expansion -----------------------------------------------------------------------------

    [Fact]
    public void Groups_start_collapsed_by_default()
    {
        var view = View();
        view.GroupDescriptions.Add(new GroupDescription("City"));

        Assert.All(view.RootGroup.Children, g => Assert.False(g.IsExpanded));
    }

    [Fact]
    public void InitiallyExpanded_makes_new_groups_expanded()
    {
        var view = View();
        view.GroupDescriptions.Add(new GroupDescription("City") { InitiallyExpanded = true });

        Assert.All(view.RootGroup.Children, g => Assert.True(g.IsExpanded));
    }

    [Fact]
    public void Expand_and_collapse_toggle_a_group()
    {
        var view = View();
        view.GroupDescriptions.Add(new GroupDescription("City"));
        var london = view.RootGroup.Children.First(g => Equals(g.Key, "London"));

        view.ExpandGroup(london);
        Assert.True(london.IsExpanded);

        view.CollapseGroup(london);
        Assert.False(london.IsExpanded);
    }

    [Fact]
    public void Expanding_a_parent_does_not_expand_its_children()
    {
        var view = View();
        view.GroupDescriptions.Add(new GroupDescription("Country"));
        view.GroupDescriptions.Add(new GroupDescription("City"));
        var uk = view.RootGroup.Children.First(g => Equals(g.Key, "UK"));

        view.ExpandGroup(uk);

        Assert.True(uk.IsExpanded);
        Assert.All(uk.Children, g => Assert.False(g.IsExpanded));
    }

    [Fact]
    public void ToggleGroupExpansion_flips_the_state()
    {
        var view = View();
        view.GroupDescriptions.Add(new GroupDescription("City"));
        var london = view.RootGroup.Children.First(g => Equals(g.Key, "London"));

        view.ToggleGroupExpansion(london);
        Assert.True(london.IsExpanded);
        view.ToggleGroupExpansion(london);
        Assert.False(london.IsExpanded);
    }

    [Fact]
    public void ExpandAll_and_CollapseAll_apply_to_every_group()
    {
        var view = View();
        view.GroupDescriptions.Add(new GroupDescription("Country"));
        view.GroupDescriptions.Add(new GroupDescription("City"));

        view.ExpandAllGroups();
        Assert.All(view.RootGroup.Children.SelectMany(g => g.Children), g => Assert.True(g.IsExpanded));

        view.CollapseAllGroups();
        Assert.All(view.RootGroup.Children, g => Assert.False(g.IsExpanded));
    }

    [Fact]
    public void GroupExpanding_can_be_canceled()
    {
        var view = View();
        view.GroupDescriptions.Add(new GroupDescription("City"));
        var london = view.RootGroup.Children.First(g => Equals(g.Key, "London"));
        view.GroupExpanding += (_, e) => e.Cancel = true;

        view.ExpandGroup(london);

        Assert.False(london.IsExpanded);
    }

    [Fact]
    public void GroupCollapsing_can_be_canceled()
    {
        var view = View();
        view.GroupDescriptions.Add(new GroupDescription("City") { InitiallyExpanded = true });
        var london = view.RootGroup.Children.First(g => Equals(g.Key, "London"));
        view.GroupCollapsing += (_, e) => e.Cancel = true;

        view.CollapseGroup(london);

        Assert.True(london.IsExpanded);
    }

    [Fact]
    public void Group_events_report_the_group_and_its_level()
    {
        var view = View();
        view.GroupDescriptions.Add(new GroupDescription("Country"));
        view.GroupDescriptions.Add(new GroupDescription("City"));
        Group? reported = null;
        view.GroupExpanding += (_, e) => reported = e.Group;
        var rome = view.RootGroup.Children.First(g => Equals(g.Key, "UK")).Children[0];

        view.ExpandGroup(rome);

        Assert.Same(rome, reported);
        Assert.Equal(1, reported!.Level);
    }

    [Fact]
    public void Expansion_state_survives_a_regroup_by_key_path()
    {
        var view = View();
        view.GroupDescriptions.Add(new GroupDescription("Country"));
        var uk = view.RootGroup.Children.First(g => Equals(g.Key, "UK"));
        view.ExpandGroup(uk);

        // Force a regroup (e.g. a filter change rebuilds the tree).
        view.ItemProperties["Age"]!.FilterCriterion = Filter.GreaterThan(0);

        Assert.True(view.RootGroup.Children.First(g => Equals(g.Key, "UK")).IsExpanded);
    }

    [Fact]
    public void MaxGroupLevels_caps_the_number_of_levels()
    {
        var view = View();
        view.MaxGroupLevels = 1;

        view.GroupDescriptions.Add(new GroupDescription("Country"));
        view.GroupDescriptions.Add(new GroupDescription("City"));

        Assert.Single(view.GroupDescriptions);   // the second level was refused
    }

    [Fact]
    public void MaxGroupLevels_minus_one_is_unlimited()
    {
        var view = View();
        view.MaxGroupLevels = -1;

        foreach (var p in new[] { "Country", "City", "Name", "Age" }) view.GroupDescriptions.Add(new GroupDescription(p));

        Assert.Equal(4, view.GroupDescriptions.Count);
    }

    // ---- Flattened visible walk --------------------------------------------------------------------

    [Fact]
    public void Flattened_walk_yields_headers_items_and_footers_for_expanded_groups_only()
    {
        var view = View();
        view.GroupDescriptions.Add(new GroupDescription("City"));
        var london = view.RootGroup.Children.First(g => Equals(g.Key, "London"));
        view.ExpandGroup(london);

        var walk = view.GetVisibleRows().ToList();

        // Null group (collapsed): header + footer. London (expanded): header, 2 items, footer.
        // New York and Rotterdam (collapsed): header + footer each. 2 + 4 + 2 + 2 = 10.
        Assert.Equal(10, walk.Count);
        Assert.Equal(RowKind.GroupHeader, walk[0].Kind);
        Assert.Equal(RowKind.GroupFooter, walk[1].Kind);
        Assert.Equal(RowKind.GroupHeader, walk[2].Kind);
        Assert.Same(london, walk[2].Group);
        Assert.Equal(RowKind.Item, walk[3].Kind);
        Assert.Equal(RowKind.Item, walk[4].Kind);
        Assert.Equal(RowKind.GroupFooter, walk[5].Kind);
    }

    [Fact]
    public void Flattened_walk_with_no_groups_is_just_the_items()
    {
        var view = View();

        var walk = view.GetVisibleRows().ToList();

        Assert.Equal(5, walk.Count);
        Assert.All(walk, r => Assert.Equal(RowKind.Item, r.Kind));
    }

    [Fact]
    public void Flattened_walk_nests_levels_in_display_order()
    {
        var view = View();
        view.GroupDescriptions.Add(new GroupDescription("Country"));
        view.GroupDescriptions.Add(new GroupDescription("City"));
        view.ExpandAllGroups();

        var kinds = view.GetVisibleRows().Select(r => (r.Kind, r.Group?.Level)).ToList();

        // NL header (0), Rotterdam header (1), 1 item, Rotterdam footer (1), NL footer (0);
        // then UK (0): London header (1), 2 items, footer (1), UK footer (0); then USA...
        Assert.Equal((RowKind.GroupHeader, 0), kinds[0]);
        Assert.Equal((RowKind.GroupHeader, 1), kinds[1]);
        Assert.Equal((RowKind.Item, 1), kinds[2]);   // item rows carry their leaf group's level
        Assert.Equal((RowKind.GroupFooter, 1), kinds[3]);
        Assert.Equal((RowKind.GroupFooter, 0), kinds[4]);
        Assert.Equal((RowKind.GroupHeader, 0), kinds[5]);
        Assert.Equal((RowKind.GroupHeader, 1), kinds[6]);
    }

    [Fact]
    public void Flattened_walk_of_a_collapsed_nested_group_skips_its_descendants()
    {
        var view = View();
        view.GroupDescriptions.Add(new GroupDescription("Country"));
        view.GroupDescriptions.Add(new GroupDescription("City"));
        var uk = view.RootGroup.Children.First(g => Equals(g.Key, "UK"));
        view.ExpandGroup(uk);   // children stay collapsed

        var walk = view.GetVisibleRows().ToList();

        // NL (collapsed: 2) + UK expanded (header, London header, London footer, footer = 4)
        // + USA (collapsed: 2) = 8. UK's nested London group is collapsed, so its items are skipped.
        Assert.Equal(8, walk.Count);
        var ukHeader = walk.First(r => r.Kind == RowKind.GroupHeader && Equals(r.Group!.Key, "UK"));
        var afterUk = walk[walk.IndexOf(ukHeader) + 1];
        Assert.Equal(RowKind.GroupHeader, afterUk.Kind);
        Assert.Equal(1, afterUk.Group!.Level);
        Assert.Equal(0, walk.Count(r => r.Kind == RowKind.Item));
    }

    [Fact]
    public void A_walk_row_carries_its_item_or_group()
    {
        var view = View();
        view.GroupDescriptions.Add(new GroupDescription("City"));
        view.ExpandAllGroups();

        // Groups are nulls-first, so the first item row belongs to the null-city group (id 4).
        var itemRow = view.GetVisibleRows().First(r => r.Kind == RowKind.Item);

        Assert.Equal(4, ((GroupItem)itemRow.Item!).Id);
        Assert.Same(view.RootGroup.Children.First(g => g.Key is null), itemRow.Group);
    }
}
