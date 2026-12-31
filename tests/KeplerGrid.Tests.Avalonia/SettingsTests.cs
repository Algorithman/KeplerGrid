using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using KeplerGrid.Data;
using KeplerGrid.Settings;
using Xunit;

namespace KeplerGrid.Tests.Avalonia;

/// <summary>
/// Settings persistence: save gathers the scoped state into the repository, load applies it to
/// a fresh grid — widths with units, positions, visibility, titles, the fixed count, the
/// multi-sort, grouping, filter criteria and auto-filter values (foreign keys as display
/// values), and the stat cells. The scope flags select what moves; unknown names are skipped.
/// </summary>
public class SettingsTests
{
    private class Row
    {
        public string Name { get; set; } = "";
        public int Age { get; set; }
        public string City { get; set; } = "";
    }

    private static ObservableCollection<Row> People() => new(
    [
        new Row { Name = "Ada", Age = 36, City = "London" },
        new Row { Name = "Grace", Age = 45, City = "Arlington" },
        new Row { Name = "Edsger", Age = 46, City = "Eindhoven" },
    ]);

    private static KeplerGrid Grid(ObservableCollection<Row>? source = null)
    {
        var grid = new KeplerGrid();
        grid.Columns.Add(new Column { FieldName = "Name", Width = new GridLength(140) });
        grid.Columns.Add(new Column { FieldName = "Age", Width = new GridLength(90) });
        grid.Columns.Add(new Column { FieldName = "City", Width = new GridLength(110) });
        grid.ItemsSource = source ?? People();
        return grid;
    }

    private static Window Host(KeplerGrid grid)
    {
        var window = new Window { Width = 460, Height = 160, Content = grid };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private sealed class MemoryRepository : ISettingsRepository
    {
        public Dictionary<string, string> Storage { get; } = new();

        public string? Load(string key) => Storage.TryGetValue(key, out var payload) ? payload : null;

        public void Save(string key, string settings) => Storage[key] = settings;
    }

    // ---- The seam ------------------------------------------------------------------------------

    [AvaloniaFact]
    public void Saving_without_a_repository_or_key_does_nothing()
    {
        var grid = Grid();
        Host(grid);

        Assert.False(grid.SaveUserSettings());

        grid.SettingsRepository = new MemoryRepository();
        Assert.False(grid.SaveUserSettings());   // still no key

        grid.SettingsKey = "grid";
        Assert.True(grid.SaveUserSettings());
    }

    [AvaloniaFact]
    public void Loading_without_payload_returns_false()
    {
        var grid = Grid();
        Host(grid);
        grid.SettingsRepository = new MemoryRepository();
        grid.SettingsKey = "grid";

        Assert.False(grid.LoadUserSettings());
    }

    [AvaloniaFact]
    public void Keys_isolate_the_payloads()
    {
        var repository = new MemoryRepository();
        var first = Grid();
        first.SettingsRepository = repository;
        first.SettingsKey = "first";
        Host(first);
        first.Columns["Age"]!.Width = new GridLength(333);

        var second = Grid();
        second.SettingsRepository = repository;
        second.SettingsKey = "second";
        Host(second);

        Assert.True(first.SaveUserSettings());
        Assert.True(second.SaveUserSettings());
        Assert.Equal(2, repository.Storage.Count);   // two payloads, no collision
    }

    // ---- The round trip ------------------------------------------------------------------------

    [AvaloniaFact]
    public void A_full_round_trip_restores_the_layout_and_state()
    {
        var repository = new MemoryRepository();

        var source = Grid();
        source.SettingsRepository = repository;
        source.SettingsKey = "grid";
        Host(source);

        // The state to remember: widths, positions, visibility, title, fixed count, sorts,
        // grouping, filters, auto-filter values, stat cells.
        source.Columns["Name"]!.Width = new GridLength(1, GridUnitType.Star);
        source.Columns["Age"]!.Width = new GridLength(60);
        source.Columns["Name"]!.VisiblePosition = 2;   // Name last
        source.Columns["City"]!.Visible = false;
        source.Columns["Age"]!.Title = "Years";
        source.FixedColumnCount = 1;
        source.View.SortDescriptions.Add(new SortDescription("Age", SortDirection.Descending));
        source.View.SortDescriptions.Add(new SortDescription("Name", SortDirection.Ascending));
        source.GroupDescriptions.Add(new GroupDescription("City"));
        source.View.SetFilterCriterion("Age", Filter.GreaterThan(30));
        source.View.ItemProperties["City"]!.AutoFilterValues.Add("London");
        source.StatCells.Add(new StatCellConfiguration(
            source.View.ItemProperties["Age"]!, Stats.Sum(source.View.ItemProperties["Age"]!))
        {
            Format = "N0",
            Culture = CultureInfo.InvariantCulture,
            Label = "Total",
            LabelPlacement = StatLabelPlacement.LabelBesideValue,
        });
        Dispatcher.UIThread.RunJobs();

        Assert.True(source.SaveUserSettings());

        // A fresh grid over a fresh source: nothing configured yet.
        var target = Grid(People());
        target.SettingsRepository = repository;
        target.SettingsKey = "grid";
        Host(target);

        Assert.True(target.LoadUserSettings());

        Assert.Equal(new GridLength(1, GridUnitType.Star), target.Columns["Name"]!.Width);
        Assert.Equal(new GridLength(60, GridUnitType.Pixel), target.Columns["Age"]!.Width);
        Assert.Equal(new[] { "Age", "City", "Name" }, target.Columns.Select(c => c.FieldName));   // Name moved last
        Assert.False(target.Columns["City"]!.Visible);
        Assert.Equal("Years", target.Columns["Age"]!.Title);
        Assert.Equal(1, target.FixedColumnCount);
        Assert.Equal(
        [
            new SortDescription("Age", SortDirection.Descending),
            new SortDescription("Name", SortDirection.Ascending),
        ], target.View.SortDescriptions.ToList());
        Assert.Equal(["City"], target.GroupDescriptions.Select(g => g.PropertyName));
        Assert.Equal(Filter.GreaterThan(30), target.View.ItemProperties["Age"]!.FilterCriterion);
        Assert.Equal("London", target.View.ItemProperties["City"]!.AutoFilterValues.Single());   // converted back to the column's type
        Assert.Single(target.StatCells);
        Assert.Equal("Total", target.StatCells[0].Label);
        Assert.Equal("Sum", target.StatCells[0].Function.Name);
        Assert.Equal("N0", target.StatCells[0].Format);
        Assert.Equal(StatLabelPlacement.LabelBesideValue, target.StatCells[0].LabelPlacement);
    }

    // ---- The scope -----------------------------------------------------------------------------

    [AvaloniaFact]
    public void The_scope_flags_select_what_moves()
    {
        var repository = new MemoryRepository();
        var source = Grid();
        source.SettingsRepository = repository;
        source.SettingsKey = "grid";
        source.UserSettingsScope = UserSettingsScope.Sorting;
        Host(source);
        source.Columns["Age"]!.Width = new GridLength(333);
        source.View.SortDescriptions.Add(new SortDescription("Age", SortDirection.Descending));

        Assert.True(source.SaveUserSettings());

        var target = Grid();
        target.SettingsRepository = repository;
        target.SettingsKey = "grid";
        target.UserSettingsScope = UserSettingsScope.All;
        Host(target);

        Assert.True(target.LoadUserSettings());

        Assert.Equal(SortDirection.Descending, target.View.GetSortDirection("Age"));   // the sort moved
        Assert.NotEqual(333, target.Columns["Age"]!.Width.Value);                      // the width did not
    }

    [AvaloniaFact]
    public void Unknown_column_names_are_skipped_on_load()
    {
        var repository = new MemoryRepository();
        repository.Storage["grid"] = """
            <?xml version="1.0" encoding="utf-16"?>
            <GridSettings xmlns:x="http://www.w3.org/2001/XMLSchema" xmlns:xsd="http://www.w3.org/2001/XMLSchema-instance">
              <Columns>
                <ColumnSetting FieldName="Gone" WidthValue="500" WidthUnit="Pixel" Position="0" Visible="true" />
                <ColumnSetting FieldName="Name" WidthValue="120" WidthUnit="Pixel" Position="1" Visible="true" />
              </Columns>
            </GridSettings>
            """;

        var grid = Grid();
        grid.SettingsRepository = repository;
        grid.SettingsKey = "grid";
        Host(grid);

        Assert.True(grid.LoadUserSettings());
        Assert.Equal(new GridLength(120, GridUnitType.Pixel), grid.Columns["Name"]!.Width);   // the known column applied
    }

    [AvaloniaFact]
    public void Duplicate_stat_cell_settings_collapse_to_one_on_load()
    {
        var repository = new MemoryRepository();
        repository.Storage["grid"] = """
            <?xml version="1.0" encoding="utf-16"?>
            <GridSettings xmlns:x="http://www.w3.org/2001/XMLSchema" xmlns:xsd="http://www.w3.org/2001/XMLSchema-instance">
              <StatCells>
                <StatCellSetting PropertyName="Age" Function="Average" Format="N1" Label="Avg age" LabelPlacement="LabelBesideValue" />
                <StatCellSetting PropertyName="Age" Function="Average" Format="N1" Label="Avg age" LabelPlacement="LabelBesideValue" />
                <StatCellSetting PropertyName="Age" Function="Sum" Format="N0" Label="Total age" LabelPlacement="LabelBesideValue" />
              </StatCells>
            </GridSettings>
            """;

        var grid = Grid();
        grid.SettingsRepository = repository;
        grid.SettingsKey = "grid";
        Host(grid);

        Assert.True(grid.LoadUserSettings());
        Assert.Equal(2, grid.StatCells.Count);   // the duplicated Average dropped, Sum kept
        Assert.Equal("Average", grid.StatCells[0].Function.Name);
        Assert.Equal("Sum", grid.StatCells[1].Function.Name);
    }

    // ---- Filters -------------------------------------------------------------------------------

    [AvaloniaFact]
    public void Filter_criteria_round_trip_through_their_expressions()
    {
        var grid = Grid();
        var repository = new MemoryRepository();
        grid.SettingsRepository = repository;
        grid.SettingsKey = "grid";
        Host(grid);

        grid.View.SetFilterCriterion("Name", Filter.StartsWith("A"));
        Assert.True(grid.SaveUserSettings());

        var target = Grid();
        target.SettingsRepository = repository;
        target.SettingsKey = "grid";
        Host(target);

        Assert.True(target.LoadUserSettings());
        Assert.Equal(Filter.StartsWith("A"), target.View.ItemProperties["Name"]!.FilterCriterion);
        var names = target.View.OfType<Row>().Select(r => r.Name).ToList();
        Assert.Equal(new[] { "Ada" }, names);
    }
}
