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
/// Fixed columns: the first N visible columns stay put while the rest scroll (headers and
/// cells, per region), the count relays live, and the splitter between the regions drags the
/// boundary with drop marks.
/// </summary>
public class FixedColumnsTests
{
    private static ObservableCollection<ControlPerson> People(int count = 20) =>
        new(Enumerable.Range(1, count).Select(i => new ControlPerson { Id = i, Name = $"Person {i}", Age = 20 + i }));

    private static KeplerGrid PixelGrid(int columns, int fixedCount)
    {
        var grid = new KeplerGrid { FixedColumnCount = fixedCount };
        foreach (var name in Enumerable.Range(0, columns).Select(i => $"F{i}"))
        {
            grid.Columns.Add(new Column { FieldName = name, Width = new GridLength(100) });
        }
        grid.ItemsSource = People();
        return grid;
    }

    private static Window Host(KeplerGrid grid)
    {
        var window = new Window { Width = 400, Height = 120, Content = grid };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static Point WindowPoint(Visual visual) =>
        visual.TranslatePoint(new Point(0, 0), visual.GetSelfAndVisualAncestors().OfType<Window>().Single())!.Value;

    private static HeaderContainer Header(KeplerGrid grid, string fieldName) =>
        grid.Headers!.RealizedHeaders.Single(h => h.Column!.FieldName == fieldName);

    private static CellContainer Cell(RowContainer row, string fieldName) =>
        row.Cells.Single(c => c.Column!.FieldName == fieldName);

    [AvaloniaFact]
    public void Fixed_headers_stay_put_while_the_rest_scroll()
    {
        var grid = PixelGrid(8, fixedCount: 2);
        var window = Host(grid);

        grid.Rows!.Offset = new Vector(300, 0);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(0, WindowPoint(Header(grid, "F0")).X);    // fixed: screen-static
        Assert.Equal(100, WindowPoint(Header(grid, "F1")).X);  // fixed
        Assert.Equal(200, WindowPoint(Header(grid, "F5")).X);  // scroll window opens at the fixed edge
        Assert.Equal(300, WindowPoint(Header(grid, "F6")).X);
    }

    [AvaloniaFact]
    public void Fixed_cells_stay_put_while_the_rest_scroll()
    {
        var grid = PixelGrid(8, fixedCount: 2);
        var window = Host(grid);

        grid.Rows!.Offset = new Vector(300, 0);
        Dispatcher.UIThread.RunJobs();

        var row = grid.Rows!.RealizedRows.Single(r => r.Index == 0);
        Assert.Equal(0, WindowPoint(Cell(row, "F0")).X);
        Assert.Equal(100, WindowPoint(Cell(row, "F1")).X);
        Assert.Equal(200, WindowPoint(Cell(row, "F5")).X);
        Assert.Equal(300, WindowPoint(Cell(row, "F6")).X);
    }

    [AvaloniaFact]
    public void Changing_FixedColumnCount_relays_to_both_surfaces()
    {
        var grid = PixelGrid(8, fixedCount: 0);
        var window = Host(grid);

        grid.Rows!.Offset = new Vector(300, 0);
        Dispatcher.UIThread.RunJobs();
        Assert.DoesNotContain(grid.Headers!.RealizedHeaders, h => h.Column!.FieldName == "F0");   // scrolled away entirely

        grid.FixedColumnCount = 2;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(0, WindowPoint(Header(grid, "F0")).X);      // frozen at the new boundary
        Assert.Equal(0, WindowPoint(Cell(grid.Rows!.RealizedRows.Single(r => r.Index == 0), "F0")).X);
        Assert.Equal(100, WindowPoint(Cell(grid.Rows.RealizedRows.Single(r => r.Index == 0), "F1")).X);
    }

    [AvaloniaFact]
    public void Dragging_the_splitter_sets_the_fixed_boundary()
    {
        var grid = PixelGrid(8, fixedCount: 2);
        var window = Host(grid);

        // The splitter sits at the fixed boundary (x = 200 with two 100px fixed columns);
        // dragging it to the boundary after F3 fixes three columns.
        var headerOrigin = WindowPoint(Header(grid, "F0"));
        var start = new Point(headerOrigin.X + 200, headerOrigin.Y + 13);
        window.MouseDown(start, MouseButton.Left, RawInputModifiers.None);
        window.MouseMove(new Point(330, headerOrigin.Y + 13), RawInputModifiers.None);
        window.MouseUp(new Point(330, headerOrigin.Y + 13), MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(3, grid.FixedColumnCount);
        Assert.Equal(200, WindowPoint(Header(grid, "F2")).X);    // F2 joined the fixed region
    }

    [AvaloniaFact]
    public void The_splitter_shows_a_drop_mark_while_dragging()
    {
        var grid = PixelGrid(8, fixedCount: 2);
        var window = Host(grid);

        var headerY = WindowPoint(Header(grid, "F0")).Y;
        window.MouseDown(new Point(200, headerY + 13), MouseButton.Left, RawInputModifiers.None);
        window.MouseMove(new Point(330, headerY + 13), RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.True(grid.Headers!.IsDropMarkVisible);

        window.MouseUp(new Point(330, headerY + 13), MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.False(grid.Headers.IsDropMarkVisible);
    }
}
