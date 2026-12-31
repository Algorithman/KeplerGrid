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
/// Header resize grips: the grips are boundary splitters — the right grip resizes its own
/// column, the left grip the left neighbor (inert on the first column). Star widths convert
/// to absolute pixels, Min/MaxWidth clamp the drag, and the relayout reaches headers and cells.
/// </summary>
public class ColumnResizeTests
{
    private static ObservableCollection<ControlPerson> People(int count = 3) =>
        new(Enumerable.Range(1, count).Select(i => new ControlPerson { Id = i, Name = $"Person {i}", Age = 20 + i }));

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

    private static CellContainer Cell(RowContainer row, string fieldName) =>
        row.Cells.Single(c => c.Column!.FieldName == fieldName);

    private static HeaderContainer Header(KeplerGrid grid, string fieldName) =>
        grid.Headers!.RealizedHeaders.Single(h => h.Column!.FieldName == fieldName);

    private static Point GripPoint(Window window, HeaderContainer header, bool rightEdge)
    {
        var x = rightEdge ? header.Bounds.Width - HeaderContainer.GripWidth / 2 : HeaderContainer.GripWidth / 2;
        return header.TranslatePoint(new Point(x, header.Bounds.Height / 2), window)!.Value;
    }

    private static Point Drag(Point point, double deltaX) => point + new Point(deltaX, 0);

    [AvaloniaFact]
    public void Dragging_the_right_grip_resizes_the_column()
    {
        var grid = GridWithColumns(new Column { FieldName = "Name" }, new Column { FieldName = "Age" });
        grid.ItemsSource = People();
        var window = Host(grid);

        var grip = GripPoint(window, Header(grid, "Name"), rightEdge: true);

        window.MouseDown(grip, MouseButton.Left, RawInputModifiers.None);
        window.MouseMove(Drag(grip, 40), RawInputModifiers.None);
        window.MouseUp(Drag(grip, 40), MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(new GridLength(240), grid.Columns["Name"]!.Width);
        Assert.True(grid.Columns["Name"]!.Width.IsAbsolute);   // star converted on manual resize
        Assert.Equal(new GridLength(1, GridUnitType.Star), grid.Columns["Age"]!.Width);   // the sibling keeps its star

        var row = grid.Rows!.RealizedRows.Single(r => r.Index == 0);
        Assert.Equal(240, Cell(row, "Name").Bounds.Width);
        Assert.Equal(160, Cell(row, "Age").Bounds.Width);      // the star absorbs the remainder
        Assert.Equal(240, Header(grid, "Name").Bounds.Width);
        Assert.Equal(160, Header(grid, "Age").Bounds.Width);
    }

    [AvaloniaFact]
    public void Dragging_the_left_grip_resizes_the_neighbor_on_the_left()
    {
        var grid = GridWithColumns(new Column { FieldName = "Name" }, new Column { FieldName = "Age" });
        grid.ItemsSource = People();
        var window = Host(grid);

        // Age's left grip sits on Name's right boundary: dragging it right grows Name.
        var grip = GripPoint(window, Header(grid, "Age"), rightEdge: false);

        window.MouseDown(grip, MouseButton.Left, RawInputModifiers.None);
        window.MouseMove(Drag(grip, 40), RawInputModifiers.None);
        window.MouseUp(Drag(grip, 40), MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(new GridLength(240), grid.Columns["Name"]!.Width);   // the neighbor was resized
        Assert.Equal(new GridLength(1, GridUnitType.Star), grid.Columns["Age"]!.Width);   // Age keeps its star

        var row = grid.Rows!.RealizedRows.Single(r => r.Index == 0);
        Assert.Equal(240, Cell(row, "Name").Bounds.Width);
        Assert.Equal(160, Cell(row, "Age").Bounds.Width);      // the star absorbs the remainder
    }

    [AvaloniaFact]
    public void Dragging_the_left_grip_tracks_the_full_cursor_distance_over_a_move_stream()
    {
        var grid = GridWithColumns(new Column { FieldName = "Name" }, new Column { FieldName = "Age" });
        grid.ItemsSource = People();
        var window = Host(grid);
        var before = Header(grid, "Name").Bounds.Width;

        // Age's left grip (just right of the divider) resizes Name. The real pointer streams
        // many small moves — and growing Name slides Age's header itself, so the pointer must
        // be measured in coordinates that do not move with the resized layout. A single big
        // move cannot tell the difference; a stream can.
        var grip = GripPoint(window, Header(grid, "Age"), rightEdge: false);
        window.MouseDown(grip, MouseButton.Left, RawInputModifiers.None);
        foreach (var i in Enumerable.Range(1, 4))
        {
            window.MouseMove(Drag(grip, 10 * i), RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
        }

        window.MouseUp(Drag(grip, 40), MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(before + 40, Header(grid, "Name").Bounds.Width, 1);   // the full distance, no feedback halving
    }

    [AvaloniaFact]
    public void Dragging_a_left_grip_left_shrinks_the_neighbor()
    {
        var grid = GridWithColumns(
            new Column { FieldName = "Name", Width = new GridLength(150) },
            new Column { FieldName = "Age", Width = new GridLength(150) });
        grid.ItemsSource = People();
        var window = Host(grid);

        // The reported bug: grabbing the thumb between the columns and dragging left made the
        // column on the RIGHT grow; it must shrink the column on the LEFT instead.
        var grip = GripPoint(window, Header(grid, "Age"), rightEdge: false);

        window.MouseDown(grip, MouseButton.Left, RawInputModifiers.None);
        window.MouseMove(Drag(grip, -40), RawInputModifiers.None);
        window.MouseUp(Drag(grip, -40), MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(new GridLength(110), grid.Columns["Name"]!.Width);
        Assert.Equal(new GridLength(150), grid.Columns["Age"]!.Width);
    }

    [AvaloniaFact]
    public void The_first_column_left_grip_is_inert()
    {
        var grid = GridWithColumns(new Column { FieldName = "Name" }, new Column { FieldName = "Age" });
        grid.ItemsSource = People();
        var window = Host(grid);

        var grip = GripPoint(window, Header(grid, "Name"), rightEdge: false);

        window.MouseDown(grip, MouseButton.Left, RawInputModifiers.None);
        window.MouseMove(Drag(grip, 40), RawInputModifiers.None);
        window.MouseUp(Drag(grip, 40), MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(new GridLength(1, GridUnitType.Star), grid.Columns["Name"]!.Width);
        var row = grid.Rows!.RealizedRows.Single(r => r.Index == 0);
        Assert.Equal(200, Cell(row, "Name").Bounds.Width);   // untouched share of the two stars
    }

    [AvaloniaFact]
    public void Resizing_clamps_to_the_column_min_and_max_width()
    {
        var grid = GridWithColumns(
            new Column { FieldName = "Name", MinWidth = 150, MaxWidth = 250 },
            new Column { FieldName = "Age" });
        grid.ItemsSource = People();
        var window = Host(grid);

        // Age's left grip drags Name's right boundary below Name's minimum:
        var ageLeftGrip = GripPoint(window, Header(grid, "Age"), rightEdge: false);
        window.MouseDown(ageLeftGrip, MouseButton.Left, RawInputModifiers.None);
        window.MouseMove(Drag(ageLeftGrip, -100), RawInputModifiers.None);   // wants Name = 100 < min 150
        window.MouseUp(Drag(ageLeftGrip, -100), MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(new GridLength(150), grid.Columns["Name"]!.Width);      // clamped to the minimum
        var row = grid.Rows!.RealizedRows.Single(r => r.Index == 0);
        Assert.Equal(150, Cell(row, "Name").Bounds.Width);
        Assert.Equal(250, Cell(row, "Age").Bounds.Width);                  // the star absorbs the rest

        var nameRightGrip = GripPoint(window, Header(grid, "Name"), rightEdge: true);
        window.MouseDown(nameRightGrip, MouseButton.Left, RawInputModifiers.None);
        window.MouseMove(Drag(nameRightGrip, 150), RawInputModifiers.None); // wants Name = 300 > max 250
        window.MouseUp(Drag(nameRightGrip, 150), MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(new GridLength(250), grid.Columns["Name"]!.Width);     // clamped to the maximum
        Assert.Equal(250, Header(grid, "Name").Bounds.Width);
    }

    [AvaloniaFact]
    public void A_press_without_a_drag_leaves_the_width_alone()
    {
        var grid = GridWithColumns(new Column { FieldName = "Name" }, new Column { FieldName = "Age" });
        grid.ItemsSource = People();
        var window = Host(grid);

        var grip = GripPoint(window, Header(grid, "Name"), rightEdge: true);

        window.MouseDown(grip, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(grip, MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(new GridLength(1, GridUnitType.Star), grid.Columns["Name"]!.Width);
    }
}
