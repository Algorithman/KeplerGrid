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
/// The grid owns its visual scrolling: the rows surface slides under the pinned headers as the
/// offset moves, headers slide only horizontally, and the mouse wheel drives the offset.
/// Positions are asserted through visual transforms (TranslatePoint to the window).
/// </summary>
public class ViewportScrollingTests
{
    private static ObservableCollection<ControlPerson> People(int count = 20) =>
        new(Enumerable.Range(1, count).Select(i => new ControlPerson { Id = i, Name = $"Person {i}", Age = 20 + i }));

    private static KeplerGrid PixelGrid(int columns)
    {
        var grid = new KeplerGrid();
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
    public void Vertical_scroll_slides_rows_under_the_pinned_headers()
    {
        var grid = new KeplerGrid();
        grid.Columns.Add(new Column { FieldName = "Name" });
        grid.Columns.Add(new Column { FieldName = "Age" });
        grid.ItemsSource = People();
        var window = Host(grid);

        grid.Rows!.Offset = new Vector(0, 48);
        Dispatcher.UIThread.RunJobs();

        var row = grid.Rows.RealizedRows.Single(r => r.Index == 2);
        var headersBottom = WindowPoint(grid.Headers!).Y + grid.Headers!.Bounds.Height;
        Assert.Equal(headersBottom, WindowPoint(row).Y);   // logical 48 - 48 translate: flush under the header strip

        var header = Header(grid, "Name");
        Assert.Equal(WindowPoint(grid.Headers!).Y, WindowPoint(header).Y); // pinned: still at the top after a vertical scroll
    }

    [AvaloniaFact]
    public void Horizontal_scroll_slides_headers_and_cells_left()
    {
        var grid = PixelGrid(8);
        var window = Host(grid);

        grid.Rows!.Offset = new Vector(100, 0);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(0, WindowPoint(Header(grid, "F1")).X);   // logical 100 - 100

        var row = grid.Rows!.RealizedRows.Single(r => r.Index == 0);
        var inWindow = Cell(row, "F1").TranslatePoint(new Point(0, 0), window)!.Value;
        Assert.Equal(0, inWindow.X);
        Assert.Equal(WindowPoint(grid.Headers!).Y + grid.Headers!.Bounds.Height, inWindow.Y);
    }

    [AvaloniaFact]
    public void The_wheel_scrolls_rows_and_back()
    {
        var grid = PixelGrid(4);
        var window = Host(grid);

        window.MouseWheel(new Point(200, 60), new Vector(0, -1), RawInputModifiers.None);   // wheel down
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(72, grid.Rows!.Offset.Y);          // three rows per notch
        Assert.Equal(3, grid.Rows.FirstIndex);

        window.MouseWheel(new Point(200, 60), new Vector(0, 1), RawInputModifiers.None);    // wheel up
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(0, grid.Rows.Offset.Y);
        Assert.Equal(0, grid.Rows.FirstIndex);
    }

    [AvaloniaFact]
    public void The_wheel_scrolls_horizontally()
    {
        var grid = PixelGrid(8);
        var window = Host(grid);

        window.MouseWheel(new Point(200, 60), new Vector(1, 0), RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(48, grid.Rows!.Offset.X);
        Assert.Equal(0, grid.Rows.Offset.Y);
    }
}
