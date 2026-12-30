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

    // ---- Reverse lookup: a display value back to its key --------------------------------------

    [Fact]
    public void TryGetKey_resolves_a_display_value_ignoring_case()
    {
        var fk = new ForeignKeyConfiguration { ItemsSource = Customers, ValuePath = "Id", DisplayMemberPath = "Name" };

        Assert.True(fk.TryGetKey("Ada Lovelace", out var ada));
        Assert.Equal(1, ada);
        Assert.True(fk.TryGetKey("john smith", out var john));   // as the user might type it
        Assert.Equal(17, john);
        Assert.False(fk.TryGetKey("Nobody", out _));
        Assert.False(fk.TryGetKey(null, out _));
        Assert.False(fk.TryGetKey("", out _));
    }

    [Fact]
    public void TryGetKey_gives_the_first_lookup_item_when_displays_repeat()
    {
        var lookup = new[]
        {
            new LookupCustomer { Id = 5, Name = "Doe" },
            new LookupCustomer { Id = 9, Name = "Doe" },
        };
        var fk = new ForeignKeyConfiguration { ItemsSource = lookup, ValuePath = "Id", DisplayMemberPath = "Name" };

        Assert.True(fk.TryGetKey("Doe", out var key));
        Assert.Equal(5, key);
    }

    [Fact]
    public void The_reverse_index_follows_the_lookup_source()
    {
        var lookup = new ObservableCollection<LookupCustomer> { new() { Id = 1, Name = "Ada Lovelace" } };
        var fk = new ForeignKeyConfiguration { ItemsSource = lookup, ValuePath = "Id", DisplayMemberPath = "Name" };
        Assert.False(fk.TryGetKey("Grace Hopper", out _));

        lookup.Add(new LookupCustomer { Id = 2, Name = "Grace Hopper" });

        Assert.True(fk.TryGetKey("Grace Hopper", out var key));
        Assert.Equal(2, key);
    }

    // ---- Filter operands: type what the cell shows, filter on the key -------------------------

    [Fact]
    public void A_known_key_wins_over_the_display_value()
    {
        var property = ViewWithFk().ItemProperties["CustomerId"]!;

        Assert.Equal(17, property.ResolveFilterOperand("17"));
        Assert.Equal(1, property.ResolveFilterOperand("1"));
    }

    [Fact]
    public void A_display_value_resolves_to_its_key_in_the_property_type()
    {
        var property = ViewWithFk().ItemProperties["CustomerId"]!;

        Assert.Equal(17, property.ResolveFilterOperand("John Smith"));
        Assert.Equal(1, property.ResolveFilterOperand("ada lovelace"));   // as the user might type it
        Assert.All(new[] { "John Smith", "17" }, t => Assert.IsType<int>(property.ResolveFilterOperand(t)));   // int, not the lookup's type
    }

    [Fact]
    public void An_unknown_key_stays_typed_so_orphans_still_filter()
    {
        var property = ViewWithFk().ItemProperties["CustomerId"]!;

        Assert.Equal(999, property.ResolveFilterOperand("999"));
    }

    [Fact]
    public void Neither_key_nor_display_yields_null()
    {
        var property = ViewWithFk().ItemProperties["CustomerId"]!;

        Assert.Null(property.ResolveFilterOperand("Nobody"));
    }

    [Fact]
    public void A_lookup_keyed_in_another_numeric_type_resolves_to_the_property_type()
    {
        var lookup = new[] { new { Id = 17L, Name = "John Smith" } };
        var view = new DataGridCollectionView(Orders());
        view.ItemProperties["CustomerId"]!.ForeignKeyConfiguration = new ForeignKeyConfiguration
        {
            ItemsSource = lookup,
            ValuePath = "Id",
            DisplayMemberPath = "Name"
        };

        var resolved = view.ItemProperties["CustomerId"]!.ResolveFilterOperand("John Smith");

        Assert.Equal(17, resolved);
        Assert.IsType<int>(resolved);
    }

    [Fact]
    public void A_string_keyed_foreign_key_resolves_its_display_values()
    {
        var countries = new[]
        {
            new { Code = "UK", Name = "United Kingdom" },
            new { Code = "USA", Name = "United States" },
        };
        var view = new DataGridCollectionView(new[] { new { Country = "UK" } });
        view.ItemProperties["Country"]!.ForeignKeyConfiguration = new ForeignKeyConfiguration
        {
            ItemsSource = countries,
            ValuePath = "Code",
            DisplayMemberPath = "Name"
        };
        var property = view.ItemProperties["Country"]!;

        Assert.Equal("UK", property.ResolveFilterOperand("UK"));                    // a key typed as is
        Assert.Equal("USA", property.ResolveFilterOperand("United States"));         // the display value
        Assert.Equal("Nowhere", property.ResolveFilterOperand("Nowhere"));           // unknown: typed, as before
    }

    [Fact]
    public void Without_a_foreign_key_the_resolver_declines()
    {
        var property = new DataGridCollectionView(Orders()).ItemProperties["CustomerId"]!;

        Assert.Null(property.ResolveFilterOperand("17"));
    }

    [Fact]
    public void An_explicit_operator_accepts_a_display_value_and_filters_the_key()
    {
        var view = ViewWithFk();
        var property = view.ItemProperties["CustomerId"]!;

        // A multi-word display value is quoted, like any multi-word operand of the expression language.
        var criterion = FilterParser.Parse("= \"John Smith\"", property.DataType, property.DefaultFilterOperator, property.ResolveFilterOperand);
        Assert.Equal(Filter.EqualTo(17), criterion);

        view.SetFilterCriterion("CustomerId", criterion);
        Assert.Equal([101], view.Select(i => ((Order)i).Id));

        // The other operators, and a default operator other than Contains, resolve the same way.
        Assert.Equal(Filter.DifferentThan(17), FilterParser.Parse("<> \"John Smith\"", property.DataType, operandResolver: property.ResolveFilterOperand));
        Assert.Equal(Filter.EqualTo(1), FilterParser.Parse("\"Ada Lovelace\"", property.DataType, FilterOperator.EqualTo, property.ResolveFilterOperand));
    }

    [Fact]
    public void A_single_word_display_value_needs_no_quotes()
    {
        var property = ViewWithAwkwardNames().ItemProperties["CustomerId"]!;

        Assert.Equal(Filter.EqualTo(2), FilterParser.Parse("=Alpha", property.DataType, operandResolver: property.ResolveFilterOperand));
        Assert.Equal(Filter.EqualTo(2), FilterParser.Parse("= Alpha", property.DataType, operandResolver: property.ResolveFilterOperand));

        // Cut at the first space like every unquoted operand of the language, whatever the type.
        Assert.False(FilterParser.TryParse("= Alpha Omega", property.DataType, out _, out var error, operandResolver: property.ResolveFilterOperand));
        Assert.Contains("Unexpected text after the end of the expression", error!.Message);
    }

    [Fact]
    public void A_display_value_round_trips_through_the_expression()
    {
        var property = ViewWithFk().ItemProperties["CustomerId"]!;
        Func<object?, string?> display = property.GetForeignKeyDisplayText;

        Assert.Equal("=\"John Smith\"", Filter.EqualTo(17).ToExpression(null, display));
        Assert.Equal("=\"Ada Lovelace\" OR <>\"John Smith\"", Filter.Or(Filter.EqualTo(1), Filter.DifferentThan(17)).ToExpression(null, display));
        Assert.Equal("NOT =\"John Smith\"", Filter.Not(Filter.EqualTo(17)).ToExpression(null, display));
        Assert.Equal("=999", Filter.EqualTo(999).ToExpression(null, display));   // unknown key: the raw operand
        Assert.Equal("=17", Filter.EqualTo(17).ToExpression());                 // without the projection: unchanged

        var text = Filter.Or(Filter.EqualTo(1), Filter.EqualTo(17)).ToExpression(null, display);
        Assert.Equal(Filter.Or(Filter.EqualTo(1), Filter.EqualTo(17)), FilterParser.Parse(text, property.DataType, operandResolver: property.ResolveFilterOperand));
    }

    [Fact]
    public void An_unknown_operand_is_neither_key_nor_display_value()
    {
        var property = ViewWithFk().ItemProperties["CustomerId"]!;

        Assert.False(FilterParser.TryParse("= Nobody", property.DataType, out _, out var error, property.DefaultFilterOperator, property.ResolveFilterOperand));
        Assert.Contains("neither a key nor a display value", error!.Message);
        Assert.Contains("Quote a value with spaces", error.Message);   // the usual cause: an unquoted multi-word display value

        // Without a resolver the typed error is unchanged.
        Assert.False(FilterParser.TryParse("= Nobody", property.DataType, out _, out var typedError));
        Assert.Contains("'Nobody' is not a valid Int32 value", typedError!.Message);
    }

    [Fact]
    public void TryConvert_is_the_typed_operand_conversion()
    {
        Assert.True(FilterParser.TryConvert("17", typeof(int), out var i));
        Assert.Equal(17, i);
        Assert.True(FilterParser.TryConvert("17", typeof(int?), out var n));   // nullable unwrapped
        Assert.Equal(17, n);
        Assert.True(FilterParser.TryConvert("Utc", typeof(DateTimeKind), out var kind));
        Assert.Equal(DateTimeKind.Utc, kind);
        Assert.True(FilterParser.TryConvert("2026-12-30", typeof(DateTime), out var date));
        Assert.Equal(new DateTime(2026, 12, 30), date);
        Assert.True(FilterParser.TryConvert("as is", typeof(string), out var s));
        Assert.Equal("as is", s);

        Assert.False(FilterParser.TryConvert("Nobody", typeof(int), out _));
        Assert.False(FilterParser.TryConvert(null, typeof(int), out _));
    }

    // ---- Display order reaches groups and distinct values through the property's comparer -----------

    private static DataGridCollectionView ViewWithAwkwardNames()
    {
        var lookup = new[]
        {
            new LookupCustomer { Id = 1, Name = "Zed" },
            new LookupCustomer { Id = 2, Name = "Alpha" },
        };
        var view = new DataGridCollectionView(new[] { new Order { Id = 1, CustomerId = 1 }, new Order { Id = 2, CustomerId = 2 } });
        view.ItemProperties["CustomerId"]!.ForeignKeyConfiguration = new ForeignKeyConfiguration
        {
            ItemsSource = lookup,
            ValuePath = "Id",
            DisplayMemberPath = "Name"
        };
        return view;
    }

    [Fact]
    public void Group_and_distinct_order_follow_the_property_sort_comparer()
    {
        var view = ViewWithAwkwardNames();
        view.GroupDescriptions.Add(new GroupDescription("CustomerId"));
        Assert.Equal([1, 2], view.RootGroup.Children.Select(g => g.Key));   // by key, as before
        Assert.Equal([1, 2], view.GetDistinctValues("CustomerId")!);

        view.ItemProperties["CustomerId"]!.SortComparer = new ForeignKeyDisplayComparer(view.ItemProperties["CustomerId"]!.ForeignKeyConfiguration!);
        view.GroupDescriptions.Clear();
        view.GroupDescriptions.Add(new GroupDescription("CustomerId"));   // regrouped with the comparer in place

        Assert.Equal([2, 1], view.RootGroup.Children.Select(g => g.Key));   // Alpha, Zed: the order the headers show
        Assert.Equal([2, 1], view.GetDistinctValues("CustomerId")!);
    }

    [Fact]
    public void A_level_comparer_still_wins_over_the_property_comparer()
    {
        var view = ViewWithFk();
        view.ItemProperties["CustomerId"]!.SortComparer = new ForeignKeyDisplayComparer(view.ItemProperties["CustomerId"]!.ForeignKeyConfiguration!);
        view.GroupDescriptions.Add(new GroupDescription("CustomerId", comparer: Comparer<object?>.Create((x, y) => -Comparer<object?>.Default.Compare(x, y))));

        Assert.Equal([17, 2, 1], view.RootGroup.Children.Select(g => g.Key));   // the level's own comparer: keys descending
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
