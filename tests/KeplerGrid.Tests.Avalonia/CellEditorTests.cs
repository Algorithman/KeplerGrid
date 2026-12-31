using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using KeplerGrid.Editing;
using Xunit;

namespace KeplerGrid.Tests.Avalonia;

/// <summary>Answers with a marked text box for items whose name starts with a prefix, null otherwise.</summary>
internal sealed class PrefixSelector(string prefix) : ICellEditorSelector
{
    public int Asked { get; private set; }

    public CellEditor? SelectCellEditor(Column column, object? item)
    {
        Asked++;
        return item is EditablePerson { Name: var name } && name.StartsWith(prefix, StringComparison.Ordinal)
            ? MarkedEditor()
            : null;
    }

    internal static CellEditor MarkedEditor() => new()
    {
        EditTemplate = new FuncDataTemplate<object>((_, _) => new TextBox { Classes = { "kg-editor", "kg-marked" } }
            .WithText(new CellEditorBinding().Build())),
    };
}

/// <summary>
/// Choosing editors per cell: the column's selector, the column's editor, the grid's selector and
/// the type default, most specific first — and the commit gate that keeps an editor reporting an
/// error open.
/// </summary>
public class CellEditorTests
{
    private static Control? EditorControl(KeplerGrid grid, int row, int column) =>
        KeplerGrid.FindEditorControl(EditTestHelpers.Cell(grid, row, column));

    [AvaloniaFact]
    public void A_column_selector_picks_the_editor_per_item()
    {
        var selector = new PrefixSelector("Person 2");
        var grid = EditTestHelpers.Grid(configure: columns => columns["Name"]!.CellEditorSelector = selector);
        EditTestHelpers.Host(grid);

        Assert.True(grid.BeginEdit(1, 1));
        Assert.Contains("kg-marked", Assert.IsType<TextBox>(EditorControl(grid, 1, 1)).Classes);
        grid.CancelEdit();

        Assert.True(grid.BeginEdit(0, 1));   // Person 1: no answer, the column's own editor
        Assert.DoesNotContain("kg-marked", Assert.IsType<TextBox>(EditorControl(grid, 0, 1)).Classes);
    }

    [AvaloniaFact]
    public void ResolveCellEditor_follows_the_precedence_column_selector_then_column_editor_then_grid_selector_then_default()
    {
        var grid = EditTestHelpers.Grid(configure: columns => columns["Name"]!.CellEditor = null);   // Name falls through; Age keeps its editor
        var columnSelector = new PrefixSelector("Person 2");
        var gridSelector = new PrefixSelector("Person 1");
        grid.Columns["Name"]!.CellEditorSelector = columnSelector;
        grid.CellEditorSelector = gridSelector;
        EditTestHelpers.Host(grid);
        var column = grid.Columns["Name"]!;
        var person1 = grid.View[0];
        var person2 = grid.View[1];

        static bool IsMarked(CellEditor editor) =>
            editor.EditTemplate!.Build(null) is TextBox { Classes: var classes } && classes.Contains("kg-marked");

        Assert.True(IsMarked(grid.ResolveCellEditor(column, person2)!));   // the column selector's answer
        Assert.True(IsMarked(grid.ResolveCellEditor(column, person1)!));   // column selector silent: the grid selector's answer

        grid.CellEditorSelector = null;
        var fallback = grid.ResolveCellEditor(column, person1)!;          // then the type default
        Assert.False(IsMarked(fallback));
        Assert.True(fallback.ActivationGestures.HasTextInput);

        grid.CellEditorSelector = gridSelector;                            // a column editor wins over the grid selector
        Assert.Same(grid.Columns["Age"]!.CellEditor, grid.ResolveCellEditor(grid.Columns["Age"]!, person1));
    }

    [AvaloniaFact]
    public void An_editor_still_reporting_an_error_blocks_the_commit_until_it_is_fixed()
    {
        var grid = EditTestHelpers.Grid();
        var window = EditTestHelpers.Host(grid);
        grid.MoveCurrentToIndex(0, 1);
        grid.BeginEdit();
        var editor = EditTestHelpers.EditorOf(grid, 0, 1);

        DataValidationErrors.SetError(editor, new InvalidOperationException("nope"));
        EditTestHelpers.Press(grid, window, Key.Return);
        Assert.True(grid.IsEditingCell);

        DataValidationErrors.ClearErrors(editor);
        EditTestHelpers.Press(grid, window, Key.Return);
        Assert.False(grid.IsEditingRow);
    }

    [AvaloniaFact]
    public void A_value_the_property_refuses_keeps_the_editor_open_with_the_error_on_it()
    {
        // Age is an int edited as text; a value the setter refuses surfaces on the editor.
        var people = EditTestHelpers.People();
        var grid = EditTestHelpers.Grid(people);
        var window = EditTestHelpers.Host(grid);
        var column = grid.Columns["Age"]!;
        grid.MoveCurrentToIndex(0, 2);
        grid.BeginEdit();
        EditTestHelpers.EditorOf(grid, 0, 2).Text = "forty";

        EditTestHelpers.Press(grid, window, Key.Return);

        Assert.True(grid.IsEditingCell);   // the conversion failed at the push
        Assert.Equal(21, people[0].Age);
    }

    // ---- Display conditions ----------------------------------------------------------------------

    [AvaloniaFact]
    public void CellIsCurrent_shows_the_editor_on_the_current_cell_only()
    {
        var grid = EditTestHelpers.Grid();
        EditTestHelpers.Host(grid);
        grid.CellEditorDisplayConditions = CellEditorDisplayConditions.CellIsCurrent;
        grid.MoveCurrentToIndex(1, 2);
        EditTestHelpers.RunJobs();

        Assert.True(EditTestHelpers.Cell(grid, 1, 2).IsEditorDisplayed);
        Assert.Equal("22", EditTestHelpers.EditorOf(grid, 1, 2).Text);   // the buffer mirrors the item
        Assert.False(EditTestHelpers.Cell(grid, 1, 1).IsEditorDisplayed);
        Assert.False(EditTestHelpers.Cell(grid, 0, 2).IsEditorDisplayed);
        Assert.False(grid.IsEditingRow);
    }

    [AvaloniaFact]
    public void RowIsCurrent_shows_editors_on_every_editable_cell_of_the_current_row()
    {
        var grid = EditTestHelpers.Grid();
        EditTestHelpers.Host(grid);
        grid.CellEditorDisplayConditions = CellEditorDisplayConditions.RowIsCurrent;
        grid.MoveCurrentToIndex(0, 2);
        EditTestHelpers.RunJobs();

        Assert.True(EditTestHelpers.Cell(grid, 0, 1).IsEditorDisplayed);
        Assert.True(EditTestHelpers.Cell(grid, 0, 2).IsEditorDisplayed);
        Assert.False(EditTestHelpers.Cell(grid, 0, 0).IsEditorDisplayed);   // read-only: never
        Assert.False(EditTestHelpers.Cell(grid, 1, 1).IsEditorDisplayed);
    }

    [AvaloniaFact]
    public void RowIsBeingEdited_shows_editors_on_the_edited_rows_other_cells()
    {
        var grid = EditTestHelpers.Grid();
        EditTestHelpers.Host(grid);
        grid.CellEditorDisplayConditions = CellEditorDisplayConditions.RowIsBeingEdited;
        grid.MoveCurrentToIndex(0, 1);
        Assert.False(EditTestHelpers.Cell(grid, 0, 2).IsEditorDisplayed);

        grid.BeginEdit();
        EditTestHelpers.RunJobs();

        Assert.True(EditTestHelpers.Cell(grid, 0, 2).IsEditorDisplayed);
        Assert.Equal("21", EditTestHelpers.EditorOf(grid, 0, 2).Text);
        Assert.False(EditTestHelpers.Cell(grid, 0, 2).IsEditing);
        Assert.False(EditTestHelpers.Cell(grid, 1, 1).IsEditorDisplayed);

        grid.CancelEdit();
        Assert.False(EditTestHelpers.Cell(grid, 0, 2).IsEditorDisplayed);
    }

    [AvaloniaFact]
    public void A_column_overrides_the_grids_display_conditions()
    {
        var grid = EditTestHelpers.Grid(configure: columns => columns["Age"]!.CellEditorDisplayConditions = CellEditorDisplayConditions.Always);
        EditTestHelpers.Host(grid);
        grid.CellEditorDisplayConditions = CellEditorDisplayConditions.None;
        EditTestHelpers.RunJobs();

        Assert.True(EditTestHelpers.Cell(grid, 0, 2).IsEditorDisplayed);
        Assert.False(EditTestHelpers.Cell(grid, 0, 1).IsEditorDisplayed);
    }

    [AvaloniaFact]
    public void MouseOverCell_shows_the_editor_under_the_pointer()
    {
        var grid = EditTestHelpers.Grid();
        var window = EditTestHelpers.Host(grid);
        grid.CellEditorDisplayConditions = CellEditorDisplayConditions.MouseOverCell;

        var overAge = grid.Rows!.TranslatePoint(new Point(300, 24 + 12), window)!.Value;
        window.MouseMove(overAge);
        EditTestHelpers.RunJobs();
        Assert.True(EditTestHelpers.Cell(grid, 1, 2).IsEditorDisplayed);
        Assert.False(EditTestHelpers.Cell(grid, 1, 1).IsEditorDisplayed);

        window.MouseMove(overAge + new Vector(0, 24));   // the same column, the row below
        EditTestHelpers.RunJobs();
        Assert.False(EditTestHelpers.Cell(grid, 1, 2).IsEditorDisplayed);
        Assert.True(EditTestHelpers.Cell(grid, 2, 2).IsEditorDisplayed);
    }

    [AvaloniaFact]
    public void MouseOverRow_shows_editors_on_the_whole_row_under_the_pointer()
    {
        var grid = EditTestHelpers.Grid();
        var window = EditTestHelpers.Host(grid);
        grid.CellEditorDisplayConditions = CellEditorDisplayConditions.MouseOverRow;

        var overRow = grid.Rows!.TranslatePoint(new Point(50, 12), window)!.Value;   // over the read-only Id cell
        window.MouseMove(overRow);
        EditTestHelpers.RunJobs();

        Assert.True(EditTestHelpers.Cell(grid, 0, 1).IsEditorDisplayed);
        Assert.True(EditTestHelpers.Cell(grid, 0, 2).IsEditorDisplayed);
        Assert.False(EditTestHelpers.Cell(grid, 1, 1).IsEditorDisplayed);

        window.MouseMove(overRow + new Vector(0, 48));
        EditTestHelpers.RunJobs();
        Assert.False(EditTestHelpers.Cell(grid, 0, 1).IsEditorDisplayed);
        Assert.True(EditTestHelpers.Cell(grid, 2, 1).IsEditorDisplayed);
    }
}
