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
/// Selection gestures over the rows surface: a plain click replaces, Ctrl+click toggles,
/// Shift+click selects the anchored range, dragging rubber-bands from the anchor, and the
/// single mode collapses everything to one row/cell. Cell-unit clicks target the cell.
/// </summary>
public class SelectionGestureTests
{
    private static ObservableCollection<CellRow> CellRows(int count = 6) =>
        new(Enumerable.Range(1, count).Select(i => new CellRow { F0 = $"R{i}", F1 = $"V{i}", F2 = $"W{i}", F3 = $"X{i}" }));

    private static KeplerGrid Grid(int rows = 6, int columns = 4)
    {
        var grid = new KeplerGrid();
        foreach (var i in Enumerable.Range(0, columns))
        {
            grid.Columns.Add(new Column { FieldName = $"F{i}", Width = new GridLength(100) });
        }

        grid.ItemsSource = CellRows(rows);
        return grid;
    }

    private static Window Host(KeplerGrid grid)
    {
        var window = new Window { Width = 400, Height = 160, Content = grid };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static Point SurfacePoint(KeplerGrid grid, Window window, double localX, double localY) =>
        grid.Rows!.TranslatePoint(new Point(localX, localY), window)!.Value;

    private static void Click(KeplerGrid grid, Window window, double localX, double localY, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        var point = SurfacePoint(grid, window, localX, localY);
        window.MouseDown(point, MouseButton.Left, modifiers);
        window.MouseUp(point, MouseButton.Left, modifiers);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Drag(KeplerGrid grid, Window window, double fromX, double fromY, double toX, double toY)
    {
        var from = SurfacePoint(grid, window, fromX, fromY);
        var to = SurfacePoint(grid, window, toX, toY);
        window.MouseDown(from, MouseButton.Left, RawInputModifiers.None);
        window.MouseMove(to, RawInputModifiers.None);
        window.MouseUp(to, MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    private static double RowY(int index) => index * 24 + 12;   // row centers in presenter space

    private static string[] Ranges(KeplerGrid grid) => grid.SelectedItemRanges.Select(r => r.ToString()).ToArray();

    [AvaloniaFact]
    public void A_plain_click_selects_the_row_and_the_next_click_replaces()
    {
        var grid = Grid();
        var window = Host(grid);

        Click(grid, window, 50, RowY(1));
        Assert.Equal(["1"], Ranges(grid));
        Assert.All(grid.Rows!.RealizedRows, row => Assert.Equal(row.Index == 1, row.IsSelected));

        Click(grid, window, 150, RowY(3));   // a plain click is never additive
        Assert.Equal(["3"], Ranges(grid));
    }

    [AvaloniaFact]
    public void Ctrl_click_toggles()
    {
        var grid = Grid();
        var window = Host(grid);

        Click(grid, window, 50, RowY(1));
        Click(grid, window, 150, RowY(3), RawInputModifiers.Control);
        Assert.Equal(["1", "3"], Ranges(grid));

        Click(grid, window, 150, RowY(3), RawInputModifiers.Control);
        Assert.Equal(["1"], Ranges(grid));
    }

    [AvaloniaFact]
    public void Shift_click_selects_the_anchored_range()
    {
        var grid = Grid();
        var window = Host(grid);

        Click(grid, window, 50, RowY(1));
        Click(grid, window, 50, RowY(4), RawInputModifiers.Shift);

        Assert.Equal(["1..4"], Ranges(grid));
        Assert.All(grid.Rows!.RealizedRows, row => Assert.Equal(row.Index >= 1 && row.Index <= 4, row.IsSelected));
    }

    [AvaloniaFact]
    public void Dragging_rubber_bands_from_the_anchor()
    {
        var grid = Grid();
        var window = Host(grid);

        Drag(grid, window, 50, RowY(1), 150, RowY(4));

        Assert.Equal(["1..4"], Ranges(grid));
    }

    [AvaloniaFact]
    public void Rubber_band_upward_selects_backwards()
    {
        var grid = Grid();
        var window = Host(grid);

        Drag(grid, window, 50, RowY(4), 150, RowY(1));

        Assert.Equal(["1..4"], Ranges(grid));
    }

    [AvaloniaFact]
    public void Single_mode_collapses_every_gesture_to_one_row()
    {
        var grid = Grid();
        grid.SelectionMode = SelectionMode.Single;
        var window = Host(grid);

        Click(grid, window, 50, RowY(1));
        Click(grid, window, 50, RowY(4), RawInputModifiers.Shift);   // shift replaces in single mode
        Assert.Equal(["4"], Ranges(grid));

        Click(grid, window, 50, RowY(2), RawInputModifiers.Control);
        Assert.Equal(["2"], Ranges(grid));
    }

    [AvaloniaFact]
    public void A_click_below_the_last_row_selects_nothing()
    {
        var grid = Grid(rows: 3);
        var window = Host(grid);

        Click(grid, window, 50, 24 * 10);

        Assert.Empty(Ranges(grid));
    }

    [AvaloniaFact]
    public void Cell_unit_clicks_target_the_cell_and_shift_builds_the_rectangle()
    {
        var grid = Grid();
        grid.SelectionUnit = SelectionUnit.Cell;
        var window = Host(grid);

        Click(grid, window, 150, RowY(1));
        Assert.Single(grid.SelectedCellRanges);
        Assert.True(grid.SelectedCellRanges[0].Contains(1, 1));   // F1 at x=150
        Assert.All(grid.Rows!.RealizedRows.Where(r => r.Index == 1), r => Assert.False(r.IsSelected));

        Click(grid, window, 250, RowY(3), RawInputModifiers.Shift);
        Assert.True(grid.SelectedCellRanges[0].Contains(1, 1));
        Assert.True(grid.SelectedCellRanges[0].Contains(3, 2));   // F2 at x=250
    }

    [AvaloniaFact]
    public void Clicking_beyond_the_last_column_in_cell_unit_selects_nothing()
    {
        var grid = Grid(columns: 2);   // two 100px columns leave the window's right half empty
        grid.SelectionUnit = SelectionUnit.Cell;
        var window = Host(grid);

        Click(grid, window, 300, RowY(1));

        Assert.Empty(grid.SelectedCellRanges);
    }

    [AvaloniaFact]
    public void Ctrl_A_selects_everything()
    {
        var grid = Grid();
        var window = Host(grid);

        grid.Focus();
        window.KeyPress(Key.A, RawInputModifiers.Control, PhysicalKey.A, "a");
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(6, grid.SelectedItems.Count);
        Assert.All(grid.Rows!.RealizedRows, row => Assert.True(row.IsSelected));
    }
}
