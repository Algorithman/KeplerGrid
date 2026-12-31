using System.Collections.ObjectModel;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using KeplerGrid;
using KeplerGrid.Controls;
using Xunit;

namespace KeplerGrid.Tests.Avalonia;

/// <summary>
/// Live column edits: width, visibility, position and cell-template changes relay to the
/// realized rows without rebinding the source.
/// </summary>
public class ColumnBehaviorTests
{
    private static ObservableCollection<ControlPerson> People(int count = 3) =>
        new(Enumerable.Range(1, count).Select(i => new ControlPerson { Id = i, Name = $"Person {i}", Age = 20 + i }));

    private static ObservableCollection<CellRow> CellRows(int count = 3) =>
        new(Enumerable.Range(1, count).Select(i => new CellRow { F0 = $"R{i}-0", F1 = $"R{i}-1", F2 = $"R{i}-2", F3 = $"R{i}-3" }));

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

    private static CellContainer Cell(RowContainer row, string fieldName) =>
        row.Cells.Single(c => c.Column!.FieldName == fieldName);

    // ---- Width ------------------------------------------------------------------------------

    [AvaloniaFact]
    public void A_width_change_relays_out_the_realized_cells()
    {
        var grid = GridWithColumns(new Column { FieldName = "Name" }, new Column { FieldName = "Age" });
        grid.ItemsSource = People();
        Host(grid);
        var row = grid.Rows!.RealizedRows.Single(r => r.Index == 0);
        Assert.Equal(200, Cell(row, "Name").Bounds.Width);

        grid.Columns["Name"]!.Width = new GridLength(100);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(100, Cell(row, "Name").Bounds.Width);
        Assert.Equal(300, Cell(row, "Age").Bounds.Width);
        Assert.Equal(100, Cell(row, "Age").Bounds.X);
    }

    // ---- Visibility -------------------------------------------------------------------------

    [AvaloniaFact]
    public void Visibility_toggles_remove_and_restore_cells_in_place()
    {
        var grid = GridWithColumns(new Column { FieldName = "Name" }, new Column { FieldName = "Age" });
        grid.ItemsSource = People();
        Host(grid);

        grid.Columns["Age"]!.Visible = false;
        Dispatcher.UIThread.RunJobs();

        var row = grid.Rows!.RealizedRows.Single(r => r.Index == 0);
        Assert.Single(row.Cells);
        Assert.Equal(400, Cell(row, "Name").Bounds.Width);

        grid.Columns["Age"]!.Visible = true;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(2, row.Cells.Count);
        Assert.Equal(200, Cell(row, "Age").Bounds.X);
    }

    // ---- Reordering -------------------------------------------------------------------------

    [AvaloniaFact]
    public void Setting_VisiblePosition_moves_the_column_and_its_cell()
    {
        var grid = GridWithColumns(new Column { FieldName = "Name" }, new Column { FieldName = "Age" });
        grid.ItemsSource = People();
        Host(grid);

        grid.Columns["Name"]!.VisiblePosition = 1;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(["Age", "Name"], grid.Columns.Select(c => c.FieldName));
        var row = grid.Rows!.RealizedRows.Single(r => r.Index == 0);
        Assert.Equal(0, Cell(row, "Age").Bounds.X);
        Assert.Equal(200, Cell(row, "Name").Bounds.X);

        var rowPeer = (RowContainerAutomationPeer)new KeplerGridAutomationPeer(grid).GetChildren()![0];
        Assert.Equal(["21", "Person 1"], rowPeer.GetChildren()!.Select(p => p.GetName()));
    }

    [AvaloniaFact]
    public void Reordering_within_the_viewport_keeps_the_cell_instances()
    {
        var grid = GridWithColumns(Enumerable.Range(0, 4).Select(i => new Column
        {
            FieldName = $"F{i}",
            Width = new GridLength(100),
        }).ToArray());
        grid.ItemsSource = CellRows();
        Host(grid);
        var row = grid.Rows!.RealizedRows.Single(r => r.Index == 0);
        var f0Cell = Cell(row, "F0");

        grid.Columns["F0"]!.VisiblePosition = 3;
        Dispatcher.UIThread.RunJobs();

        Assert.Same(f0Cell, Cell(row, "F0"));
        Assert.Equal(300, Cell(row, "F0").Bounds.X);
        Assert.Equal("R1-0", f0Cell.Content);
    }

    // ---- Templates --------------------------------------------------------------------------

    [AvaloniaFact]
    public void A_cell_template_change_applies_to_the_realized_cells()
    {
        var grid = GridWithColumns(new Column { FieldName = "Name" });
        grid.ItemsSource = People();
        Host(grid);
        var row = grid.Rows!.RealizedRows.Single(r => r.Index == 0);
        Assert.NotNull(Cell(row, "Name").ContentTemplate);   // the default text template

        var template = new FuncDataTemplate<string>((value, _) => new TextBlock { Text = "T:" + value });
        grid.Columns["Name"]!.CellTemplate = template;
        Dispatcher.UIThread.RunJobs();

        var cell = Cell(row, "Name");
        Assert.Same(template, cell.ContentTemplate);
        Assert.Equal("T:Person 1", cell.GetVisualDescendants().OfType<TextBlock>().Single().Text);
    }

    // ---- Column set edits -------------------------------------------------------------------

    [AvaloniaFact]
    public void Clearing_Columns_on_a_live_grid_does_not_throw_nor_autoregenerate()
    {
        var grid = GridWithColumns(new Column { FieldName = "Name" }, new Column { FieldName = "Age" });
        grid.ItemsSource = People();
        Host(grid);

        // Clearing used to re-enter the collection from within its own CollectionChanged
        // event (the refresh re-filled the now-empty grid from the item properties) — an
        // InvalidOperationException; and even without the throw, the auto-generation would
        // have resurrected every property as a column, undoing the clear.
        grid.Columns.Clear();
        Dispatcher.UIThread.RunJobs();

        Assert.Empty(grid.Columns);
        Assert.All(grid.Rows!.RealizedRows, row => Assert.Empty(row.Cells));
    }
}
