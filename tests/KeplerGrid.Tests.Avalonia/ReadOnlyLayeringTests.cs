using System.Collections.Generic;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using KeplerGrid.Data;
using KeplerGrid.Editing;
using Xunit;

namespace KeplerGrid.Tests.Avalonia;

/// <summary>An item with a key and a per-row lock, for the row and key layers of read-only.</summary>
public class LockedItem
{
    public LockedItem(int id, string name, bool locked)
    {
        Id = id;
        Name = name;
        IsLocked = locked;
    }

    [GridKey]
    public int Id { get; set; }

    public string Name { get; set; }

    public bool IsLocked { get; set; }
}

/// <summary>
/// The read-only decision, layer by layer: the grid, the column, the item property (no setter,
/// or a key while editing), the row through a path, and the view's own permission — and that a
/// read-only cell never starts an edit and is stamped so a theme can show it.
/// </summary>
public class ReadOnlyLayeringTests
{
    private static KeplerGrid LockedGrid(out List<LockedItem> items)
    {
        items = [new(1, "Open", false), new(2, "Locked", true)];
        var grid = new KeplerGrid { AutoGenerateColumns = false, NavigationBehavior = NavigationBehavior.CellOnly, ItemsSource = items };
        grid.Columns.Add(new Column { FieldName = "Id", Width = new GridLength(100), CellEditor = EditTestHelpers.TextEditor() });
        grid.Columns.Add(new Column { FieldName = "Name", Width = new GridLength(150), CellEditor = EditTestHelpers.TextEditor() });
        return grid;
    }

    [AvaloniaFact]
    public void The_grid_read_only_gate_stops_every_edit()
    {
        var grid = EditTestHelpers.Grid();
        var window = EditTestHelpers.Host(grid);
        grid.ReadOnly = true;
        grid.MoveCurrentToIndex(0, 1);

        Assert.False(grid.CanBeginEdit);
        Assert.True(grid.IsCellReadOnly(0, 1));
        Assert.False(grid.BeginEdit());
        EditTestHelpers.Press(grid, window, Key.F2);
        Assert.False(grid.IsEditingRow);
        Assert.True(EditTestHelpers.Cell(grid, 0, 1).IsReadOnly);
    }

    [AvaloniaFact]
    public void A_column_read_only_gate_stops_that_column_only()
    {
        var grid = EditTestHelpers.Grid();
        EditTestHelpers.Host(grid);
        grid.Columns["Name"]!.ReadOnly = true;

        Assert.True(grid.IsCellReadOnly(0, 1));
        Assert.False(grid.IsCellReadOnly(0, 2));
        Assert.False(grid.BeginEdit(0, 1));
        Assert.True(grid.BeginEdit(0, 2));
    }

    [AvaloniaFact]
    public void A_getter_only_property_is_read_only_regardless_of_its_editor()
    {
        var grid = EditTestHelpers.Grid();
        EditTestHelpers.Host(grid);
        grid.Columns["Id"]!.CellEditor = EditTestHelpers.TextEditor();   // even with an editor

        Assert.True(grid.View.ItemProperties["Id"]!.IsReadOnly);
        Assert.False(grid.CanEditCell(0, 0));
        Assert.True(EditTestHelpers.Cell(grid, 0, 0).IsReadOnly);
    }

    [AvaloniaFact]
    public void A_key_property_is_read_only_while_editing()
    {
        var grid = LockedGrid(out _);
        EditTestHelpers.Host(grid);

        Assert.True(grid.View.ItemProperties["Id"]!.IsKey);
        Assert.True(grid.IsCellReadOnly(0, 0));
        Assert.False(grid.IsCellReadOnly(0, 1));
    }

    [AvaloniaFact]
    public void Clearing_a_columns_editor_falls_back_to_the_default_editor_for_the_type()
    {
        var grid = EditTestHelpers.Grid();
        EditTestHelpers.Host(grid);
        grid.Columns["Name"]!.CellEditor = null;
        EditTestHelpers.RunJobs();

        Assert.False(grid.IsCellReadOnly(0, 1));
        Assert.True(grid.BeginEdit(0, 1));
        Assert.IsType<TextBox>(KeplerGrid.FindEditorControl(EditTestHelpers.Cell(grid, 0, 1)));
    }

    [AvaloniaFact]
    public void A_property_of_a_type_without_any_editor_is_read_only()
    {
        var items = new List<OpaqueItem> { new(1, new Payload()) };
        var grid = new KeplerGrid { AutoGenerateColumns = false, NavigationBehavior = NavigationBehavior.CellOnly, ItemsSource = items };
        grid.Columns.Add(new Column { FieldName = "Id", Width = new GridLength(100) });
        grid.Columns.Add(new Column { FieldName = "Data", Width = new GridLength(150) });
        EditTestHelpers.Host(grid);

        Assert.False(grid.IsCellReadOnly(0, 0));   // int: the numeric editor
        Assert.True(grid.IsCellReadOnly(0, 1));    // an opaque class: no default editor
        Assert.True(EditTestHelpers.Cell(grid, 0, 1).IsReadOnly);
        Assert.False(grid.BeginEdit(0, 1));
    }

    public sealed class Payload;

    public sealed class OpaqueItem(int id, Payload data)
    {
        public int Id { get; set; } = id;
        public Payload Data { get; set; } = data;
    }

    [AvaloniaFact]
    public void RowReadOnlyPath_marks_only_the_matching_rows()
    {
        var grid = LockedGrid(out _);
        EditTestHelpers.Host(grid);
        grid.RowReadOnlyPath = "IsLocked";

        Assert.False(grid.IsCellReadOnly(0, 1));   // Open
        Assert.True(grid.IsCellReadOnly(1, 1));    // Locked
        Assert.False(EditTestHelpers.Cell(grid, 0, 1).IsReadOnly);
        Assert.True(EditTestHelpers.Cell(grid, 1, 1).IsReadOnly);
        Assert.True(grid.BeginEdit(0, 1));
    }

    [AvaloniaFact]
    public void A_bad_RowReadOnlyPath_fails_fast_when_set()
    {
        var grid = EditTestHelpers.Grid();
        EditTestHelpers.Host(grid);

        Assert.Throws<MissingMemberException>(() => grid.RowReadOnlyPath = "NoSuchFlag");
    }

    [AvaloniaFact]
    public void A_view_that_forbids_editing_makes_every_cell_read_only()
    {
        var grid = EditTestHelpers.Grid();
        EditTestHelpers.Host(grid);
        grid.View.AllowEdit = false;

        Assert.True(grid.IsCellReadOnly(0, 1));
        Assert.False(grid.BeginEdit(0, 1));
    }

    [AvaloniaFact]
    public void F2_edits_the_current_cell_and_is_consumed()
    {
        var grid = EditTestHelpers.Grid();
        var window = EditTestHelpers.Host(grid);
        grid.MoveCurrentToIndex(1, 2);

        EditTestHelpers.Press(grid, window, Key.F2);

        Assert.Equal((1, 2), grid.EditingCell);
        Assert.Equal("22", EditTestHelpers.EditorOf(grid, 1, 2).Text);
    }

    [AvaloniaFact]
    public void F2_does_nothing_without_the_BeginEditCommand_trigger()
    {
        var grid = EditTestHelpers.Grid();
        var window = EditTestHelpers.Host(grid);
        grid.EditTriggers = EditTriggers.None;
        grid.MoveCurrentToIndex(1, 2);

        EditTestHelpers.Press(grid, window, Key.F2);

        Assert.False(grid.IsEditingRow);
    }

    [AvaloniaFact]
    public void PreserveSelectionWhenEnteringEdit_off_selects_the_edited_cell()
    {
        var grid = EditTestHelpers.Grid();
        EditTestHelpers.Host(grid);
        grid.PreserveSelectionWhenEnteringEdit = false;

        grid.BeginEdit(1, 2);

        Assert.Equal(1, grid.SelectedIndex);
        Assert.Equal(2, grid.CurrentColumnIndex);
    }
}
