using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Avalonia.Threading;
using KeplerGrid.Controls;
using KeplerGrid.Data;
using Xunit;

namespace KeplerGrid.Tests.Avalonia;

/// <summary>
/// The stats UI: the stat row shows one cell per configured column with the function computed
/// over the view's filtered items (recomputed as the view changes), auto-create fills the
/// rest with counts, placements and formats follow the configuration, group headers show the
/// inline stats, and the statistics editor window adds and removes cells.
/// </summary>
public class StatsTests
{
    private class Row
    {
        public string Name { get; set; } = "";
        public int Age { get; set; }
        public string City { get; set; } = "";
    }

    private static ObservableCollection<Row> People() => new(
    [
        new Row { Name = "Ada", Age = 20, City = "London" },
        new Row { Name = "Grace", Age = 30, City = "Arlington" },
        new Row { Name = "Edsger", Age = 40, City = "Eindhoven" },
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
        var window = new Window { Width = 400, Height = 180, Content = grid };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static StatRowPresenter StatRow(KeplerGrid grid) =>
        grid.GetVisualDescendants().OfType<StatRowPresenter>().Single();

    private static StatCell? CellOf(KeplerGrid grid, string fieldName) =>
        StatRow(grid).RealizedCells.SingleOrDefault(c => c.Column?.FieldName == fieldName);

    // ---- The stat row ---------------------------------------------------------------------------

    [AvaloniaFact]
    public void A_stat_cell_shows_the_function_over_the_filtered_items()
    {
        var grid = Grid();
        var window = Host(grid);
        Assert.False(StatRow(grid).IsVisible);   // nothing configured yet

        grid.StatCells.Add(new StatCellConfiguration(grid.View.ItemProperties["Age"]!, Stats.Sum(grid.View.ItemProperties["Age"]!)));
        Dispatcher.UIThread.RunJobs();

        Assert.True(StatRow(grid).IsVisible);
        var cell = CellOf(grid, "Age");
        Assert.NotNull(cell);
        Assert.Equal("Sum", cell!.Label);
        Assert.Equal("90", cell.Value);   // 20 + 30 + 40
    }

    [AvaloniaFact]
    public void The_value_recomputes_when_the_view_changes()
    {
        var grid = Grid();
        var window = Host(grid);
        grid.StatCells.Add(new StatCellConfiguration(grid.View.ItemProperties["Age"]!, Stats.Sum(grid.View.ItemProperties["Age"]!)));
        Dispatcher.UIThread.RunJobs();

        ((ObservableCollection<Row>)grid.ItemsSource!).Add(new Row { Name = "Extra", Age = 50, City = "Berlin" });
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("140", CellOf(grid, "Age")!.Value);
    }

    [AvaloniaFact]
    public void The_value_follows_a_filter()
    {
        var grid = Grid();
        Host(grid);
        grid.StatCells.Add(new StatCellConfiguration(grid.View.ItemProperties["Age"]!, Stats.Sum(grid.View.ItemProperties["Age"]!)));

        grid.View.SetFilterCriterion("Age", Filter.GreaterThan(25));
        grid.View.Refresh();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("70", CellOf(grid, "Age")!.Value);   // 30 + 40
    }

    [AvaloniaFact]
    public void Auto_create_fills_the_other_columns_with_counts()
    {
        var grid = Grid();
        grid.AutoCreateStatCells = true;
        grid.StatCells.Add(new StatCellConfiguration(grid.View.ItemProperties["Age"]!, Stats.Sum(grid.View.ItemProperties["Age"]!)));
        var window = Host(grid);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("90", CellOf(grid, "Age")!.Value);   // the explicit config
        Assert.Equal("3", CellOf(grid, "Name")!.Value);   // auto-created count
        Assert.Equal("Sum", CellOf(grid, "Age")!.Label);
        Assert.Equal("Count", CellOf(grid, "Name")!.Label);
    }

    [AvaloniaFact]
    public void Format_and_culture_follow_the_configuration()
    {
        var grid = Grid();
        var window = Host(grid);
        grid.StatCells.Add(new StatCellConfiguration(
            grid.View.ItemProperties["Age"]!, Stats.Sum(grid.View.ItemProperties["Age"]!))
        {
            Format = "N2",
            Culture = CultureInfo.InvariantCulture,
        });
        Dispatcher.UIThread.RunJobs();

        var cell = CellOf(grid, "Age");
        Assert.Equal("90.00", cell!.Value);
    }

    [AvaloniaFact]
    public void The_label_placement_follows_the_configuration()
    {
        var grid = Grid();
        var window = Host(grid);
        grid.StatCells.Add(new StatCellConfiguration(
            grid.View.ItemProperties["Age"]!, Stats.Sum(grid.View.ItemProperties["Age"]!))
        {
            LabelPlacement = StatLabelPlacement.LabelBesideValue,
        });
        Dispatcher.UIThread.RunJobs();
        var beside = CellOf(grid, "Age");

        Assert.Equal("Sum: 90", beside!.RenderedValue);

        grid.StatCells.Clear();
        grid.StatCells.Add(new StatCellConfiguration(
            grid.View.ItemProperties["Age"]!, Stats.Sum(grid.View.ItemProperties["Age"]!))
        {
            LabelPlacement = StatLabelPlacement.ValueOnly,
        });
        Dispatcher.UIThread.RunJobs();
        var only = CellOf(grid, "Age");
        Assert.Equal("90", only!.Value);
        Assert.Null(only.RenderedLabel);   // the placement hides the label
    }

    // ---- Group inline stats ---------------------------------------------------------------------

    [AvaloniaFact]
    public void Group_headers_show_the_inline_stats()
    {
        var grid = Grid();
        grid.GroupDescriptions.Add(new GroupDescription("City"));
        grid.ItemsSource = new ObservableCollection<Row>(
        [
            new Row { Name = "Ada", Age = 20, City = "London" },
            new Row { Name = "Alonzo", Age = 69, City = "London" },
        ]);
        Host(grid);
        grid.StatCells.Add(new StatCellConfiguration(grid.View.ItemProperties["Age"]!, Stats.Sum(grid.View.ItemProperties["Age"]!)));
        Dispatcher.UIThread.RunJobs();

        var header = grid.Rows!.RealizedGroupRows.Single();
        Assert.Contains("Sum: 89", header.StatsText);   // 20 + 69 within the group
    }

    // ---- The editor window ----------------------------------------------------------------------

    [AvaloniaFact]
    public void The_header_menu_offers_the_statistics_editor()
    {
        var grid = Grid();
        var window = Host(grid);

        var header = grid.Headers!.RealizedHeaders.First();
        var point = header.TranslatePoint(new Point(header.Bounds.Width / 2, header.Bounds.Height / 2), window)!.Value;
        window.MouseDown(point, MouseButton.Right, RawInputModifiers.None);
        window.MouseUp(point, MouseButton.Right, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        var menu = grid.HeaderContextMenu!;
        var entry = menu.Items.OfType<MenuItem>().Single(i => Equals(i.Header, "Statistics…"));
        entry.Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.NotNull(grid.StatsEditorWindow);   // opened (internal accessor on the grid)
        grid.StatsEditorWindow!.Close();
    }

    [AvaloniaFact]
    public void The_editor_window_adds_and_removes_stat_cells()
    {
        var grid = Grid();
        var window = Host(grid);
        grid.ShowStatsEditor();
        Dispatcher.UIThread.RunJobs();

        var editorWindow = grid.StatsEditorWindow!;
        var combos = editorWindow.GetVisualDescendants().OfType<ComboBox>().ToList();
        var buttons = editorWindow.GetVisualDescendants().OfType<Button>().ToList();

        // Column: Age (second), function: Sum (second).
        combos[0].SelectedIndex = 1;
        combos[1].SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs();
        buttons.Single(b => Equals(b.Content, "Add")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();

        Assert.Single(grid.StatCells);
        Assert.Equal("Age", grid.StatCells[0].Property.Name);
        Assert.Equal("Sum", grid.StatCells[0].Function.Name);

        // Remove it again through the list selection.
        var list = editorWindow.GetVisualDescendants().OfType<ListBox>().Single();
        list.SelectedIndex = 0;
        Dispatcher.UIThread.RunJobs();
        buttons.Single(b => Equals(b.Content, "Remove")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();

        Assert.Empty(grid.StatCells);
        editorWindow.Close();
    }
}
