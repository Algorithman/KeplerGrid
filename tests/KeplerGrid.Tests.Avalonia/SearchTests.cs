using System.Collections.ObjectModel;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using KeplerGrid.Controls;
using KeplerGrid.Data;
using Xunit;

namespace KeplerGrid.Tests.Avalonia;

/// <summary>
/// The built-in search: Ctrl+F opens the strip, typing searches incrementally over the display
/// text with a debounce, F3 walks the matches, the currency follows a match without touching
/// the selection, matching cells highlight, and collapsed groups holding matches expand for
/// the search and collapse back when it ends.
/// </summary>
public class SearchTests
{
    private class Row
    {
        public string Name { get; set; } = "";
        public int Age { get; set; }
        public string City { get; set; } = "";
    }

    private static ObservableCollection<Row> People() => new(
    [
        new Row { Name = "Ada Lovelace", Age = 36, City = "London" },
        new Row { Name = "Grace Hopper", Age = 45, City = "Arlington" },
        new Row { Name = "Edsger Dijkstra", Age = 46, City = "Eindhoven" },
        new Row { Name = "Alonzo Church", Age = 69, City = "London" },
    ]);

    private static KeplerGrid Grid()
    {
        var grid = new KeplerGrid();
        grid.Columns.Add(new Column { FieldName = "Name", Width = new GridLength(140) });
        grid.Columns.Add(new Column { FieldName = "Age", Width = new GridLength(90) });
        grid.Columns.Add(new Column { FieldName = "City", Width = new GridLength(110) });
        grid.ItemsSource = People();
        return grid;
    }

    private static Window Host(KeplerGrid grid)
    {
        var window = new Window { Width = 400, Height = 160, Content = grid };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static void Press(KeplerGrid grid, Window window, Key key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        grid.Focus();
        window.KeyPress(key, modifiers, PhysicalKey.None, null);
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>The debounce runs on real time: wait it out, then let the dispatcher run the (single-slice) scan.</summary>
    private static async System.Threading.Tasks.Task SetSearchText(KeplerGrid grid, Window window, string text)
    {
        grid.SetCurrentValue(KeplerGrid.SearchTextProperty, text);
        await System.Threading.Tasks.Task.Delay(300);
        Dispatcher.UIThread.RunJobs();
    }

    private static string _dummy(KeplerGrid grid) => "";

    private static CellContainer Cell(KeplerGrid grid, int row, int column) =>
        grid.Rows!.CellAt(row, column) ?? throw new InvalidOperationException($"cell {row}/{column} not realized");

    // ---- The strip ------------------------------------------------------------------------------

    [AvaloniaFact]
    public void CtrlF_opens_the_strip_and_Esc_over_it_closes()
    {
        var grid = Grid();
        var window = Host(grid);

        Press(grid, window, Key.F, RawInputModifiers.Control);
        Assert.True(grid.IsSearchOpen);
        Assert.True(window.FocusManager?.GetFocusedElement() is TextBox);

        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.None, null);   // Esc over the strip's box
        Dispatcher.UIThread.RunJobs();
        Assert.False(grid.IsSearchOpen);
    }

    [AvaloniaFact]
    public void AllowSearch_off_blocks_the_strip()
    {
        var grid = Grid();
        grid.AllowSearch = false;
        var window = Host(grid);

        Press(grid, window, Key.F, RawInputModifiers.Control);

        Assert.False(grid.IsSearchOpen);
        grid.OpenSearch();
        Assert.False(grid.IsSearchOpen);
    }

    // ---- Matching -------------------------------------------------------------------------------

    [AvaloniaFact]
    public async System.Threading.Tasks.Task Typing_searches_incrementally_over_the_display_text()
    {
        var grid = Grid();
        var window = Host(grid);
        grid.OpenSearch();
        Dispatcher.UIThread.RunJobs();

        grid.SetCurrentValue(KeplerGrid.SearchTextProperty, "dijk");
        Assert.Equal(0, grid.MatchCount);   // nothing yet: the debounce is running

        await Task.Delay(300);   // the debounce elapses
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(1, grid.MatchCount);
        Assert.Equal(0, grid.CurrentMatchIndex);
        Assert.Equal("Edsger Dijkstra", grid.CurrentItem is Row current ? current.Name : "");   // the currency sits on the first match
    }

    [AvaloniaFact]
    public async System.Threading.Tasks.Task Matches_highlight_their_cells()
    {
        var grid = Grid();
        var window = Host(grid);
        grid.OpenSearch();
        await SetSearchText(grid, window, "London");   // City of rows 0 and 3

        Assert.Equal(2, grid.MatchCount);
        var cell = Cell(grid, 0, 2);
        Assert.True(cell.IsMatch);
        Assert.True(cell.IsCurrentMatch);   // the first match is current
        Assert.Contains(":match", cell.Classes);
        Assert.False(Cell(grid, 1, 2).IsMatch);
    }

    [AvaloniaFact]
    public async System.Threading.Tasks.Task F3_walks_the_matches_and_wraps()
    {
        var grid = Grid();
        var window = Host(grid);
        grid.OpenSearch();
        await SetSearchText(grid, window, "London");   // rows 0 and 3

        Press(grid, window, Key.F3);
        Assert.Equal(1, grid.CurrentMatchIndex);
        Assert.Equal("Alonzo Church", grid.View.OfType<Row>().ElementAt(3).Name);

        Press(grid, window, Key.F3);
        Assert.Equal(0, grid.CurrentMatchIndex);   // wrapped around

        Press(grid, window, Key.F3, RawInputModifiers.Shift);
        Assert.Equal(1, grid.CurrentMatchIndex);   // backwards
    }

    [AvaloniaFact]
    public async System.Threading.Tasks.Task The_currency_follows_a_match_without_touching_the_selection()
    {
        var grid = Grid();
        var window = Host(grid);

        // Select row 3 first: the search must not disturb the selection.
        var cell = Cell(grid, 3, 0);
        var point = cell.TranslatePoint(new Point(cell.Bounds.Width / 2, cell.Bounds.Height / 2), window)!.Value;
        window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.Single(grid.SelectedItems);

        grid.OpenSearch();
        await SetSearchText(grid, window, "Grace");

        Assert.Equal("Grace Hopper", grid.CurrentItem is Row r ? r.Name : "");   // the currency moved to the match
        Assert.Single(grid.SelectedItems);   // the selection stayed
        Assert.Same(grid.SelectedItems[0], grid.View[3]);
    }

    [AvaloniaFact]
    public async System.Threading.Tasks.Task Clearing_the_text_clears_the_highlights()
    {
        var grid = Grid();
        var window = Host(grid);
        grid.OpenSearch();
        await SetSearchText(grid, window, "London");
        Assert.True(Cell(grid, 0, 2).IsMatch);

        await SetSearchText(grid, window, "");

        Assert.Equal(0, grid.MatchCount);
        Assert.False(Cell(grid, 0, 2).IsMatch);
    }

    // ---- Groups ---------------------------------------------------------------------------------

    [AvaloniaFact]
    public async System.Threading.Tasks.Task Collapsed_groups_with_matches_expand_for_the_search()
    {
        var grid = Grid();
        grid.GroupDescriptions.Add(new GroupDescription("City") { InitiallyExpanded = false });
        grid.ItemsSource = People();
        var window = Host(grid);
        Assert.DoesNotContain(grid.View.GetVisibleRows(), r => r.IsItem);   // collapsed: headers only, no item rows

        grid.OpenSearch();
        grid.SetCurrentValue(KeplerGrid.SearchTextProperty, "Dijkstra");
        await Task.Delay(300);
        Dispatcher.UIThread.RunJobs();

        var visibleItems = grid.View.GetVisibleRows().Where(r => r.IsItem).Select(r => r.Item as Row).ToList();
        Assert.Single(visibleItems);
        Assert.Equal("Edsger Dijkstra", visibleItems[0]!.Name);   // the group holding Dijkstra expanded for the search

        grid.CloseSearch();
        Dispatcher.UIThread.RunJobs();
        Assert.DoesNotContain(grid.View.GetVisibleRows(), r => r.IsItem);   // it collapsed back when the search ended
    }
}
