using System.Collections.ObjectModel;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Avalonia.Threading;
using KeplerGrid.Controls;
using KeplerGrid.Data;
using Xunit;

namespace KeplerGrid.Tests.Avalonia;

/// <summary>
/// Master-detail: expanding a master row hosts a nested KeplerGrid below it — the detail's own
/// columns over its own view, recursive through the nested grid's own DetailConfigurations.
/// The expansion is cancelable, the nested grids are cached across master recycling and
/// disposed on collapse or removal, and groups compose with details.
/// </summary>
public class DetailTests
{
    public class OrderLine
    {
        public string Product { get; set; } = "";
        public int Quantity { get; set; }
    }

    public class Order
    {
        public int Id { get; set; }
        public string Customer { get; set; } = "";
        public List<OrderLine> Lines { get; set; } = new();
    }

    private static ObservableCollection<Order> Orders() => new(
    [
        new Order
        {
            Id = 1,
            Customer = "Ada",
            Lines = { new OrderLine { Product = "Analytical engine", Quantity = 1 } },
        },
        new Order { Id = 2, Customer = "Grace", Lines = { new OrderLine { Product = "Compiler", Quantity = 3 } } },
        new Order { Id = 3, Customer = "Edsger", Lines = { new OrderLine { Product = "Proof", Quantity = 7 } } },
    ]);

    internal static KeplerGrid Grid(ObservableCollection<Order>? source = null)
    {
        var grid = new KeplerGrid();
        grid.Columns.Add(new Column { FieldName = "Id", Width = new GridLength(60) });
        grid.Columns.Add(new Column { FieldName = "Customer", Width = new GridLength(160) });
        grid.ItemsSource = source ?? Orders();
        return grid;
    }

    internal static Window Host(KeplerGrid grid)
    {
        var window = new Window { Width = 460, Height = 220, Content = grid };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static DetailBandContainer Band(KeplerGrid grid, object master) =>
        grid.Rows!.RealizedDetailRows.Single(b => ReferenceEquals(b.ParentItem, master));

    // ---- Expansion ------------------------------------------------------------------------------

    [AvaloniaFact]
    public void Expanding_hosts_a_nested_grid_under_the_master_row()
    {
        var grid = Grid();
        var window = Host(grid);
        var order = grid.View.OfType<Order>().First();

        var log = new List<string>();
        grid.DetailsExpanding += (_, _) => log.Add("expanding");
        grid.DetailsExpanded += (_, _) => log.Add("expanded");

        grid.ExpandDetails(order);
        Dispatcher.UIThread.RunJobs();

        Assert.True(grid.IsDetailExpanded(order));
        Assert.Equal(["expanding", "expanded"], log);

        var band = Band(grid, order);
        Assert.Same(order, band.ParentItem);
        var nested = band.ChildGrid!;
        Assert.NotNull(nested.ItemsSource);
        Assert.Single(nested.View);   // the order's single line
        var productRow = nested.Rows!.RealizedRows.Single();
        var product = productRow.Cells.Single(c => c.Column!.FieldName == "Product");
        Assert.Equal("Analytical engine", product.Content);
    }

    [AvaloniaFact]
    public void A_canceled_expanding_refuses_the_expansion()
    {
        var grid = Grid();
        var window = Host(grid);
        var order = grid.View.OfType<Order>().First();
        grid.DetailsExpanding += (_, e) => e.Cancel = true;

        grid.ExpandDetails(order);

        Assert.False(grid.IsDetailExpanded(order));
        Assert.Empty(grid.Rows!.RealizedDetailRows);
    }

    [AvaloniaFact]
    public void The_nested_grid_sorts_independently_of_the_master()
    {
        var grid = Grid();
        var window = Host(grid);
        var order = grid.View.OfType<Order>().Skip(1).First();   // Grace
        order.Lines.Add(new OrderLine { Product = "Aardvark", Quantity = 9 });

        grid.ExpandDetails(order);
        Dispatcher.UIThread.RunJobs();
        var nested = Band(grid, order).ChildGrid!;

        nested.View.SortDescriptions.Add(new SortDescription("Product", SortDirection.Ascending));
        Dispatcher.UIThread.RunJobs();

        var products = nested.View.OfType<OrderLine>().Select(l => l.Product).ToList();
        Assert.Equal(new[] { "Aardvark", "Compiler" }, products);   // the nested view sorted
        Assert.Empty(grid.View.SortDescriptions);                   // the master is untouched
    }

    [AvaloniaFact]
    public void The_lazy_hook_fires_once_per_expand()
    {
        var grid = Grid();
        grid.View.DetailDescriptions.Clear();
        var fires = 0;
        var lazy = new QueryDetailsDetailDescription("Lines");
        lazy.QueryDetails += (_, e) => { fires++; e.Details = new List<OrderLine> { new() { Product = "lazy" } }; };
        grid.View.DetailDescriptions.Add(lazy);
        grid.ShowColumnManager = true;
        var window = Host(grid);

        var order = grid.View.OfType<Order>().First();
        grid.ExpandDetails(order);
        Assert.Equal(1, fires);

        grid.CollapseDetails(order);
        grid.ExpandDetails(order);
        Assert.Equal(2, fires);
    }

    [AvaloniaFact]
    public void Two_configurations_stack_two_bands_in_order()
    {
        var grid = Grid();
        grid.ItemsSource = new ObservableCollection<TaggedRow>(
        [
            new TaggedRow
            {
                Id = 1,
                Customer = "Ada",
                Lines = { new OrderLine { Product = "engine" } },
                Tags = { "t1", "t2" },
            },
        ]);
        grid.DetailConfigurations.Add(new DetailConfiguration("Lines") { DetailHeight = 120 });
        grid.DetailConfigurations.Add(new DetailConfiguration("Tags") { DetailHeight = 90 });
        var window = Host(grid);

        var order = grid.View.OfType<TaggedRow>().First();
        grid.ExpandDetails(order);
        Dispatcher.UIThread.RunJobs();

        var bands = grid.Rows!.RealizedDetailRows.OrderBy(b => b.Index).ToList();
        Assert.Equal(2, bands.Count);
        Assert.Equal(120, bands[0].Bounds.Height);   // Lines first
        Assert.Equal(90, bands[1].Bounds.Height);    // Tags below
        Assert.True(bands[0].Index < bands[1].Index);
    }

    [AvaloniaFact]
    public void Details_nest_recursively()
    {
        var grid = Grid();
        var window = Host(grid);

        // Configure the Lines relation to carry its own nested detail: each line's Product as a
        // self-enumerable child (artificial, but proves the recursion machinery).
        var linesConfiguration = new DetailConfiguration("Lines");
        grid.DetailConfigurations.Add(linesConfiguration);
        linesConfiguration.DetailConfigurations.Add(new DetailConfiguration("Children"));

        // Wrap a line in an enumerable-of-itself? The recursion machinery is exercised through
        // the nested grid's own DetailConfigurations; here we verify the configuration graph
        // survived into the nested grid.
        var order = grid.View.OfType<Order>().First();
        grid.ExpandDetails(order);
        Dispatcher.UIThread.RunJobs();

        var nested = Band(grid, order).ChildGrid!;
        Assert.Equal("Children", nested.DetailConfigurations.Single().RelationName);

        // The nested grid's own view over OrderLines cannot expand further (OrderLine has no
        // matching description content), but the configuration chain is intact for real
        // recursive models.
        Assert.True(nested.DetailConfigurations.Count > 0);
    }

    [AvaloniaFact]
    public void Collapsing_disposes_the_nested_grid_and_raises_the_events()
    {
        var grid = Grid();
        var window = Host(grid);
        var order = grid.View.OfType<Order>().First();
        var log = new List<string>();
        grid.DetailsCollapsing += (_, _) => log.Add("collapsing");
        grid.DetailsCollapsed += (_, _) => log.Add("collapsed");

        grid.ExpandDetails(order);
        Assert.Equal(1, grid.CachedDetailGridCount);

        grid.CollapseDetails(order);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(["collapsing", "collapsed"], log);
        Assert.Equal(0, grid.CachedDetailGridCount);
        Assert.False(grid.IsDetailExpanded(order));
        Assert.Empty(grid.Rows!.RealizedDetailRows);
    }

    [AvaloniaFact]
    public void Scrolling_recycles_the_band_but_rehosts_the_same_nested_grid()
    {
        var grid = Grid();
        var window = Host(grid);
        grid.Rows!.RowHeight = 24;
        var order = grid.View.OfType<Order>().First();

        grid.ExpandDetails(order);
        Dispatcher.UIThread.RunJobs();
        var band = Band(grid, order);
        var nested = band.ChildGrid!;
        Assert.NotNull(nested);

        // Scroll far enough that the band (and its master) leave the viewport; the band shell
        // releases but the nested grid stays cached. Scrolling back re-hosts the same instance.
        // A tall fixture: more orders so the grid can scroll well past the band.
        for (var i = 100; i < 112; i++)
        {
            ((ObservableCollection<Order>)grid.ItemsSource!).Add(new Order { Id = i, Customer = $"Extra {i}" });
        }

        Dispatcher.UIThread.RunJobs();
        var rowsPresenter = grid.Rows!;
        rowsPresenter.Offset = new Vector(0, band.Index * 24 + 400);   // far below the band
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(grid.Rows!.RealizedDetailRows);

        rowsPresenter.Offset = new Vector(0, 0);
        Dispatcher.UIThread.RunJobs();
        Assert.Same(nested, Band(grid, order).ChildGrid);
    }

    [AvaloniaFact]
    public void Removing_the_master_disposes_its_nested_grid_without_the_collapse_events()
    {
        var grid = Grid();
        var window = Host(grid);
        var order = grid.View.OfType<Order>().First();
        var collapses = 0;
        grid.DetailsCollapsed += (_, _) => collapses++;

        grid.ExpandDetails(order);
        Assert.Equal(1, grid.CachedDetailGridCount);

        grid.View.Remove(order);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(0, grid.CachedDetailGridCount);   // disposed with the item
        Assert.Equal(0, collapses);                    // removal is not a collapse
        Assert.False(grid.IsDetailExpanded(order));
    }

    [AvaloniaFact]
    public void Groups_and_details_compose()
    {
        var grid = Grid();
        grid.GroupDescriptions.Add(new GroupDescription("Customer"));
        grid.ItemsSource = Orders();
        var window = Host(grid);
        Dispatcher.UIThread.RunJobs();

        // Collapsed groups hide everything; expanding the group shows masters (details closed).
        grid.View.ExpandAllGroups();
        Dispatcher.UIThread.RunJobs();
        var order = grid.View.OfType<Order>().First();
        grid.ExpandDetails(order);
        Dispatcher.UIThread.RunJobs();
        Assert.Single(grid.Rows!.RealizedDetailRows);

        // Collapsing the group hides the band; re-expanding the group restores it (same cache).
        var cityGroup = grid.View.RootGroup.Children.First();
        grid.View.CollapseGroup(cityGroup);
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(grid.Rows!.RealizedDetailRows);
        Assert.True(grid.IsDetailExpanded(order));   // expansion state persists

        grid.View.ExpandGroup(cityGroup);
        Dispatcher.UIThread.RunJobs();
        Assert.Single(grid.Rows!.RealizedDetailRows);
        Assert.NotNull(Band(grid, order).ChildGrid);
    }

    [AvaloniaFact]
    public void The_extent_grows_by_the_band_height()
    {
        var grid = Grid();
        var window = Host(grid);
        grid.DetailConfigurations.Add(new DetailConfiguration("Lines") { DetailHeight = 140 });

        var heightBefore = grid.Rows!.Extent.Height;
        grid.ExpandDetails(grid.View.OfType<Order>().First());
        Dispatcher.UIThread.RunJobs();
        var heightAfter = grid.Rows!.Extent.Height;

        Assert.Equal(heightBefore + 140, heightAfter);
    }
}

public class TaggedRow
{
    public int Id { get; set; }
    public string Customer { get; set; } = "";
    public List<DetailTests.OrderLine> Lines { get; set; } = new();
    public List<string> Tags { get; set; } = new();
}

// ---- The master-row toggle ---------------------------------------------------------------------

public class DetailToggleTests
{
    private static (KeplerGrid Grid, Window Window) Host()
    {
        var grid = DetailTests.Grid();
        var window = new Window { Width = 460, Height = 220, Content = grid };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (grid, window);
    }

    [AvaloniaFact]
    public void The_toggle_click_expands_and_collapses_without_touching_selection()
    {
        var (grid, window) = Host();
        var order = grid.View.OfType<DetailTests.Order>().First();

        // Select a DIFFERENT row first: the toggle click must not change the selection.
        grid.MoveCurrentToIndex(2);
        grid.SelectedItems.Add(grid.View[2]);
        Dispatcher.UIThread.RunJobs();

        Button ToggleOf(KeplerGrid g, object item) => g.Rows!.RealizedRows
            .Single(r => ReferenceEquals(r.Item, item))
            .GetVisualDescendants().OfType<Button>()
            .Single(b => b.Classes.Contains("kg-detail-toggle"));

        var toggle = ToggleOf(grid, order);
        Assert.True(toggle.IsVisible);

        toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.True(grid.IsDetailExpanded(order));
        Assert.Single(grid.Rows!.RealizedDetailRows);
        Assert.Single(grid.SelectedItems);   // selection untouched
        Assert.Equal(2, grid.SelectedIndex);   // currency untouched

        // The expansion recycled the master's container: re-resolve the row's toggle.
        toggle = ToggleOf(grid, order);
        toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.False(grid.IsDetailExpanded(order));
    }

    [AvaloniaFact]
    public void AllowDetailToggle_off_hides_toggles_but_keeps_the_programmatic_path()
    {
        var (grid, _) = Host();
        grid.AllowDetailToggle = false;
        Dispatcher.UIThread.RunJobs();   // the change re-realizes the rows (releasing + re-stamping the toggles)
        var order = grid.View.OfType<DetailTests.Order>().First();

        var row = grid.Rows!.RealizedRows.Single(r => ReferenceEquals(r.Item, order));
        var toggle = row.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Classes.Contains("kg-detail-toggle"));
        Assert.True(toggle is null || !toggle.IsVisible);

        grid.ExpandDetails(order);   // the programmatic path still works
        Dispatcher.UIThread.RunJobs();
        var dump = $"expanded={grid.IsDetailExpanded(order)} desc={grid.View.DetailDescriptions.Count} configs={grid.DetailConfigurations.Count} bands={grid.Rows!.RealizedDetailRows.Count}";
        if (!grid.IsDetailExpanded(order))
        {
            Assert.Fail(dump + $" | providerHasBands={(grid.Rows!.RowProvider as ViewRowProvider)?.HasDetailBands}");
        }
        Assert.Single(grid.Rows!.RealizedDetailRows);
    }

    [AvaloniaFact]
    public void A_recycled_container_reinitializes_its_toggle()
    {
        var (grid, _) = Host();
        var orders = grid.View.OfType<DetailTests.Order>().ToList();

        grid.ExpandDetails(orders[0]);
        Dispatcher.UIThread.RunJobs();

        // Scroll so row 0 leaves the viewport and its container recycles onto another item.
        var rows = grid.Rows!;
        rows.Offset = new Vector(0, 500);
        Dispatcher.UIThread.RunJobs();
        rows.Offset = new Vector(0, 0);
        Dispatcher.UIThread.RunJobs();

        var row = rows.RealizedRows.Single(r => ReferenceEquals(r.Item, orders[0]));
        var toggle = row.GetVisualDescendants().OfType<Button>().Single(b => b.Classes.Contains("kg-detail-toggle"));
        Assert.True(toggle.IsVisible);
        Assert.Equal("▼", toggle.Content);   // still expanded: the state followed the item
    }
}
