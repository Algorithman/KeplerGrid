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
using KeplerGrid.Data;
using Xunit;

namespace KeplerGrid.Tests.Avalonia;

/// <summary>
/// Header click sort: a plain click toggles the column's sort additively (every click joins
/// the multi-sort — an unsorted column becomes the last level, a sorted one cycles through
/// its direction cycle, None removes its level) and the badge (direction glyph + 1-based
/// order number) follows. Column and item-property gates, the cancelable event, drags and
/// grip drags stay out of the way, programmatic sort edits light the badge up, and recycled
/// headers re-realize with their badge intact.
/// </summary>
public class SortHeaderTests
{
    private static ObservableCollection<CellRow> ShuffledRows() =>
        new([new CellRow { F0 = "R3-0", F1 = "R3-1", F2 = "R3-2", F3 = "R3-3" },
             new CellRow { F0 = "R1-0", F1 = "R1-1", F2 = "R1-2", F3 = "R1-3" },
             new CellRow { F0 = "R2-0", F1 = "R2-1", F2 = "R2-2", F3 = "R2-3" }]);

    private static KeplerGrid Grid(int columns = 4, ObservableCollection<CellRow>? rows = null)
    {
        var grid = new KeplerGrid();
        foreach (var i in Enumerable.Range(0, columns))
        {
            grid.Columns.Add(new Column { FieldName = $"F{i}", Width = new GridLength(100) });
        }

        grid.ItemsSource = rows ?? ShuffledRows();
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

    private static Point HeaderPoint(Window window, HeaderContainer header, double x) =>
        header.TranslatePoint(new Point(x, header.Bounds.Height / 2), window)!.Value;

    private static void Click(KeplerGrid grid, Window window, string fieldName, double x = 50)
    {
        var point = HeaderPoint(window, Header(grid, fieldName), x);
        window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    private static string[] SortFields(KeplerGrid grid) =>
        grid.View.SortDescriptions.Select(d => d.PropertyName).ToArray();

    private static string FirstRowF0(KeplerGrid grid) =>
        ((CellRow)grid.Rows!.RealizedRows.Single(r => r.Index == 0).Item!).F0;

    [AvaloniaFact]
    public void A_plain_click_sorts_ascending_and_lights_the_badge()
    {
        var grid = Grid();
        var window = Host(grid);

        Click(grid, window, "F0");

        Assert.Equal(["F0"], SortFields(grid));
        Assert.Equal(SortDirection.Ascending, grid.View.SortDescriptions[0].Direction);
        Assert.Equal("R1-0", FirstRowF0(grid));   // source was shuffled: the sort reordered rows

        var header = Header(grid, "F0");
        Assert.Equal(SortDirection.Ascending, header.SortDirection);
        Assert.Equal(0, header.SortLevel);        // rendered as the number 1
    }

    [AvaloniaFact]
    public void Successive_clicks_cycle_through_the_direction_cycle()
    {
        var grid = Grid();
        var window = Host(grid);

        Click(grid, window, "F0");
        Assert.Equal(SortDirection.Ascending, Header(grid, "F0").SortDirection);

        Click(grid, window, "F0");
        Assert.Equal([new SortDescription("F0", SortDirection.Descending)], grid.View.SortDescriptions);
        Assert.Equal("R3-0", FirstRowF0(grid));
        Assert.Equal(SortDirection.Descending, Header(grid, "F0").SortDirection);

        Click(grid, window, "F0");
        Assert.Empty(grid.View.SortDescriptions);
        Assert.Equal("R3-0", FirstRowF0(grid));   // source order restored
        Assert.Equal(SortDirection.None, Header(grid, "F0").SortDirection);
        Assert.Equal(-1, Header(grid, "F0").SortLevel);
    }

    [AvaloniaFact]
    public void Clicking_a_second_header_joins_the_multisort_additively()
    {
        var grid = Grid();
        var window = Host(grid);

        Click(grid, window, "F0");
        Click(grid, window, "F1");

        Assert.Equal(["F0", "F1"], SortFields(grid));
        Assert.Equal(0, Header(grid, "F0").SortLevel);
        Assert.Equal(1, Header(grid, "F1").SortLevel);   // order number 2
    }

    [AvaloniaFact]
    public void A_column_with_AllowSort_false_ignores_clicks()
    {
        var grid = Grid();
        grid.Columns["F1"]!.AllowSort = false;
        var window = Host(grid);

        Click(grid, window, "F1");

        Assert.Empty(grid.View.SortDescriptions);
        Assert.Equal(SortDirection.None, Header(grid, "F1").SortDirection);

        Click(grid, window, "F0");   // the gate is per column
        Assert.Equal(["F0"], SortFields(grid));
    }

    [AvaloniaFact]
    public void An_item_property_with_AllowSort_false_ignores_clicks()
    {
        var grid = Grid();
        grid.View.ItemProperties["F1"]!.AllowSort = false;
        var window = Host(grid);

        Click(grid, window, "F1");

        Assert.Empty(grid.View.SortDescriptions);
    }

    [AvaloniaFact]
    public void Dragging_a_header_reorders_but_does_not_sort()
    {
        var grid = Grid();
        var window = Host(grid);

        var start = HeaderPoint(window, Header(grid, "F0"), 50);
        window.MouseDown(start, MouseButton.Left, RawInputModifiers.None);
        window.MouseMove(start + new Point(220, 0), RawInputModifiers.None);
        window.MouseUp(start + new Point(220, 0), MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(["F1", "F2", "F0", "F3"], grid.Columns.Select(c => c.FieldName!).ToArray());
        Assert.Empty(grid.View.SortDescriptions);
    }

    [AvaloniaFact]
    public void Grip_drags_resize_without_sorting()
    {
        var grid = Grid();
        var window = Host(grid);

        var start = HeaderPoint(window, Header(grid, "F0"), x: 97);   // inside the right grip
        window.MouseDown(start, MouseButton.Left, RawInputModifiers.None);
        window.MouseMove(start + new Point(-40, 0), RawInputModifiers.None);
        window.MouseUp(start + new Point(-40, 0), MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.Empty(grid.View.SortDescriptions);
        Assert.Equal(new GridLength(60), grid.Columns["F0"]!.Width);   // 100 - 40: the grip did resize
    }

    [AvaloniaFact]
    public void Canceling_SortDirectionChanging_keeps_the_sort_unchanged()
    {
        var grid = Grid();
        grid.View.SortDirectionChanging += (_, e) => e.Cancel = true;
        var window = Host(grid);

        Click(grid, window, "F0");

        Assert.Empty(grid.View.SortDescriptions);
        Assert.Equal(SortDirection.None, Header(grid, "F0").SortDirection);
    }

    [AvaloniaFact]
    public void Programmatic_sort_edits_light_the_badge_and_the_column_mirror()
    {
        var grid = Grid();
        var window = Host(grid);

        grid.View.SortDescriptions.Add(new SortDescription("F2", SortDirection.Descending));
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(SortDirection.Descending, Header(grid, "F2").SortDirection);
        Assert.Equal(0, Header(grid, "F2").SortLevel);
        Assert.Equal(0, grid.Columns["F2"]!.SortingLevel);

        grid.View.SortDescriptions.Clear();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(SortDirection.None, Header(grid, "F2").SortDirection);
        Assert.Equal(-1, grid.Columns["F2"]!.SortingLevel);
    }

    [AvaloniaFact]
    public void Column_SortingLevel_mirrors_the_sort_index_as_levels_shift()
    {
        var grid = Grid();
        var window = Host(grid);

        Click(grid, window, "F0");
        Click(grid, window, "F1");
        Assert.Equal(0, grid.Columns["F0"]!.SortingLevel);
        Assert.Equal(1, grid.Columns["F1"]!.SortingLevel);

        Click(grid, window, "F0");   // F0: Asc → Desc, level kept
        Click(grid, window, "F0");   // F0: Desc → None, its level leaves
        Assert.Equal(-1, grid.Columns["F0"]!.SortingLevel);
        Assert.Equal(0, grid.Columns["F1"]!.SortingLevel);   // F1 is the primary now

        Assert.Equal(["F1"], SortFields(grid));
    }

    [AvaloniaFact]
    public void ShowSortIndex_false_hides_the_order_number_but_keeps_the_glyph()
    {
        var grid = Grid();
        grid.ShowSortIndex = false;
        var window = Host(grid);

        Click(grid, window, "F0");

        Assert.Equal(SortDirection.Ascending, Header(grid, "F0").SortDirection);
        Assert.Equal(-1, Header(grid, "F0").SortLevel);
    }

    [AvaloniaFact]
    public void Recycled_headers_re_realize_with_their_badge()
    {
        var grid = Grid(columns: 8);
        var window = Host(grid);

        Click(grid, window, "F0");
        grid.Rows!.Offset = new Vector(400, 0);   // F0..F3 leave the 400px window
        Dispatcher.UIThread.RunJobs();

        Assert.DoesNotContain(grid.Headers!.RealizedHeaders, h => h.Column!.FieldName == "F0");

        grid.Rows.Offset = new Vector(0, 0);
        Dispatcher.UIThread.RunJobs();

        var header = Header(grid, "F0");
        Assert.Equal(SortDirection.Ascending, header.SortDirection);
        Assert.Equal(0, header.SortLevel);
    }
}
