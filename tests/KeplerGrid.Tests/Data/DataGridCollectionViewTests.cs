using System.Collections;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Linq;
using KeplerGrid.Data;
using Xunit;

namespace KeplerGrid.Tests.Data;

public class Person
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int Age { get; set; }
    public string? City { get; set; }
}

public class DataGridCollectionViewTests
{
    private static List<Person> People() =>
    [
        new() { Id = 1, Name = "Ada", Age = 36, City = "London" },
        new() { Id = 2, Name = "Grace", Age = 45, City = "New York" },
        new() { Id = 3, Name = "Alan", Age = 41, City = "London" },
    ];

    // ---- Construction & enumeration -------------------------------------------------------

    [Fact]
    public void Wraps_a_plain_list_and_enumerates_in_order()
    {
        var view = new DataGridCollectionView(People());

        Assert.Equal(["Ada", "Grace", "Alan"], view.Select(p => ((Person)p).Name));
        Assert.Equal(3, view.Count);
    }

    [Fact]
    public void Empty_source_enumerates_nothing()
    {
        var view = new DataGridCollectionView(Array.Empty<Person>());

        Assert.Empty(view);
    }

    [Fact]
    public void Null_source_enumerates_nothing()
    {
        var view = new DataGridCollectionView(null);

        Assert.Empty(view);
        Assert.Equal(typeof(object), view.ItemType);
    }

    [Fact]
    public void Item_type_is_resolved_from_an_empty_generic_collection()
    {
        var view = new DataGridCollectionView(new ObservableCollection<Person>());

        Assert.Equal(typeof(Person), view.ItemType);
    }

    [Fact]
    public void Item_type_can_be_pinned_explicitly()
    {
        var view = new DataGridCollectionView(new List<object>(), itemType: typeof(Person));

        Assert.Equal(typeof(Person), view.ItemType);
    }

    [Fact]
    public void Source_enumeration_is_deferred_not_copied_up_front_for_plain_lists()
    {
        // The view holds a reference to the source; a List<T> added to later is seen.
        var source = People();
        var view = new DataGridCollectionView(source);

        source.Add(new Person { Name = "Edsger" });

        Assert.Equal(4, view.Count);
    }

    [Fact]
    public void Indexer_returns_the_item_at_the_view_position()
    {
        var view = new DataGridCollectionView(People());

        Assert.Equal("Grace", ((Person)view[1]).Name);
    }

    // ---- Item properties --------------------------------------------------------------------

    [Fact]
    public void Item_properties_are_auto_created_from_the_item_type()
    {
        var view = new DataGridCollectionView(new ObservableCollection<Person>());

        Assert.Equal(["Id", "Name", "Age", "City"], view.ItemProperties.Select(p => p.Name));
    }

    [Fact]
    public void Item_properties_are_empty_when_nothing_can_be_inferred()
    {
        var view = new DataGridCollectionView(null);

        Assert.Empty(view.ItemProperties);
    }

    [Fact]
    public void Explicit_properties_replace_auto_creation()
    {
        var view = new DataGridCollectionView(People(), autoCreateItemProperties: false);
        view.ItemProperties.Add(ItemProperty.Bound(typeof(Person), "Name"));

        Assert.Equal(["Name"], view.ItemProperties.Select(p => p.Name));
    }

    [Fact]
    public void Properties_can_be_read_through_the_view()
    {
        var view = new DataGridCollectionView(People());
        var ada = view[0];

        Assert.Equal("Ada", view.ItemProperties["Name"]!.GetValue(ada));
    }

    // ---- Custom item property sources (the seam a DataTable adapter would use) -----------

    [Fact]
    public void A_registered_property_source_describes_schema_less_items()
    {
        var source = new DynamicTable(
            new Column("Sku", typeof(string)),
            new Column("Qty", typeof(int)));
        source.Add("A-1", 5);
        source.Add("B-2", 9);

        ItemPropertySourceRegistry.Register(new DynamicTablePropertySource());
        try
        {
            var view = new DataGridCollectionView(source);

            Assert.Equal(["Sku", "Qty"], view.ItemProperties.Select(p => p.Name));
            Assert.Equal(typeof(int), view.ItemProperties["Qty"]!.DataType);
            Assert.Equal("B-2", view.ItemProperties["Sku"]!.GetValue(view[1]));
            Assert.Equal(9, view.ItemProperties["Qty"]!.GetValue(view[1]));
        }
        finally
        {
            ItemPropertySourceRegistry.Unregister(new DynamicTablePropertySource());
        }
    }

    [Fact]
    public void A_custom_source_that_declines_falls_back_to_reflection()
    {
        ItemPropertySourceRegistry.Register(new DecliningPropertySource());
        try
        {
            var view = new DataGridCollectionView(People());

            Assert.Equal(["Id", "Name", "Age", "City"], view.ItemProperties.Select(p => p.Name));
        }
        finally
        {
            ItemPropertySourceRegistry.Unregister(new DecliningPropertySource());
        }
    }

    [Fact]
    public void Custom_source_values_round_trip_through_the_view()
    {
        var source = new DynamicTable(new Column("Sku", typeof(string)));
        source.Add("A-1");
        ItemPropertySourceRegistry.Register(new DynamicTablePropertySource());
        try
        {
            var view = new DataGridCollectionView(source);

            view.ItemProperties["Sku"]!.SetValue(view[0], "Z-9");

            Assert.Equal("Z-9", ((DynamicRow)view[0])["Sku"]);
        }
        finally
        {
            ItemPropertySourceRegistry.Unregister(new DynamicTablePropertySource());
        }
    }

    [Fact]
    public void Read_only_custom_columns_cannot_be_set()
    {
        var source = new DynamicTable(new Column("Fixed", typeof(string)) { ReadOnly = true });
        source.Add("x");
        ItemPropertySourceRegistry.Register(new DynamicTablePropertySource());
        try
        {
            var view = new DataGridCollectionView(source);

            Assert.True(view.ItemProperties["Fixed"]!.IsReadOnly);
            Assert.Throws<InvalidOperationException>(() => view.ItemProperties["Fixed"]!.SetValue(view[0], "y"));
        }
        finally
        {
            ItemPropertySourceRegistry.Unregister(new DynamicTablePropertySource());
        }
    }

    // ---- Source change notification --------------------------------------------------------

    [Fact]
    public void Adding_to_an_ObservableCollection_raises_CollectionChanged_Add()
    {
        var source = new ObservableCollection<Person>(People());
        var view = new DataGridCollectionView(source);
        var received = new List<NotifyCollectionChangedAction>();
        view.CollectionChanged += (_, e) => received.Add(e.Action);

        source.Add(new Person { Name = "Edsger" });

        Assert.Equal([NotifyCollectionChangedAction.Add], received);
        Assert.Equal(4, view.Count);
    }

    [Fact]
    public void Removing_from_an_ObservableCollection_raises_CollectionChanged_Remove()
    {
        var source = new ObservableCollection<Person>(People());
        var view = new DataGridCollectionView(source);
        object? removed = null;
        view.CollectionChanged += (_, e) => removed = e.OldItems?[0];

        source.RemoveAt(1);

        Assert.Equal("Grace", ((Person)removed!).Name);
        Assert.Equal(2, view.Count);
    }

    [Fact]
    public void Replacing_in_an_ObservableCollection_raises_CollectionChanged_Replace()
    {
        var source = new ObservableCollection<Person>(People());
        var view = new DataGridCollectionView(source);
        object? newItem = null;
        view.CollectionChanged += (_, e) => newItem = e.NewItems?[0];

        var replacement = new Person { Name = "Barbara" };
        source[1] = replacement;

        Assert.Same(replacement, newItem);
    }

    [Fact]
    public void Resetting_the_source_raises_CollectionChanged_Reset()
    {
        var source = new ObservableCollection<Person>(People());
        var view = new DataGridCollectionView(source);
        var resets = 0;
        view.CollectionChanged += (_, e) => { if (e.Action == NotifyCollectionChangedAction.Reset) resets++; };

        source.Clear();

        Assert.Equal(1, resets);
        Assert.Empty(view);
    }

    [Fact]
    public void A_plain_List_raises_no_change_notifications()
    {
        var view = new DataGridCollectionView(People());
        var raised = false;
        view.CollectionChanged += (_, _) => raised = true;

        ((List<Person>)view.Source!).Add(new Person());

        Assert.False(raised);
    }

    [Fact]
    public void Plain_List_changes_are_visible_only_after_Refresh()
    {
        var source = People();
        var view = new DataGridCollectionView(source);
        var resets = 0;
        view.CollectionChanged += (_, e) => { if (e.Action == NotifyCollectionChangedAction.Reset) resets++; };

        source.Add(new Person());
        view.Refresh();

        Assert.Equal(4, view.Count);
        Assert.Equal(1, resets);
    }

    // ---- DeferRefresh ----------------------------------------------------------------------

    [Fact]
    public void Refresh_raises_Reset_and_PropertyChanged_for_Count()
    {
        var view = new DataGridCollectionView(new ObservableCollection<Person>(People()));
        var actions = new List<NotifyCollectionChangedAction>();
        var props = new List<string?>();
        view.CollectionChanged += (_, e) => actions.Add(e.Action);
        view.PropertyChanged += (_, e) => props.Add(e.PropertyName);

        view.Refresh();

        Assert.Equal([NotifyCollectionChangedAction.Reset], actions);
        Assert.Contains(nameof(view.Count), props);
    }

    [Fact]
    public void DeferRefresh_coalesces_multiple_refreshes_into_one_Reset()
    {
        var view = new DataGridCollectionView(new ObservableCollection<Person>(People()));
        var resets = 0;
        view.CollectionChanged += (_, e) => { if (e.Action == NotifyCollectionChangedAction.Reset) resets++; };

        using (view.DeferRefresh())
        {
            view.Refresh();
            view.Refresh();
            view.Refresh();
            Assert.Equal(0, resets);   // nothing until the scope ends
        }

        Assert.Equal(1, resets);
    }

    [Fact]
    public void Nested_DeferRefresh_scopes_refresh_only_when_the_outermost_disposes()
    {
        var view = new DataGridCollectionView(new ObservableCollection<Person>(People()));
        var resets = 0;
        view.CollectionChanged += (_, e) => { if (e.Action == NotifyCollectionChangedAction.Reset) resets++; };

        using (view.DeferRefresh())
        {
            using (view.DeferRefresh())
            {
                view.Refresh();
            }

            Assert.Equal(0, resets);
        }

        Assert.Equal(1, resets);
    }

    [Fact]
    public void Source_changes_inside_a_deferred_scope_are_coalesced_into_a_single_Reset()
    {
        var source = new ObservableCollection<Person>(People());
        var view = new DataGridCollectionView(source);
        var actions = new List<NotifyCollectionChangedAction>();
        view.CollectionChanged += (_, e) => actions.Add(e.Action);

        using (view.DeferRefresh())
        {
            source.Add(new Person { Name = "X" });
            source.Add(new Person { Name = "Y" });
            source.RemoveAt(0);
            Assert.Empty(actions);
        }

        Assert.Equal([NotifyCollectionChangedAction.Reset], actions);
        Assert.Equal(4, view.Count);
    }

    [Fact]
    public void Disposing_the_deferred_scope_twice_does_not_refresh_twice()
    {
        var view = new DataGridCollectionView(new ObservableCollection<Person>(People()));
        var resets = 0;
        view.CollectionChanged += (_, e) => { if (e.Action == NotifyCollectionChangedAction.Reset) resets++; };

        var scope = view.DeferRefresh();
        scope.Dispose();
        scope.Dispose();

        Assert.Equal(1, resets);
    }
}

#region Schema-less model + custom property source

public sealed class Column(string name, Type type)
{
    public string Name { get; } = name;
    public Type Type { get; } = type;
    public bool ReadOnly { get; init; }
}

public sealed class DynamicRow
{
    public DynamicRow(Dictionary<string, object?> values) => Values = values;

    public object? this[string name] => Values.GetValueOrDefault(name);
    internal Dictionary<string, object?> Values { get; }
}

public sealed class DynamicTable(params Column[] columns) : List<DynamicRow>
{
    public IReadOnlyList<Column> Columns { get; } = columns;

    public void Add(params object?[] cells)
    {
        var values = new Dictionary<string, object?>();
        for (var i = 0; i < columns.Length; i++)
        {
            values[columns[i].Name] = cells[i];
        }

        Add(new DynamicRow(values));
    }
}

/// Describes <see cref="DynamicRow"/> items — the shapeless case reflection cannot handle.</summary>
public sealed class DynamicTablePropertySource : IItemPropertySource
{
    public IReadOnlyList<ItemProperty>? GetProperties(Type itemType, IEnumerable? source)
    {
        if (itemType != typeof(DynamicRow) || source is not DynamicTable table)
        {
            return null;
        }

        return table.Columns.Select(c => CreateProperty(c)).ToArray();
    }

    private static ItemProperty CreateProperty(Column column)
    {
        var property = ItemProperty.Unbound(column.Name, column.Type) with
        {
            Title = column.Name,
            IsReadOnlyOverride = column.ReadOnly
        };

        property.QueryValue += (_, e) => e.Value = (e.Item as DynamicRow)?[column.Name];
        property.CommittingValue += (_, e) =>
        {
            if (column.ReadOnly || e.Item is not DynamicRow row) return;
            row.Values[column.Name] = e.Value;
            e.Accept = true;
        };

        return property;
    }
}

public sealed class DecliningPropertySource : IItemPropertySource
{
    public IReadOnlyList<ItemProperty>? GetProperties(Type itemType, IEnumerable? source) => null;
}

#endregion
