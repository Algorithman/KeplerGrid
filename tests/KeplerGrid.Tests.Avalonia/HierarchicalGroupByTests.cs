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
using KeplerGrid.Data;
using Xunit;

namespace KeplerGrid.Tests.Avalonia;

/// <summary>
/// The hierarchical group-by: the area shows a row of level chips per grouping context — the
/// view's root row plus one indented, titled row per visible detail configuration. Chips drag
/// within their row (reorder), onto another row (cross-context move of the same description),
/// out of the area (remove) and click-sort their field. Header drops accept on the root row
/// only — over a detail row the strip falls back to column reordering; detail grouping starts
/// in the band's own bar and flows in live (the bands share the configuration's collection).
/// </summary>
public class HierarchicalGroupByTests
{
    public class Certification
    {
        public string Name { get; set; } = "";
        public int Year { get; set; }
    }

    public class Employee
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public List<Certification> Certifications { get; } = new();
    }

    private static ObservableCollection<Employee> Employees() => new(
    [
        new Employee { Id = 1, Name = "Anna" },
        new Employee { Id = 2, Name = "Bob" },
    ]);

    private static KeplerGrid Grid(ObservableCollection<Employee>? employees = null)
    {
        var grid = new KeplerGrid();
        grid.Columns.Add(new Column { FieldName = "Id", Width = new GridLength(60) });
        grid.Columns.Add(new Column { FieldName = "Name", Width = new GridLength(140) });
        grid.ItemsSource = employees ?? Employees();

        grid.View.DetailDescriptions.Add(new PropertyDetailDescription("Certifications"));
        var configuration = new DetailConfiguration("Certifications") { Title = "Certifications", DetailHeight = 120 };
        configuration.Columns.Add(new Column { FieldName = "Name", Width = new GridLength(120) });
        configuration.Columns.Add(new Column { FieldName = "Year", Width = new GridLength(80) });
        grid.DetailConfigurations.Add(configuration);
        return grid;
    }

    private static Window Host(KeplerGrid grid)
    {
        var window = new Window { Width = 420, Height = 420, Content = grid };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static Point WindowPoint(Visual visual, double x, double y) =>
        visual.TranslatePoint(new Point(x, y), visual.GetSelfAndVisualAncestors().OfType<Window>().Single())!.Value;

    private static void Drag(Window window, Point from, Point to)
    {
        window.MouseDown(from, MouseButton.Left, RawInputModifiers.None);
        window.MouseMove(to, RawInputModifiers.None);
        window.MouseUp(to, MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    private static TextBlock NodeTitle(KeplerGrid grid) =>
        grid.GroupByArea!.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Classes.Contains("kg-groupby-node-title"));

    // ---- The tree -------------------------------------------------------------------------------

    [AvaloniaFact]
    public void The_area_renders_the_root_row_and_one_titled_row_per_visible_configuration()
    {
        var grid = Grid();
        var window = Host(grid);

        var nodes = grid.GroupByArea!.Nodes;
        Assert.Equal(2, nodes.Count);
        Assert.True(nodes[0].IsRoot);
        Assert.Equal(0, nodes[0].Level);
        Assert.False(nodes[1].IsRoot);
        Assert.Equal(1, nodes[1].Level);
        Assert.Equal("Certifications", nodes[1].Title);
    }

    [AvaloniaFact]
    public void A_configuration_row_shows_its_title_even_without_chips()
    {
        var grid = Grid();
        var window = Host(grid);

        Assert.True(grid.GroupByArea!.PlaceholderVisible);   // the view groups by nothing
        Assert.Single(grid.GroupByArea.Nodes, n => !n.IsRoot);   // the discovery row is there
        Assert.Empty(grid.GroupByArea.ChipsOf("Certifications"));
    }

    [AvaloniaFact]
    public void A_hidden_configuration_renders_no_row()
    {
        var grid = Grid();
        grid.DetailConfigurations["Certifications"]!.Visible = false;
        Host(grid);

        Assert.Single(grid.GroupByArea!.Nodes);   // only the root
    }

    [AvaloniaFact]
    public void The_configurations_rows_follow_the_collection_live()
    {
        var grid = Grid();
        var window = Host(grid);
        Assert.Equal(2, grid.GroupByArea!.Nodes.Count);

        var second = new DetailConfiguration("Extra") { Title = "Extra" };
        grid.DetailConfigurations.Add(second);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(3, grid.GroupByArea.Nodes.Count);
        Assert.Equal("Extra", grid.GroupByArea.Nodes[2].Title);

        grid.DetailConfigurations.Remove(second);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(2, grid.GroupByArea.Nodes.Count);
    }

    // ---- Cross-context chip moves ----------------------------------------------------------------

    [AvaloniaFact]
    public void Dragging_a_root_chip_onto_the_detail_row_moves_the_level()
    {
        var grid = Grid();
        grid.GroupDescriptions.Add(new GroupDescription("Name") { InitiallyExpanded = true });
        var window = Host(grid);

        var chip = grid.GroupByArea!.Chips.Single();
        var from = WindowPoint(chip, 20, chip.Bounds.Height / 2);
        var title = NodeTitle(grid);
        var to = WindowPoint(title, 40, title.Bounds.Height / 2);
        Drag(window, from, to);

        Assert.Empty(grid.GroupDescriptions);   // left the view
        Assert.Equal(["Name"], grid.DetailConfigurations["Certifications"]!.GroupDescriptions.Select(d => d.PropertyName));
    }

    [AvaloniaFact]
    public void Dragging_a_detail_chip_onto_the_root_row_moves_the_level_back()
    {
        var grid = Grid();
        grid.DetailConfigurations["Certifications"]!.GroupDescriptions.Add(new GroupDescription("Name"));
        var window = Host(grid);

        var chip = grid.GroupByArea!.ChipsOf("Certifications").Single();
        var from = WindowPoint(chip, 20, chip.Bounds.Height / 2);
        var to = WindowPoint(grid.GroupByArea, 60, 8);   // over the root row
        Drag(window, from, to);

        Assert.Empty(grid.DetailConfigurations["Certifications"]!.GroupDescriptions);
        Assert.Equal(["Name"], grid.GroupDescriptions.Select(d => d.PropertyName));
    }

    [AvaloniaFact]
    public void Dragging_a_detail_chip_out_of_the_area_removes_the_level()
    {
        var grid = Grid();
        grid.DetailConfigurations["Certifications"]!.GroupDescriptions.Add(new GroupDescription("Name"));
        var window = Host(grid);

        var chip = grid.GroupByArea!.ChipsOf("Certifications").Single();
        var from = WindowPoint(chip, 20, chip.Bounds.Height / 2);
        var to = WindowPoint(chip, 20, chip.Bounds.Height + 120);   // out, into the rows
        Drag(window, from, to);

        Assert.Empty(grid.DetailConfigurations["Certifications"]!.GroupDescriptions);
    }

    [AvaloniaFact]
    public void A_detail_chip_click_toggles_the_configurations_sort()
    {
        var grid = Grid();
        grid.DetailConfigurations["Certifications"]!.GroupDescriptions.Add(new GroupDescription("Name"));
        var window = Host(grid);

        var chip = grid.GroupByArea!.ChipsOf("Certifications").Single();
        var click = WindowPoint(chip, 12, chip.Bounds.Height / 2);
        window.MouseDown(click, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(click, MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        var sorts = grid.DetailConfigurations["Certifications"]!.SortDescriptions;
        var sort = Assert.Single(sorts);
        Assert.Equal("Name", sort.PropertyName);
        Assert.Equal(SortDirection.Ascending, sort.Direction);
        Assert.Empty(grid.View.SortDescriptions);   // the master is untouched
    }

    // ---- Header drops ----------------------------------------------------------------------------

    [AvaloniaFact]
    public void A_header_drop_over_the_root_row_still_groups_the_view()
    {
        var grid = Grid();
        var window = Host(grid);

        var header = grid.Headers!.RealizedHeaders.Single(h => h.Column!.FieldName == "Name");
        var from = WindowPoint(header, header.Bounds.Width / 2, header.Bounds.Height / 2);
        var to = WindowPoint(grid.GroupByArea!, 30, 8);   // the root row
        Drag(window, from, to);

        Assert.Equal(["Name"], grid.GroupDescriptions.Select(d => d.PropertyName));
        Assert.Empty(grid.DetailConfigurations["Certifications"]!.GroupDescriptions);
    }

    [AvaloniaFact]
    public void A_header_drop_over_a_detail_row_is_refused_and_reorders_instead()
    {
        var grid = Grid();
        var window = Host(grid);

        var header = grid.Headers!.RealizedHeaders.Single(h => h.Column!.FieldName == "Name");
        var from = WindowPoint(header, header.Bounds.Width / 2, header.Bounds.Height / 2);
        var title = NodeTitle(grid);
        var to = WindowPoint(title, 4, title.Bounds.Height / 2);
        Drag(window, from, to);

        Assert.Empty(grid.GroupDescriptions);   // the view did not group
        Assert.Empty(grid.DetailConfigurations["Certifications"]!.GroupDescriptions);   // neither did the relation
        Assert.Equal(["Name", "Id"], grid.Columns.Select(c => c.FieldName));   // the strip fell back to reordering
    }

    // ---- Live flow from the bands (M3 will make the bands share the collection) ------------------

    [AvaloniaFact]
    public void An_edit_on_the_configurations_collection_rebuilds_its_row()
    {
        var grid = Grid();
        var window = Host(grid);

        grid.DetailConfigurations["Certifications"]!.GroupDescriptions.Add(new GroupDescription("Year"));
        Dispatcher.UIThread.RunJobs();

        Assert.Single(grid.GroupByArea!.ChipsOf("Certifications"));
        Assert.Equal(1, grid.GroupByArea.Nodes[1].ChipCount);
    }

    // ---- Drop-boundary geometry -----------------------------------------------------------------

    internal static KeplerGrid GridWithTwoDetailChips()
    {
        var grid = Grid();
        var configuration = grid.DetailConfigurations["Certifications"]!;
        configuration.GroupDescriptions.Add(new GroupDescription("Name"));
        configuration.GroupDescriptions.Add(new GroupDescription("Year"));
        return grid;
    }

    [AvaloniaFact]
    public void The_drop_boundaries_on_a_titled_row_follow_the_chips_not_the_row()
    {
        var grid = GridWithTwoDetailChips();
        var window = Host(grid);

        // Chips: [Name][Year] after the indent and the "Certifications" title. Hovering over
        // Year's LEFT half must mark the boundary between the two chips — the pointer arrives
        // row-relative, and mixing that with chip-relative bounds once skewed every boundary on
        // titled rows rightward by the indent + title width.
        var chip = grid.GroupByArea!.ChipsOf("Certifications")[1];   // Year
        var press = WindowPoint(chip, chip.Bounds.Width / 2, chip.Bounds.Height / 2);
        var overItsLeftHalf = WindowPoint(chip, 4, chip.Bounds.Height / 2);
        window.MouseDown(press, MouseButton.Left, RawInputModifiers.None);
        window.MouseMove(overItsLeftHalf, RawInputModifiers.None);   // arms the drag and previews
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(("Certifications", 1), grid.GroupByArea.ActiveDrop);

        // Hovering left of all chips marks the first boundary.
        var title = NodeTitle(grid);
        var leftOfTheChips = WindowPoint(title, 20, title.Bounds.Height / 2);
        window.MouseMove(leftOfTheChips, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(("Certifications", 0), grid.GroupByArea.ActiveDrop);

        window.MouseUp(leftOfTheChips, MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void Dragging_a_chip_left_across_its_neighbor_reorders_in_a_titled_row()
    {
        var grid = GridWithTwoDetailChips();
        var window = Host(grid);

        // Grab Year and release left of all chips: it becomes the first level.
        var chip = grid.GroupByArea!.ChipsOf("Certifications")[1];
        var from = WindowPoint(chip, 20, chip.Bounds.Height / 2);
        var title = NodeTitle(grid);
        var to = WindowPoint(title, 20, title.Bounds.Height / 2);
        Drag(window, from, to);

        Assert.Equal(["Year", "Name"], grid.DetailConfigurations["Certifications"]!.GroupDescriptions.Select(d => d.PropertyName));
    }

    [AvaloniaFact]
    public void The_drop_mark_paints_at_the_marked_boundary_not_mid_panel()
    {
        var grid = GridWithTwoDetailChips();
        var window = Host(grid);

        var yearChip = grid.GroupByArea!.ChipsOf("Certifications")[1];
        var press = WindowPoint(yearChip, yearChip.Bounds.Width / 2, yearChip.Bounds.Height / 2);
        var hover = WindowPoint(yearChip, yearChip.Bounds.Width / 2 - 10, yearChip.Bounds.Height / 2);
        window.MouseDown(press, MouseButton.Left, RawInputModifiers.None);
        window.MouseMove(hover, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        // The mark's ARRANGED position, not its margin: a sized Border in a Stretch slot
        // centers itself in Avalonia — the mark used to paint mid-panel, roughly half a window
        // away from the boundary it reported.
        var markX = grid.GroupByArea.DropMarkBounds.X;
        var boundary = yearChip.TranslatePoint(new Point(0, 0), grid.GroupByArea)!.Value.X - 2;   // the gap before Year's margin
        Assert.True(Math.Abs(markX - boundary) <= 4, $"markX={markX} boundary={boundary}");

        window.MouseUp(hover, MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }
}
