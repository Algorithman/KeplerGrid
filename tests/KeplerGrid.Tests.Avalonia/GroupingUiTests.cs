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
using KeplerGrid.Data;
using Xunit;

namespace KeplerGrid.Tests.Avalonia;

/// <summary>
/// The grouping UI: the group-by area groups by a dragged header (at the boundary the pointer
/// is over), chips reorder by drag, leave the area to remove the level, and click-sort their
/// field; the rows walk renders group headers with counts, indent and expansion toggles;
/// clicking a header body selects its exact member set (three-state marker on the header); and
/// item clicks and currency keep mapping through the interleaved headers to the view indexes.
/// </summary>
public class GroupingUiTests
{
    public sealed class GroupPerson
    {
        public string Name { get; set; } = "";

        public string City { get; set; } = "";

        public int Dept { get; set; }
    }

    private static ObservableCollection<GroupPerson> People() => new(
    [
        new GroupPerson { Name = "Anna", City = "Berlin", Dept = 1 },
        new GroupPerson { Name = "Bob", City = "Berlin", Dept = 2 },
        new GroupPerson { Name = "Chen", City = "Amsterdam", Dept = 1 },
        new GroupPerson { Name = "Dana", City = "Berlin", Dept = 1 },
    ]);

    private static KeplerGrid Grid(ObservableCollection<GroupPerson> people, bool initiallyExpanded = true)
    {
        var grid = new KeplerGrid();
        grid.Columns.Add(new Column { FieldName = "Name", Width = new GridLength(100) });
        grid.Columns.Add(new Column { FieldName = "City", Width = new GridLength(100) });
        grid.Columns.Add(new Column { FieldName = "Dept", Width = new GridLength(100) });
        grid.ItemsSource = people;
        grid.GroupDescriptions.Add(new GroupDescription("City") { InitiallyExpanded = initiallyExpanded });
        return grid;
    }

    private static Window Host(KeplerGrid grid)
    {
        var window = new Window { Width = 400, Height = 400, Content = grid };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static Point WindowPoint(Visual visual, double x, double y) =>
        visual.TranslatePoint(new Point(x, y), visual.GetSelfAndVisualAncestors().OfType<Window>().Single())!.Value;

    private static void Click(KeplerGrid grid, Window window, Visual visual, double x, double y, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        var point = WindowPoint(visual, x, y);
        window.MouseDown(point, MouseButton.Left, modifiers);
        window.MouseUp(point, MouseButton.Left, modifiers);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Drag(Window window, Point from, Point to)
    {
        window.MouseDown(from, MouseButton.Left, RawInputModifiers.None);
        window.MouseMove(to, RawInputModifiers.None);
        window.MouseUp(to, MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    private static GroupRowContainer HeaderRow(KeplerGrid grid, string key) =>
        grid.Rows!.RealizedGroupRows.Single(r => r.Group!.Description!.PropertyName == "City" && Equals(r.Group.Key?.ToString(), key));

    private static string[] Selected(KeplerGrid grid) =>
        grid.SelectedItems.OfType<GroupPerson>().Select(p => p.Name).OrderBy(n => n).ToArray();

    [AvaloniaFact]
    public void Grouping_shows_headers_with_counts_and_members()
    {
        var grid = Grid(People());
        var window = Host(grid);

        Assert.Equal(2, grid.Rows!.RealizedGroupRows.Count);   // Amsterdam, Berlin
        Assert.Equal(["Amsterdam", "Berlin"], grid.Rows.RealizedGroupRows.OrderBy(r => r.Group!.Key?.ToString()).Select(r => r.KeyText));
        Assert.Equal(4, grid.Rows.RealizedRows.Count);   // all members visible (initially expanded)
        Assert.All(grid.Rows.RealizedGroupRows, r => Assert.Equal(0, r.Group!.Level));
    }

    [AvaloniaFact]
    public void Counts_show_the_own_level_size()
    {
        var grid = Grid(People());
        var window = Host(grid);

        Assert.Equal("×1", HeaderRow(grid, "Amsterdam").CountText);
        Assert.Equal("×3", HeaderRow(grid, "Berlin").CountText);
    }

    [AvaloniaFact]
    public void Foreign_key_headers_show_display_values_in_display_order()
    {
        var people = People();
        people.Add(new GroupPerson { Name = "Eve", City = "Berlin", Dept = 7 });   // an orphan key
        var grid = Grid(people, initiallyExpanded: false);
        grid.GroupDescriptions.Clear();
        var departments = new[]
        {
            new { Id = 1, Title = "Zeta" },
            new { Id = 2, Title = "Alpha" },
        };
        var property = grid.View.ItemProperties["Dept"]!;
        property.ForeignKeyConfiguration = new ForeignKeyConfiguration { ItemsSource = departments, ValuePath = "Id", DisplayMemberPath = "Title" };
        property.SortComparer = new ForeignKeyDisplayComparer(property.ForeignKeyConfiguration);   // the headers order as they read
        grid.GroupDescriptions.Add(new GroupDescription("Dept"));
        var window = Host(grid);

        // Keys still bucket; the headers show titles, in title order, and the orphan its key —
        // the same text the cells and the distinct-values list show.
        Assert.Equal([2, 1, 7], grid.View.RootGroup.Children.Select(g => g.Key));
        Assert.Equal(["Alpha", "Zeta", "7"], grid.Rows!.RealizedGroupRows.OrderBy(r => r.Bounds.Y).Select(r => r.KeyText));
        Assert.Equal("Zeta", grid.Columns["Dept"]!.ItemProperty!.GetDisplayText(1));
    }

    [AvaloniaFact]
    public void The_toggle_expands_and_collapses()
    {
        var grid = Grid(People());
        var window = Host(grid);

        var header = HeaderRow(grid, "Amsterdam");
        var toggle = header.GetVisualDescendants().OfType<Button>().Single();
        Click(grid, window, toggle, toggle.Bounds.Width / 2, toggle.Bounds.Height / 2);

        // Collapsed: the member left the walk; the containers were re-realized, so refetch.
        Assert.DoesNotContain(grid.Rows!.RealizedRows, r => ((GroupPerson)r.Item!).Name == "Chen");
        Assert.Equal("▶", HeaderRow(grid, "Amsterdam").GetVisualDescendants().OfType<Button>().Single().Content);

        toggle = HeaderRow(grid, "Amsterdam").GetVisualDescendants().OfType<Button>().Single();
        Click(grid, window, toggle, toggle.Bounds.Width / 2, toggle.Bounds.Height / 2);
        Assert.Contains(grid.Rows!.RealizedRows, r => ((GroupPerson)r.Item!).Name == "Chen");   // expanded again
        Assert.Equal("▼", HeaderRow(grid, "Amsterdam").GetVisualDescendants().OfType<Button>().Single().Content);
    }

    [AvaloniaFact]
    public void A_canceled_collapse_stays_expanded()
    {
        var grid = Grid(People());
        var window = Host(grid);

        grid.View.GroupCollapsing += (_, e) => e.Cancel = true;

        var header = HeaderRow(grid, "Amsterdam");
        var toggle = header.GetVisualDescendants().OfType<Button>().Single();
        Click(grid, window, toggle, toggle.Bounds.Width / 2, toggle.Bounds.Height / 2);

        Assert.Contains(grid.Rows!.RealizedRows, r => ((GroupPerson)r.Item!).Name == "Chen");   // still expanded
    }

    [AvaloniaFact]
    public void Uncollapsed_by_default_groups_start_collapsed()
    {
        var grid = Grid(People(), initiallyExpanded: false);
        var window = Host(grid);

        Assert.Empty(grid.Rows!.RealizedRows);   // headers only
        Assert.Equal(2, grid.Rows.RealizedGroupRows.Count);
    }

    [AvaloniaFact]
    public void Nested_levels_nest_and_indent()
    {
        var grid = Grid(People());
        grid.GroupDescriptions.Add(new GroupDescription("Dept") { InitiallyExpanded = true });
        var window = Host(grid);

        Assert.Equal(2, grid.GroupDescriptions.Count);
        Assert.Contains(grid.Rows!.RealizedGroupRows, r => r.Group!.Level == 1);
        Assert.All(grid.Rows.RealizedGroupRows.Where(r => r.Group!.Level == 1), r => Assert.True(r.KeyText is not null));
    }

    [AvaloniaFact]
    public void Body_click_selects_the_exact_member_set()
    {
        var grid = Grid(People());
        var window = Host(grid);

        var header = HeaderRow(grid, "Berlin");
        Click(grid, window, header, 80, header.Bounds.Height / 2);   // the body, past the toggle

        Assert.Equal(["Anna", "Bob", "Dana"], Selected(grid));   // exactly Berlin's members
        Assert.Equal(SelectionCoverage.All, header.SelectionState);

        Click(grid, window, header, 80, header.Bounds.Height / 2);
        Assert.Empty(Selected(grid));
        Assert.Equal(SelectionCoverage.None, header.SelectionState);
    }

    [AvaloniaFact]
    public void The_marker_shows_partial_coverage()
    {
        var grid = Grid(People());
        var window = Host(grid);

        grid.SelectedIndex = 0;   // the first member of Berlin's group
        Assert.Equal(SelectionCoverage.Partial, HeaderRow(grid, "Berlin").SelectionState);
        Assert.Equal(SelectionCoverage.None, HeaderRow(grid, "Amsterdam").SelectionState);
    }

    [AvaloniaFact]
    public void An_item_click_selects_the_item_under_the_visual_row()
    {
        var grid = Grid(People());
        var window = Host(grid);

        // The walk nests key-sorted groups, so visual rows and view indexes disagree.
        var bob = grid.Rows!.RealizedRows.Single(r => ((GroupPerson)r.Item!).Name == "Bob");
        Click(grid, window, bob, 50, bob.Bounds.Height / 2);

        var selected = Assert.Single(grid.SelectedItems.Cast<GroupPerson>());
        Assert.Equal("Bob", selected.Name);
        Assert.True(bob.IsSelected);
    }

    [AvaloniaFact]
    public void Currency_follows_the_visual_row_on_a_click()
    {
        var grid = Grid(People());
        var window = Host(grid);

        var chen = grid.Rows!.RealizedRows.Single(r => ((GroupPerson)r.Item!).Name == "Chen");
        Click(grid, window, chen, 50, chen.Bounds.Height / 2);

        Assert.Equal("Chen", Assert.IsType<GroupPerson>(grid.CurrentItem).Name);
    }

    [AvaloniaFact]
    public void Dragging_a_header_onto_the_area_groups_by_it()
    {
        var grid = Grid(People(), initiallyExpanded: false);
        grid.GroupDescriptions.Clear();
        var window = Host(grid);

        Assert.True(grid.GroupByArea!.PlaceholderVisible);

        var nameHeader = grid.Headers!.RealizedHeaders.Single(h => h.Column!.FieldName == "Name");
        var from = WindowPoint(nameHeader, nameHeader.Bounds.Width / 2, nameHeader.Bounds.Height / 2);
        var to = WindowPoint(grid.GroupByArea, 30, 8);
        Drag(window, from, to);

        Assert.Equal(["Name"], grid.GroupDescriptions.Select(d => d.PropertyName));
        Assert.False(grid.GroupByArea.PlaceholderVisible);
        Assert.NotEmpty(grid.Rows!.RealizedGroupRows);
    }

    [AvaloniaFact]
    public void Dragging_a_chip_reorders_the_levels()
    {
        var grid = Grid(People(), initiallyExpanded: false);
        grid.GroupDescriptions.Add(new GroupDescription("Dept"));
        var window = Host(grid);

        // City is level 0, Dept level 1: drag the City chip past the Dept chip.
        var chips = grid.GroupByArea!.Chips;
        Assert.Equal(2, chips.Count);
        var from = WindowPoint(chips[0], 20, chips[0].Bounds.Height / 2);
        var to = WindowPoint(chips[1], chips[1].Bounds.Width - 2, chips[1].Bounds.Height / 2);
        Drag(window, from, to);

        Assert.Equal(["Dept", "City"], grid.GroupDescriptions.Select(d => d.PropertyName));
    }

    [AvaloniaFact]
    public void Dragging_a_chip_out_removes_the_level()
    {
        var grid = Grid(People(), initiallyExpanded: false);
        var window = Host(grid);

        var chip = grid.GroupByArea!.Chips.Single();
        var from = WindowPoint(chip, 20, chip.Bounds.Height / 2);
        var to = WindowPoint(chip, 20, chip.Bounds.Height + 80);   // out of the area, into the rows
        Drag(window, from, to);

        Assert.Empty(grid.GroupDescriptions);
        Assert.True(grid.GroupByArea.PlaceholderVisible);
        Assert.Empty(grid.Rows!.RealizedGroupRows);
    }

    [AvaloniaFact]
    public void A_chip_click_sorts_by_the_field()
    {
        var grid = Grid(People(), initiallyExpanded: false);
        var window = Host(grid);

        var chip = grid.GroupByArea!.Chips.Single();
        Click(grid, window, chip, 12, chip.Bounds.Height / 2);

        Assert.Equal(["City"], grid.View.SortDescriptions.Select(d => d.PropertyName));
    }

    [AvaloniaFact]
    public void MaxGroupLevels_caps_the_levels()
    {
        var grid = Grid(People(), initiallyExpanded: false);
        grid.GroupDescriptions.Clear();
        grid.MaxGroupLevels = 1;
        var window = Host(grid);

        grid.GroupDescriptions.Add(new GroupDescription("City"));

        var nameHeader = grid.Headers!.RealizedHeaders.Single(h => h.Column!.FieldName == "Name");
        var from = WindowPoint(nameHeader, nameHeader.Bounds.Width / 2, nameHeader.Bounds.Height / 2);
        var to = WindowPoint(grid.GroupByArea!, 30, 8);
        Drag(window, from, to);

        Assert.Single(grid.GroupDescriptions);   // the cap refused the second level
        Assert.Equal("City", grid.GroupDescriptions.Single().PropertyName);
    }

    // ---- Keyboard navigation walks the visible rows -------------------------------------------

    private void Press(KeplerGrid grid, Window window, Key key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        grid.Focus();
        window.KeyPress(key, modifiers, PhysicalKey.None, null);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void Down_moves_through_the_visible_rows_in_walk_order()
    {
        var grid = Grid(People());
        var window = Host(grid);

        // The walk nests key-sorted groups, so its order (Amsterdam's Chen, then Berlin's
        // Anna/Bob/Dana) differs from the flat view order.
        Press(grid, window, Key.Down);
        Assert.Equal("Chen", Assert.IsType<GroupPerson>(grid.CurrentItem).Name);

        Press(grid, window, Key.Down);
        Assert.Equal("Anna", Assert.IsType<GroupPerson>(grid.CurrentItem).Name);   // not view order's "Anna first" accident — the walk continues Berlin

        Press(grid, window, Key.Down);
        Assert.Equal("Bob", Assert.IsType<GroupPerson>(grid.CurrentItem).Name);
    }

    [AvaloniaFact]
    public void Collapsed_groups_are_skipped_and_a_fully_collapsed_grid_does_not_move()
    {
        var grid = Grid(People(), initiallyExpanded: false);
        var window = Host(grid);

        Press(grid, window, Key.Down);
        Assert.Null(grid.CurrentItem);   // everything is hidden: the key does nothing
        Assert.Empty(grid.SelectedItems);

        grid.View.ExpandGroup(grid.View.RootGroup.Children.Single(g => Equals(g.Key, "Amsterdam")));
        Dispatcher.UIThread.RunJobs();

        Press(grid, window, Key.Down);
        Assert.Equal("Chen", Assert.IsType<GroupPerson>(grid.CurrentItem).Name);   // Amsterdam's member

        Press(grid, window, Key.Down);
        Assert.Equal("Chen", Assert.IsType<GroupPerson>(grid.CurrentItem).Name);   // Berlin is collapsed: no next visible item

        Press(grid, window, Key.Up);
        Assert.Equal("Chen", Assert.IsType<GroupPerson>(grid.CurrentItem).Name);   // no visible item upward either
    }

    [AvaloniaFact]
    public void Home_and_End_target_the_visible_ends()
    {
        var grid = Grid(People());
        grid.View.CollapseGroup(grid.View.RootGroup.Children.Single(g => Equals(g.Key, "Amsterdam")));
        var window = Host(grid);

        Press(grid, window, Key.End);
        Assert.Equal("Dana", Assert.IsType<GroupPerson>(grid.CurrentItem).Name);   // Berlin's last member

        Press(grid, window, Key.Home);
        Assert.Equal("Anna", Assert.IsType<GroupPerson>(grid.CurrentItem).Name);   // the first visible item
    }

    [AvaloniaFact]
    public void Shift_down_selects_only_the_visible_members()
    {
        var grid = Grid(People());
        var window = Host(grid);

        Press(grid, window, Key.Down);                          // Chen (Amsterdam)
        Press(grid, window, Key.Down, RawInputModifiers.Shift); // Anna (Berlin)

        Assert.Equal(["Anna", "Chen"], Selected(grid));   // Bob, sitting between them in view order, is not in the visual span
    }

    [AvaloniaFact]
    public void Ungrouping_backfills_the_plain_rows()
    {
        var grid = Grid(People());
        var window = Host(grid);

        grid.GroupDescriptions.Clear();
        Dispatcher.UIThread.RunJobs();

        Assert.Empty(grid.Rows!.RealizedGroupRows);
        Assert.Equal(4, grid.Rows.RealizedRows.Count);
    }
}
