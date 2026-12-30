using System.Collections.Generic;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using KeplerGrid.Data;
using KeplerGrid.Editing;
using Xunit;

namespace KeplerGrid.Tests.Avalonia;

public enum Status { Draft, Review, Done }

/// <summary>An item with a boolean and an enum, for the check-box and combo editors.</summary>
public class StatusItem
{
    public StatusItem(int id, Status status, bool flag)
    {
        Id = id;
        Status = status;
        Flag = flag;
    }

    public int Id { get; }
    public Status Status { get; set; }
    public bool Flag { get; set; }
}

/// <summary>
/// Type-to-edit and activation gestures: the keystroke that starts the edit is replayed into the
/// editor that just appeared, so typing replaces a cell's text and Space or F4 operate the
/// check box or combo the moment the edit begins.
/// </summary>
public class TypeToEditTests
{
    private static CellEditor CheckBoxEditor() => new()
    {
        EditTemplate = new FuncDataTemplate<object>((_, _) =>
        {
            var box = new CheckBox { Classes = { "kg-editor" } };
            box.Bind(ToggleButton.IsCheckedProperty, new CellEditorBinding().Build());
            return box;
        }),
        ActivationGestures = { new KeyActivationGesture(Key.Space) },
    };

    private static CellEditor ComboEditor() => new()
    {
        EditTemplate = new FuncDataTemplate<object>((_, _) =>
        {
            var combo = new ComboBox { Classes = { "kg-editor" }, ItemsSource = Enum.GetValues(typeof(Status)) };
            combo.Bind(SelectingItemsControl.SelectedItemProperty, new CellEditorBinding().Build());
            return combo;
        }),
        ActivationGestures = { new KeyActivationGesture(Key.F4), new KeyActivationGesture(Key.Down, KeyModifiers.Alt), new KeyActivationGesture(Key.Space) },
    };

    private static KeplerGrid TextGrid() => EditTestHelpers.Grid();

    private static KeplerGrid StatusGrid()
    {
        var items = new List<StatusItem> { new(1, Status.Review, false), new(2, Status.Done, true) };
        var grid = new KeplerGrid { AutoGenerateColumns = false, NavigationBehavior = NavigationBehavior.CellOnly, ItemsSource = items };
        grid.Columns.Add(new Column { FieldName = "Id", Width = new GridLength(100) });
        grid.Columns.Add(new Column { FieldName = "Status", Width = new GridLength(150), CellEditor = ComboEditor() });
        grid.Columns.Add(new Column { FieldName = "Flag", Width = new GridLength(100), CellEditor = CheckBoxEditor() });
        return grid;
    }

    // ---- Type-to-edit ------------------------------------------------------------------------

    [AvaloniaFact]
    public void Typing_on_the_current_cell_starts_the_edit_and_the_text_replaces_the_content()
    {
        var grid = TextGrid();
        var window = EditTestHelpers.Host(grid);
        grid.MoveCurrentToIndex(0, 1);
        grid.Focus();

        EditTestHelpers.Type(window, "Q");

        Assert.True(grid.IsEditingCell);
        Assert.Equal("Q", EditTestHelpers.EditorOf(grid, 0, 1).Text);   // not "Person 1Q": the content was selected
        Assert.True(EditTestHelpers.EditorOf(grid, 0, 1).IsFocused);
    }

    [AvaloniaFact]
    public void Further_typing_goes_straight_into_the_editor()
    {
        var grid = TextGrid();
        var window = EditTestHelpers.Host(grid);
        grid.MoveCurrentToIndex(0, 1);
        grid.Focus();
        EditTestHelpers.Type(window, "Q");

        EditTestHelpers.Type(window, "ue");

        Assert.Equal("Que", EditTestHelpers.EditorOf(grid, 0, 1).Text);
        EditTestHelpers.Press(grid, window, Key.Return);
        Assert.Equal("Que", ((EditablePerson)grid.View[0]).Name);
    }

    [AvaloniaFact]
    public void Typing_does_nothing_without_the_ActivationGesture_trigger()
    {
        var grid = TextGrid();
        var window = EditTestHelpers.Host(grid);
        grid.EditTriggers = EditTriggers.BeginEditCommand;
        grid.MoveCurrentToIndex(0, 1);
        grid.Focus();

        EditTestHelpers.Type(window, "Q");

        Assert.False(grid.IsEditingRow);
    }

    [AvaloniaFact]
    public void Typing_does_nothing_when_the_editor_has_no_text_gesture()
    {
        var grid = EditTestHelpers.Grid(configure: columns => columns["Name"]!.CellEditor = new CellEditor
        {
            EditTemplate = EditTestHelpers.TextEditor().EditTemplate,
            ActivationGestures = { new KeyActivationGesture(Key.Space) },
        });
        var window = EditTestHelpers.Host(grid);
        grid.MoveCurrentToIndex(0, 1);
        grid.Focus();

        EditTestHelpers.Type(window, "Q");

        Assert.False(grid.IsEditingRow);
    }

    [AvaloniaFact]
    public void Typing_edits_the_first_editable_column_under_row_only_navigation()
    {
        var grid = TextGrid();
        var window = EditTestHelpers.Host(grid);
        grid.NavigationBehavior = NavigationBehavior.RowOnly;
        grid.MoveCurrentToIndex(0);
        grid.Focus();

        EditTestHelpers.Type(window, "Z");

        Assert.Equal((0, 1), grid.EditingCell);   // Id has no editor
        Assert.Equal("Z", EditTestHelpers.EditorOf(grid, 0, 1).Text);
    }

    // ---- Key gestures --------------------------------------------------------------------------

    [AvaloniaFact]
    public void Space_on_a_check_box_column_toggles_it_as_the_edit_begins()
    {
        var grid = StatusGrid();
        var window = EditTestHelpers.Host(grid);
        grid.UpdateSourceTrigger = EditUpdateSourceTrigger.CellContentChanged;
        grid.MoveCurrentToIndex(0, 2);
        var item = (StatusItem)grid.View[0];

        EditTestHelpers.Press(grid, window, Key.Space);

        Assert.True(grid.IsEditingCell);
        Assert.True(item.Flag);   // toggled from false by the replayed Space, pushed per change
        Assert.True(Assert.IsType<CheckBox>(KeplerGrid.FindEditorControl(EditTestHelpers.Cell(grid, 0, 2))).IsChecked);
    }

    [AvaloniaFact]
    public void F4_opens_a_combo_box_editor_as_the_edit_begins()
    {
        var grid = StatusGrid();
        var window = EditTestHelpers.Host(grid);
        grid.MoveCurrentToIndex(0, 1);

        EditTestHelpers.Press(grid, window, Key.F4);

        Assert.True(grid.IsEditingCell);
        Assert.True(Assert.IsType<ComboBox>(KeplerGrid.FindEditorControl(EditTestHelpers.Cell(grid, 0, 1))).IsDropDownOpen);
        Assert.Equal(Status.Review, ((StatusItem)grid.View[0]).Status);   // unchanged so far
    }

    [AvaloniaFact]
    public void Alt_Down_opens_a_combo_box_editor_instead_of_navigating()
    {
        var grid = StatusGrid();
        var window = EditTestHelpers.Host(grid);
        grid.MoveCurrentToIndex(0, 1);

        EditTestHelpers.Press(grid, window, Key.Down, RawInputModifiers.Alt);

        Assert.Equal((0, 1), grid.EditingCell);   // the currency did not move down
        Assert.True(Assert.IsType<ComboBox>(KeplerGrid.FindEditorControl(EditTestHelpers.Cell(grid, 0, 1))).IsDropDownOpen);
    }

    [AvaloniaFact]
    public void Space_on_a_check_box_column_does_not_toggle_the_row_selection()
    {
        var grid = StatusGrid();
        var window = EditTestHelpers.Host(grid);
        grid.MoveCurrentToIndex(0, 2);

        EditTestHelpers.Press(grid, window, Key.Space);

        Assert.True(grid.IsEditingCell);
        Assert.Empty(grid.SelectedItems);   // the gesture won over the selection toggle
    }
}
