using System.Collections.ObjectModel;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using KeplerGrid.Controls;
using KeplerGrid.Data;
using Xunit;

namespace KeplerGrid.Tests.Avalonia;

/// <summary>
/// Flattened tree mode: each expanded master's children render as inline rows in the master's
/// rows surface instead of nested grids in bands. A detail row belongs to its relation — its
/// view index is -1, so it never selects, never edits, never matches a search, and carries no
/// detail toggle (the relation resolves by name regardless of item type; stamping it would put
/// an expandable ▶ on every child row). M1 scope: geometry — detail cells are still blank until
/// their columns map onto the master layout (M2).
/// </summary>
public class FlattenDetailTests
{
    public class OrderLine
    {
        public string Customer { get; set; } = "";   // denormalized: the field maps onto the master's Customer column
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
            Lines = { new OrderLine { Customer = "Ada", Product = "Analytical engine", Quantity = 1 } },
        },
        new Order { Id = 2, Customer = "Grace", Lines = { new OrderLine { Customer = "Grace", Product = "Compiler", Quantity = 3 } } },
        new Order { Id = 3, Customer = "Edsger", Lines = { new OrderLine { Customer = "Edsger", Product = "Proof", Quantity = 7 } } },
    ]);

    private static KeplerGrid Grid(ObservableCollection<Order>? source = null)
    {
        var grid = new KeplerGrid { MasterDetailLayout = MasterDetailLayoutMode.Flatten };
        grid.Columns.Add(new Column { FieldName = "Id", Width = new GridLength(60) });
        grid.Columns.Add(new Column { FieldName = "Customer", Width = new GridLength(160) });
        grid.ItemsSource = source ?? Orders();
        return grid;
    }

    private static Window Host(KeplerGrid grid)
    {
        var window = new Window { Width = 460, Height = 320, Content = grid };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static RowContainer? RowOf(KeplerGrid grid, object item) =>
        grid.Rows!.RealizedRows.FirstOrDefault(r => ReferenceEquals(r.Item, item));

    // ---- The walk -------------------------------------------------------------------------------

    [AvaloniaFact]
    public void Expanding_in_flatten_mode_realizes_detail_item_rows_not_bands()
    {
        var grid = Grid();
        var window = Host(grid);
        var order = grid.View.OfType<Order>().First();

        grid.ExpandDetails(order);
        Dispatcher.UIThread.RunJobs();

        Assert.Empty(grid.Rows!.RealizedDetailRows);   // no band: the child renders inline
        var childRow = RowOf(grid, order.Lines[0]);
        Assert.NotNull(childRow);
        Assert.Equal(1, childRow!.Index);   // immediately after the master's visual row
        Assert.Equal(-1, childRow.ItemIndex);   // a relation item has no view index
        Assert.Equal(RowKind.DetailItem, childRow.Kind);
    }

    [AvaloniaFact]
    public void Detail_cells_paint_the_configuration_columns_at_master_positions()
    {
        var grid = Grid();
        var window = Host(grid);
        var order = grid.View.OfType<Order>().First();

        grid.ExpandDetails(order);
        Dispatcher.UIThread.RunJobs();

        // The auto-created detail columns (Customer, Product, Quantity from the child schema)
        // map onto the master's columns by field name: the child's Customer cell paints the
        // child's value in the master Customer column's slot; Id has no counterpart and its
        // strip stays empty (no cell at all).
        var childRow = RowOf(grid, order.Lines[0])!;
        var customerCell = childRow.Cells.Single(c => c.Column!.FieldName == "Customer");
        Assert.Equal("Ada", customerCell.Content);
        var masterRow = RowOf(grid, order)!;
        var masterCustomerCell = masterRow.Cells.Single(c => c.Column!.FieldName == "Customer");
        Assert.Equal(masterCustomerCell.Bounds.X, customerCell.Bounds.X);
        Assert.DoesNotContain(childRow.Cells, c => c.Column!.FieldName == "Id");
    }

    [AvaloniaFact]
    public void Sorting_the_relation_reorders_the_flatten_walk()
    {
        var grid = Grid();
        var window = Host(grid);
        var order = grid.View.OfType<Order>().First();
        order.Lines.Add(new OrderLine { Customer = "Ada", Product = "Aardvark", Quantity = 9 });

        var configuration = grid.DetailConfigurations["Lines"]!;
        configuration.SortDescriptions.Add(new SortDescription("Product", SortDirection.Ascending));
        grid.ExpandDetails(order);
        Dispatcher.UIThread.RunJobs();

        var products = grid.Rows!.RealizedRows
            .Where(r => r.Kind == RowKind.DetailItem)
            .Select(r => ((OrderLine)r.Item!).Product)
            .ToArray();
        Assert.Equal(["Aardvark", "Analytical engine"], products);   // the relation's sort orders the walk
    }

    [AvaloniaFact]
    public void Detail_rows_hide_the_detail_toggle()
    {
        var grid = Grid();
        var window = Host(grid);
        var order = grid.View.OfType<Order>().First();

        grid.ExpandDetails(order);
        Dispatcher.UIThread.RunJobs();

        var childRow = RowOf(grid, order.Lines[0])!;
        var toggles = childRow.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("kg-detail-toggle")).ToList();
        Assert.Single(toggles);
        Assert.False(toggles[0].IsVisible);   // no expandable ▶ on a child row
    }

    [AvaloniaFact]
    public void Collapse_removes_the_inline_rows_and_disposes_the_child_view()
    {
        var grid = Grid();
        var window = Host(grid);
        var order = grid.View.OfType<Order>().First();

        grid.ExpandDetails(order);
        Dispatcher.UIThread.RunJobs();
        Assert.NotNull(RowOf(grid, order.Lines[0]));

        grid.CollapseDetails(order);
        Dispatcher.UIThread.RunJobs();

        Assert.Null(RowOf(grid, order.Lines[0]));   // the inline rows are gone
        Assert.Equal(3, grid.Rows!.RealizedRows.Count);   // the masters alone remain
    }

    [AvaloniaFact]
    public void QueryDetails_fires_once_per_expansion_not_per_rebuild()
    {
        var grid = Grid();
        grid.View.DetailDescriptions.Clear();
        var fires = 0;
        List<OrderLine>? details = null;
        var lazy = new QueryDetailsDetailDescription("Lines");
        lazy.QueryDetails += (_, e) =>
        {
            fires++;
            details = new List<OrderLine> { new() { Product = "lazy" } };
            e.Details = details;
        };
        grid.View.DetailDescriptions.Add(lazy);
        var window = Host(grid);

        var order = grid.View.OfType<Order>().First();
        grid.ExpandDetails(order);
        Assert.Equal(1, fires);

        Dispatcher.UIThread.RunJobs();
        Dispatcher.UIThread.RunJobs();   // layout passes must not re-fire the hook

        Assert.Equal(1, fires);
        Assert.NotNull(RowOf(grid, details![0]));   // the child row realized from the fetched details
    }

    // ---- The index-space conventions -------------------------------------------------------------

    [AvaloniaFact]
    public void Down_from_a_master_walks_onto_its_first_detail_row()
    {
        var grid = Grid();
        var window = Host(grid);
        var orders = grid.View.OfType<Order>().ToList();
        grid.ExpandDetails(orders[0]);
        grid.ExpandDetails(orders[1]);
        grid.Focus();
        grid.MoveCurrentToIndex(0);
        Dispatcher.UIThread.RunJobs();

        window.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.None, null);
        Dispatcher.UIThread.RunJobs();

        // The currency walks onto the child row; the view-space currency snaps
        // to the owning master; the selection is untouched (detail-row selection is deferred).
        Assert.Same(orders[0], grid.CurrentItem);
        Assert.Equal(1, grid.Rows!.Current?.Row);   // the visual frame rides the first child
        Assert.Empty(grid.SelectedItems);

        window.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.None, null);
        Dispatcher.UIThread.RunJobs();
        Assert.Same(orders[1], grid.CurrentItem);   // past the child: the next master
        Assert.Equal(2, grid.Rows!.Current?.Row);

        window.KeyPress(Key.Up, RawInputModifiers.None, PhysicalKey.None, null);
        Dispatcher.UIThread.RunJobs();
        Assert.Same(orders[0], grid.CurrentItem);   // Up from master 1 reaches its predecessor's child
        Assert.Equal(1, grid.Rows!.Current?.Row);
    }

    [AvaloniaFact]
    public void Shift_down_skips_detail_rows()
    {
        var grid = Grid();
        var window = Host(grid);
        var orders = grid.View.OfType<Order>().ToList();
        grid.ExpandDetails(orders[0]);
        grid.ExpandDetails(orders[1]);
        grid.Focus();
        grid.MoveCurrentToIndex(0);
        grid.SelectedItems.Add(grid.View[0]);
        Dispatcher.UIThread.RunJobs();

        window.KeyPress(Key.Down, RawInputModifiers.Shift, PhysicalKey.None, null);
        Dispatcher.UIThread.RunJobs();

        Assert.Same(orders[1], grid.CurrentItem);   // shift skips the children — master-space
        Assert.Single(grid.SelectedItems);   // (a shift with no anchor moves the selection, the established semantics)
        Assert.Same(orders[1], grid.SelectedItems[0]);
        Assert.Equal(2, grid.Rows!.Current?.Row);   // the visual current landed on master 1, not the child
    }

    [AvaloniaFact]
    public void Clicking_a_detail_row_moves_the_visual_currency_without_selecting()
    {
        var grid = Grid();
        var window = Host(grid);
        var orders = grid.View.OfType<Order>().ToList();
        grid.ExpandDetails(orders[0]);
        grid.SelectedItems.Add(grid.View[2]);
        Dispatcher.UIThread.RunJobs();

        var childRow = RowOf(grid, orders[0].Lines[0])!;
        var point = childRow.TranslatePoint(new Point(childRow.Bounds.Width / 2, childRow.Bounds.Height / 2), window)!.Value;
        window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.Same(orders[0], grid.CurrentItem);   // the owner is the view-space current
        Assert.Equal(1, grid.Rows!.Current?.Row);   // the visual frame rides the clicked child
        Assert.Single(grid.SelectedItems);   // selection untouched
        Assert.Same(grid.View[2], grid.SelectedItems[0]);
    }

    // ---- The mode switch ------------------------------------------------------------------------

    [AvaloniaFact]
    public void Switching_back_to_nested_hosts_bands_again()
    {
        var grid = Grid();
        var window = Host(grid);
        var order = grid.View.OfType<Order>().First();
        grid.ExpandDetails(order);
        Dispatcher.UIThread.RunJobs();
        Assert.NotNull(RowOf(grid, order.Lines[0]));

        grid.MasterDetailLayout = MasterDetailLayoutMode.Nested;
        Dispatcher.UIThread.RunJobs();

        Assert.Null(RowOf(grid, order.Lines[0]));   // the inline rows are gone
        Assert.Single(grid.Rows!.RealizedDetailRows);   // the band is back
    }

    [AvaloniaFact]
    public void Switching_modes_reseeds_the_other_caches_and_keeps_expansion()
    {
        var grid = new KeplerGrid { MasterDetailLayout = MasterDetailLayoutMode.Nested };   // start nested
        grid.Columns.Add(new Column { FieldName = "Id", Width = new GridLength(60) });
        grid.Columns.Add(new Column { FieldName = "Customer", Width = new GridLength(160) });
        grid.ItemsSource = Orders();
        var window = Host(grid);
        var order = grid.View.OfType<Order>().First();

        grid.ExpandDetails(order);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(1, grid.CachedDetailGridCount);   // the nested side cached

        grid.MasterDetailLayout = MasterDetailLayoutMode.Flatten;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(0, grid.CachedDetailGridCount);   // the nested grids went away with the mode
        Assert.True(grid.IsDetailExpanded(order));   // the expansion state survived
        Assert.NotNull(RowOf(grid, order.Lines[0]));   // the flattened child realized

        grid.MasterDetailLayout = MasterDetailLayoutMode.Nested;
        Dispatcher.UIThread.RunJobs();

        Assert.Single(grid.Rows!.RealizedDetailRows);
        Assert.Equal(1, grid.CachedDetailGridCount);   // re-ensured for the still-expanded item
    }

    [AvaloniaFact]
    public void Detail_rows_indent_one_step_past_their_master()
    {
        var grid = Grid();
        var window = Host(grid);
        var order = grid.View.OfType<Order>().First();

        grid.ExpandDetails(order);
        Dispatcher.UIThread.RunJobs();

        var masterRow = RowOf(grid, order)!;
        var childRow = RowOf(grid, order.Lines[0])!;
        var masterPadding = masterRow.Cells.Single(c => c.Column!.FieldName == "Id").Padding.Left;   // the master's leftmost cell carries the toggle indent
        var childPadding = childRow.Cells.Single(c => c.Column!.FieldName == "Customer").Padding.Left;   // the child's leftmost (Id is unmapped) carries the step indent
        Assert.Equal(RowContainer.DetailToggleIndent, masterPadding);
        Assert.Equal(RowContainer.DetailToggleIndent, childPadding);
        Assert.True(childRow.IsDetailItem);
        Assert.False(masterRow.IsDetailItem);
    }
}
