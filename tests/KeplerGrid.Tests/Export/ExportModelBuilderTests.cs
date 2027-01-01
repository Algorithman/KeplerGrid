using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using KeplerGrid;
using KeplerGrid.Data;
using KeplerGrid.Export;
using Xunit;

namespace KeplerGrid.Tests.Export;

/// <summary>
/// The pure export model builder: it walks ALL view items (grouped structure included,
/// expansion state ignored), recurses into details gated by DetailDepth, maps flattened detail
/// fields onto the master slots by field name, stamps RepeatParentData rows, filters by
/// Exportable, and tracks the model-row ranges the stat rows' formulas read. The grid is
/// never touched — the builder runs over plain inputs.
/// </summary>
public class ExportModelBuilderTests
{
    public sealed class Person
    {
        public string Name { get; set; } = "";
        public int Age { get; set; }
    }

    public class OrderLine
    {
        public string Customer { get; set; } = "";
        public string Product { get; set; } = "";
        public int Quantity { get; set; }
    }

    public class Order
    {
        public int Id { get; set; }
        public string Customer { get; set; } = "";
        public List<OrderLine> Lines { get; set; } = new();
    }

    private static (DataGridCollectionView View, ColumnCollection Columns) PeopleGrid(params Person[] people)
    {
        var view = new DataGridCollectionView(new ObservableCollection<Person>(people));
        var columns = new ColumnCollection
        {
            new Column { FieldName = "Name", Width = new GridLength(100) },
            new Column { FieldName = "Age", Width = new GridLength(60) },
        };
        foreach (var column in columns)
        {
            column.ItemProperty = view.ItemProperties[column.FieldName!];
        }

        return (view, columns);
    }

    private static ExportInputs Inputs(DataGridCollectionView view, ColumnCollection columns, GridExporterOptions? options = null,
        IReadOnlyList<DetailConfiguration>? configurations = null,
        Func<DetailConfiguration, object, DataGridCollectionView>? detailViews = null) => new(
        view,
        columns,
        Array.Empty<StatCellConfiguration>(),
        Flatten: false,
        configurations ?? Array.Empty<DetailConfiguration>(),
        DetailConfigurationSelector: null,
        detailViews ?? ((_, _) => new DataGridCollectionView(Array.Empty<object>())),
        options ?? new GridExporterOptions());

    private static List<ExportRow> Build(ExportInputs inputs)
    {
        var builder = new ExportModelBuilder(inputs);
        return builder.Build().Rows;
    }

    // ---- The flat walk ---------------------------------------------------------------------------

    [Fact]
    public void A_flat_export_yields_the_header_and_one_row_per_item_in_view_order()
    {
        var (view, columns) = PeopleGrid(
            new Person { Name = "Anna", Age = 30 },
            new Person { Name = "Bob", Age = 40 });

        var rows = Build(Inputs(view, columns, new GridExporterOptions()));

        Assert.Equal(3, rows.Count);
        Assert.IsType<ExportHeaderRow>(rows[0]);
        var data = rows.OfType<ExportDataRow>().ToList();
        Assert.Equal(2, data.Count);
        Assert.All(data, r => Assert.Equal(0, r.DetailLevel));
        Assert.Equal("Anna", data[0].Values[0]);
        Assert.Equal(40, data[1].Values[1]);
    }

    [Fact]
    public void Header_rows_show_titles_by_default_and_field_names_on_option()
    {
        var (view, columns) = PeopleGrid(new Person { Name = "Anna", Age = 30 });
        columns["Name"]!.Title = "Person";

        var titled = Build(Inputs(view, columns, new GridExporterOptions()));
        var headerRow = Assert.IsType<ExportHeaderRow>(titled[0]);
        Assert.Equal(["Person", "Age"], headerRow.Columns.Select(c => c.Title));

        var byField = Build(Inputs(view, columns, new GridExporterOptions { UseFieldNamesInHeader = true }));
        var fieldRow = Assert.IsType<ExportHeaderRow>(byField[0]);
        Assert.Equal(["Name", "Age"], fieldRow.Columns.Select(c => c.Title));
    }

    [Fact]
    public void Non_exportable_columns_are_dropped_and_their_slots_collapse()
    {
        var (view, columns) = PeopleGrid(
            new Person { Name = "Anna", Age = 30 },
            new Person { Name = "Bob", Age = 40 });
        columns["Age"]!.Exportable = false;

        var rows = Build(Inputs(view, columns, new GridExporterOptions()));

        var header = Assert.IsType<ExportHeaderRow>(rows[0]);
        Assert.Single(header.Columns);   // Age gone
        var data = rows.OfType<ExportDataRow>().First();
        Assert.Single(data.Values);   // the slot registry sized to the export's own columns
        Assert.Equal("Anna", data.Values[0]);
    }

    // ---- Details ---------------------------------------------------------------------------------

    private static (DataGridCollectionView View, ColumnCollection Columns, DetailConfiguration Configuration, Func<DetailConfiguration, object, DataGridCollectionView> DetailViews) OrdersFixture(
        GridExporterOptions? options = null)
    {
        var order1 = new Order
        {
            Id = 1,
            Customer = "Ada",
            Lines = { new OrderLine { Customer = "Ada", Product = "Engine", Quantity = 1 } },
        };
        var order2 = new Order { Id = 2, Customer = "Grace", Lines = { new OrderLine { Customer = "Grace", Product = "Compiler", Quantity = 3 } } };
        var view = new DataGridCollectionView(new ObservableCollection<Order>([order1, order2]));
        var columns = new ColumnCollection
        {
            new Column { FieldName = "Id", Width = new GridLength(60) },
            new Column { FieldName = "Customer", Width = new GridLength(160) },
        };
        foreach (var column in columns)
        {
            column.ItemProperty = view.ItemProperties[column.FieldName!];
        }

        var configuration = new DetailConfiguration("Lines") { DetailHeight = 120 };
        configuration.Columns.Add(new Column { FieldName = "Product", Width = new GridLength(200) });
        configuration.Columns.Add(new Column { FieldName = "Quantity", Width = new GridLength(90) });

        var views = new Dictionary<object, DataGridCollectionView>();
        return (view, columns, configuration, (config, item) =>
            views.TryGetValue(item, out var v)
                ? v
                : views[item] = new DataGridCollectionView(((Order)item).Lines));
    }

    [Fact]
    public void DetailDepth_zero_exports_the_masters_alone()
    {
        var (view, columns, configuration, detailViews) = OrdersFixture();

        var rows = Build(Inputs(view, columns, new GridExporterOptions { DetailDepth = 0 }, [configuration], detailViews));

        Assert.Equal(3, rows.Count);   // header + 2 masters
        Assert.DoesNotContain(rows, r => r is ExportDataRow { DetailLevel: 1 });
    }

    [Fact]
    public void Detail_rows_follow_their_master_at_appended_slots()
    {
        var (view, columns, configuration, detailViews) = OrdersFixture();

        var rows = Build(Inputs(view, columns, new GridExporterOptions { DetailDepth = 1 }, [configuration], detailViews));

        var data = rows.OfType<ExportDataRow>().ToList();
        Assert.Equal(4, data.Count);   // 2 masters + 2 lines
        Assert.Equal(1, data[1].DetailLevel);
        Assert.Same(((Order)view[0]).Lines[0], data[1].Item);   // directly after its master
        Assert.Equal("Engine", data[1].Values[2]);   // Product at the appended slot 2
        Assert.Equal(1, data[1].Values[3]);   // Quantity at slot 3
        Assert.Null(data[1].ParentValues);   // RepeatParentData off
    }

    [Fact]
    public void Repeat_parent_data_stamps_the_master_values_into_detail_rows()
    {
        var (view, columns, configuration, detailViews) = OrdersFixture();

        var rows = Build(Inputs(view, columns, new GridExporterOptions { DetailDepth = 1, RepeatParentData = true }, [configuration], detailViews));

        var detail = rows.OfType<ExportDataRow>().First(r => r.DetailLevel == 1);
        Assert.Equal(1, detail.Values[0]);   // the master's Id re-emitted
        Assert.Equal("Ada", detail.Values[1]);
        Assert.NotNull(detail.ParentValues);
    }

    [Fact]
    public void An_export_never_mutates_the_configurations_columns()
    {
        var (view, columns, configuration, detailViews) = OrdersFixture();
        var before = configuration.Columns.Select(c => (c.FieldName, c.Title, c.Exportable)).ToList();

        Build(Inputs(view, columns, new GridExporterOptions { DetailDepth = 1 }, [configuration], detailViews));

        Assert.Equal(before, configuration.Columns.Select(c => (c.FieldName, c.Title, c.Exportable)));
    }

    // ---- The flattened mapping ---------------------------------------------------------------------

    [Fact]
    public void Flatten_mode_maps_detail_fields_onto_the_master_slots_by_field_name()
    {
        var (view, columns, configuration, detailViews) = OrdersFixture();
        // Customer exists on both: the line's Customer lands under the master's Customer column;
        // Product/Quantity are unmapped and drop.

        var rows = Build(new ExportInputs(
            view, columns, Array.Empty<StatCellConfiguration>(), Flatten: true, [configuration], null, detailViews,
            new GridExporterOptions { DetailDepth = 1 }));

        var detail = rows.OfType<ExportDataRow>().First(r => r.DetailLevel == 1);
        Assert.Equal("Ada", detail.Values[1]);   // the line's Customer under the master Customer slot
        Assert.DoesNotContain(detail.Values, v => v as string == "Engine");   // Product unmapped: dropped
    }

    [Fact]
    public void Flatten_orders_children_by_the_master_sort()
    {
        var order = new Order
        {
            Id = 1,
            Customer = "Ada",
            Lines =
            {
                new OrderLine { Customer = "Ada", Product = "Zeppelin", Quantity = 1 },
                new OrderLine { Customer = "Ada", Product = "Aardvark", Quantity = 2 },
            },
        };
        var view = new DataGridCollectionView(new ObservableCollection<Order>([order]));
        var columns = new ColumnCollection { new Column { FieldName = "Id", Width = new GridLength(60) } };
        columns["Id"]!.ItemProperty = view.ItemProperties["Id"];
        var configuration = new DetailConfiguration("Lines");
        view.SortDescriptions.Add(new SortDescription("Product", SortDirection.Ascending));   // the master sorts by Product

        var rows = Build(new ExportInputs(
            view, columns, Array.Empty<StatCellConfiguration>(), Flatten: true, [configuration], null,
            (_, item) => new DataGridCollectionView(((Order)item).Lines),
            new GridExporterOptions { DetailDepth = 1 }));

        var products = rows.OfType<ExportDataRow>()
            .Where(r => r.DetailLevel == 1)
            .Select(r => ((OrderLine)r.Item!).Product)
            .ToArray();
        Assert.Equal(["Aardvark", "Zeppelin"], products);   // the master sort re-orders the children statelessly
    }

    // ---- Groups ----------------------------------------------------------------------------------

    private static (DataGridCollectionView View, ColumnCollection Columns) CitiesGrid()
    {
        var people = new ObservableCollection<Person>
        {
            new() { Name = "Anna", Age = 30 },
            new() { Name = "Bob", Age = 30 },
            new() { Name = "Chen", Age = 40 },
        };
        var view = new DataGridCollectionView(people);
        var columns = new ColumnCollection { new Column { FieldName = "Name", Width = new GridLength(100) } };
        columns["Name"]!.ItemProperty = view.ItemProperties["Name"];
        view.GroupDescriptions.Add(new GroupDescription("Age") { InitiallyExpanded = true });
        return (view, columns);
    }

    [Fact]
    public void Grouped_exports_contain_every_member_despite_collapsed_groups()
    {
        var (view, columns) = CitiesGrid();
        var group = view.RootGroup.Children.First();
        view.CollapseGroup(group);   // collapsed: the on-screen walk shows only its header

        var rows = Build(Inputs(view, columns, new GridExporterOptions()));

        Assert.Equal(2, rows.OfType<ExportGroupHeaderRow>().Count());   // ages 30 and 40
        Assert.Equal(3, rows.OfType<ExportDataRow>().Count());   // all members exported
    }

    [Fact]
    public void Group_headers_carry_title_key_and_count()
    {
        var (view, columns) = CitiesGrid();

        var rows = Build(Inputs(view, columns, new GridExporterOptions()));

        Assert.Equal(2, rows.OfType<ExportGroupHeaderRow>().Count());   // two age groups
        var first = rows.OfType<ExportGroupHeaderRow>().First();
        Assert.Equal("Age", first.Title);
        Assert.Equal(2, first.ItemCount);   // Anna and Bob share age 30
    }
}
