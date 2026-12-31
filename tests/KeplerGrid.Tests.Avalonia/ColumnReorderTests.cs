using System.Collections.ObjectModel;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using KeplerGrid;
using KeplerGrid.Controls;
using Xunit;

namespace KeplerGrid.Tests.Avalonia;

/// <summary>
/// Header drag-reorder: dragging a header body past the threshold shows the drop mark at the
/// slot boundary and moves the column on release. The first half of a slot drops before it,
/// the second half after it; grips consume their own presses and plain clicks (below the
/// threshold) reorder nothing.
/// </summary>
public class ColumnReorderTests
{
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

    private static Window Host(KeplerGrid grid)
    {
        var window = new Window { Width = 400, Height = 120, Content = grid };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static HeaderContainer Header(KeplerGrid grid, string fieldName) =>
        grid.Headers!.RealizedHeaders.Single(h => h.Column!.FieldName == fieldName);

    private static string[] Order(KeplerGrid grid) => grid.Columns.Select(c => c.FieldName!).ToArray();

    private static Point HeaderPoint(Window window, HeaderContainer header, double x) =>
        header.TranslatePoint(new Point(x, header.Bounds.Height / 2), window)!.Value;

    private static Point Drag(Point point, double deltaX) => point + new Point(deltaX, 0);

    private static void DragHeader(KeplerGrid grid, Window window, string from, double startX, double deltaX)
    {
        var start = HeaderPoint(window, Header(grid, from), startX);
        window.MouseDown(start, MouseButton.Left, RawInputModifiers.None);
        window.MouseMove(Drag(start, deltaX), RawInputModifiers.None);
        window.MouseUp(Drag(start, deltaX), MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    private static KeplerGrid FourPixelColumns()
    {
        var grid = GridWithColumns(Enumerable.Range(0, 4).Select(i => new Column
        {
            FieldName = $"F{i}",
            Width = new GridLength(100),
        }).ToArray());
        grid.ItemsSource = CellRows();
        return grid;
    }

    [AvaloniaFact]
    public void Dragging_a_header_moves_the_column()
    {
        var grid = FourPixelColumns();
        var window = Host(grid);

        // F0 dragged to the second half of F2's slot: it lands after F2.
        DragHeader(grid, window, "F0", startX: 50, deltaX: 220);   // pointer at x = 270

        Assert.Equal(["F1", "F2", "F0", "F3"], Order(grid));
        var row = grid.Rows!.RealizedRows.Single(r => r.Index == 0);
        Assert.Equal(200, row.Cells.Single(c => c.Column!.FieldName == "F0").Bounds.X);
    }

    [AvaloniaFact]
    public void Dropping_in_the_first_half_of_a_slot_lands_before_it()
    {
        var grid = FourPixelColumns();
        var window = Host(grid);

        // F1 (window x 150 at local 50) dragged to the first half of F3's slot: lands before F3.
        DragHeader(grid, window, "F1", startX: 50, deltaX: 170);   // pointer at x = 320

        Assert.Equal(["F0", "F2", "F1", "F3"], Order(grid));
        var row = grid.Rows!.RealizedRows.Single(r => r.Index == 0);
        Assert.Equal(200, row.Cells.Single(c => c.Column!.FieldName == "F1").Bounds.X);   // index 2
    }

    [AvaloniaFact]
    public void Dropping_past_the_last_column_moves_the_column_to_the_end()
    {
        var grid = FourPixelColumns();
        var window = Host(grid);

        DragHeader(grid, window, "F0", startX: 50, deltaX: 340);   // pointer at x = 390: past F3

        Assert.Equal(["F1", "F2", "F3", "F0"], Order(grid));
        var row = grid.Rows!.RealizedRows.Single(r => r.Index == 0);
        Assert.Equal(300, row.Cells.Single(c => c.Column!.FieldName == "F0").Bounds.X);
    }

    [AvaloniaFact]
    public void A_drag_below_the_threshold_does_not_reorder()
    {
        var grid = FourPixelColumns();
        var window = Host(grid);

        DragHeader(grid, window, "F0", startX: 50, deltaX: 2);     // below DragThreshold

        Assert.Equal(["F0", "F1", "F2", "F3"], Order(grid));
        Assert.False(grid.Headers!.IsDropMarkVisible);
    }

    [AvaloniaFact]
    public void The_drop_mark_follows_the_drag()
    {
        var grid = FourPixelColumns();
        var window = Host(grid);

        var start = HeaderPoint(window, Header(grid, "F0"), 50);
        window.MouseDown(start, MouseButton.Left, RawInputModifiers.None);
        window.MouseMove(Drag(start, 180), RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.True(grid.Headers!.IsDropMarkVisible);

        window.MouseUp(Drag(start, 180), MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.False(grid.Headers.IsDropMarkVisible);
        Assert.Equal(["F1", "F0", "F2", "F3"], Order(grid));   // 230: first half of F2 → before it
    }
}
