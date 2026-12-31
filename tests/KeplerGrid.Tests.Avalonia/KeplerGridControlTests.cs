using System.Collections.ObjectModel;
using Avalonia.Headless.XUnit;
using Avalonia.Automation.Peers;
using KeplerGrid.Data;
using Xunit;

namespace KeplerGrid.Tests.Avalonia;

public class ControlPerson
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int Age { get; set; }
}

public class KeplerGridControlTests
{
    private static ObservableCollection<ControlPerson> People(int count = 3) =>
        new(Enumerable.Range(1, count).Select(i => new ControlPerson { Id = i, Name = $"Person {i}", Age = 20 + i }));

    private static KeplerGrid Grid() => new();

    // ---- Items source and view -----------------------------------------------------------

    [AvaloniaFact]
    public void Setting_a_source_creates_a_view()
    {
        var grid = Grid();

        grid.ItemsSource = People();

        Assert.NotNull(grid.View);
        Assert.Equal(3, grid.View.Count);
        Assert.Equal(typeof(ControlPerson), grid.View.ItemType);
    }

    [AvaloniaFact]
    public void A_DataGridCollectionView_passed_as_the_source_is_used_directly()
    {
        var grid = Grid();
        var view = new DataGridCollectionView(People());

        grid.ItemsSource = view;

        Assert.Same(view, grid.View);
    }

    [AvaloniaFact]
    public void Changing_the_source_rebinds_the_view()
    {
        var grid = Grid();
        grid.ItemsSource = People(3);

        grid.ItemsSource = People(5);

        Assert.Equal(5, grid.View.Count);
    }

    [AvaloniaFact]
    public void A_null_source_yields_an_empty_view()
    {
        var grid = Grid();

        grid.ItemsSource = null;

        Assert.Empty(grid.View);
    }

    // ---- Columns ---------------------------------------------------------------------------

    [AvaloniaFact]
    public void Columns_are_auto_generated_from_the_item_properties()
    {
        var grid = Grid();

        grid.ItemsSource = People();

        Assert.Equal(["Id", "Name", "Age"], grid.Columns.Select(c => c.FieldName));
    }

    [AvaloniaFact]
    public void Adding_items_to_a_live_source_regenerates_nothing_but_the_view_updates()
    {
        var source = People(3);
        var grid = Grid();
        grid.ItemsSource = source;

        source.Add(new ControlPerson { Id = 4, Name = "Person 4", Age = 24 });

        Assert.Equal(4, grid.View.Count);
        Assert.Equal(3, grid.Columns.Count);   // shape unchanged
    }

    [Fact]
    public void Explicit_columns_suppress_auto_generation()
    {
        var grid = Grid();
        grid.Columns.Add(new Column { FieldName = "Name" });   // explicit column first...
        grid.ItemsSource = People();                            // ...so auto-generation is suppressed

        Assert.Single(grid.Columns);
        Assert.Equal("Name", grid.Columns[0].FieldName);
    }

    [Fact]
    public void AutoGenerateColumns_false_starts_with_no_columns()
    {
        var grid = Grid();
        grid.AutoGenerateColumns = false;

        grid.ItemsSource = People();

        Assert.Empty(grid.Columns);
    }

    [Fact]
    public void A_column_resolves_its_ItemProperty_by_field_name()
    {
        var grid = Grid();
        grid.ItemsSource = People();
        grid.AutoGenerateColumns = false;
        grid.Columns.Clear();
        var column = new Column { FieldName = "Name" };
        grid.Columns.Add(column);

        Assert.NotNull(column.ItemProperty);
        Assert.Equal("Name", column.ItemProperty!.Name);
    }

    [Fact]
    public void A_column_for_an_unknown_field_reports_a_field_error()
    {
        var grid = Grid();
        grid.ItemsSource = People();

        var column = new Column { FieldName = "Nope" };
        grid.Columns.Add(column);

        Assert.Null(column.ItemProperty);
        Assert.True(column.HasFieldError);
    }

    [Fact]
    public void The_effective_title_falls_back_to_the_field_name()
    {
        var grid = Grid();
        grid.AutoGenerateColumns = false;
        grid.ItemsSource = People();

        var column = new Column { FieldName = "Name", Title = "Full name" };
        grid.Columns.Add(column);
        Assert.Equal("Full name", column.EffectiveTitle);

        var untitled = new Column { FieldName = "Age" };
        grid.Columns.Add(untitled);
        Assert.Equal("Age", untitled.EffectiveTitle);
    }

    [Fact]
    public void Columns_lookup_by_field_name_is_case_insensitive()
    {
        var grid = Grid();
        grid.Columns.Add(new Column { FieldName = "Name" });
        grid.ItemsSource = People();

        Assert.NotNull(grid.Columns["name"]);
    }

    [Fact]
    public void Duplicate_field_names_are_rejected()
    {
        var grid = Grid();
        grid.Columns.Add(new Column { FieldName = "Name" });

        Assert.Throws<InvalidOperationException>(() => grid.Columns.Add(new Column { FieldName = "Name" }));
    }

    // ---- Automation --------------------------------------------------------------------------

    [AvaloniaFact]
    public void The_grid_creates_an_automation_peer_reporting_itself_as_a_data_grid()
    {
        var grid = new ExposedGrid();

        var peer = grid.ExposedPeer;

        Assert.IsType<KeplerGridAutomationPeer>(peer);
        Assert.Equal("KeplerGrid", peer!.GetClassName());
        Assert.Equal(AutomationControlType.DataGrid, peer.GetAutomationControlType());
    }

    private sealed class ExposedGrid : KeplerGrid
    {
        public AutomationPeer? ExposedPeer => OnCreateAutomationPeer();
    }
}
