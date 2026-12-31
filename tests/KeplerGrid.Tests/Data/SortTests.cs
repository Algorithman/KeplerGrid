using System.Collections.ObjectModel;
using KeplerGrid.Data;
using Xunit;

namespace KeplerGrid.Tests.Data;

public class SortItem
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int Age { get; set; }
    public string? City { get; set; }
}

public class SortDirectionCycleTests
{
    [Fact]
    public void Default_cycle_is_None_Ascending_Descending()
    {
        var cycle = SortDirectionCycle.Default;

        Assert.Equal([SortDirection.None, SortDirection.Ascending, SortDirection.Descending], cycle);
    }

    [Fact]
    public void Next_after_the_last_entry_wraps_to_the_first()
    {
        var cycle = SortDirectionCycle.Default;

        Assert.Equal(SortDirection.Ascending, cycle.Next(SortDirection.None));
        Assert.Equal(SortDirection.Descending, cycle.Next(SortDirection.Ascending));
        Assert.Equal(SortDirection.None, cycle.Next(SortDirection.Descending));
    }

    [Fact]
    public void A_direction_not_in_the_cycle_starts_at_the_first_entry()
    {
        var cycle = new SortDirectionCycle(SortDirection.Ascending, SortDirection.Descending);

        Assert.Equal(SortDirection.Ascending, cycle.Next(SortDirection.None));
    }

    [Fact]
    public void Cycle_entries_must_be_unique()
    {
        Assert.Throws<ArgumentException>(() => new SortDirectionCycle(SortDirection.Ascending, SortDirection.Ascending));
    }

    [Fact]
    public void An_empty_cycle_means_no_sorting_is_possible()
    {
        var cycle = new SortDirectionCycle();

        Assert.Equal(SortDirection.None, cycle.Next(SortDirection.None));
    }
}

public class SortDescriptionTests
{
    [Fact]
    public void Equality_is_by_property_and_direction()
    {
        var a = new SortDescription("Name", SortDirection.Ascending);
        var b = new SortDescription("Name", SortDirection.Ascending, StringComparer.Ordinal);

        Assert.Equal(a, b);
        Assert.NotEqual(a, new SortDescription("Name", SortDirection.Descending));
        Assert.NotEqual(a, new SortDescription("Age", SortDirection.Ascending));
    }

    [Fact]
    public void None_is_not_a_valid_direction_for_a_description()
    {
        Assert.Throws<ArgumentException>(() => new SortDescription("Name", SortDirection.None));
    }

    [Fact]
    public void Property_names_are_case_insensitive()
    {
        Assert.Equal(new SortDescription("name", SortDirection.Ascending), new SortDescription("Name", SortDirection.Ascending));
    }
}

public class SortEngineTests
{
    private static ObservableCollection<SortItem> Source() =>
    [
        new() { Id = 1, Name = "Ada", Age = 36, City = "London" },
        new() { Id = 2, Name = "Grace", Age = 45, City = "New York" },
        new() { Id = 3, Name = "Alan", Age = 41, City = "London" },
        new() { Id = 4, Name = "barbara", Age = 45, City = "New York" },
    ];

    // ---- Sorting the view ------------------------------------------------------------------

    [Fact]
    public void Sorting_by_one_property_ascending_reorders_the_view()
    {
        var view = new DataGridCollectionView(Source());
        view.SortDescriptions.Add(new SortDescription("Age", SortDirection.Ascending));

        Assert.Equal([36, 41, 45, 45], view.Select(i => ((SortItem)i).Age));
    }

    [Fact]
    public void Sorting_by_one_property_descending_reorders_the_view()
    {
        var view = new DataGridCollectionView(Source());
        view.SortDescriptions.Add(new SortDescription("Age", SortDirection.Descending));

        Assert.Equal([45, 45, 41, 36], view.Select(i => ((SortItem)i).Age));
    }

    [Fact]
    public void Sorting_is_stable_for_equal_keys()
    {
        var view = new DataGridCollectionView(Source());
        view.SortDescriptions.Add(new SortDescription("Age", SortDirection.Descending));

        // Grace (id 2) and barbara (id 4) share age 45: source order is preserved.
        Assert.Equal([2, 4, 3, 1], view.Select(i => ((SortItem)i).Id));
    }

    [Fact]
    public void Multi_level_sort_applies_descriptions_in_order()
    {
        var view = new DataGridCollectionView(Source());
        view.SortDescriptions.Add(new SortDescription("City", SortDirection.Ascending));
        view.SortDescriptions.Add(new SortDescription("Age", SortDirection.Descending));

        // London first ( ascending ), then New York; within each, older first.
        Assert.Equal([3, 1, 2, 4], view.Select(i => ((SortItem)i).Id));
    }

    [Fact]
    public void Changing_a_description_re_sorts()
    {
        var view = new DataGridCollectionView(Source());
        view.SortDescriptions.Add(new SortDescription("Age", SortDirection.Ascending));
        view.SortDescriptions[0] = new SortDescription("Age", SortDirection.Descending);

        Assert.Equal([45, 45, 41, 36], view.Select(i => ((SortItem)i).Age));
    }

    [Fact]
    public void Clearing_descriptions_restores_source_order()
    {
        var source = Source();
        var view = new DataGridCollectionView(source);
        view.SortDescriptions.Add(new SortDescription("Age", SortDirection.Descending));

        view.SortDescriptions.Clear();

        Assert.Equal(source.Select(i => i.Id), view.Select(i => ((SortItem)i).Id));
    }

    [Fact]
    public void Sorting_raises_a_Reset()
    {
        var view = new DataGridCollectionView(Source());
        var actions = new List<System.Collections.Specialized.NotifyCollectionChangedAction>();
        view.CollectionChanged += (_, e) => actions.Add(e.Action);

        view.SortDescriptions.Add(new SortDescription("Age", SortDirection.Ascending));

        Assert.Equal([System.Collections.Specialized.NotifyCollectionChangedAction.Reset], actions);
    }

    [Fact]
    public void Nulls_sort_first_ascending_and_last_descending()
    {
        var items = new List<SortItem>
        {
            new() { Id = 1, City = "b" },
            new() { Id = 2, City = null },
            new() { Id = 3, City = "a" },
        };
        var view = new DataGridCollectionView(items);

        view.SortDescriptions.Add(new SortDescription("City", SortDirection.Ascending));
        Assert.Equal([2, 3, 1], view.Select(i => ((SortItem)i).Id));

        view.SortDescriptions[0] = new SortDescription("City", SortDirection.Descending);
        Assert.Equal([1, 3, 2], view.Select(i => ((SortItem)i).Id));
    }

    [Fact]
    public void Sorting_an_empty_view_is_harmless()
    {
        var view = new DataGridCollectionView(new ObservableCollection<SortItem>());

        view.SortDescriptions.Add(new SortDescription("Age", SortDirection.Ascending));

        Assert.Empty(view);
    }

    // ---- Items moving through a sorted view ---------------------------------------------------

    [Fact]
    public void An_item_added_to_the_source_lands_at_its_sorted_position()
    {
        var source = Source();
        var view = new DataGridCollectionView(source);
        view.SortDescriptions.Add(new SortDescription("Age", SortDirection.Ascending));

        var young = new SortItem { Id = 0, Age = 20 };
        source.Add(young);

        Assert.Equal(0, view.IndexOf(young));
        Assert.Equal([0, 1, 3, 2, 4], view.Select(i => ((SortItem)i).Id));
    }

    [Fact]
    public void An_item_removed_from_the_source_disappears_from_the_sorted_view()
    {
        var source = Source();
        var view = new DataGridCollectionView(source);
        view.SortDescriptions.Add(new SortDescription("Age", SortDirection.Ascending));

        source.Remove(source.First(i => i.Id == 3));

        Assert.Equal([1, 2, 4], view.Select(i => ((SortItem)i).Id));
    }

    [Fact]
    public void A_property_change_on_a_tracked_item_re_sorts_it_into_place()
    {
        var source = new ObservableCollection<ObservableSortItem>(
        [
            new ObservableSortItem { Id = 1, Age = 30 },
            new ObservableSortItem { Id = 2, Age = 40 }
        ]);
        var view = new DataGridCollectionView(source);
        view.SortDescriptions.Add(new SortDescription("Age", SortDirection.Ascending));
        Assert.Equal([1, 2], view.Select(i => ((ObservableSortItem)i).Id));

        source[0].Age = 50;

        Assert.Equal([2, 1], view.Select(i => ((ObservableSortItem)i).Id));
    }

    // ---- Custom comparers ---------------------------------------------------------------------

    [Fact]
    public void A_description_level_comparer_is_used()
    {
        var view = new DataGridCollectionView(Source());
        view.SortDescriptions.Add(new SortDescription("Name", SortDirection.Ascending, StringComparer.OrdinalIgnoreCase));

        Assert.Equal(["Ada", "Alan", "barbara", "Grace"], view.Select(i => ((SortItem)i).Name));
    }

    [Fact]
    public void Default_string_comparison_is_ordinal_case_sensitive()
    {
        var view = new DataGridCollectionView(Source());
        view.SortDescriptions.Add(new SortDescription("Name", SortDirection.Ascending));

        // Ordinal: uppercase letters sort before all lowercase ones (ASCII), so 'barbara' is last.
        Assert.Equal(["Ada", "Alan", "Grace", "barbara"], view.Select(i => ((SortItem)i).Name));
    }

    [Fact]
    public void A_property_level_comparer_applies_to_every_description_on_that_property()
    {
        var view = new DataGridCollectionView(Source());
        view.ItemProperties["Name"]!.SortComparer = StringComparer.OrdinalIgnoreCase;
        view.SortDescriptions.Add(new SortDescription("Name", SortDirection.Ascending));

        Assert.Equal(["Ada", "Alan", "barbara", "Grace"], view.Select(i => ((SortItem)i).Name));
    }

    [Fact]
    public void A_description_level_comparer_wins_over_the_property_level_one()
    {
        var view = new DataGridCollectionView(Source());
        view.ItemProperties["Name"]!.SortComparer = StringComparer.Ordinal;
        view.SortDescriptions.Add(new SortDescription("Name", SortDirection.Ascending, StringComparer.OrdinalIgnoreCase));

        Assert.Equal(["Ada", "Alan", "barbara", "Grace"], view.Select(i => ((SortItem)i).Name));
    }

    // ---- Toggle (the additive header-click model) ---------------------------------------------

    [Fact]
    public void Toggling_an_unsorted_column_adds_it_as_the_last_level()
    {
        var view = new DataGridCollectionView(Source());

        view.ToggleSort("Age");

        Assert.Equal([new SortDescription("Age", SortDirection.Ascending)], view.SortDescriptions);
        Assert.Equal(0, view.SortIndex!["Age"]);
    }

    [Fact]
    public void Toggling_a_sorted_column_advances_its_direction_in_place()
    {
        var view = new DataGridCollectionView(Source());
        view.ToggleSort("Age");
        view.ToggleSort("City");

        view.ToggleSort("Age");   // Ascending -> Descending, stays level 0

        Assert.Equal(new SortDescription("Age", SortDirection.Descending), view.SortDescriptions[0]);
        Assert.Equal(0, view.SortIndex!["Age"]);
        Assert.Equal(1, view.SortIndex!["City"]);
    }

    [Fact]
    public void Toggling_past_descending_removes_the_level_and_shifts_the_rest_down()
    {
        var view = new DataGridCollectionView(Source());
        view.ToggleSort("Age");    // level 0
        view.ToggleSort("City");   // level 1
        view.ToggleSort("Name");   // level 2

        view.ToggleSort("Age");    // -> Descending
        view.ToggleSort("Age");    // -> None: removed

        Assert.Equal(["City", "Name"], view.SortDescriptions.Select(d => d.PropertyName));
        Assert.Equal(0, view.SortIndex!["City"]);
        Assert.Equal(1, view.SortIndex!["Name"]);
        Assert.Equal(-1, view.SortIndex!["Age"]);
    }

    [Fact]
    public void Every_click_is_additive_never_resets_other_levels()
    {
        // The local deviation: a plain click on a third column never clears the first two.
        var view = new DataGridCollectionView(Source());
        view.ToggleSort("Age");
        view.ToggleSort("City");

        view.ToggleSort("Name");

        Assert.Equal(["Age", "City", "Name"], view.SortDescriptions.Select(d => d.PropertyName));
    }

    [Fact]
    public void A_column_with_a_custom_cycle_advances_through_that_cycle()
    {
        var view = new DataGridCollectionView(Source());
        view.ItemProperties["Age"]!.SortDirectionCycle = new SortDirectionCycle(SortDirection.Descending, SortDirection.Ascending);

        view.ToggleSort("Age");
        Assert.Equal(SortDirection.Descending, view.SortDescriptions[0].Direction);

        view.ToggleSort("Age");
        Assert.Equal(SortDirection.Ascending, view.SortDescriptions[0].Direction);

        view.ToggleSort("Age");
        Assert.Equal(SortDirection.Descending, view.SortDescriptions[0].Direction);   // wraps, never None
    }

    [Fact]
    public void A_column_that_disallows_sorting_cannot_be_toggled()
    {
        var view = new DataGridCollectionView(Source());
        view.ItemProperties["Age"]!.AllowSort = false;

        view.ToggleSort("Age");

        Assert.Empty(view.SortDescriptions);
    }

    [Fact]
    public void MaxSortLevels_caps_the_number_of_levels_when_adding()
    {
        var view = new DataGridCollectionView(Source()) { MaxSortLevels = 2 };
        view.ToggleSort("Age");
        view.ToggleSort("City");

        view.ToggleSort("Name");   // third level refused

        Assert.Equal(2, view.SortDescriptions.Count);
        Assert.Equal(-1, view.SortIndex!["Name"]);
    }

    [Fact]
    public void MaxSortLevels_does_not_block_changing_an_existing_level()
    {
        var view = new DataGridCollectionView(Source()) { MaxSortLevels = 1 };
        view.ToggleSort("Age");

        view.ToggleSort("Age");   // Ascending -> Descending is fine at the cap

        Assert.Equal(new SortDescription("Age", SortDirection.Descending), view.SortDescriptions[0]);
    }

    [Fact]
    public void MaxSortLevels_of_minus_one_means_unlimited()
    {
        var view = new DataGridCollectionView(Source()) { MaxSortLevels = -1 };

        foreach (var name in new[] { "Age", "City", "Name", "Id" }) view.ToggleSort(name);

        Assert.Equal(4, view.SortDescriptions.Count);
    }

    [Fact]
    public void Toggling_an_unknown_property_is_a_no_op()
    {
        var view = new DataGridCollectionView(Source());

        view.ToggleSort("NoSuchProperty");

        Assert.Empty(view.SortDescriptions);
    }

    // ---- Cancelable changing event ---------------------------------------------------------------

    [Fact]
    public void SortDirectionChanging_can_cancel_by_setting_the_same_direction()
    {
        var view = new DataGridCollectionView(Source());
        view.SortDirectionChanging += (_, e) => e.NextSortDirection = e.CurrentSortDirection;

        view.ToggleSort("Age");

        Assert.Empty(view.SortDescriptions);
    }

    [Fact]
    public void SortDirectionChanging_can_override_the_next_direction()
    {
        var view = new DataGridCollectionView(Source());
        view.SortDirectionChanging += (_, e) => e.NextSortDirection = SortDirection.Descending;

        view.ToggleSort("Age");

        Assert.Equal(SortDirection.Descending, view.SortDescriptions[0].Direction);
    }

    [Fact]
    public void SortDirectionChanging_reports_property_current_and_next()
    {
        var view = new DataGridCollectionView(Source());
        string? property = null;
        SortDirection? current = null, next = null;
        view.SortDirectionChanging += (_, e) => { property = e.PropertyName; current = e.CurrentSortDirection; next = e.NextSortDirection; };

        view.ToggleSort("Age");

        Assert.Equal("Age", property);
        Assert.Equal(SortDirection.None, current);
        Assert.Equal(SortDirection.Ascending, next);
    }

    // ---- Programmatic API -----------------------------------------------------------------------

    [Fact]
    public void SetSortDirection_replaces_or_adds_the_level()
    {
        var view = new DataGridCollectionView(Source());

        view.SetSortDirection("Age", SortDirection.Descending);
        view.SetSortDirection("City", SortDirection.Ascending);
        view.SetSortDirection("Age", SortDirection.Ascending);

        Assert.Equal(
            [new SortDescription("Age", SortDirection.Ascending), new SortDescription("City", SortDirection.Ascending)],
            view.SortDescriptions);
    }

    [Fact]
    public void SetSortDirection_None_removes_the_level()
    {
        var view = new DataGridCollectionView(Source());
        view.SetSortDirection("Age", SortDirection.Ascending);
        view.SetSortDirection("City", SortDirection.Ascending);

        view.SetSortDirection("Age", SortDirection.None);

        Assert.Equal(["City"], view.SortDescriptions.Select(d => d.PropertyName));
    }

    [Fact]
    public void SetSortIndex_moves_a_level_to_a_new_position()
    {
        var view = new DataGridCollectionView(Source());
        view.ToggleSort("Age");
        view.ToggleSort("City");
        view.ToggleSort("Name");

        view.SetSortIndex("Name", 0);

        Assert.Equal(["Name", "Age", "City"], view.SortDescriptions.Select(d => d.PropertyName));
    }

    [Fact]
    public void SortIndex_reports_minus_one_for_unsorted_properties()
    {
        var view = new DataGridCollectionView(Source());
        view.ToggleSort("Age");

        Assert.Equal(0, view.SortIndex["Age"]);
        Assert.Equal(-1, view.SortIndex["City"]);
    }

    [Fact]
    public void SortDirection_reports_the_current_direction_of_a_property()
    {
        var view = new DataGridCollectionView(Source());

        Assert.Equal(SortDirection.None, view.GetSortDirection("Age"));
        view.ToggleSort("Age");
        Assert.Equal(SortDirection.Ascending, view.GetSortDirection("Age"));
    }
}

public class ObservableSortItem : System.ComponentModel.INotifyPropertyChanged
{
    private int _age;
    public int Id { get; set; }
    public int Age
    {
        get => _age;
        set { if (_age != value) { _age = value; PropertyChanged?.Invoke(this, new(nameof(Age))); } }
    }
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
}

public class CalculatedColumnSortTests
{
    [Fact]
    public void Calculated_unbound_properties_sort_by_their_computed_values()
    {
        var view = new DataGridCollectionView(new ObservableCollection<SortItem>(
            new[]
            {
                new SortItem { Id = 1, Age = 30 },
                new SortItem { Id = 2, Age = 20 },
                new SortItem { Id = 3, Age = 40 },
            }));
        var annual = ItemProperty.Unbound("Annual", typeof(int));
        annual.QueryValue += (_, e) => e.Value = e.Item is SortItem { Age: var age } ? age * 12 : null;
        view.ItemProperties.Add(annual);

        Assert.True(view.ToggleSort("Annual"));
        Assert.Equal(SortDirection.Ascending, view.GetSortDirection("Annual"));

        Assert.Equal(new[] { 20, 30, 40 }, view.OfType<SortItem>().Select(p => p.Age).ToList());

        view.ToggleSort("Annual");
        Assert.Equal(new[] { 40, 30, 20 }, view.OfType<SortItem>().Select(p => p.Age).ToList());
    }
}
