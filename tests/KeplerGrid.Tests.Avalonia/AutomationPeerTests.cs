using System.Collections.ObjectModel;
using System.Linq;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using KeplerGrid;
using KeplerGrid.Controls;
using Xunit;

namespace KeplerGrid.Tests.Avalonia;

public class AutomationPeerTests
{
    private static ObservableCollection<ControlPerson> People(int count = 3) =>
        new(Enumerable.Range(1, count).Select(i => new ControlPerson { Id = i, Name = $"Person {i}", Age = 20 + i }));

    // ---- Value pattern ---------------------------------------------------------------------------

    [AvaloniaFact]
    public void A_cell_peer_exposes_its_value_and_whether_it_can_be_edited()
    {
        var grid = GridWithColumns(new Column { FieldName = "Name", Width = new GridLength(150) }, new Column { FieldName = "Age", Width = new GridLength(100) });
        grid.ItemsSource = People(2);
        Host(grid);

        var name = new CellContainerAutomationPeer(grid.Rows!.CellAt(0, 0)!);

        Assert.Same(name, name.GetProvider<IValueProvider>());
        Assert.Equal("Person 1", name.Value);
        Assert.Equal("Person 1", name.GetName());
        Assert.False(name.IsReadOnly);

        grid.Columns["Name"]!.ReadOnly = true;
        Dispatcher.UIThread.RunJobs();
        Assert.True(name.IsReadOnly);
    }

    [AvaloniaFact]
    public void A_cell_peer_shows_the_buffer_while_the_cell_edits()
    {
        var grid = GridWithColumns(new Column { FieldName = "Name", Width = new GridLength(150) });
        grid.NavigationBehavior = NavigationBehavior.CellOnly;
        grid.ItemsSource = People(1);
        Host(grid);
        grid.MoveCurrentToIndex(0, 0);
        grid.BeginEdit();
        var peer = new CellContainerAutomationPeer(grid.Rows!.CellAt(0, 0)!);

        Assert.Equal("Person 1", peer.Value);   // the buffer, not the item's type name (the template's data context)
    }

    [AvaloniaFact]
    public void A_cell_peer_writes_its_value_through_the_grids_edit_path()
    {
        var grid = GridWithColumns(new Column { FieldName = "Name", Width = new GridLength(150) }, new Column { FieldName = "Age", Width = new GridLength(100) });
        grid.ItemsSource = People(1);
        Host(grid);
        var age = new CellContainerAutomationPeer(grid.Rows!.CellAt(0, 1)!);

        age.SetValue("42");

        Assert.Equal(42, ((ControlPerson)grid.View[0]).Age);   // the string became the property's type
        Assert.False(grid.IsEditingRow);
        Assert.Equal("42", age.Value);
    }

    [AvaloniaFact]
    public void The_insertion_row_peer_names_it_for_screen_readers()
    {
        var grid = GridWithColumns(new Column { FieldName = "Name", Width = new GridLength(150) });
        grid.ShowInsertionRow = true;
        grid.ItemsSource = People(2);
        Host(grid);
        var ghost = grid.Rows!.RealizedRows.Single(r => r.IsInsertionRow);

        Assert.Equal("New item row", new RowContainerAutomationPeer(ghost).GetName());
    }

    [AvaloniaFact]
    public void A_read_only_cell_peer_refuses_writes()
    {
        var grid = GridWithColumns(new Column { FieldName = "Name", Width = new GridLength(150), ReadOnly = true });
        grid.ItemsSource = People(1);
        Host(grid);

        Assert.Throws<InvalidOperationException>(() => new CellContainerAutomationPeer(grid.Rows!.CellAt(0, 0)!).SetValue("x"));
        Assert.Equal("Person 1", ((ControlPerson)grid.View[0]).Name);
    }

    private static KeplerGrid GridWithColumns(params Column[] columns)
    {
        var grid = new KeplerGrid();
        foreach (var column in columns)
        {
            grid.Columns.Add(column);
        }
        return grid;
    }

    private static void Host(KeplerGrid grid, double width = 400, double height = 120)
    {
        var window = new Window { Width = width, Height = height, Content = grid };
        window.Show();
        Dispatcher.UIThread.RunJobs();
    }

    private static KeplerGridAutomationPeer Peer(KeplerGrid grid) => new(grid);

    private static string[] ChildNames(KeplerGridAutomationPeer peer) =>
        peer.GetChildren()!.Select(p => p.GetName()!).ToArray();

    // ---- Tree structure ----------------------------------------------------------------------

    [AvaloniaFact]
    public void The_grid_peer_exposes_the_realized_rows_as_its_children()
    {
        var grid = GridWithColumns(new Column { FieldName = "Name" }, new Column { FieldName = "Age" });
        grid.ItemsSource = People();
        Host(grid);

        var children = Peer(grid).GetChildren()!;

        Assert.Equal(3, children.Count);
        Assert.All(children, p => Assert.IsType<RowContainerAutomationPeer>(p));
        Assert.Equal(["Person 1", "Person 2", "Person 3"], ChildNames(Peer(grid)));
    }

    [AvaloniaFact]
    public void The_grid_peer_reports_itself_as_a_data_grid()
    {
        var peer = Peer(new KeplerGrid());

        Assert.Equal("KeplerGrid", peer.GetClassName());
        Assert.Equal(AutomationControlType.DataGrid, peer.GetAutomationControlType());
    }

    [AvaloniaFact]
    public void A_row_peer_is_a_named_data_item()
    {
        var grid = GridWithColumns(new Column { FieldName = "Name" }, new Column { FieldName = "Age" });
        grid.ItemsSource = People();
        Host(grid);

        var rowPeer = (RowContainerAutomationPeer)Peer(grid).GetChildren()![0];

        Assert.Equal("KeplerGridRow", rowPeer.GetClassName());
        Assert.Equal(AutomationControlType.DataItem, rowPeer.GetAutomationControlType());
        Assert.True(rowPeer.IsContentElement());
        Assert.Equal("Person 1", rowPeer.GetName());
    }

    [AvaloniaFact]
    public void A_row_peer_exposes_its_cells_in_display_order()
    {
        var grid = GridWithColumns(new Column { FieldName = "Name" }, new Column { FieldName = "Age" });
        grid.ItemsSource = People();
        Host(grid);

        var rowPeer = (RowContainerAutomationPeer)Peer(grid).GetChildren()![0];
        var cells = rowPeer.GetChildren()!;

        Assert.Equal(2, cells.Count);
        Assert.All(cells, p => Assert.IsType<CellContainerAutomationPeer>(p));
        Assert.Equal(["Person 1", "21"], cells.Select(p => p.GetName()));
        Assert.Equal("KeplerGridCell", cells[0].GetClassName());
        Assert.Equal(AutomationControlType.Custom, cells[0].GetAutomationControlType());
        Assert.True(cells[0].IsContentElement());
    }

    [AvaloniaFact]
    public void Hidden_columns_do_not_appear_in_the_automation_tree()
    {
        var grid = GridWithColumns(new Column { FieldName = "Name" }, new Column { FieldName = "Age", Visible = false });
        grid.ItemsSource = People();
        Host(grid);

        var rowPeer = (RowContainerAutomationPeer)Peer(grid).GetChildren()![0];

        Assert.Single(rowPeer.GetChildren()!);
        Assert.Equal("Person 1", rowPeer.GetName());
    }

    // ---- Virtualization ----------------------------------------------------------------------

    [AvaloniaFact]
    public void Only_realized_rows_and_cells_are_in_the_tree()
    {
        var grid = GridWithColumns(new Column { FieldName = "Name" }, new Column { FieldName = "Age" });
        grid.ItemsSource = People(20);
        Host(grid);

        var peer = Peer(grid);

        Assert.Equal(4, peer.GetChildren()!.Count);                       // rows area: 120 - 26 header → ceil(94/24)
        var rowPeer = (RowContainerAutomationPeer)peer.GetChildren()![0];
        Assert.Equal(2, rowPeer.GetChildren()!.Count);                    // visible columns only
        Assert.Equal("Person 1", rowPeer.GetName());
    }

    [AvaloniaFact]
    public void Scrolling_updates_the_peer_names_to_the_current_items()
    {
        var grid = GridWithColumns(new Column { FieldName = "Name" }, new Column { FieldName = "Age" });
        grid.ItemsSource = People(20);
        Host(grid);
        var peer = Peer(grid);

        grid.Rows!.Offset = new Vector(0, 240);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(
            Enumerable.Range(11, 4).Select(i => $"Person {i}"),
            ChildNames(peer));
    }
}
