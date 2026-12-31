using Avalonia.Headless.XUnit;
using Avalonia.Input;
using KeplerGrid.Data;
using KeplerGrid.Editing;
using Xunit;

namespace KeplerGrid.Tests.Avalonia;

/// <summary>
/// When an edited value reaches the item: at the row's commit (the default), when its own cell
/// edit ends, or on every change of the editor — and how Escape undoes each.
/// </summary>
public class UpdateSourceTriggerTests
{
    [AvaloniaFact]
    public void RowEndingEdit_keeps_the_value_in_the_buffer_until_the_row_commits()
    {
        var grid = EditTestHelpers.Grid();
        var window = EditTestHelpers.Host(grid);
        grid.MoveCurrentToIndex(0, 1);
        grid.BeginEdit();
        var item = (EditablePerson)grid.View[0];

        EditTestHelpers.EditorOf(grid, 0, 1).Text = "Ada";
        Assert.Equal("Person 1", item.Name);

        grid.MoveCurrentToIndex(0, 2);   // the cell's edit ends, the row's does not
        Assert.Equal("Person 1", item.Name);
        Assert.True(grid.IsEditingRow);

        EditTestHelpers.Press(grid, window, Key.Return);
        Assert.Equal("Ada", item.Name);
    }

    [AvaloniaFact]
    public void CellEndingEdit_pushes_when_the_cells_edit_ends()
    {
        var grid = EditTestHelpers.Grid();
        var window = EditTestHelpers.Host(grid);
        grid.UpdateSourceTrigger = EditUpdateSourceTrigger.CellEndingEdit;
        grid.MoveCurrentToIndex(0, 1);
        grid.BeginEdit();
        var item = (EditablePerson)grid.View[0];

        EditTestHelpers.EditorOf(grid, 0, 1).Text = "Ada";
        Assert.Equal("Person 1", item.Name);

        grid.MoveCurrentToIndex(0, 2);
        Assert.Equal("Ada", item.Name);             // pushed with the cell
        Assert.False(EditTestHelpers.Cell(grid, 0, 1).IsEditorDisplayed);   // nothing staged any more: the viewer shows it

        EditTestHelpers.Press(grid, window, Key.Return);
        Assert.Equal("Ada", item.Name);
    }

    [AvaloniaFact]
    public void Escape_after_a_CellEndingEdit_push_restores_through_the_view_snapshot()
    {
        var grid = EditTestHelpers.Grid();
        var window = EditTestHelpers.Host(grid);
        grid.UpdateSourceTrigger = EditUpdateSourceTrigger.CellEndingEdit;
        grid.MoveCurrentToIndex(0, 1);
        grid.BeginEdit();
        var item = (EditablePerson)grid.View[0];

        EditTestHelpers.EditorOf(grid, 0, 1).Text = "Ada";
        grid.MoveCurrentToIndex(0, 2);
        Assert.Equal("Ada", item.Name);

        EditTestHelpers.Press(grid, window, Key.Escape);
        Assert.Equal("Person 1", item.Name);
    }

    [AvaloniaFact]
    public void CellContentChanged_pushes_every_change_and_Escape_restores()
    {
        var grid = EditTestHelpers.Grid();
        var window = EditTestHelpers.Host(grid);
        grid.UpdateSourceTrigger = EditUpdateSourceTrigger.CellContentChanged;
        grid.MoveCurrentToIndex(0, 1);
        grid.BeginEdit();
        var item = (EditablePerson)grid.View[0];
        var editor = EditTestHelpers.EditorOf(grid, 0, 1);

        editor.Text = "A";
        Assert.Equal("A", item.Name);
        editor.Text = "Ad";
        Assert.Equal("Ad", item.Name);

        EditTestHelpers.Press(grid, window, Key.Escape);
        Assert.Equal("Person 1", item.Name);
    }

    [AvaloniaFact]
    public void CellContentChanged_pushes_while_the_editor_stays_put_on_a_sorted_view()
    {
        var grid = EditTestHelpers.Grid();
        var window = EditTestHelpers.Host(grid);
        grid.View.SortDescriptions.Add(new SortDescription("Name", SortDirection.Ascending));
        grid.UpdateSourceTrigger = EditUpdateSourceTrigger.CellContentChanged;
        EditTestHelpers.RunJobs();
        grid.MoveCurrentToIndex(0, 1);
        grid.BeginEdit();
        var item = (EditablePerson)grid.View[0];
        var editor = EditTestHelpers.EditorOf(grid, 0, 1);

        editor.Text = "Zed";
        EditTestHelpers.RunJobs();

        Assert.Equal("Zed", item.Name);
        Assert.Equal(0, grid.View.IndexOf(item));           // the deferral holds the sort
        Assert.Same(editor, EditTestHelpers.EditorOf(grid, 0, 1));
        Assert.True(grid.IsEditingCell);

        EditTestHelpers.Press(grid, window, Key.Return);
        Assert.Equal(2, grid.View.IndexOf(item));
    }
}
