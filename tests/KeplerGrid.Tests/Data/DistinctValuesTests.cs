using System.Collections.ObjectModel;
using System.Collections.Specialized;
using KeplerGrid.Data;
using Xunit;

namespace KeplerGrid.Tests.Data;

public class DistinctItem
{
    public int Id { get; set; }
    public string? City { get; set; }
    public int Age { get; set; }
}

public class ObservableDistinctItem : System.ComponentModel.INotifyPropertyChanged
{
    private string? _city;
    public string? City
    {
        get => _city;
        set { if (_city != value) { _city = value; PropertyChanged?.Invoke(this, new(nameof(City))); } }
    }
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
}

public class DistinctValuesTests
{
    private static ObservableCollection<DistinctItem> Source() =>
    [
        new() { Id = 1, City = "London", Age = 36 },
        new() { Id = 2, City = "New York", Age = 45 },
        new() { Id = 3, City = "London", Age = 41 },
        new() { Id = 4, City = null, Age = 45 },
        new() { Id = 5, City = "london", Age = 36 },
    ];

    [Fact]
    public void Distinct_values_are_computed_lazily_on_first_access()
    {
        var view = new DataGridCollectionView(Source());

        var values = view.GetDistinctValues("City");

        Assert.NotNull(values);
        Assert.Equal(["London", "New York", "london", null], values);
    }

    [Fact]
    public void Distinct_values_are_sorted_ordinal_with_nulls_last()
    {
        var view = new DataGridCollectionView(Source());

        Assert.Equal(["London", "New York", "london"], view.GetDistinctValues("City")!.Where(v => v is not null));
        Assert.Null(view.GetDistinctValues("City")!.Last());
    }

    [Fact]
    public void Distinct_values_of_a_numeric_property()
    {
        var view = new DataGridCollectionView(Source());

        Assert.Equal([36, 41, 45], view.GetDistinctValues("Age"));
    }

    [Fact]
    public void Distinct_values_of_an_unknown_property_are_null()
    {
        var view = new DataGridCollectionView(Source());

        Assert.Null(view.GetDistinctValues("Nope"));
    }

    [Fact]
    public void Distinct_values_use_the_property_sort_comparer_for_ordering()
    {
        var view = new DataGridCollectionView(Source());
        view.ItemProperties["City"]!.DistinctValuesSortComparer = StringComparer.OrdinalIgnoreCase;

        // Ordering is case-insensitive; "London" and "london" remain two distinct values
        // (equality is governed by DistinctValuesEqualityComparer, independently).
        Assert.Equal(["London", "london", "New York", null], view.GetDistinctValues("City"));
    }

    [Fact]
    public void Distinct_values_equality_comparer_collapses_values()
    {
        var view = new DataGridCollectionView(Source());
        view.ItemProperties["City"]!.DistinctValuesEqualityComparer = StringComparer.OrdinalIgnoreCase;
        view.ItemProperties["City"]!.DistinctValuesSortComparer = StringComparer.OrdinalIgnoreCase;

        Assert.Equal(["London", "New York", null], view.GetDistinctValues("City"));
    }

    [Fact]
    public void MaxDistinctValues_caps_the_result()
    {
        var view = new DataGridCollectionView(Source());
        view.ItemProperties["City"]!.MaxDistinctValues = 2;

        Assert.Equal(2, view.GetDistinctValues("City")!.Count(v => v is not null));
    }

    [Fact]
    public void MaxDistinctValues_zero_means_unlimited()
    {
        var view = new DataGridCollectionView(Source());
        view.ItemProperties["City"]!.MaxDistinctValues = 0;

        Assert.Equal(4, view.GetDistinctValues("City")!.Count);
    }

    [Fact]
    public void Distinct_values_are_cached_until_invalidated()
    {
        var view = new DataGridCollectionView(Source());

        var first = view.GetDistinctValues("City");
        var second = view.GetDistinctValues("City");

        Assert.Same(first, second);
    }

    [Fact]
    public void Adding_an_item_with_a_new_value_invalidates_and_updates_distinct_values()
    {
        var source = Source();
        var view = new DataGridCollectionView(source);
        Assert.Equal(4, view.GetDistinctValues("City")!.Count);

        source.Add(new DistinctItem { Id = 6, City = "Paris" });

        Assert.Equal(["London", "New York", "Paris", "london", null], view.GetDistinctValues("City"));
    }

    [Fact]
    public void Removing_the_last_item_having_a_value_removes_it_from_distinct_values()
    {
        var source = Source();
        var view = new DataGridCollectionView(source);

        source.Remove(source.First(i => i.City == "New York"));

        Assert.DoesNotContain("New York", view.GetDistinctValues("City")!);
    }

    [Fact]
    public void Removing_one_of_several_items_with_the_same_value_keeps_the_value()
    {
        var source = Source();
        var view = new DataGridCollectionView(source);

        source.Remove(source.First(i => i.City == "London"));

        Assert.Contains("London", view.GetDistinctValues("City")!);
    }

    [Fact]
    public void A_property_change_on_a_tracked_item_updates_distinct_values()
    {
        var item = new ObservableDistinctItem { City = "Oslo" };
        var source = new ObservableCollection<ObservableDistinctItem> { item, new() { City = "Oslo" } };
        var view = new DataGridCollectionView(source);
        Assert.Equal(["Oslo"], view.GetDistinctValues("City"));

        item.City = "Rome";

        Assert.Equal(["Oslo", "Rome"], view.GetDistinctValues("City"));
    }

    [Fact]
    public void DistinctValuesChanged_is_raised_when_the_set_changes()
    {
        var source = Source();
        var view = new DataGridCollectionView(source);
        var changed = new List<string?>();
        view.DistinctValuesChanged += (_, e) => changed.Add(e.PropertyName);
        _ = view.GetDistinctValues("City");   // materialize

        source.Add(new DistinctItem { Id = 6, City = "Paris" });

        Assert.Equal(["City"], changed);
    }

    [Fact]
    public void DistinctValuesChanged_is_not_raised_when_the_set_is_unchanged()
    {
        var source = Source();
        var view = new DataGridCollectionView(source);
        var raised = 0;
        view.DistinctValuesChanged += (_, _) => raised++;
        _ = view.GetDistinctValues("City");

        source.Add(new DistinctItem { Id = 6, City = "London" });   // existing value

        Assert.Equal(0, raised);
    }

    [Fact]
    public void Refresh_invalidates_all_distinct_values()
    {
        var view = new DataGridCollectionView(Source());
        var before = view.GetDistinctValues("City");

        view.Refresh();

        Assert.NotSame(before, view.GetDistinctValues("City"));
    }

    [Fact]
    public void InvalidateDistinctValues_forces_recomputation_for_one_property()
    {
        var view = new DataGridCollectionView(Source());
        var before = view.GetDistinctValues("City");
        var beforeAge = view.GetDistinctValues("Age");

        view.InvalidateDistinctValues("City");

        Assert.NotSame(before, view.GetDistinctValues("City"));
        Assert.Same(beforeAge, view.GetDistinctValues("Age"));
    }

    [Fact]
    public void Distinct_values_of_an_empty_view_are_empty()
    {
        var view = new DataGridCollectionView(new ObservableCollection<DistinctItem>());

        Assert.Empty(view.GetDistinctValues("City")!);
    }
}
