using System.Collections.ObjectModel;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using KeplerGrid.Data;
using Xunit;

namespace KeplerGrid.Tests.Avalonia;

/// <summary>
/// The header drag ghost: once a drag passes the threshold, a half-transparent copy of the
/// header floats in the grid's top layer and follows the pointer — over the strip and into the
/// group-by area alike — until the drag ends.
/// </summary>
public class DragGhostTests
{
    private class Row
    {
        public string F0 { get; set; } = "";
        public string F1 { get; set; } = "";
        public string F2 { get; set; } = "";
        public string F3 { get; set; } = "";
    }

    private static KeplerGrid Grid()
    {
        var grid = new KeplerGrid { NavigationBehavior = NavigationBehavior.RowOnly };
        foreach (var i in Enumerable.Range(0, 4))
        {
            grid.Columns.Add(new Column { FieldName = $"F{i}", Width = new GridLength(90) });
        }

        grid.ItemsSource = new ObservableCollection<Row>(
            Enumerable.Range(1, 3).Select(i => new Row { F0 = $"R{i}", F1 = $"R{i}", F2 = $"R{i}", F3 = $"R{i}" }));
        return grid;
    }

    private static Window Host(KeplerGrid grid)
    {
        var window = new Window { Width = 400, Height = 160, Content = grid };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static void DragTo(KeplerGrid grid, Window window, string fieldName, Vector offset)
    {
        var header = grid.Headers!.RealizedHeaders.Single(h => h.Column!.FieldName == fieldName);
        var start = header.TranslatePoint(new Point(header.Bounds.Width / 2, header.Bounds.Height / 2), window)!.Value;
        window.MouseDown(start, MouseButton.Left, RawInputModifiers.None);
        window.MouseMove(start + offset, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Release(KeplerGrid grid, Window window, Vector offset)
    {
        var header = grid.Headers!.RealizedHeaders.First();
        var start = header.TranslatePoint(new Point(header.Bounds.Width / 2, header.Bounds.Height / 2), window)!.Value;
        window.MouseUp(start + offset, MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    private static Border? Ghost(KeplerGrid grid) => grid.DragLayer?.Children.OfType<Border>().SingleOrDefault();

    // ---- The ghost ------------------------------------------------------------------------------

    [AvaloniaFact]
    public void Dragging_a_header_shows_a_card_carrying_the_header_title()
    {
        var grid = Grid();
        var window = Host(grid);

        DragTo(grid, window, "F1", new Vector(30, 0));

        var ghost = Ghost(grid);
        Assert.NotNull(ghost);
        Assert.False(ghost!.IsHitTestVisible);   // it never eats the drag's events
        Assert.True(ghost.Opacity < 1);          // half transparent
        Assert.NotNull(ghost.Background);        // a solid backdrop: the header paints none
        Assert.Equal(90, ghost.Width);           // the header's width
        var title = Assert.IsType<TextBlock>(ghost.Child! is StackPanel panel ? panel.Children[0] : ghost.Child);
        Assert.Equal("F1", title.Text);          // the copy says what is being dragged
    }

    [AvaloniaFact]
    public void The_ghost_sits_at_the_grab_point_under_the_pointer()
    {
        var grid = Grid();
        var window = Host(grid);

        DragTo(grid, window, "F1", new Vector(30, 0));

        var ghost = Ghost(grid)!;
        var transform = (TranslateTransform)ghost.RenderTransform!;
        var header = grid.Headers!.RealizedHeaders.Single(h => h.Column!.FieldName == "F1");
        var headerInLayer = header.TranslatePoint(new Point(0, 0), grid.DragLayer!)!.Value;
        // The header's slot, plus the 30px the pointer moved since the press.
        Assert.Equal(headerInLayer.X + 30, transform.X, 1);
        Assert.Equal(headerInLayer.Y, transform.Y, 1);
    }

    [AvaloniaFact]
    public void The_ghost_follows_the_pointer()
    {
        var grid = Grid();
        var window = Host(grid);

        DragTo(grid, window, "F1", new Vector(30, 0));
        var ghost = Ghost(grid)!;
        var transform = (TranslateTransform)ghost.RenderTransform!;
        var xAfterStart = transform.X;
        var yAfterStart = transform.Y;

        var header = grid.Headers!.RealizedHeaders.Single(h => h.Column!.FieldName == "F1");
        var start = header.TranslatePoint(new Point(header.Bounds.Width / 2, header.Bounds.Height / 2), window)!.Value;
        window.MouseMove(start + new Vector(120, 10), RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.True(transform.X > xAfterStart);
        Assert.True(transform.Y > yAfterStart);
    }

    [AvaloniaFact]
    public void Releasing_the_header_removes_the_ghost()
    {
        var grid = Grid();
        var window = Host(grid);

        DragTo(grid, window, "F1", new Vector(30, 0));
        Assert.NotNull(Ghost(grid));

        Release(grid, window, new Vector(30, 0));

        Assert.Null(Ghost(grid));
    }

    [AvaloniaFact]
    public void A_plain_click_never_shows_a_ghost()
    {
        var grid = Grid();
        var window = Host(grid);

        DragTo(grid, window, "F1", new Vector(2, 0));   // below the drag threshold
        Release(grid, window, new Vector(2, 0));

        Assert.Null(Ghost(grid));
    }

    [AvaloniaFact]
    public void Dragging_toward_the_group_by_area_keeps_the_ghost_at_the_pointer()
    {
        var grid = Grid();
        var window = Host(grid);

        // Up and left: into the group-by area above the strip.
        DragTo(grid, window, "F1", new Vector(-40, -30));

        var ghost = Ghost(grid)!;
        var transform = (TranslateTransform)ghost.RenderTransform!;
        var header = grid.Headers!.RealizedHeaders.Single(h => h.Column!.FieldName == "F1");
        var headerInLayer = header.TranslatePoint(new Point(0, 0), grid.DragLayer!)!.Value;
        Assert.Equal(headerInLayer.X - 40, transform.X, 1);   // raw pointer tracking, not clamped
        Assert.Equal(headerInLayer.Y - 30, transform.Y, 1);
        Assert.True(grid.DragLayer!.ClipToBounds);            // the layer hides what falls outside
    }
}
