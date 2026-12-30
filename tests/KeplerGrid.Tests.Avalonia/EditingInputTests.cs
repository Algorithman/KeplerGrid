using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using KeplerGrid.Controls;
using KeplerGrid.Editing;
using Xunit;

namespace KeplerGrid.Tests.Avalonia;

/// <summary>
/// The editing input surface: Tab walks the editable cells of a row, click and currency triggers
/// start edits, a press outside the editor commits, and a displayed editor takes a click as its
/// own edit.
/// </summary>
public class EditingInputTests
{
    // Column x ranges on the editing fixture: Id 0..100, Name 100..250, Age 250..350.

    private static void Click(KeplerGrid grid, Window window, double localX, int row)
    {
        var point = grid.Rows!.TranslatePoint(new Point(localX, row * 24 + 12), window)!.Value;
        window.MouseDown(point, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();   // a real press and release have a layout pass between them
        window.MouseUp(point, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    // ---- Tab -----------------------------------------------------------------------------------

    [AvaloniaFact]
    public void Tab_while_editing_moves_to_the_next_editable_column_and_edits_it()
    {
        var grid = EditTestHelpers.Grid();
        var window = EditTestHelpers.Host(grid);
        grid.MoveCurrentToIndex(0, 1);
        grid.BeginEdit();
        EditTestHelpers.EditorOf(grid, 0, 1).Text = "Ada";

        EditTestHelpers.Press(grid, window, Key.Tab);

        Assert.Equal((0, 2), grid.EditingCell);                         // Id is read-only: skipped
        Assert.Equal("21", EditTestHelpers.EditorOf(grid, 0, 2).Text);
        Assert.True(EditTestHelpers.Cell(grid, 0, 1).IsEditorDisplayed);   // Name's staged value still shown
        Assert.True(grid.IsEditingRow);

        EditTestHelpers.EditorOf(grid, 0, 2).Text = "30";
        EditTestHelpers.Press(grid, window, Key.Return);
        var item = (EditablePerson)grid.View[0];
        Assert.Equal("Ada", item.Name);
        Assert.Equal(30, item.Age);
    }

    [AvaloniaFact]
    public void Shift_Tab_moves_back_to_the_previous_editable_column()
    {
        var grid = EditTestHelpers.Grid();
        var window = EditTestHelpers.Host(grid);
        grid.MoveCurrentToIndex(0, 2);
        grid.BeginEdit();

        EditTestHelpers.Press(grid, window, Key.Tab, RawInputModifiers.Shift);

        Assert.Equal((0, 1), grid.EditingCell);
        Assert.Equal("Person 1", EditTestHelpers.EditorOf(grid, 0, 1).Text);
    }

    [AvaloniaFact]
    public void Tab_past_the_last_editable_column_commits_and_continues_on_the_next_row()
    {
        var grid = EditTestHelpers.Grid();
        var window = EditTestHelpers.Host(grid);
        grid.MoveCurrentToIndex(0, 2);
        grid.BeginEdit();
        EditTestHelpers.EditorOf(grid, 0, 2).Text = "30";

        EditTestHelpers.Press(grid, window, Key.Tab);

        Assert.Equal(30, ((EditablePerson)grid.View[0]).Age);   // committed
        Assert.Equal((1, 1), grid.EditingCell);                  // first editable cell of the row below
        Assert.Equal("Person 2", EditTestHelpers.EditorOf(grid, 1, 1).Text);
    }

    [AvaloniaFact]
    public void Tab_past_the_end_of_the_last_row_commits_and_stops()
    {
        var grid = EditTestHelpers.Grid();
        var window = EditTestHelpers.Host(grid);
        grid.MoveCurrentToIndex(2, 2);
        grid.BeginEdit();
        EditTestHelpers.EditorOf(grid, 2, 2).Text = "30";

        EditTestHelpers.Press(grid, window, Key.Tab);

        Assert.False(grid.IsEditingRow);
        Assert.Equal(30, ((EditablePerson)grid.View[2]).Age);
        Assert.Same(grid.View[2], grid.CurrentItem);
    }

    // ---- Click triggers ------------------------------------------------------------------------

    [AvaloniaFact]
    public void SingleClick_edits_the_clicked_cell()
    {
        var grid = EditTestHelpers.Grid();
        var window = EditTestHelpers.Host(grid);
        grid.EditTriggers |= EditTriggers.SingleClick;

        Click(grid, window, localX: 300, row: 1);

        Assert.Equal((1, 2), grid.EditingCell);
        Assert.Equal("22", EditTestHelpers.EditorOf(grid, 1, 2).Text);
        Assert.Equal(1, grid.SelectedIndex);   // the click still selected the row
    }

    [AvaloniaFact]
    public void ClickOnCurrentCell_edits_on_the_second_click_only()
    {
        var grid = EditTestHelpers.Grid();
        var window = EditTestHelpers.Host(grid);

        Click(grid, window, localX: 300, row: 1);
        Assert.False(grid.IsEditingRow);
        Assert.Same(grid.View[1], grid.CurrentItem);
        Assert.Equal(2, grid.CurrentColumnIndex);

        Click(grid, window, localX: 300, row: 1);
        Assert.Equal((1, 2), grid.EditingCell);
    }

    [AvaloniaFact]
    public void Without_click_triggers_a_click_only_moves_the_currency()
    {
        var grid = EditTestHelpers.Grid();
        var window = EditTestHelpers.Host(grid);
        grid.EditTriggers = EditTriggers.BeginEditCommand;

        Click(grid, window, localX: 300, row: 1);
        Click(grid, window, localX: 300, row: 1);

        Assert.False(grid.IsEditingRow);
    }

    // ---- Presses while editing -------------------------------------------------------------------

    [AvaloniaFact]
    public void A_press_outside_the_editor_commits_the_edit()
    {
        var grid = EditTestHelpers.Grid();
        var window = EditTestHelpers.Host(grid);
        grid.MoveCurrentToIndex(0, 1);
        grid.BeginEdit();
        EditTestHelpers.EditorOf(grid, 0, 1).Text = "Ada";

        Click(grid, window, localX: 50, row: 2);

        Assert.Equal("Ada", ((EditablePerson)grid.View[0]).Name);
        Assert.False(grid.IsEditingRow);
        Assert.Same(grid.View[2], grid.CurrentItem);
    }

    [AvaloniaFact]
    public void A_press_outside_the_editor_is_swallowed_when_the_commit_is_refused()
    {
        var grid = EditTestHelpers.Grid();
        var window = EditTestHelpers.Host(grid);
        grid.MoveCurrentToIndex(0, 1);
        grid.BeginEdit();
        grid.RowEditEnding += (_, e) => e.Cancel = true;

        Click(grid, window, localX: 50, row: 2);

        Assert.True(grid.IsEditingCell);
        Assert.Same(grid.View[0], grid.CurrentItem);
    }

    [AvaloniaFact]
    public void A_press_inside_the_editing_cell_keeps_the_edit()
    {
        var grid = EditTestHelpers.Grid();
        var window = EditTestHelpers.Host(grid);
        grid.MoveCurrentToIndex(0, 1);
        grid.BeginEdit();

        Click(grid, window, localX: 150, row: 0);

        Assert.True(grid.IsEditingCell);
        Assert.True(EditTestHelpers.EditorOf(grid, 0, 1).IsFocused);
    }

    [AvaloniaFact]
    public void A_press_on_a_header_commits_the_edit()
    {
        var grid = EditTestHelpers.Grid();
        var window = EditTestHelpers.Host(grid);
        grid.MoveCurrentToIndex(0, 1);
        grid.BeginEdit();
        EditTestHelpers.EditorOf(grid, 0, 1).Text = "Ada";
        var header = grid.Headers!.GetVisualDescendants().OfType<HeaderContainer>().First();
        var point = header.TranslatePoint(new Point(header.Bounds.Width / 2, header.Bounds.Height / 2), window)!.Value;

        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        EditTestHelpers.RunJobs();

        Assert.False(grid.IsEditingRow);
        Assert.Equal("Ada", ((EditablePerson)grid.View[0]).Name);
    }

    // ---- Currency triggers ----------------------------------------------------------------------

    [AvaloniaFact]
    public void CellIsCurrent_edits_whatever_cell_the_currency_lands_on()
    {
        var grid = EditTestHelpers.Grid();
        var window = EditTestHelpers.Host(grid);
        grid.MoveCurrentToIndex(0, 1);
        grid.EditTriggers = EditTriggers.CellIsCurrent;   // set after placing the currency: it edits on the next move

        EditTestHelpers.Press(grid, window, Key.Down);   // while nothing edits: a navigation key

        Assert.Equal((1, 1), grid.EditingCell);
        Assert.True(EditTestHelpers.EditorOf(grid, 1, 1).IsFocused);
    }

    [AvaloniaFact]
    public void CellIsCurrent_does_not_edit_a_read_only_current_cell()
    {
        var grid = EditTestHelpers.Grid();
        var window = EditTestHelpers.Host(grid);
        grid.EditTriggers = EditTriggers.CellIsCurrent;

        EditTestHelpers.Press(grid, window, Key.Down);   // the first key places the currency on (0, 0): Id, read-only

        Assert.Same(grid.View[0], grid.CurrentItem);
        Assert.False(grid.IsEditingRow);
    }

    [AvaloniaFact]
    public void RowIsCurrent_edits_the_first_editable_cell_of_the_row_the_currency_enters()
    {
        var grid = EditTestHelpers.Grid();
        var window = EditTestHelpers.Host(grid);
        grid.EditTriggers = EditTriggers.RowIsCurrent;

        EditTestHelpers.Press(grid, window, Key.Down);   // lands on (0, 0): Id is read-only, so Name edits
        Assert.Equal((0, 1), grid.EditingCell);

        EditTestHelpers.Press(grid, window, Key.Escape);
        EditTestHelpers.Press(grid, window, Key.Right);   // same row: nothing begins
        Assert.False(grid.IsEditingCell);
        Assert.Equal(2, grid.CurrentColumnIndex);
    }

    [AvaloniaFact]
    public void RowIsCurrent_under_row_only_navigation_edits_the_first_editable_cell()
    {
        var grid = EditTestHelpers.Grid();
        var window = EditTestHelpers.Host(grid);
        grid.NavigationBehavior = NavigationBehavior.RowOnly;
        grid.EditTriggers = EditTriggers.RowIsCurrent;

        EditTestHelpers.Press(grid, window, Key.Down);

        Assert.Equal((0, 1), grid.EditingCell);
    }

    // ---- Displayed editors ----------------------------------------------------------------------

    [AvaloniaFact]
    public void An_always_displayed_editor_shows_in_every_editable_cell_without_editing()
    {
        var grid = EditTestHelpers.Grid();
        EditTestHelpers.Host(grid);
        grid.CellEditorDisplayConditions = CellEditorDisplayConditions.Always;
        EditTestHelpers.RunJobs();

        Assert.All(new[] { 1, 2 }, c => Assert.True(EditTestHelpers.Cell(grid, 0, c).IsEditorDisplayed));
        Assert.True(EditTestHelpers.Cell(grid, 0, 0) is { IsEditorDisplayed: false });   // Id: no editor
        Assert.Equal("Person 1", EditTestHelpers.EditorOf(grid, 0, 1).Text);              // the buffer mirrors the item
        Assert.False(grid.IsEditingRow);
    }

    [AvaloniaFact]
    public void Clicking_a_displayed_editor_starts_its_edit_and_moves_the_currency()
    {
        var grid = EditTestHelpers.Grid();
        var window = EditTestHelpers.Host(grid);
        grid.CellEditorDisplayConditions = CellEditorDisplayConditions.Always;
        EditTestHelpers.RunJobs();

        Click(grid, window, localX: 300, row: 1);

        Assert.Equal((1, 2), grid.EditingCell);
        Assert.Same(grid.View[1], grid.CurrentItem);
        Assert.True(EditTestHelpers.EditorOf(grid, 1, 2).IsFocused);
    }

    [AvaloniaFact]
    public void A_check_box_displayed_editor_toggles_and_starts_the_edit_on_click()
    {
        var items = new List<StatusItem> { new(1, Status.Review, false) };
        var grid = new KeplerGrid { AutoGenerateColumns = false, NavigationBehavior = NavigationBehavior.CellOnly, ItemsSource = items, CellEditorDisplayConditions = CellEditorDisplayConditions.Always };
        grid.Columns.Add(new Column
        {
            FieldName = "Flag",
            Width = new GridLength(200),
            CellEditor = new CellEditor
            {
                EditTemplate = new FuncDataTemplate<object>((_, _) =>
                {
                    var box = new CheckBox { Classes = { "kg-editor" }, HorizontalAlignment = HorizontalAlignment.Center };
                    box.Bind(ToggleButton.IsCheckedProperty, new CellEditorBinding().Build());
                    return box;
                }),
            },
        });
        var window = EditTestHelpers.Host(grid);
        var item = items[0];

        Click(grid, window, localX: 100, row: 0);

        Assert.True(grid.IsEditingCell);   // the click into the displayed editor started the edit
        Assert.True(Assert.IsType<CheckBox>(KeplerGrid.FindEditorControl(EditTestHelpers.Cell(grid, 0, 0))).IsChecked);
        Assert.False(item.Flag);           // RowEndingEdit: the toggle is staged, not pushed yet

        Assert.True(grid.EndEdit());
        Assert.True(item.Flag);
    }
}
