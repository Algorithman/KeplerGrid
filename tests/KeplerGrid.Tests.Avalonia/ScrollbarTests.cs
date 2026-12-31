using System.Collections.ObjectModel;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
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
/// The scrollbars: the rows scroll through a real ScrollViewer driven by the surface's logical
/// scrollable. Auto shows a bar when its axis overflows and hides it when the content fits,
/// Visible always shows, Hidden never shows while wheel and keyboard still scroll, Disabled
/// hands the axis back to the viewer, and the bars track programmatic offset changes.
/// </summary>
public class ScrollbarTests
{
    public sealed class Row { public string F0 { get; set; } = ""; }

    private static ObservableCollection<Row> Rows(int count) =>
        new(Enumerable.Range(1, count).Select(i => new Row { F0 = $"R{i}" }));

    private static KeplerGrid Grid(ObservableCollection<Row> rows, int columns)
    {
        var grid = new KeplerGrid();
        for (var i = 0; i < columns; i++)
        {
            grid.Columns.Add(new Column { FieldName = $"F{i}", Width = new GridLength(100) });
        }

        grid.ItemsSource = rows;
        return grid;
    }

    private static Window Host(KeplerGrid grid)
    {
        var window = new Window { Width = 400, Height = 400, Content = grid };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static ScrollViewer Viewer(KeplerGrid grid) =>
        grid.GetVisualDescendants().OfType<ScrollViewer>().Single();

    private static ScrollBar Bar(KeplerGrid grid, Orientation orientation) =>
        Viewer(grid).GetVisualDescendants().OfType<ScrollBar>().Single(b => b.Orientation == orientation);

    [AvaloniaFact]
    public void Overflowing_content_shows_both_bars()
    {
        var grid = Grid(Rows(40), 6);
        var window = Host(grid);

        Assert.True(Bar(grid, Orientation.Vertical).IsVisible);      // 40 rows over ~355px
        Assert.True(Bar(grid, Orientation.Horizontal).IsVisible);    // 600px over 400px
    }

    [AvaloniaFact]
    public void Fitting_content_hides_the_auto_bars()
    {
        var grid = Grid(Rows(3), 3);
        var window = Host(grid);

        Assert.False(Bar(grid, Orientation.Vertical).IsVisible);
        Assert.False(Bar(grid, Orientation.Horizontal).IsVisible);
    }

    [AvaloniaFact]
    public void Visible_shows_a_bar_even_when_the_content_fits()
    {
        var grid = Grid(Rows(3), 3);
        grid.VerticalScrollBarVisibility = ScrollBarVisibility.Visible;
        var window = Host(grid);

        Assert.True(Bar(grid, Orientation.Vertical).IsVisible);
        Assert.False(Bar(grid, Orientation.Horizontal).IsVisible);   // the other axis stays Auto
    }

    [AvaloniaFact]
    public void Hidden_never_shows_but_wheel_and_keyboard_still_scroll()
    {
        var grid = Grid(Rows(40), 3);
        grid.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
        var window = Host(grid);

        Assert.False(Bar(grid, Orientation.Vertical).IsVisible);

        window.MouseWheel(new Point(200, 200), new Vector(0, -1), RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.True(grid.Rows!.Offset.Y > 0);   // the wheel still scrolls

        grid.BringItemIntoView(grid.View[^1]);
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(grid.Rows.RealizedRows, r => r.Index == 39);   // navigation still brings rows in
    }

    [AvaloniaFact]
    public void The_bars_track_programmatic_offset_changes()
    {
        var grid = Grid(Rows(40), 6);
        var window = Host(grid);

        grid.Rows!.Offset = new Vector(100, 96);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(96, Bar(grid, Orientation.Vertical).Value);
        Assert.Equal(100, Bar(grid, Orientation.Horizontal).Value);
    }

    [AvaloniaFact]
    public void Disabled_hands_the_horizontal_axis_back()
    {
        var grid = Grid(Rows(3), 6);
        grid.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        var window = Host(grid);

        Assert.False(Bar(grid, Orientation.Horizontal).IsVisible);
        Assert.False(grid.Rows!.CanHorizontallyScroll);   // the viewer tells the scrollable the axis is closed
        Assert.True(grid.Rows.CanVerticallyScroll);
    }
}
