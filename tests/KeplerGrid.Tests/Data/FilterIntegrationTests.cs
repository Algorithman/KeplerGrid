using System.Collections.ObjectModel;
using System.Collections.Specialized;
using KeplerGrid.Data;
using Xunit;

namespace KeplerGrid.Tests.Data;

public class FilterItem
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string? City { get; set; }
    public int Age { get; set; }
}

public class ObservableFilterItem : System.ComponentModel.INotifyPropertyChanged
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

public class FilterIntegrationTests
{
    private static ObservableCollection<FilterItem> Source() =>
    [
        new() { Id = 1, Name = "Ada", City = "London", Age = 36 },
        new() { Id = 2, Name = "Grace", City = "New York", Age = 45 },
        new() { Id = 3, Name = "Alan", City = "London", Age = 41 },
        new() { Id = 4, Name = "barbara", City = null, Age = 45 },
    ];

    private static DataGridCollectionView View(out ObservableCollection<FilterItem> source)
    {
        source = Source();
        return new DataGridCollectionView(source);
    }

    // ---- Per-property criteria ------------------------------------------------------------

    [Fact]
    public void A_property_criterion_filters_the_view()
    {
        var view = View(out _);

        view.ItemProperties["City"]!.FilterCriterion = Filter.Contains("Lon");

        Assert.Equal([1, 3], view.Select(i => ((FilterItem)i).Id));
    }

    [Fact]
    public void A_typed_criterion_compares_values()
    {
        var view = View(out _);

        view.ItemProperties["Age"]!.FilterCriterion = Filter.GreaterThan(40);

        Assert.Equal([2, 3, 4], view.Select(i => ((FilterItem)i).Id));
    }

    [Fact]
    public void Setting_a_criterion_raises_a_Reset()
    {
        var view = View(out _);
        var actions = new List<NotifyCollectionChangedAction>();
        view.CollectionChanged += (_, e) => actions.Add(e.Action);

        view.ItemProperties["City"]!.FilterCriterion = Filter.Contains("Lon");

        Assert.Equal([NotifyCollectionChangedAction.Reset], actions);
    }

    [Fact]
    public void Clearing_a_criterion_restores_all_items()
    {
        var view = View(out _);
        view.ItemProperties["City"]!.FilterCriterion = Filter.Contains("Lon");

        view.ItemProperties["City"]!.FilterCriterion = null;

        Assert.Equal(4, view.Count);
    }

    [Fact]
    public void Criteria_on_several_properties_combine_with_And_by_default()
    {
        var view = View(out _);

        view.ItemProperties["City"]!.FilterCriterion = Filter.Contains("Lon");
        view.ItemProperties["Age"]!.FilterCriterion = Filter.GreaterThan(40);

        Assert.Equal([3], view.Select(i => ((FilterItem)i).Id));
    }

    [Fact]
    public void FilterCriteriaMode_Or_combines_properties_with_Or()
    {
        var view = View(out _);
        view.FilterCriteriaMode = FilterCriteriaMode.Or;

        view.ItemProperties["City"]!.FilterCriterion = Filter.Contains("Lon");
        view.ItemProperties["Age"]!.FilterCriterion = Filter.GreaterThan(44);

        Assert.Equal([1, 2, 3, 4], view.Select(i => ((FilterItem)i).Id));
    }

    [Fact]
    public void FilterCriteriaMode_None_ignores_all_criteria()
    {
        var view = View(out _);
        view.FilterCriteriaMode = FilterCriteriaMode.None;
        view.ItemProperties["City"]!.FilterCriterion = Filter.Contains("ZZZ");

        Assert.Equal(4, view.Count);
    }

    [Fact]
    public void Changing_FilterCriteriaMode_re_evaluates()
    {
        var view = View(out _);
        view.ItemProperties["City"]!.FilterCriterion = Filter.Contains("Lon");
        view.ItemProperties["Age"]!.FilterCriterion = Filter.GreaterThan(44);
        Assert.Equal([], view.Select(i => ((FilterItem)i).Id));

        view.FilterCriteriaMode = FilterCriteriaMode.Or;

        Assert.Equal([1, 2, 3, 4], view.Select(i => ((FilterItem)i).Id));
    }

    [Fact]
    public void A_criterion_on_an_unknown_property_is_ignored()
    {
        var view = View(out _);

        view.SetFilterCriterion("Nope", Filter.Contains("x"));

        Assert.Equal(4, view.Count);
    }

    [Fact]
    public void Text_criteria_match_display_text_not_raw_values()
    {
        var view = View(out _);
        // Age displays as text, so Contains("4") matches 45 (and would match 140).
        view.ItemProperties["Age"]!.FilterCriterion = Filter.Contains("4");

        Assert.Equal([2, 3, 4], view.Select(i => ((FilterItem)i).Id));
    }

    [Fact]
    public void A_custom_display_text_projection_is_used_for_text_criteria()
    {
        var view = View(out _);
        view.ItemProperties["Age"]!.DisplayTextConverter = v => $"age {v}";

        view.ItemProperties["Age"]!.FilterCriterion = Filter.Contains("age 4");

        Assert.Equal([2, 3, 4], view.Select(i => ((FilterItem)i).Id));
    }

    // ---- Auto-filter values ----------------------------------------------------------------

    [Fact]
    public void AutoFilterValues_keeps_only_items_with_a_checked_value()
    {
        var view = View(out _);

        view.ItemProperties["City"]!.AutoFilterValues.Add("London");

        Assert.Equal([1, 3], view.Select(i => ((FilterItem)i).Id));
    }

    [Fact]
    public void Several_auto_filter_values_combine_with_Or()
    {
        var view = View(out _);

        view.ItemProperties["City"]!.AutoFilterValues.Add("London");
        view.ItemProperties["City"]!.AutoFilterValues.Add("New York");

        Assert.Equal([1, 2, 3], view.Select(i => ((FilterItem)i).Id));
    }

    [Fact]
    public void AutoFilterValues_can_hold_null_to_match_items_with_null()
    {
        var view = View(out _);

        view.ItemProperties["City"]!.AutoFilterValues.Add(null);

        Assert.Equal([4], view.Select(i => ((FilterItem)i).Id));
    }

    [Fact]
    public void Auto_filter_values_use_the_property_equality_comparer()
    {
        var view = View(out _);
        view.ItemProperties["City"]!.DistinctValuesEqualityComparer = StringComparer.OrdinalIgnoreCase;

        view.ItemProperties["City"]!.AutoFilterValues.Add("london");

        Assert.Equal([1, 3], view.Select(i => ((FilterItem)i).Id));
    }

    [Fact]
    public void AutoFilterMode_Or_combines_properties_with_Or()
    {
        var view = View(out _);
        view.AutoFilterMode = AutoFilterMode.Or;

        view.ItemProperties["City"]!.AutoFilterValues.Add("New York");
        view.ItemProperties["Age"]!.AutoFilterValues.Add(41);

        Assert.Equal([2, 3], view.Select(i => ((FilterItem)i).Id));   // id 4 matches neither
    }

    [Fact]
    public void AutoFilterMode_None_disables_auto_filtering()
    {
        var view = View(out _);
        view.AutoFilterMode = AutoFilterMode.None;

        view.ItemProperties["City"]!.AutoFilterValues.Add("London");

        Assert.Equal(4, view.Count);
    }

    [Fact]
    public void Clearing_auto_filter_values_restores_the_items()
    {
        var view = View(out _);
        view.ItemProperties["City"]!.AutoFilterValues.Add("London");

        view.ItemProperties["City"]!.AutoFilterValues.Clear();

        Assert.Equal(4, view.Count);
    }

    // ---- Predicate filter ------------------------------------------------------------------

    [Fact]
    public void A_predicate_filter_is_applied()
    {
        var view = View(out _);

        view.Filter = i => ((FilterItem)i).Age > 40;

        Assert.Equal([2, 3, 4], view.Select(i => ((FilterItem)i).Id));
    }

    [Fact]
    public void Predicate_criterion_and_auto_filter_all_must_pass()
    {
        var view = View(out _);
        view.Filter = i => ((FilterItem)i).Id != 3;
        view.ItemProperties["City"]!.FilterCriterion = Filter.Contains("Lon");
        view.ItemProperties["Age"]!.AutoFilterValues.Add(41);

        // Only id 3 is in London with age 41, but the predicate excludes it.
        Assert.Empty(view);
    }

    // ---- Interaction with sorting ---------------------------------------------------------

    [Fact]
    public void Filtered_views_can_still_be_sorted()
    {
        var view = View(out _);
        view.ItemProperties["City"]!.FilterCriterion = Filter.Contains("New");

        view.SortDescriptions.Add(new SortDescription("Age", SortDirection.Descending));

        Assert.Equal([2], view.Select(i => ((FilterItem)i).Id));   // id 4 has a null city
    }

    // ---- Source changes under a filter ----------------------------------------------------

    [Fact]
    public void An_added_item_that_passes_the_filter_enters_at_its_position()
    {
        var view = View(out var source);
        view.ItemProperties["City"]!.FilterCriterion = Filter.Contains("Lon");

        var lonePine = new FilterItem { Id = 9, City = "Lone Pine" };
        source.Add(lonePine);

        Assert.Equal([1, 3, 9], view.Select(i => ((FilterItem)i).Id));
    }

    [Fact]
    public void An_added_item_that_fails_the_filter_is_not_in_the_view()
    {
        var view = View(out var source);
        view.ItemProperties["City"]!.FilterCriterion = Filter.Contains("Lon");

        source.Add(new FilterItem { Id = 9, City = "Paris" });

        Assert.Equal([1, 3], view.Select(i => ((FilterItem)i).Id));
    }

    [Fact]
    public void Removing_an_item_that_was_filtered_out_is_harmless()
    {
        var view = View(out var source);
        view.ItemProperties["City"]!.FilterCriterion = Filter.Contains("Lon");

        source.Remove(source.First(i => i.City == "Paris" || i.City == null));

        Assert.Equal([1, 3], view.Select(i => ((FilterItem)i).Id));
    }

    [Fact]
    public void A_property_change_that_makes_an_item_pass_brings_it_into_the_view()
    {
        var a = new ObservableFilterItem { Id = 1, City = "Oslo" };
        var b = new ObservableFilterItem { Id = 2, City = "Rome" };
        var view = new DataGridCollectionView(new ObservableCollection<ObservableFilterItem> { a, b });
        view.ItemProperties["City"]!.FilterCriterion = Filter.Contains("Rom");
        Assert.Equal([2], view.Select(i => ((ObservableFilterItem)i).Id));

        a.City = "Rome";

        Assert.Equal([1, 2], view.Select(i => ((ObservableFilterItem)i).Id));
    }

    [Fact]
    public void A_property_change_that_makes_an_item_fail_removes_it_from_the_view()
    {
        var a = new ObservableFilterItem { Id = 1, City = "Rome" };
        var view = new DataGridCollectionView(new ObservableCollection<ObservableFilterItem> { a });
        view.ItemProperties["City"]!.FilterCriterion = Filter.Contains("Rom");
        Assert.Equal([1], view.Select(i => ((ObservableFilterItem)i).Id));

        a.City = "Oslo";

        Assert.Empty(view);
    }

    [Fact]
    public void A_property_change_on_an_unrelated_property_does_not_re_evaluate_the_filter()
    {
        var a = new ObservableFilterItem { Id = 1, City = "Rome" };
        var view = new DataGridCollectionView(new ObservableCollection<ObservableFilterItem> { a });
        view.ItemProperties["City"]!.FilterCriterion = Filter.Contains("Rom");
        var resets = 0;
        view.CollectionChanged += (_, e) => { if (e.Action == NotifyCollectionChangedAction.Reset) resets++; };

        a.City = "Rome";   // same value: PropertyChanged still fires, but nothing can change

        Assert.Equal(0, resets);
    }

    [Fact]
    public void Refresh_re_evaluates_the_filter()
    {
        var items = Source();
        var view = new DataGridCollectionView(items);
        view.ItemProperties["City"]!.FilterCriterion = Filter.Contains("Lon");

        items[1].City = "London";   // plain list: no notification
        view.Refresh();

        Assert.Equal([1, 2, 3], view.Select(i => ((FilterItem)i).Id));
    }

    // ---- Distinct values under a filter ---------------------------------------------------

    [Fact]
    public void Distinct_values_default_to_all_items_regardless_of_filter()
    {
        var view = View(out _);
        view.ItemProperties["City"]!.FilterCriterion = Filter.Contains("Lon");

        Assert.Equal(["London", "New York", null], view.GetDistinctValues("City"));
    }

    [Fact]
    public void DistinctValuesConstraint_Filtered_uses_only_passing_items_excluding_the_own_filter()
    {
        var view = View(out _);
        view.ItemProperties["City"]!.DistinctValuesConstraint = DistinctValuesConstraint.Filtered;
        view.ItemProperties["Age"]!.FilterCriterion = Filter.GreaterThan(40);

        // Ages > 40 are ids 2,3,4 → cities New York, London, null.
        Assert.Equal(["London", "New York", null], view.GetDistinctValues("City"));
    }

    [Fact]
    public void DistinctValuesConstraint_Filtered_ignores_the_property_s_own_criterion()
    {
        var view = View(out _);
        view.ItemProperties["City"]!.DistinctValuesConstraint = DistinctValuesConstraint.Filtered;
        view.ItemProperties["City"]!.FilterCriterion = Filter.Contains("New");

        // The city criterion itself is excluded, so all cities remain available to pick from.
        Assert.Equal(["London", "New York", null], view.GetDistinctValues("City"));
    }

    [Fact]
    public void DistinctValuesConstraint_FilteredWithAllFilters_includes_the_own_filter()
    {
        var view = View(out _);
        view.ItemProperties["City"]!.DistinctValuesConstraint = DistinctValuesConstraint.FilteredWithAllFilters;
        view.ItemProperties["City"]!.FilterCriterion = Filter.Contains("New");

        Assert.Equal(["New York"], view.GetDistinctValues("City"));
    }

    // ---- DeferRefresh ------------------------------------------------------------------------

    [Fact]
    public void Filter_changes_inside_a_deferred_scope_apply_once()
    {
        var view = View(out _);
        var resets = 0;
        view.CollectionChanged += (_, e) => { if (e.Action == NotifyCollectionChangedAction.Reset) resets++; };

        using (view.DeferRefresh())
        {
            view.ItemProperties["City"]!.FilterCriterion = Filter.Contains("Lon");
            view.ItemProperties["Age"]!.FilterCriterion = Filter.GreaterThan(40);
            Assert.Equal(0, resets);
        }

        Assert.Equal(1, resets);
        Assert.Equal([3], view.Select(i => ((FilterItem)i).Id));
    }
}
