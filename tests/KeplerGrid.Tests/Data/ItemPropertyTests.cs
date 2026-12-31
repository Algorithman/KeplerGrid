using System.Globalization;
using KeplerGrid.Data;
using Xunit;

namespace KeplerGrid.Tests.Data;

public class Product
{
    [GridKey]
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public decimal Price { get; set; }
    public DateTime? ReleasedOn { get; set; }
    public string Computed => Name.ToUpperInvariant();
}

public class ItemPropertyTests
{
    [Fact]
    public void Built_in_property_resolves_name_path_and_type()
    {
        var prop = ItemProperty.Bound(typeof(Product), "Name");

        Assert.Equal("Name", prop.Name);
        Assert.Equal(PropertyPath.Parse("Name"), prop.Path);
        Assert.Equal(typeof(string), prop.DataType);
        Assert.False(prop.IsReadOnly);
        Assert.True(prop.IsBound);
    }

    [Fact]
    public void Nullable_leaf_type_is_unwrapped_in_DataType()
    {
        var prop = ItemProperty.Bound(typeof(Product), "ReleasedOn");

        Assert.Equal(typeof(DateTime), prop.DataType);
    }

    [Fact]
    public void Nested_path_has_a_flat_name_and_a_path()
    {
        var prop = ItemProperty.Bound(typeof(Customer), "Address.City");

        Assert.Equal("Address.City", prop.Name);
        Assert.Equal(2, prop.Path.Count);
        Assert.Equal(typeof(string), prop.DataType);
    }

    [Fact]
    public void Getter_only_properties_are_read_only()
    {
        Assert.True(ItemProperty.Bound(typeof(Product), "Computed").IsReadOnly);
    }

    [Fact]
    public void GridKey_attribute_marks_a_key_property()
    {
        var prop = ItemProperty.Bound(typeof(Product), "Id");

        Assert.True(prop.IsKey);
        Assert.False(ItemProperty.Bound(typeof(Product), "Name").IsKey);
    }

    [Fact]
    public void Key_properties_are_read_only_except_during_insertion()
    {
        var prop = ItemProperty.Bound(typeof(Product), "Id");

        Assert.False(prop.IsReadOnly);                 // the CLR setter exists
        Assert.True(prop.IsReadOnlyDuringEdit);
        Assert.False(prop.IsReadOnlyDuringInsertion);
    }

    [Fact]
    public void Non_key_properties_follow_the_same_rules_for_edit_and_insertion()
    {
        var prop = ItemProperty.Bound(typeof(Product), "Name");

        Assert.False(prop.IsReadOnlyDuringEdit);
        Assert.False(prop.IsReadOnlyDuringInsertion);
    }

    [Fact]
    public void Read_only_is_inherited_by_edit_and_insertion_unless_overridden_for_insertion()
    {
        var prop = ItemProperty.Bound(typeof(Product), "Computed");

        Assert.True(prop.IsReadOnlyDuringEdit);
        Assert.True(prop.IsReadOnlyDuringInsertion);
    }

    [Fact]
    public void OverrideReadOnlyForInsertion_reopens_a_read_only_property_that_has_a_setter()
    {
        var prop = ItemProperty.Bound(typeof(Product), "Name") with
        {
            IsReadOnlyOverride = true,
            OverrideReadOnlyForInsertion = true,
        };

        Assert.True(prop.IsReadOnlyDuringEdit);
        Assert.False(prop.IsReadOnlyDuringInsertion);
        Assert.True(prop.CanWrite(forInsertion: true));
        Assert.False(prop.CanWrite(forInsertion: false));
    }

    [Fact]
    public void The_insertion_write_path_goes_through_an_overridden_read_only_property()
    {
        var prop = ItemProperty.Bound(typeof(Product), "Name") with
        {
            IsReadOnlyOverride = true,
            OverrideReadOnlyForInsertion = true,
        };
        var product = new Product { Name = "before" };

        prop.SetValue(product, "after", forInsertion: true);

        Assert.Equal("after", product.Name);
        Assert.Throws<InvalidOperationException>(() => prop.SetValue(product, "again"));   // the edit context stays closed
    }

    [Fact]
    public void A_setter_less_property_stays_read_only_for_insertion_despite_the_override()
    {
        // There is no setter to write through, so the override cannot make it editable.
        var prop = ItemProperty.Bound(typeof(Product), "Computed") with { OverrideReadOnlyForInsertion = true };

        Assert.True(prop.IsReadOnlyDuringEdit);
        Assert.True(prop.IsReadOnlyDuringInsertion);
        Assert.False(prop.CanWrite(forInsertion: true));
    }

    [Fact]
    public void GetValue_reads_through_the_accessor()
    {
        var prop = ItemProperty.Bound(typeof(Product), "Name");
        var product = new Product { Name = "Widget" };

        Assert.Equal("Widget", prop.GetValue(product));
    }

    [Fact]
    public void SetValue_writes_through_the_accessor()
    {
        var prop = ItemProperty.Bound(typeof(Product), "Price");
        var product = new Product();

        prop.SetValue(product, 9.75m);

        Assert.Equal(9.75m, product.Price);
    }

    [Fact]
    public void GetValue_on_a_null_item_is_null()
    {
        Assert.Null(ItemProperty.Bound(typeof(Product), "Name").GetValue(null));
    }

    [Fact]
    public void Explicit_is_read_only_overrides_reflection()
    {
        var prop = ItemProperty.Bound(typeof(Product), "Name") with { IsReadOnlyOverride = true };

        Assert.True(prop.IsReadOnlyDuringEdit);
    }

    [Fact]
    public void Converter_is_applied_on_get()
    {
        var prop = ItemProperty.Bound(typeof(Product), "Price") with
        {
            Converter = new DelegateValueConverter(
                (v, _) => ((decimal)v!).ToString("C", CultureInfo.InvariantCulture),
                (v, _) => decimal.Parse((string)v!, CultureInfo.InvariantCulture))
        };

        Assert.Equal("¤9.75", prop.GetValue(new Product { Price = 9.75m }));
    }

    [Fact]
    public void Converter_is_applied_in_reverse_on_set()
    {
        var prop = ItemProperty.Bound(typeof(Product), "Price") with
        {
            Converter = new DelegateValueConverter(
                (v, _) => ((decimal)v!).ToString(CultureInfo.InvariantCulture),
                (v, _) => decimal.Parse((string)v!, CultureInfo.InvariantCulture))
        };
        var product = new Product();

        prop.SetValue(product, "12.5");

        Assert.Equal(12.5m, product.Price);
    }

    [Fact]
    public void Unbound_property_has_no_accessor_and_raises_QueryValue()
    {
        var prop = ItemProperty.Unbound("Total", typeof(decimal));
        object? asked = null;

        prop.QueryValue += (_, e) => { asked = e.Item; e.Value = 42m; };

        Assert.False(prop.IsBound);
        Assert.False(prop.IsReadOnly);    // writable through CommittingValue
        Assert.Equal(42m, prop.GetValue("the-item"));
        Assert.Equal("the-item", asked);
    }

    [Fact]
    public void Unbound_property_CommittingValue_can_accept_or_reject()
    {
        var prop = ItemProperty.Unbound("Total", typeof(decimal));
        object? committed = null;
        prop.CommittingValue += (_, e) => { committed = e.Item; e.Accept = true; };

        prop.SetValue("an-item", 7m);

        Assert.Equal("an-item", committed);
    }

    [Fact]
    public void An_unbound_property_is_editable_only_while_a_CommittingValue_handler_is_attached()
    {
        var prop = ItemProperty.Unbound("Total", typeof(decimal));

        Assert.False(prop.HasCommittingValueHandler);
        Assert.False(prop.CanWrite(forInsertion: false));
        Assert.True(prop.IsReadOnlyDuringEdit);
        Assert.True(prop.IsReadOnlyDuringInsertion);

        EventHandler<CommittingValueEventArgs> handler = (_, e) => e.Accept = true;
        prop.CommittingValue += handler;

        Assert.True(prop.HasCommittingValueHandler);
        Assert.True(prop.CanWrite(forInsertion: false));
        Assert.True(prop.CanWrite(forInsertion: true));
        Assert.False(prop.IsReadOnlyDuringEdit);

        prop.CommittingValue -= handler;

        Assert.False(prop.HasCommittingValueHandler);
        Assert.False(prop.CanWrite(forInsertion: false));
    }

    [Fact]
    public void A_with_copy_of_an_unbound_property_starts_without_its_handlers()
    {
        var prop = ItemProperty.Unbound("Total", typeof(decimal));
        prop.CommittingValue += (_, e) => e.Accept = true;

        var copy = prop with { Title = "Sum" };

        Assert.True(prop.HasCommittingValueHandler);
        Assert.False(copy.HasCommittingValueHandler);
    }

    [Fact]
    public void A_calculated_property_without_a_handler_is_still_writeable_through_SetValue_rules()
    {
        // IsReadOnly stays false for unbound properties so the CommittingValue path is reachable;
        // a write with no handler is rejected, not silently ignored.
        var prop = ItemProperty.Unbound("Total", typeof(decimal));

        Assert.False(prop.IsReadOnly);
        Assert.Throws<InvalidOperationException>(() => prop.SetValue("an-item", 7m));
    }

    [Fact]
    public void Only_writable_bound_and_handled_unbound_properties_are_restorable_on_cancel()
    {
        var handled = ItemProperty.Unbound("Total", typeof(decimal));
        handled.CommittingValue += (_, e) => e.Accept = true;

        Assert.True(ItemProperty.Bound(typeof(Product), "Name").IsRestorableOnCancel);
        Assert.True(ItemProperty.Bound(typeof(Product), "Id").IsRestorableOnCancel);          // keys restore
        Assert.False(ItemProperty.Bound(typeof(Product), "Computed").IsRestorableOnCancel);   // getter-only
        Assert.True(handled.IsRestorableOnCancel);
        Assert.False(ItemProperty.Unbound("Total", typeof(decimal)).IsRestorableOnCancel);
    }

    [Fact]
    public void Equals_is_by_name_and_path()
    {
        var a = ItemProperty.Bound(typeof(Product), "Name");
        var b = ItemProperty.Bound(typeof(Product), "Name") with { Title = "Different" };

        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
    }

    [Fact]
    public void Title_defaults_to_the_name()
    {
        Assert.Equal("Name", ItemProperty.Bound(typeof(Product), "Name").Title);
    }

    [Fact]
    public void FromType_discovers_all_properties_as_a_collection()
    {
        var collection = ItemPropertyCollection.FromType(typeof(Product));

        Assert.Equal(["Id", "Name", "Price", "ReleasedOn", "Computed"], collection.Select(p => p.Name));
    }

    [Fact]
    public void Collection_looks_up_by_name()
    {
        var collection = ItemPropertyCollection.FromType(typeof(Product));

        Assert.Equal("Price", collection["Price"]!.Name);
        Assert.Null(collection["Missing"]);
    }

    [Fact]
    public void Collection_is_case_insensitive()
    {
        var collection = ItemPropertyCollection.FromType(typeof(Product));

        Assert.NotNull(collection["price"]);
    }

    [Fact]
    public void Properties_are_sealed_once_added_to_a_collection()
    {
        var collection = new ItemPropertyCollection();
        var prop = ItemProperty.Bound(typeof(Product), "Name");
        collection.Add(prop);

        Assert.True(prop.IsSealed);
    }

    [Fact]
    public void A_with_expression_on_a_sealed_property_yields_an_unsealed_copy()
    {
        var prop = ItemProperty.Bound(typeof(Product), "Name");
        new ItemPropertyCollection { prop };

        var copy = prop with { Title = "X" };

        Assert.False(copy.IsSealed);
        Assert.Equal("X", copy.Title);
        Assert.Equal("Name", prop.Title);   // the sealed original is untouched
    }

    [Fact]
    public void Properties_can_be_configured_before_being_added()
    {
        var prop = ItemProperty.Bound(typeof(Product), "Name") with { Title = "Product" };
        var collection = new ItemPropertyCollection { prop };

        Assert.Equal("Product", collection[0].Title);
    }

    [Fact]
    public void Collection_rejects_duplicate_names()
    {
        var collection = new ItemPropertyCollection { ItemProperty.Bound(typeof(Product), "Name") };

        Assert.Throws<InvalidOperationException>(
            () => collection.Add(ItemProperty.Bound(typeof(Product), "Name")));
    }

    [Fact]
    public void Collection_rejects_properties_of_a_different_item_type()
    {
        var collection = new ItemPropertyCollection { ItemProperty.Bound(typeof(Product), "Name") };

        Assert.Throws<InvalidOperationException>(
            () => collection.Add(ItemProperty.Bound(typeof(Customer), "Name")));
    }

    [Fact]
    public void Collection_preserves_insertion_order()
    {
        var collection = new ItemPropertyCollection
        {
            ItemProperty.Bound(typeof(Product), "Price"),
            ItemProperty.Bound(typeof(Product), "Id")
        };

        Assert.Equal(["Price", "Id"], collection.Select(p => p.Name));
    }
}
