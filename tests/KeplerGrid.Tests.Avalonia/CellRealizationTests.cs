using System.Collections.ObjectModel;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using KeplerGrid;
using KeplerGrid.Controls;
using KeplerGrid.Data;
using Xunit;

namespace KeplerGrid.Tests.Avalonia;

public class FkItem
{
    public int Id { get; set; }
    public int ManagerId { get; set; }
}

public class FkManager
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
}

public class CellRow
{
    public string F0 { get; set; } = "";
    public string F1 { get; set; } = "";
    public string F2 { get; set; } = "";
    public string F3 { get; set; } = "";
}

public class CellRealizationTests
{
    private static ObservableCollection<ControlPerson> People(int count = 3) =>
        new(Enumerable.Range(1, count).Select(i => new ControlPerson { Id = i, Name = $"Person {i}", Age = 20 + i }));

    private static ObservableCollection<CellRow> CellRows(int count = 3) =>
        new(Enumerable.Range(1, count).Select(i => new CellRow { F0 = $"R{i}-0", F1 = $"R{i}-1", F2 = $"R{i}-2", F3 = $"R{i}-3" }));

    private static KeplerGrid GridWithColumns(params Column[] columns)
    {
        var grid = new KeplerGrid();
        foreach (var column in columns)
        {
            grid.Columns.Add(column);
        }
        return grid;
    }

    private static Window Host(KeplerGrid grid, double width = 400, double height = 120)
    {
        var window = new Window { Width = width, Height = height, Content = grid };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static CellContainer Cell(RowContainer row, string fieldName) =>
        row.Cells.Single(c => c.Column!.FieldName == fieldName);

    // ---- Cell realization ---------------------------------------------------------------------

    [AvaloniaFact]
    public void Rows_realize_a_cell_for_every_visible_column()
    {
        var grid = GridWithColumns(
            new Column { FieldName = "Name" },
            new Column { FieldName = "Age", Visible = false },
            new Column { FieldName = "Id" });
        grid.ItemsSource = People();
        Host(grid);

        var presenter = grid.Rows!;
        Assert.Equal(3, presenter.RealizedCount);
        Assert.All(presenter.RealizedRows, row =>
            Assert.Equal(["Id", "Name"], row.Cells.Select(c => c.Column!.FieldName).OrderBy(f => f)));
    }

    [AvaloniaFact]
    public void Cell_content_is_the_field_value_through_the_item_property()
    {
        var grid = GridWithColumns(
            new Column { FieldName = "Name" },
            new Column { FieldName = "Age" });
        grid.ItemsSource = People();
        var view = grid.View;
        view.ItemProperties["Age"]!.DisplayTextConverter = value => $"age:{value}";
        Host(grid);

        var row = grid.Rows!.RealizedRows.Single(r => r.Index == 0);

        Assert.Equal("Person 1", Cell(row, "Name").Content);
        Assert.Equal("age:21", Cell(row, "Age").Content);
    }

    [AvaloniaFact]
    public void CellTemplate_renders_the_cell_content()
    {
        var template = new FuncDataTemplate<string>((value, _) => new TextBlock { Text = "T:" + value });
        var grid = GridWithColumns(new Column { FieldName = "Name", CellTemplate = template });
        grid.ItemsSource = People();
        Host(grid);

        var row = grid.Rows!.RealizedRows.Single(r => r.Index == 0);
        var cell = Cell(row, "Name");

        Assert.Same(template, cell.ContentTemplate);
        Assert.Equal("Person 1", cell.Content);
        var rendered = cell.GetVisualDescendants().OfType<TextBlock>().Single();
        Assert.Equal("T:Person 1", rendered.Text);
    }

    [AvaloniaFact]
    public void Recycled_cells_carry_the_template_and_rebind_the_item()
    {
        var template = new FuncDataTemplate<string>((value, _) => new TextBlock { Text = "T:" + value });
        var grid = GridWithColumns(new Column { FieldName = "Name", CellTemplate = template });
        grid.ItemsSource = People(20);
        Host(grid);

        grid.Rows!.Offset = new Vector(0, 240);
        Dispatcher.UIThread.RunJobs();

        var row = grid.Rows.RealizedRows.Single(r => r.Index == 10);
        var cell = Cell(row, "Name");

        Assert.Same(template, cell.ContentTemplate);
        Assert.Equal("Person 11", cell.Content);
        Assert.Equal("T:Person 11", cell.GetVisualDescendants().OfType<TextBlock>().Single().Text);
    }

    [AvaloniaFact]
    public void A_cell_returned_to_its_pool_is_reused_when_the_column_becomes_visible_again()
    {
        var grid = GridWithColumns(Enumerable.Range(0, 4).Select(i => new Column
        {
            FieldName = $"F{i}",
            Width = new GridLength(100),
        }).ToArray());
        grid.ItemsSource = CellRows();
        Host(grid, width: 250);

        var presenter = grid.Rows!;
        var firstWindow = presenter.RealizedRows.First().Cells.Select(c => c.Column!.FieldName).OrderBy(f => f).ToList();
        Assert.Equal(["F0", "F1", "F2"], firstWindow);

        var circulating = presenter.RealizedRows.SelectMany(r => r.Cells).ToHashSet();

        presenter.Offset = new Vector(100, 0);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["F1", "F2", "F3"], presenter.RealizedRows.First().Cells.Select(c => c.Column!.FieldName).OrderBy(f => f));

        presenter.Offset = new Vector(0, 0);
        Dispatcher.UIThread.RunJobs();

        // Cells cross rows and columns through the pools: after the round trip the same
        // instances circulate — nothing new was created and nothing was lost.
        var now = presenter.RealizedRows.SelectMany(r => r.Cells).ToHashSet();
        Assert.True(now.SetEquals(circulating));
        Assert.Equal("R1-0", Cell(presenter.RealizedRows.First(), "F0").Content);
    }

    [AvaloniaFact]
    public void Horizontal_scrolling_realizes_the_visible_column_window_per_row()
    {
        var grid = GridWithColumns(Enumerable.Range(0, 4).Select(i => new Column
        {
            FieldName = $"F{i}",
            Width = new GridLength(100),
        }).ToArray());
        grid.ItemsSource = CellRows();
        Host(grid, width: 250);

        var presenter = grid.Rows!;
        Assert.All(presenter.RealizedRows, row => Assert.Equal(3, row.Cells.Count));

        presenter.Offset = new Vector(100, 0);
        Dispatcher.UIThread.RunJobs();

        Assert.All(presenter.RealizedRows, row =>
        {
            Assert.Equal(3, row.Cells.Count);
            Assert.Equal(["F1", "F2", "F3"], row.Cells.Select(c => c.Column!.FieldName).OrderBy(f => f));
        });
        Assert.Equal("R1-3", Cell(presenter.RealizedRows.Single(r => r.Index == 0), "F3").Content);
    }

    // ---- Foreign keys ---------------------------------------------------------------------------

    [AvaloniaFact]
    public void Foreign_key_columns_show_the_display_value()
    {
        var managers = new ObservableCollection<FkManager>
        {
            new() { Id = 1, Name = "Alice" },
            new() { Id = 2, Name = "Bob" },
        };
        var view = new DataGridCollectionView(new ObservableCollection<FkItem>
        {
            new() { Id = 1, ManagerId = 2 },
        });
        view.ItemProperties["ManagerId"]!.ForeignKeyConfiguration = new ForeignKeyConfiguration
        {
            ItemsSource = managers,
            ValuePath = "Id",
            DisplayMemberPath = "Name",
        };

        var grid = GridWithColumns(new Column { FieldName = "ManagerId" });
        grid.ItemsSource = view;
        Host(grid);

        var row = grid.Rows!.RealizedRows.Single();
        Assert.Equal("Bob", Cell(row, "ManagerId").Content);
    }

    [AvaloniaFact]
    public void An_unknown_foreign_key_shows_the_raw_key_as_the_headers_do()
    {
        var managers = new ObservableCollection<FkManager>
        {
            new() { Id = 1, Name = "Alice" },
        };
        var view = new DataGridCollectionView(new ObservableCollection<FkItem>
        {
            new() { Id = 1, ManagerId = 42 },   // an orphan key: no manager 42
        });
        view.ItemProperties["ManagerId"]!.ForeignKeyConfiguration = new ForeignKeyConfiguration
        {
            ItemsSource = managers,
            ValuePath = "Id",
            DisplayMemberPath = "Name",
        };

        var grid = GridWithColumns(new Column { FieldName = "ManagerId" });
        grid.ItemsSource = view;
        Host(grid);

        // Not blank: the same text the group headers and the distinct-values list show for it.
        Assert.Equal(42, Cell(grid.Rows!.RealizedRows.Single(), "ManagerId").Content);
        Assert.Equal("42", view.ItemProperties["ManagerId"]!.GetDisplayText(42));
    }
}
