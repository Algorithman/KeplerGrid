using System.Collections.ObjectModel;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using KeplerGrid;
using KeplerGrid.Controls;
using Xunit;

namespace KeplerGrid.Tests.Avalonia;

/// <summary>
/// Column presentation: the default cell text template with its alignment, trimming and
/// wrapping, and the header strip showing titles and tooltips over the shared column layout.
/// </summary>
public class ColumnPresentationTests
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

    private static void Host(KeplerGrid grid, double width = 400, double height = 120)
    {
        var window = new Window { Width = width, Height = height, Content = grid };
        window.Show();
        Dispatcher.UIThread.RunJobs();
    }

    private static CellContainer Cell(RowContainer row, string fieldName) =>
        row.Cells.Single(c => c.Column!.FieldName == fieldName);

    private static HeaderContainer Header(KeplerGrid grid, string fieldName) =>
        grid.Headers!.RealizedHeaders.Single(h => h.Column!.FieldName == fieldName);

    // ---- Cell text presentation -----------------------------------------------------------

    [AvaloniaFact]
    public void Default_cells_render_a_text_block_with_the_value()
    {
        var grid = GridWithColumns(new Column { FieldName = "Name" });
        grid.ItemsSource = People();
        Host(grid);

        var cell = Cell(grid.Rows!.RealizedRows.Single(r => r.Index == 0), "Name");
        var text = cell.GetVisualDescendants().OfType<TextBlock>().Single();

        Assert.Equal("Person 1", text.Text);
        Assert.Equal(TextAlignment.Left, text.TextAlignment);
    }

    [AvaloniaFact]
    public void Text_presentation_properties_apply_to_the_default_cells()
    {
        var grid = GridWithColumns(new Column
        {
            FieldName = "Name",
            TextAlignment = TextAlignment.Right,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextWrapping = TextWrapping.Wrap,
        });
        grid.ItemsSource = People();
        Host(grid);

        var text = Cell(grid.Rows!.RealizedRows.Single(r => r.Index == 0), "Name")
            .GetVisualDescendants().OfType<TextBlock>().Single();

        Assert.Equal(TextAlignment.Right, text.TextAlignment);
        Assert.Equal(TextTrimming.CharacterEllipsis, text.TextTrimming);
        Assert.Equal(TextWrapping.Wrap, text.TextWrapping);
    }

    [AvaloniaFact]
    public void Changing_text_presentation_updates_the_realized_cells()
    {
        var grid = GridWithColumns(new Column { FieldName = "Name" });
        grid.ItemsSource = People();
        Host(grid);

        grid.Columns["Name"]!.TextAlignment = TextAlignment.Center;
        Dispatcher.UIThread.RunJobs();

        var text = Cell(grid.Rows!.RealizedRows.Single(r => r.Index == 0), "Name")
            .GetVisualDescendants().OfType<TextBlock>().Single();
        Assert.Equal(TextAlignment.Center, text.TextAlignment);
    }

    // ---- Header strip ---------------------------------------------------------------------

    [AvaloniaFact]
    public void The_header_strip_realizes_titles_for_the_visible_columns()
    {
        var grid = GridWithColumns(new Column { FieldName = "Name" }, new Column { FieldName = "Age" });
        grid.ItemsSource = People();
        Host(grid);

        Assert.Equal(2, grid.Headers!.RealizedHeaders.Count);
        Assert.Equal("Name", Header(grid, "Name").Content);
        Assert.Equal("Age", Header(grid, "Age").Content);

        grid.Columns["Name"]!.Title = "Full name";
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("Full name", Header(grid, "Name").Content);
    }

    [AvaloniaFact]
    public void Headers_lay_out_over_the_column_slots()
    {
        var grid = GridWithColumns(new Column { FieldName = "Name" }, new Column { FieldName = "Age" });
        grid.ItemsSource = People();
        Host(grid);

        var nameHeader = Header(grid, "Name");
        Assert.Equal(0, nameHeader.Bounds.X);
        Assert.Equal(200, nameHeader.Bounds.Width);
        Assert.Equal(grid.Headers!.HeaderHeight, nameHeader.Bounds.Height);
    }

    [AvaloniaFact]
    public void Headers_carry_the_column_tooltip()
    {
        var grid = GridWithColumns(new Column { FieldName = "Name", Tooltip = "The person's name" });
        grid.ItemsSource = People();
        Host(grid);

        Assert.Equal("The person's name", ToolTip.GetTip(Header(grid, "Name")));
    }

    [AvaloniaFact]
    public void Headers_follow_the_rows_horizontal_offset()
    {
        var grid = GridWithColumns(Enumerable.Range(0, 4).Select(i => new Column
        {
            FieldName = $"F{i}",
            Width = new GridLength(100),
        }).ToArray());
        grid.ItemsSource = CellRows();
        Host(grid, width: 250);

        Assert.Equal(["F0", "F1", "F2"], grid.Headers!.RealizedHeaders.Select(h => h.Column!.FieldName).OrderBy(f => f));

        grid.Rows!.Offset = new Vector(100, 0);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(new Vector(100, 0), grid.Headers.Offset);
        Assert.Equal(["F1", "F2", "F3"], grid.Headers.RealizedHeaders.Select(h => h.Column!.FieldName).OrderBy(f => f));
    }

    [AvaloniaFact]
    public void Hiding_a_column_removes_its_header()
    {
        var grid = GridWithColumns(new Column { FieldName = "Name" }, new Column { FieldName = "Age" });
        grid.ItemsSource = People();
        Host(grid);

        grid.Columns["Age"]!.Visible = false;
        Dispatcher.UIThread.RunJobs();

        Assert.Single(grid.Headers!.RealizedHeaders);
        Assert.Equal("Name", grid.Headers.RealizedHeaders.Single().Content);
    }
}
