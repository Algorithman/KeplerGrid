using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using KeplerGrid.Editing;
using Xunit;

namespace KeplerGrid.Tests.Avalonia;

/// <summary>
/// Templated cells: a column's viewer template while a cell is shown, its editor template while
/// it edits, and the swap between them — with the editor bound to the cell's buffer through
/// <see cref="CellEditorBinding"/> and the item as its data context.
/// </summary>
public class TemplatedCellTests
{
    private sealed class UpperConverter : IValueConverter
    {
        public static readonly UpperConverter Instance = new();

        public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            value?.ToString()?.ToUpperInvariant();

        public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            value?.ToString()?.ToUpperInvariant();
    }

    private static KeplerGrid Grid(Action<ColumnCollection>? configure = null) =>
        EditTestHelpers.Grid(configure: configure);

    private static Control? ViewedControl(KeplerGrid grid, int row, int column) =>
        EditTestHelpers.Cell(grid, row, column).GetVisualDescendants().OfType<Control>().FirstOrDefault();

    [AvaloniaFact]
    public void A_cell_shows_the_columns_template_and_its_editor_replaces_it_while_editing()
    {
        var grid = Grid(columns => columns["Name"]!.CellTemplate = new FuncDataTemplate<object>((v, _) => new TextBlock { Text = "view:" + v, Classes = { "kg-view" } }));
        EditTestHelpers.Host(grid);

        var viewed = Assert.IsType<TextBlock>(ViewedControl(grid, 0, 1));
        Assert.Contains("kg-view", viewed.Classes);
        Assert.Equal("view:Person 1", viewed.Text);

        grid.MoveCurrentToIndex(0, 1);
        grid.BeginEdit();

        var editor = Assert.IsType<TextBox>(ViewedControl(grid, 0, 1));
        Assert.Contains("kg-editor", editor.Classes);
        Assert.Equal("Person 1", editor.Text);
    }

    [AvaloniaFact]
    public void The_viewer_is_back_after_a_commit_and_after_a_cancel()
    {
        var grid = Grid();
        var window = EditTestHelpers.Host(grid);

        grid.MoveCurrentToIndex(0, 1);
        grid.BeginEdit();
        EditTestHelpers.EditorOf(grid, 0, 1).Text = "Ada";
        EditTestHelpers.Press(grid, window, Key.Return);
        Assert.Equal("Ada", Assert.IsAssignableFrom<TextBlock>(ViewedControl(grid, 0, 1)).Text);   // the edited row's viewer re-read
        Assert.Equal("Person 2", Assert.IsAssignableFrom<TextBlock>(ViewedControl(grid, 1, 1)).Text);   // the currency moved down

        grid.MoveCurrentToIndex(0, 1);
        grid.BeginEdit();
        EditTestHelpers.EditorOf(grid, 0, 1).Text = "Changed";
        EditTestHelpers.Press(grid, window, Key.Escape);
        Assert.Equal("Ada", Assert.IsAssignableFrom<TextBlock>(ViewedControl(grid, 0, 1)).Text);   // restored
    }

    [AvaloniaFact]
    public void The_editors_data_context_is_the_item_so_a_template_can_bind_sibling_properties()
    {
        var grid = Grid(columns => columns["Name"]!.CellEditor = new CellEditor
        {
            EditTemplate = new FuncDataTemplate<object>((_, _) => new StackPanel
            {
                Children =
                {
                    new TextBlock { Name = "Sibling", Classes = { "kg-sibling" } }.BoundText("Age"),
                    new TextBox { Classes = { "kg-editor" } }.WithText(new CellEditorBinding().Build()),
                },
            }),
        });
        EditTestHelpers.Host(grid);
        grid.MoveCurrentToIndex(0, 1);
        grid.BeginEdit();

        var sibling = EditTestHelpers.Cell(grid, 0, 1).GetVisualDescendants().OfType<TextBlock>().Single(t => t.Classes.Contains("kg-sibling"));
        Assert.Equal("21", sibling.Text);   // Person 1's Age through a plain binding on the item
        Assert.Equal("Person 1", EditTestHelpers.EditorOf(grid, 0, 1).Text);
    }

    [AvaloniaFact]
    public void CellEditorBinding_applies_its_converter_between_the_buffer_and_the_editor()
    {
        var grid = Grid(columns => columns["Name"]!.CellEditor = new CellEditor
        {
            EditTemplate = new FuncDataTemplate<object>((_, _) => new TextBox { Classes = { "kg-editor" } }
                .WithText(new CellEditorBinding { Converter = UpperConverter.Instance }.Build())),
        });
        var window = EditTestHelpers.Host(grid);
        grid.MoveCurrentToIndex(0, 1);
        grid.BeginEdit();
        var item = (EditablePerson)grid.View[0];

        var editor = EditTestHelpers.EditorOf(grid, 0, 1);
        Assert.Equal("PERSON 1", editor.Text);   // the buffer shown through the converter
        editor.Text = "ada lovelace";
        EditTestHelpers.Press(grid, window, Key.Return);

        Assert.Equal("ADA LOVELACE", item.Name);   // and written back through it
    }

    [AvaloniaFact]
    public void Changing_the_cell_template_while_a_cell_edits_leaves_its_editor_alone()
    {
        var grid = Grid();
        var window = EditTestHelpers.Host(grid);
        grid.MoveCurrentToIndex(0, 1);
        grid.BeginEdit();
        var editor = EditTestHelpers.EditorOf(grid, 0, 1);

        grid.Columns["Name"]!.CellTemplate = new FuncDataTemplate<object>((v, _) => new TextBlock { Text = "new " + v });
        EditTestHelpers.RunJobs();

        Assert.Same(editor, ViewedControl(grid, 0, 1));
        Assert.True(grid.IsEditingCell);

        EditTestHelpers.Press(grid, window, Key.Escape);
        Assert.Equal("new Person 1", Assert.IsType<TextBlock>(ViewedControl(grid, 0, 1)).Text);
    }
}

internal static class ControlBindingExtensions
{
    public static T WithText<T>(this T control, BindingBase binding) where T : TextBox
    {
        control.Bind(TextBox.TextProperty, binding);
        return control;
    }

    public static TextBlock BoundText(this TextBlock control, string path)
    {
        control.Bind(TextBlock.TextProperty, new Binding(path));
        return control;
    }
}
