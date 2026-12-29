using System.Collections.ObjectModel;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using KeplerGrid;
using KeplerGrid.Controls;
using Xunit;

namespace KeplerGrid.Tests.Avalonia;

/// <summary>
/// The column manager row: the bar appears only when enabled, opens the list of all columns in
/// display order, row clicks toggle visibility, and vertical row drags reorder.
/// </summary>
public class ColumnManagerTests
{
    private static ObservableCollection<CellRow> CellRows(int count = 3) =>
        new(Enumerable.Range(1, count).Select(i => new CellRow { F0 = $"R{i}-0", F1 = $"R{i}-1", F2 = $"R{i}-2", F3 = $"R{i}-3" }));

    private static KeplerGrid GridWithColumns(params Column[] columns)
    {
        var grid = new KeplerGrid { ShowColumnManager = true };
        foreach (var column in columns)
        {
            grid.Columns.Add(column);
        }
        return grid;
    }

    private static Window Host(KeplerGrid grid)
    {
        var window = new Window { Width = 400, Height = 160, Content = grid };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static string[] Order(KeplerGrid grid) => grid.Columns.Select(c => c.FieldName!).ToArray();

    /// <summary>The window point at the center of manager row <paramref name="rowIndex"/> (-1 is the bar).</summary>
    private static Point RowPoint(KeplerGrid grid, Window window, int rowIndex)
    {
        var manager = grid.ColumnManager!;
        var y = rowIndex < 0
            ? ColumnManagerPanel.BarHeight / 2
            : ColumnManagerPanel.BarHeight + rowIndex * ColumnManagerPanel.RowHeight + ColumnManagerPanel.RowHeight / 2;
        return manager.TranslatePoint(new Point(30, y), window)!.Value;
    }

    private static void Click(KeplerGrid grid, Window window, int rowIndex)
    {
        var point = RowPoint(grid, window, rowIndex);
        window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    private static void DragRow(KeplerGrid grid, Window window, int rowIndex, double targetY)
    {
        var start = RowPoint(grid, window, rowIndex);
        window.MouseDown(start, MouseButton.Left, RawInputModifiers.None);
        window.MouseMove(new Point(start.X, targetY), RawInputModifiers.None);
        window.MouseUp(new Point(start.X, targetY), MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void The_manager_bar_appears_only_when_enabled()
    {
        var grid = GridWithColumns(new Column { FieldName = "Name" }, new Column { FieldName = "Age" });
        grid.ShowColumnManager = false;
        Host(grid);

        Assert.False(grid.ColumnManager!.IsVisible);

        grid.ShowColumnManager = true;
        Dispatcher.UIThread.RunJobs();

        Assert.True(grid.ColumnManager.IsVisible);
    }

    [AvaloniaFact]
    public void Clicking_the_bar_toggles_the_column_list()
    {
        var grid = GridWithColumns(new Column { FieldName = "Name" }, new Column { FieldName = "Age" }, new Column { FieldName = "Id" });
        var window = Host(grid);

        Click(grid, window, rowIndex: -1);   // the bar

        Assert.True(grid.ColumnManager!.IsOpen);
        Assert.Equal(3, grid.ColumnManager.ListedColumns.Count);

        Click(grid, window, rowIndex: -1);

        Assert.False(grid.ColumnManager.IsOpen);
    }

    [AvaloniaFact]
    public void The_list_lists_all_columns_in_display_order()
    {
        var grid = GridWithColumns(new Column { FieldName = "Name" }, new Column { FieldName = "Age", Visible = false }, new Column { FieldName = "Id" });
        var window = Host(grid);

        Click(grid, window, rowIndex: -1);

        Assert.Equal(["Name", "Age", "Id"], grid.ColumnManager!.ListedColumns.Select(c => c.FieldName));
    }

    [AvaloniaFact]
    public void Clicking_a_row_toggles_column_visibility()
    {
        var grid = GridWithColumns(new Column { FieldName = "Name" }, new Column { FieldName = "Age" }, new Column { FieldName = "Id" });
        grid.ItemsSource = CellRows();
        var window = Host(grid);
        Click(grid, window, rowIndex: -1);   // open the list

        Click(grid, window, rowIndex: 1);    // the Age row

        Assert.False(grid.Columns["Age"]!.Visible);
        var row = grid.Rows!.RealizedRows.Single(r => r.Index == 0);
        Assert.Equal(2, row.Cells.Count);    // Name and Id remain

        Click(grid, window, rowIndex: 1);

        Assert.True(grid.Columns["Age"]!.Visible);
    }

    [AvaloniaFact]
    public void Dragging_a_list_row_reorders_the_column()
    {
        var grid = GridWithColumns(Enumerable.Range(0, 4).Select(i => new Column
        {
            FieldName = $"F{i}",
            Width = new GridLength(100),
        }).ToArray());
        grid.ItemsSource = CellRows();
        var window = Host(grid);
        Click(grid, window, rowIndex: -1);

        // F0's row dragged into the second half of F2's row: lands after it.
        DragRow(grid, window, rowIndex: 0, targetY: ColumnManagerPanel.BarHeight + 2.5 * ColumnManagerPanel.RowHeight);

        Assert.Equal(["F1", "F2", "F0", "F3"], Order(grid));
        var row = grid.Rows!.RealizedRows.Single(r => r.Index == 0);
        Assert.Equal(200, row.Cells.Single(c => c.Column!.FieldName == "F0").Bounds.X);
    }

    [AvaloniaFact]
    public void A_row_press_below_the_threshold_is_a_click_not_a_drag()
    {
        var grid = GridWithColumns(new Column { FieldName = "F0" }, new Column { FieldName = "F1" });
        grid.ItemsSource = CellRows();
        var window = Host(grid);
        Click(grid, window, rowIndex: -1);

        var start = RowPoint(grid, window, rowIndex: 0);
        window.MouseDown(start, MouseButton.Left, RawInputModifiers.None);
        window.MouseMove(start + new Point(0, 2), RawInputModifiers.None);   // below DragThreshold
        window.MouseUp(start + new Point(0, 2), MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(["F0", "F1"], Order(grid));   // the click toggled visibility, not the order
        Assert.False(grid.Columns["F0"]!.Visible);
    }
}
