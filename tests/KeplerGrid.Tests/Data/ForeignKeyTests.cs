using System.Collections.ObjectModel;
using KeplerGrid.Data;
using Xunit;

namespace KeplerGrid.Tests.Data;

public class LookupCustomer
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string? Country { get; set; }
}

public class Order
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public LookupCustomer? Customer { get; set; }
    public string? Status { get; set; }
}

public class ForeignKeyTests
{
    private static readonly List<LookupCustomer> Customers =
    [
        new() { Id = 1, Name = "Ada Lovelace", Country = "UK" },
        new() { Id = 2, Name = "Grace Hopper", Country = "USA" },
        new() { Id = 17, Name = "John Smith", Country = "UK" },
    ];

    private static ObservableCollection<Order> Orders() =>
    [
        new() { Id = 100, CustomerId = 1, Status = "Open" },
        new() { Id = 101, CustomerId = 17, Status = "Shipped" },
        new() { Id = 102, CustomerId = 2, Status = "Open" },
        new() { Id = 103, CustomerId = 1, Status = "Shipped" },
    ];

    private static DataGridCollectionView ViewWithFk()
    {
        var view = new DataGridCollectionView(Orders());
        view.ItemProperties["CustomerId"]!.ForeignKeyConfiguration = new ForeignKeyConfiguration
        {
            ItemsSource = Customers,
            ValuePath = "Id",
            DisplayMemberPath = "Name"
        };
        return view;
    }

    // ---- Lookup configuration ------------------------------------------------------------

    [Fact]
    public void Resolves_the_display_value_for_a_key()
    {
        var fk = new ForeignKeyConfiguration { ItemsSource = Customers, ValuePath = "Id", DisplayMemberPath = "Name" };

        Assert.Equal("John Smith", fk.GetDisplayValue(17));
        Assert.Equal("Ada Lovelace", fk.GetDisplayValue(1));
    }

    [Fact]
    public void A_key_not_in_the_lookup_yields_null_display()
    {
        var fk = new ForeignKeyConfiguration { ItemsSource = Customers, ValuePath = "Id", DisplayMemberPath = "Name" };

        Assert.Null(fk.GetDisplayValue(999));
    }

    [Fact]
    public void Display_member_path_defaults_to_the_item_itself()
    {
        var fk = new ForeignKeyConfiguration { ItemsSource = new[] { "a", "b" }, ValuePath = "." };

        Assert.Equal("b", fk.GetDisplayValue("b"));
    }

    [Fact]
    public void The_lookup_object_for_a_key_is_available()
    {
        var fk = new ForeignKeyConfiguration { ItemsSource = Customers, ValuePath = "Id", DisplayMemberPath = "Name" };

        var customer = Assert.IsType<LookupCustomer>(fk.GetItem(17));

        Assert.Equal("UK", customer.Country);
    }

    [Fact]
    public void The_lookup_is_indexed_once_not_scanned_per_lookup()
    {
        var fk = new ForeignKeyConfiguration { ItemsSource = Customers, ValuePath = "Id", DisplayMemberPath = "Name" };
        fk.GetDisplayValue(1);
        fk.GetDisplayValue(2);
        fk.GetDisplayValue(17);

        Assert.Equal(1, fk.BuildCount);
    }

    [Fact]
    public void Changing_the_items_source_rebuilds_the_index()
    {
        var fk = new ForeignKeyConfiguration { ItemsSource = Customers, ValuePath = "Id", DisplayMemberPath = "Name" };
        Assert.Equal("Ada Lovelace", fk.GetDisplayValue(1));

        fk.ItemsSource = new[] { new LookupCustomer { Id = 1, Name = "Someone Else" } };

        Assert.Equal("Someone Else", fk.GetDisplayValue(1));
        Assert.Equal(2, fk.BuildCount);
    }

    [Fact]
    public void An_observable_items_source_is_tracked_live()
    {
        var lookup = new ObservableCollection<LookupCustomer>(Customers);
        var fk = new ForeignKeyConfiguration { ItemsSource = lookup, ValuePath = "Id", DisplayMemberPath = "Name" };
        Assert.Null(fk.GetDisplayValue(42));

        lookup.Add(new LookupCustomer { Id = 42, Name = "New Person" });

        Assert.Equal("New Person", fk.GetDisplayValue(42));
    }

    [Fact]
    public void Keys_compare_by_the_value_paths_type()
    {
        // Keys are longs in the lookup but ints on the item; the index must still find them.
        var lookup = new[] { new { Id = 17L, Name = "John Smith" } };
        var fk = new ForeignKeyConfiguration { ItemsSource = lookup, ValuePath = "Id", DisplayMemberPath = "Name" };

        Assert.Equal("John Smith", fk.GetDisplayValue(17));
    }

    // ---- Through the item property --------------------------------------------------------

    [Fact]
    public void GetDisplayText_resolves_through_the_foreign_key()
    {
        var view = ViewWithFk();

        Assert.Equal("John Smith", view.ItemProperties["CustomerId"]!.GetDisplayText(17));
    }

    [Fact]
    public void A_text_criterion_matches_the_display_value()
    {
        var view = ViewWithFk();

        view.ItemProperties["CustomerId"]!.FilterCriterion = Filter.Contains("Smith");

        Assert.Equal([101], view.Select(i => ((Order)i).Id));
    }

    [Fact]
    public void A_typed_criterion_still_compares_the_key()
    {
        var view = ViewWithFk();

        view.ItemProperties["CustomerId"]!.FilterCriterion = Filter.GreaterThan(2);

        Assert.Equal([101], view.Select(i => ((Order)i).Id));
    }

    [Fact]
    public void Auto_filter_values_are_keys()
    {
        var view = ViewWithFk();

        view.ItemProperties["CustomerId"]!.AutoFilterValues.Add(17);

        Assert.Equal([101], view.Select(i => ((Order)i).Id));
    }

    [Fact]
    public void Distinct_values_are_keys_with_display_text_available()
    {
        var view = ViewWithFk();
        var property = view.ItemProperties["CustomerId"]!;

        var values = view.GetDistinctValues("CustomerId")!;

        Assert.Equal([1, 2, 17], values);
        Assert.Equal("John Smith", property.GetDisplayText(values[2]));
    }

    [Fact]
    public void Grouping_by_a_foreign_key_groups_by_key_and_displays_the_name()
    {
        var view = ViewWithFk();
        view.GroupDescriptions.Add(new GroupDescription("CustomerId"));

        var groups = view.RootGroup.Children;
        Assert.Equal([1, 2, 17], groups.Select(g => g.Key));
        Assert.Equal("Ada Lovelace", view.ItemProperties["CustomerId"]!.GetDisplayText(groups[0].Key));
        Assert.Equal("John Smith", view.ItemProperties["CustomerId"]!.GetDisplayText(groups[2].Key));
        Assert.Equal(2, groups[0].ItemCount);
    }

    [Fact]
    public void Sorting_by_a_foreign_key_column_sorts_by_key()
    {
        var view = ViewWithFk();

        view.SortDescriptions.Add(new SortDescription("CustomerId", SortDirection.Descending));

        Assert.Equal([101, 102, 100, 103], view.Select(i => ((Order)i).Id));
    }

    [Fact]
    public void Sorting_by_display_value_is_opt_in()
    {
        var view = ViewWithFk();
        view.ItemProperties["CustomerId"]!.SortComparer = new ForeignKeyDisplayComparer(view.ItemProperties["CustomerId"]!.ForeignKeyConfiguration!);

        view.SortDescriptions.Add(new SortDescription("CustomerId", SortDirection.Ascending));

        // Ada Lovelace (1), Grace Hopper (2), John Smith (17) — alphabetical by name.
        Assert.Equal([100, 103, 102, 101], view.Select(i => ((Order)i).Id));
    }

    [Fact]
    public void Without_a_foreign_key_the_property_behaves_as_before()
    {
        var view = new DataGridCollectionView(Orders());

        Assert.Equal("17", view.ItemProperties["CustomerId"]!.GetDisplayText(17));
    }

    // ---- Enumerations get display text for free ----------------------------------------------

    [Fact]
    public void Enum_values_display_their_name()
    {
        var view = new DataGridCollectionView(new[] { new { Kind = DateTimeKind.Utc } });

        Assert.Equal("Utc", view.ItemProperties["Kind"]!.GetDisplayText(DateTimeKind.Utc));
    }

    // ---- Nested object property: the lookup is the item's own reference -----------------------

    [Fact]
    public void A_reference_property_can_be_displayed_through_a_sub_path_without_a_lookup()
    {
        var orders = new ObservableCollection<Order>
        {
            new() { Id = 1, Customer = new LookupCustomer { Name = "Ada Lovelace" } }
        };
        var view = new DataGridCollectionView(orders);
        view.ItemProperties.Add(ItemProperty.Bound(typeof(Order), "Customer.Name"));

        Assert.Equal("Ada Lovelace", view.ItemProperties["Customer.Name"]!.GetValue(orders[0]));
    }
}
