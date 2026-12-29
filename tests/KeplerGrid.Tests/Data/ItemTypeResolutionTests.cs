using System.Collections.ObjectModel;
using KeplerGrid.Data;
using Xunit;

namespace KeplerGrid.Tests.Data;

public interface IOrder
{
    int Id { get; }
    string CustomerName { get; set; }
}

public interface IAudited
{
    DateTime ModifiedOn { get; }
}

public interface IAuditedOrder : IOrder, IAudited { }

public class AuditedOrder : IAuditedOrder
{
    public int Id { get; set; }
    public string CustomerName { get; set; } = "";
    public DateTime ModifiedOn { get; set; }
    public string InternalNote { get; set; } = "";   // not on the interface — must NOT be discovered
}

public class ItemTypeResolutionTests
{
    [Fact]
    public void Empty_collection_of_a_concrete_type_resolves_from_the_generic_argument()
    {
        var source = new ObservableCollection<AuditedOrder>();

        Assert.Equal(typeof(AuditedOrder), ItemTypeResolver.Resolve(source));
    }

    [Fact]
    public void Empty_collection_of_an_interface_resolves_the_interface()
    {
        var source = new ObservableCollection<IOrder>();

        Assert.Equal(typeof(IOrder), ItemTypeResolver.Resolve(source));
    }

    [Fact]
    public void Array_resolves_its_element_type()
    {
        Assert.Equal(typeof(IOrder), ItemTypeResolver.Resolve(Array.Empty<IOrder>()));
    }

    [Fact]
    public void Non_generic_enumerable_with_items_resolves_from_the_first_item()
    {
        System.Collections.IEnumerable source = new System.Collections.ArrayList { new AuditedOrder() };

        Assert.Equal(typeof(AuditedOrder), ItemTypeResolver.Resolve(source));
    }

    [Fact]
    public void Non_generic_enumerable_that_is_empty_resolves_to_object()
    {
        System.Collections.IEnumerable source = new System.Collections.ArrayList();

        Assert.Equal(typeof(object), ItemTypeResolver.Resolve(source));
    }

    [Fact]
    public void Object_list_resolves_to_object()
    {
        Assert.Equal(typeof(object), ItemTypeResolver.Resolve(new List<object>()));
    }

    [Fact]
    public void An_explicit_item_type_overrides_inference()
    {
        var source = new ObservableCollection<IOrder>();

        Assert.Equal(typeof(AuditedOrder), ItemTypeResolver.Resolve(source, typeof(AuditedOrder)));
    }

    // ---- property discovery on the resolved type ------------------------------------------

    [Fact]
    public void Interface_properties_are_discovered_from_an_empty_interface_collection()
    {
        var props = PropertyDiscovery.Discover(typeof(IOrder));

        Assert.Equal(["Id", "CustomerName"], props.Select(p => p.Name));
    }

    [Fact]
    public void Inherited_interface_properties_are_included()
    {
        var props = PropertyDiscovery.Discover(typeof(IAuditedOrder));

        Assert.Equal(["Id", "CustomerName", "ModifiedOn"], props.Select(p => p.Name));
    }

    [Fact]
    public void Object_type_yields_no_properties()
    {
        Assert.Empty(PropertyDiscovery.Discover(typeof(object)));
    }

    [Fact]
    public void Discovering_a_concrete_type_sees_only_its_own_public_properties()
    {
        var props = PropertyDiscovery.Discover(typeof(AuditedOrder));

        Assert.Contains(props, p => p.Name == "InternalNote");
        Assert.DoesNotContain(props, p => p.Name == "GetType" || p.Name == "ToString");
    }

    [Fact]
    public void Property_discovery_is_consistent_for_an_empty_collection()
    {
        // The whole point: an empty collection must produce the same columns as a full one.
        var source = new ObservableCollection<AuditedOrder>();
        var itemType = ItemTypeResolver.Resolve(source);

        var emptyProps = PropertyDiscovery.Discover(itemType).Select(p => p.Name);
        var fullProps = PropertyDiscovery.Discover(ItemTypeResolver.Resolve(new[] { new AuditedOrder() })).Select(p => p.Name);

        Assert.Equal(fullProps, emptyProps);
    }
}
