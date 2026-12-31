using KeplerGrid.Data;
using Xunit;

namespace KeplerGrid.Tests.Data;

#region Test model

public class Address
{
    public string? City { get; set; }
    public string? Zip { get; set; }
}

public class OrderLine
{
    public int Quantity { get; set; }
    public decimal Price { get; set; }
}

public class Customer
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public Address? Address { get; set; }
    public List<OrderLine> Lines { get; } = new();
    public Dictionary<string, string> Tags { get; } = new();
    public DateTime? CreatedOn { get; set; }
    public string ReadOnly => Name.ToUpperInvariant();
    public int PrivateSetter { get; private set; }
}

public struct Point
{
    public int X { get; init; }
    public int Y { get; init; }
}

public class Holder
{
    public Point Location { get; set; }
    public string? this[string key] => key.ToUpperInvariant();
}

#endregion

public class PropertyAccessorTests
{
    private static Customer NewCustomer() => new()
    {
        Id = 7,
        Name = "Ada",
        Address = new Address { City = "London", Zip = "E1" },
        CreatedOn = new DateTime(2024, 5, 1),
        Lines = { new OrderLine { Quantity = 3, Price = 9.5m } },
        Tags = { ["tier"] = "gold" }
    };

    [Fact]
    public void Simple_property_get()
    {
        var accessor = PropertyAccessor.Create(typeof(Customer), PropertyPath.Parse("Name"));

        Assert.Equal("Ada", accessor.GetValue(NewCustomer()));
    }

    [Fact]
    public void Nested_path_get()
    {
        var accessor = PropertyAccessor.Create(typeof(Customer), PropertyPath.Parse("Address.City"));

        Assert.Equal("London", accessor.GetValue(NewCustomer()));
    }

    [Fact]
    public void Null_in_the_middle_of_a_path_yields_null()
    {
        var accessor = PropertyAccessor.Create(typeof(Customer), PropertyPath.Parse("Address.City"));
        var customer = NewCustomer();
        customer.Address = null;

        Assert.Null(accessor.GetValue(customer));
    }

    [Fact]
    public void Numeric_indexer_into_a_list()
    {
        var accessor = PropertyAccessor.Create(typeof(Customer), PropertyPath.Parse("Lines[0].Quantity"));

        Assert.Equal(3, accessor.GetValue(NewCustomer()));
    }

    [Fact]
    public void Numeric_indexer_past_the_end_yields_null()
    {
        var accessor = PropertyAccessor.Create(typeof(Customer), PropertyPath.Parse("Lines[5].Quantity"));

        Assert.Null(accessor.GetValue(NewCustomer()));
    }

    [Fact]
    public void String_indexer_into_a_dictionary()
    {
        var accessor = PropertyAccessor.Create(typeof(Customer), PropertyPath.Parse("Tags[tier]"));

        Assert.Equal("gold", accessor.GetValue(NewCustomer()));
    }

    [Fact]
    public void Missing_dictionary_key_yields_null()
    {
        var accessor = PropertyAccessor.Create(typeof(Customer), PropertyPath.Parse("Tags[nope]"));

        Assert.Null(accessor.GetValue(NewCustomer()));
    }

    [Fact]
    public void Self_path_returns_the_item_itself()
    {
        var accessor = PropertyAccessor.Create(typeof(Customer), PropertyPath.Self);
        var customer = NewCustomer();

        Assert.Same(customer, accessor.GetValue(customer));
    }

    [Fact]
    public void Nullable_value_type_unwraps()
    {
        var accessor = PropertyAccessor.Create(typeof(Customer), PropertyPath.Parse("CreatedOn"));

        Assert.Equal(new DateTime(2024, 5, 1), accessor.GetValue(NewCustomer()));
    }

    [Fact]
    public void Nullable_value_type_with_no_value_yields_null()
    {
        var accessor = PropertyAccessor.Create(typeof(Customer), PropertyPath.Parse("CreatedOn"));
        var customer = NewCustomer();
        customer.CreatedOn = null;

        Assert.Null(accessor.GetValue(customer));
    }

    [Fact]
    public void Leaf_type_is_the_unwrapped_nullable_type()
    {
        var accessor = PropertyAccessor.Create(typeof(Customer), PropertyPath.Parse("CreatedOn"));

        Assert.Equal(typeof(DateTime), accessor.ValueType);
    }

    [Fact]
    public void ValueType_leaf_returns_boxed_value()
    {
        var accessor = PropertyAccessor.Create(typeof(Holder), PropertyPath.Parse("Location"));

        Assert.Equal(new Point { X = 1, Y = 2 }, accessor.GetValue(new Holder { Location = new Point { X = 1, Y = 2 } }));
    }

    [Fact]
    public void Property_indexer_with_string_key()
    {
        var accessor = PropertyAccessor.Create(typeof(Holder), PropertyPath.Parse("[abc]"));

        Assert.Equal("ABC", accessor.GetValue(new Holder()));
    }

    [Fact]
    public void Setter_writes_a_simple_property()
    {
        var accessor = PropertyAccessor.Create(typeof(Customer), PropertyPath.Parse("Name"));
        var customer = NewCustomer();

        accessor.SetValue(customer, "Grace");

        Assert.Equal("Grace", customer.Name);
    }

    [Fact]
    public void Setter_writes_through_a_nested_path()
    {
        var accessor = PropertyAccessor.Create(typeof(Customer), PropertyPath.Parse("Address.Zip"));
        var customer = NewCustomer();

        accessor.SetValue(customer, "SW1");

        Assert.Equal("SW1", customer.Address!.Zip);
    }

    [Fact]
    public void Setter_through_a_null_intermediate_throws_InvalidOperationException()
    {
        var accessor = PropertyAccessor.Create(typeof(Customer), PropertyPath.Parse("Address.Zip"));
        var customer = NewCustomer();
        customer.Address = null;

        Assert.Throws<InvalidOperationException>(() => accessor.SetValue(customer, "X"));
    }

    [Fact]
    public void Setter_converts_compatible_values()
    {
        var accessor = PropertyAccessor.Create(typeof(Customer), PropertyPath.Parse("Id"));
        var customer = NewCustomer();

        accessor.SetValue(customer, 42L);   // long → int
        Assert.Equal(42, customer.Id);

        accessor.SetValue(customer, "13");  // string → int
        Assert.Equal(13, customer.Id);
    }

    [Fact]
    public void Getter_only_properties_are_read_only()
    {
        Assert.True(PropertyAccessor.Create(typeof(Customer), PropertyPath.Parse("ReadOnly")).IsReadOnly);
        Assert.True(PropertyAccessor.Create(typeof(Customer), PropertyPath.Parse("PrivateSetter")).IsReadOnly);
        Assert.False(PropertyAccessor.Create(typeof(Customer), PropertyPath.Parse("Name")).IsReadOnly);
    }

    [Fact]
    public void Paths_with_indexers_are_read_only()
    {
        Assert.True(PropertyAccessor.Create(typeof(Customer), PropertyPath.Parse("Lines[0].Quantity")).IsReadOnly);
    }

    [Fact]
    public void Self_path_is_read_only()
    {
        Assert.True(PropertyAccessor.Create(typeof(Customer), PropertyPath.Self).IsReadOnly);
    }

    [Fact]
    public void Setting_a_read_only_accessor_throws_InvalidOperationException()
    {
        var accessor = PropertyAccessor.Create(typeof(Customer), PropertyPath.Parse("ReadOnly"));

        Assert.Throws<InvalidOperationException>(() => accessor.SetValue(NewCustomer(), "x"));
    }

    [Fact]
    public void Unknown_property_throws_when_creating_the_accessor()
    {
        Assert.Throws<MissingMemberException>(() => PropertyAccessor.Create(typeof(Customer), PropertyPath.Parse("NoSuchThing")));
    }

    [Fact]
    public void Unknown_nested_property_reports_the_full_path()
    {
        var ex = Assert.Throws<MissingMemberException>(
            () => PropertyAccessor.Create(typeof(Customer), PropertyPath.Parse("Address.NoSuchThing")));

        Assert.Contains("Address.NoSuchThing", ex.Message);
    }

    [Fact]
    public void Accessors_are_cached_per_type_and_path()
    {
        var a = PropertyAccessor.Create(typeof(Customer), PropertyPath.Parse("Name"));
        var b = PropertyAccessor.Create(typeof(Customer), PropertyPath.Parse("Name"));

        Assert.Same(a, b);
    }

    [Theory]
    [InlineData(100_000)]
    public void Compiled_getter_is_fast_enough_for_virtualized_rendering(int iterations)
    {
        var accessor = PropertyAccessor.Create(typeof(Customer), PropertyPath.Parse("Address.City"));
        var customer = NewCustomer();

        accessor.GetValue(customer); // warm up

        var sw = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < iterations; i++)
        {
            _ = accessor.GetValue(customer);
        }

        sw.Stop();

        // A compiled chain should do far better than ~100 ns per call; we assert a generous
        // ceiling so the test stays stable on slow CI machines while still catching a
        // regression to reflection-per-call (which is ~10x slower).
        Assert.True(sw.Elapsed.TotalMilliseconds < iterations * 0.05,
            $"Avg {sw.Elapsed.TotalMilliseconds * 1_000_000 / iterations:F0} ns per call");
    }
}
