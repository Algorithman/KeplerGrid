using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using KeplerGrid.Controls;
using KeplerGrid.Data;
using KeplerGrid.Editing;
using Xunit;

namespace KeplerGrid.Tests.Avalonia;

/// <summary>
/// An editable item that notifies: the view relays its changes the way a real model does.
/// </summary>
public class EditablePerson : INotifyPropertyChanged
{
    private string _name;
    private int _age;

    public EditablePerson(int id, string name, int age)
    {
        Id = id;
        _name = name;
        _age = age;
    }

    /// <summary>Getter-only on purpose: a read-only column.</summary>
    public int Id { get; }

    public string Name
    {
        get => _name;
        set { if (_name != value) { _name = value; OnPropertyChanged(nameof(Name)); } }
    }

    public int Age
    {
        get => _age;
        set { if (_age != value) { _age = value; OnPropertyChanged(nameof(Age)); } }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>The editing tests' shared fixture: a grid with a read-only Id and two text-editable columns.</summary>
internal static class EditTestHelpers
{
    public static CellEditor TextEditor() => new()
    {
        EditTemplate = new FuncDataTemplate<object>((_, _) =>
        {
            var box = new TextBox { Classes = { "kg-editor" } };
            box.Bind(TextBox.TextProperty, new CellEditorBinding().Build());
            return box;
        }),
        ActivationGestures = { new TextInputActivationGesture() },
    };

    public static ObservableCollection<EditablePerson> People(int count = 3) =>
        new(Enumerable.Range(1, count).Select(i => new EditablePerson(i, $"Person {i}", 20 + i)));

    /// <summary>Cell navigation (so the currency carries a column), explicit columns: Id (no editor), Name and Age with text editors.</summary>
    public static KeplerGrid Grid(IEnumerable<EditablePerson>? items = null, Action<ColumnCollection>? configure = null)
    {
        // Auto-generation off before the source arrives, or the source generates the columns first.
        var grid = new KeplerGrid { AutoGenerateColumns = false, NavigationBehavior = NavigationBehavior.CellOnly, ItemsSource = items ?? People() };
        grid.Columns.Add(new Column { FieldName = "Id", Width = new GridLength(100) });
        grid.Columns.Add(new Column { FieldName = "Name", Width = new GridLength(150), CellEditor = TextEditor() });
        grid.Columns.Add(new Column { FieldName = "Age", Width = new GridLength(100), CellEditor = TextEditor() });
        configure?.Invoke(grid.Columns);
        return grid;
    }

    public static Window Host(KeplerGrid grid, double height = 120)
    {
        var window = new Window { Width = 400, Height = height, Content = grid };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    /// <summary>A key press on the window. The grid takes focus first unless a cell is editing — the editor owns the keyboard then.</summary>
    public static void Press(KeplerGrid grid, Window window, Key key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        if (!grid.IsEditingCell)
        {
            grid.Focus();
        }

        window.KeyPress(key, modifiers, PhysicalKey.None, null);
        Dispatcher.UIThread.RunJobs();
    }

    public static void Type(Window window, string text)
    {
        window.KeyTextInput(text);
        Dispatcher.UIThread.RunJobs();
    }

    public static CellContainer Cell(KeplerGrid grid, int row, int column) =>
        grid.Rows!.CellAt(row, column) ?? throw new InvalidOperationException($"Cell {row},{column} is not realized.");

    public static TextBox EditorOf(KeplerGrid grid, int row, int column) =>
        Assert.IsType<TextBox>(KeplerGrid.FindEditorControl(Cell(grid, row, column)));

    public static void RunJobs() => Dispatcher.UIThread.RunJobs();
}

/// <summary>
/// The editing pipeline's spine: BeginEdit shows the cell's editor bound to a buffer, the
/// buffer reaches the item through the view's edit transaction on Enter, Escape restores, and the
/// recycling machinery never tears an editor down under the user.
/// </summary>
public class EditingTests
{
    // ---- Beginning -------------------------------------------------------------------------------

    [AvaloniaFact]
    public void BeginEdit_shows_the_cell_editor_bound_to_a_buffer_and_starts_the_view_transaction()
    {
        var grid = EditTestHelpers.Grid();
        var window = EditTestHelpers.Host(grid);
        grid.MoveCurrentToIndex(0, 1);

        Assert.True(grid.BeginEdit());

        Assert.True(grid.IsEditingRow);
        Assert.True(grid.IsEditingCell);
        Assert.Equal((0, 1), grid.EditingCell);
        Assert.Same(grid.View[0], grid.EditingItem);
        Assert.True(grid.View.IsEditingItem);
        var cell = EditTestHelpers.Cell(grid, 0, 1);
        Assert.True(cell.IsEditing);
        var editor = EditTestHelpers.EditorOf(grid, 0, 1);
        Assert.Equal("Person 1", editor.Text);
        Assert.Same(grid.View[0], editor.DataContext);
        Assert.True(editor.IsFocused);
        Assert.True(grid.Rows!.RealizedRows.Single(r => r.ItemIndex == 0).IsEditing);
    }

    [AvaloniaFact]
    public void BeginEdit_on_the_first_editable_column_when_the_currency_carries_none()
    {
        var grid = EditTestHelpers.Grid();
        grid.NavigationBehavior = NavigationBehavior.RowOnly;
        EditTestHelpers.Host(grid);
        grid.MoveCurrentToIndex(0);

        Assert.True(grid.BeginEdit());

        Assert.Equal((0, 1), grid.EditingCell);   // Id has no editor
    }

    [AvaloniaFact]
    public void BeginEdit_returns_false_on_a_read_only_column()
    {
        var grid = EditTestHelpers.Grid();
        EditTestHelpers.Host(grid);

        Assert.False(grid.BeginEdit(0, 0));
        Assert.False(grid.IsEditingRow);
    }

    [AvaloniaFact]
    public void CellEditBeginning_can_refuse_the_edit()
    {
        var grid = EditTestHelpers.Grid();
        EditTestHelpers.Host(grid);
        grid.CellEditBeginning += (_, e) => e.Cancel = true;

        Assert.False(grid.BeginEdit(0, 1));
        Assert.False(grid.IsEditingRow);
        Assert.False(grid.View.IsEditingItem);
    }

    [AvaloniaFact]
    public void The_grid_events_follow_the_begin_sequence()
    {
        var grid = EditTestHelpers.Grid();
        EditTestHelpers.Host(grid);
        var log = new List<string>();
        grid.CellEditBeginning += (_, _) => log.Add("cell beginning");
        grid.RowEditBeginning += (_, _) => log.Add("row beginning");
        grid.RowEditBegun += (_, _) => log.Add("row begun");
        grid.CellEditBegun += (_, _) => log.Add("cell begun");

        grid.BeginEdit(0, 1);

        Assert.Equal(["cell beginning", "row beginning", "row begun", "cell begun"], log);
    }

    [AvaloniaFact]
    public void RowEditBeginning_can_refuse_the_edit()
    {
        var grid = EditTestHelpers.Grid();
        EditTestHelpers.Host(grid);
        grid.RowEditBeginning += (_, e) => e.Cancel = true;

        Assert.False(grid.BeginEdit(0, 1));
        Assert.False(grid.View.IsEditingItem);
    }

    [AvaloniaFact]
    public void A_view_BeginningEdit_handler_refuses_through_the_grid_too()
    {
        var grid = EditTestHelpers.Grid();
        EditTestHelpers.Host(grid);
        grid.View.BeginningEdit += (_, e) => e.Cancel = true;

        Assert.False(grid.BeginEdit(0, 1));
        Assert.False(grid.IsEditingRow);
    }

    // ---- Commit -------------------------------------------------------------------------------

    [AvaloniaFact]
    public void Enter_pushes_the_buffer_into_the_item_through_the_view_commit()
    {
        var grid = EditTestHelpers.Grid();
        var window = EditTestHelpers.Host(grid);
        grid.MoveCurrentToIndex(0, 1);
        grid.BeginEdit();
        var item = (EditablePerson)grid.View[0];
        var log = new List<string>();
        grid.View.CommittingEdit += (_, _) => log.Add("committing");
        grid.View.EditCommitted += (_, _) => log.Add("committed");

        EditTestHelpers.EditorOf(grid, 0, 1).Text = "Ada";
        EditTestHelpers.RunJobs();
        EditTestHelpers.Press(grid, window, Key.Return);
        EditTestHelpers.RunJobs();

        Assert.Equal("Ada", item.Name);          // the handler saw the value in place
        Assert.Equal(["committing", "committed"], log);
        Assert.False(grid.IsEditingRow);
        Assert.False(grid.View.IsEditingItem);
    }

    [AvaloniaFact]
    public void Enter_moves_the_currency_to_the_next_editable_cell()
    {
        var grid = EditTestHelpers.Grid();
        var window = EditTestHelpers.Host(grid);
        grid.MoveCurrentToIndex(0, 1);
        grid.BeginEdit();

        EditTestHelpers.Press(grid, window, Key.Return);

        Assert.Equal((0, 2), (grid.SelectedIndex, grid.CurrentColumnIndex));
    }

    [AvaloniaFact]
    public void Enter_on_the_last_cell_moves_to_the_next_records_first_editable_cell()
    {
        var grid = EditTestHelpers.Grid();
        var window = EditTestHelpers.Host(grid);
        grid.MoveCurrentToIndex(0, 2);   // Age, the row's last editable cell
        grid.BeginEdit();

        EditTestHelpers.Press(grid, window, Key.Return);

        Assert.Equal((1, 1), (grid.SelectedIndex, grid.CurrentColumnIndex));   // the next record's first editable cell
    }

    [AvaloniaFact]
    public void Shift_Enter_moves_the_currency_to_the_previous_editable_cell()
    {
        var grid = EditTestHelpers.Grid();
        var window = EditTestHelpers.Host(grid);
        grid.MoveCurrentToIndex(1, 2);
        grid.BeginEdit();

        EditTestHelpers.Press(grid, window, Key.Return, RawInputModifiers.Shift);

        Assert.Equal((1, 1), (grid.SelectedIndex, grid.CurrentColumnIndex));
    }

    [AvaloniaFact]
    public void Shift_Enter_on_the_first_editable_cell_moves_to_the_previous_records_last_editable_cell()
    {
        var grid = EditTestHelpers.Grid();
        var window = EditTestHelpers.Host(grid);
        grid.MoveCurrentToIndex(1, 1);   // Name: the row's first editable cell (Id has no setter)
        grid.BeginEdit();

        EditTestHelpers.Press(grid, window, Key.Return, RawInputModifiers.Shift);

        Assert.Equal((0, 2), (grid.SelectedIndex, grid.CurrentColumnIndex));
    }

    [AvaloniaFact]
    public void After_commit_the_viewer_shows_the_new_value_and_the_grid_has_focus()
    {
        var grid = EditTestHelpers.Grid();
        var window = EditTestHelpers.Host(grid);
        grid.MoveCurrentToIndex(0, 1);
        grid.BeginEdit();

        EditTestHelpers.EditorOf(grid, 0, 1).Text = "Ada";
        EditTestHelpers.Press(grid, window, Key.Return);

        var cell = EditTestHelpers.Cell(grid, 1, 1);
        Assert.False(cell.IsEditing);
        Assert.False(cell.IsEditorDisplayed);
        Assert.Equal("Person 2", cell.Content);   // the viewer is back on the (new) current cell
        Assert.True(grid.IsFocused);
    }

    [AvaloniaFact]
    public void RowEditEnding_can_refuse_the_commit_and_keeps_the_editor()
    {
        var grid = EditTestHelpers.Grid();
        var window = EditTestHelpers.Host(grid);
        grid.MoveCurrentToIndex(0, 1);
        grid.BeginEdit();
        var item = (EditablePerson)grid.View[0];
        grid.RowEditEnding += (_, e) => e.Cancel = true;

        EditTestHelpers.EditorOf(grid, 0, 1).Text = "Ada";
        EditTestHelpers.Press(grid, window, Key.Return);

        Assert.Equal("Person 1", item.Name);
        Assert.True(grid.IsEditingCell);
        Assert.True(grid.View.IsEditingItem);
        Assert.True(EditTestHelpers.EditorOf(grid, 0, 1).IsFocused);
    }

    [AvaloniaFact]
    public void CellEditEnding_can_refuse_and_keeps_the_editor()
    {
        var grid = EditTestHelpers.Grid();
        var window = EditTestHelpers.Host(grid);
        grid.MoveCurrentToIndex(0, 1);
        grid.BeginEdit();
        grid.CellEditEnding += (_, e) => e.Cancel = true;

        EditTestHelpers.Press(grid, window, Key.Return);

        Assert.True(grid.IsEditingCell);
    }

    [AvaloniaFact]
    public void A_view_CommittingEdit_handler_refusing_keeps_the_editor_open()
    {
        var grid = EditTestHelpers.Grid();
        var window = EditTestHelpers.Host(grid);
        grid.MoveCurrentToIndex(0, 1);
        grid.BeginEdit();
        var item = (EditablePerson)grid.View[0];
        grid.View.CommittingEdit += (_, e) => e.Cancel = true;

        EditTestHelpers.EditorOf(grid, 0, 1).Text = "Ada";
        EditTestHelpers.Press(grid, window, Key.Return);

        Assert.Equal("Ada", item.Name);          // values are not rolled back by a refused commit
        Assert.True(grid.IsEditingCell);
        Assert.True(grid.View.IsEditingItem);
    }

    [AvaloniaFact]
    public void The_grid_events_follow_the_commit_sequence()
    {
        var grid = EditTestHelpers.Grid();
        var window = EditTestHelpers.Host(grid);
        grid.MoveCurrentToIndex(0, 1);
        grid.BeginEdit();
        var log = new List<string>();
        grid.RowEditEnding += (_, _) => log.Add("row ending");
        grid.CellEditEnding += (_, _) => log.Add("cell ending");
        grid.CellEditEnded += (_, _) => log.Add("cell ended");
        grid.RowEditEnded += (_, _) => log.Add("row ended");

        EditTestHelpers.Press(grid, window, Key.Return);

        Assert.Equal(["row ending", "cell ending", "cell ended", "row ended"], log);
    }

    // ---- Cancel -------------------------------------------------------------------------------

    [AvaloniaFact]
    public void Escape_restores_the_pre_edit_value_and_the_viewer()
    {
        var grid = EditTestHelpers.Grid();
        var window = EditTestHelpers.Host(grid);
        grid.MoveCurrentToIndex(0, 1);
        grid.BeginEdit();
        var item = (EditablePerson)grid.View[0];

        EditTestHelpers.EditorOf(grid, 0, 1).Text = "Ada";
        EditTestHelpers.Press(grid, window, Key.Escape);

        Assert.Equal("Person 1", item.Name);
        Assert.False(grid.IsEditingRow);
        Assert.False(grid.View.IsEditingItem);
        Assert.Equal("Person 1", EditTestHelpers.Cell(grid, 0, 1).Content);
        Assert.True(grid.IsFocused);
    }

    [AvaloniaFact]
    public void Escape_raises_the_cancel_events()
    {
        var grid = EditTestHelpers.Grid();
        var window = EditTestHelpers.Host(grid);
        grid.MoveCurrentToIndex(0, 1);
        grid.BeginEdit();
        var log = new List<string>();
        grid.CellEditCanceled += (_, _) => log.Add("cell canceled");
        grid.RowEditCanceled += (_, _) => log.Add("row canceled");
        grid.View.EditCanceled += (_, _) => log.Add("view canceled");

        EditTestHelpers.Press(grid, window, Key.Escape);

        Assert.Equal(["cell canceled", "view canceled", "row canceled"], log);
    }

    [AvaloniaFact]
    public void Escape_keeps_the_currency_where_it_was()
    {
        var grid = EditTestHelpers.Grid();
        var window = EditTestHelpers.Host(grid);
        grid.MoveCurrentToIndex(1, 2);
        var current = grid.CurrentItem;
        grid.BeginEdit();

        EditTestHelpers.Press(grid, window, Key.Escape);

        Assert.Same(current, grid.CurrentItem);
        Assert.Equal(2, grid.CurrentColumnIndex);
    }

    // ---- Leaving -------------------------------------------------------------------------------

    [AvaloniaFact]
    public void Moving_the_currency_to_another_row_commits_the_edit()
    {
        var grid = EditTestHelpers.Grid();
        var window = EditTestHelpers.Host(grid);
        grid.MoveCurrentToIndex(0, 1);
        grid.BeginEdit();
        var item = (EditablePerson)grid.View[0];

        EditTestHelpers.EditorOf(grid, 0, 1).Text = "Ada";
        EditTestHelpers.Press(grid, window, Key.Down);

        Assert.Equal("Ada", item.Name);
        Assert.False(grid.IsEditingRow);
        Assert.Equal(1, grid.SelectedIndex);
    }

    [AvaloniaFact]
    public void A_refused_commit_blocks_the_move()
    {
        var grid = EditTestHelpers.Grid();
        var window = EditTestHelpers.Host(grid);
        grid.MoveCurrentToIndex(0, 1);
        grid.BeginEdit();
        grid.RowEditEnding += (_, e) => e.Cancel = true;

        EditTestHelpers.Press(grid, window, Key.Down);

        Assert.True(grid.IsEditingCell);
        Assert.Same(grid.View[0], grid.CurrentItem);
    }

    [AvaloniaFact]
    public void Moving_to_another_cell_of_the_row_ends_the_cells_edit_but_keeps_the_row()
    {
        var grid = EditTestHelpers.Grid();
        var window = EditTestHelpers.Host(grid);
        grid.MoveCurrentToIndex(0, 1);
        grid.BeginEdit();
        var item = (EditablePerson)grid.View[0];

        EditTestHelpers.EditorOf(grid, 0, 1).Text = "Ada";
        grid.MoveCurrentToIndex(0, 2);   // the currency leaves the cell (no trigger begins a new edit)

        Assert.True(grid.IsEditingRow);                     // RowEndingEdit: the row waits for Enter
        Assert.False(grid.IsEditingCell);
        Assert.Equal("Person 1", item.Name);
        Assert.True(EditTestHelpers.Cell(grid, 0, 1).IsEditorDisplayed);   // the staged value stays visible
        Assert.Equal("Ada", EditTestHelpers.EditorOf(grid, 0, 1).Text);
        Assert.Same(grid.View[0], grid.CurrentItem);
        Assert.Equal(2, grid.CurrentColumnIndex);

        EditTestHelpers.Press(grid, window, Key.Return);
        Assert.Equal("Ada", item.Name);
    }

    [AvaloniaFact]
    public void Removing_the_edited_column_cancels_the_edit()
    {
        var grid = EditTestHelpers.Grid();
        EditTestHelpers.Host(grid);
        grid.MoveCurrentToIndex(0, 1);
        grid.BeginEdit();

        grid.Columns.Remove(grid.Columns["Name"]!);

        Assert.False(grid.IsEditingRow);
    }

    [AvaloniaFact]
    public void Replacing_the_items_source_cancels_the_edit()
    {
        var grid = EditTestHelpers.Grid();
        EditTestHelpers.Host(grid);
        grid.MoveCurrentToIndex(0, 1);
        grid.BeginEdit();

        grid.ItemsSource = EditTestHelpers.People(5);

        Assert.False(grid.IsEditingRow);
        Assert.False(grid.View.IsEditingItem);
    }

    [AvaloniaFact]
    public void Removing_the_edited_item_from_the_source_abandons_the_edit()
    {
        var people = EditTestHelpers.People();
        var grid = EditTestHelpers.Grid(people);
        EditTestHelpers.Host(grid);
        grid.MoveCurrentToIndex(0, 1);
        grid.BeginEdit();
        var canceled = false;
        grid.RowEditCanceled += (_, _) => canceled = true;

        people.Remove(people[0]);
        EditTestHelpers.RunJobs();

        Assert.False(grid.IsEditingRow);
        Assert.False(grid.View.IsEditingItem);
        Assert.True(canceled);
    }

    [AvaloniaFact]
    public void Driving_the_view_directly_ends_the_grids_edit()
    {
        var grid = EditTestHelpers.Grid();
        EditTestHelpers.Host(grid);
        grid.MoveCurrentToIndex(0, 1);
        grid.BeginEdit();
        var ended = false;
        grid.RowEditEnded += (_, _) => ended = true;

        grid.View.CommitEdit();
        EditTestHelpers.RunJobs();

        Assert.False(grid.IsEditingRow);
        Assert.True(ended);
    }

    // ---- Recycling -------------------------------------------------------------------------------

    [AvaloniaFact]
    public void An_edit_on_a_live_item_keeps_the_row_and_editor_realized()
    {
        var grid = EditTestHelpers.Grid();
        EditTestHelpers.Host(grid);
        grid.MoveCurrentToIndex(0, 1);
        grid.BeginEdit();
        grid.UpdateSourceTrigger = EditUpdateSourceTrigger.CellContentChanged;
        var row = grid.Rows!.RealizedRows.Single(r => r.ItemIndex == 0);
        var editor = EditTestHelpers.EditorOf(grid, 0, 1);
        var item = (EditablePerson)grid.View[0];

        editor.Text = "Ada";
        EditTestHelpers.RunJobs();

        Assert.Same(row, grid.Rows.RealizedRows.Single(r => r.ItemIndex == 0));   // no teardown
        Assert.Same(editor, EditTestHelpers.EditorOf(grid, 0, 1));
        Assert.True(grid.IsEditingCell);
        Assert.Equal("Ada", item.Name);                                              // pushed per change
    }

    [AvaloniaFact]
    public void An_in_place_item_change_rebinds_its_row_without_deselecting_it()
    {
        var grid = EditTestHelpers.Grid();
        EditTestHelpers.Host(grid);
        grid.MoveCurrentToIndex(0, 1);
        grid.AddToSelection(grid.View[0]);
        grid.AddToSelection(grid.View[1]);
        var row = grid.Rows!.RealizedRows.Single(r => r.ItemIndex == 0);

        ((EditablePerson)grid.View[0]).Age = 99;   // the view relays a Replace
        EditTestHelpers.RunJobs();

        Assert.Same(row, grid.Rows.RealizedRows.Single(r => r.ItemIndex == 0));
        Assert.Equal(2, grid.SelectedItems.Count);
        Assert.Equal(99, EditTestHelpers.Cell(grid, 0, 2).Content);
    }

    [AvaloniaFact]
    public void The_editing_row_survives_being_scrolled_out_of_the_viewport()
    {
        var grid = EditTestHelpers.Grid(EditTestHelpers.People(200));
        EditTestHelpers.Host(grid, height: 120);
        grid.MoveCurrentToIndex(0, 1);
        grid.BeginEdit();
        var editor = EditTestHelpers.EditorOf(grid, 0, 1);

        grid.Rows!.Offset = new Vector(0, 100 * 24);
        EditTestHelpers.RunJobs();

        Assert.True(grid.IsEditingCell);
        Assert.Contains(grid.Rows.RealizedRows, r => r.ItemIndex == 0);   // pinned
        Assert.Same(editor, EditTestHelpers.EditorOf(grid, 0, 1));

        grid.Rows.Offset = new Vector(0, 0);
        EditTestHelpers.RunJobs();
        Assert.Same(editor, EditTestHelpers.EditorOf(grid, 0, 1));
    }

    [AvaloniaFact]
    public void Editing_a_sorted_column_moves_the_row_on_commit_not_during_typing()
    {
        var grid = EditTestHelpers.Grid();
        var window = EditTestHelpers.Host(grid);
        grid.View.SortDescriptions.Add(new SortDescription("Name", SortDirection.Ascending));
        grid.UpdateSourceTrigger = EditUpdateSourceTrigger.CellContentChanged;
        EditTestHelpers.RunJobs();
        grid.MoveCurrentToIndex(0, 1);   // "Person 1"
        grid.BeginEdit();
        var item = (EditablePerson)grid.View[0];
        var editor = EditTestHelpers.EditorOf(grid, 0, 1);

        editor.Text = "Zed";
        EditTestHelpers.RunJobs();

        Assert.Equal(0, grid.View.IndexOf(item));      // still first while the edit lasts
        Assert.True(grid.IsEditingCell);

        EditTestHelpers.Press(grid, window, Key.Return);

        Assert.Equal(2, grid.View.IndexOf(item));      // sorted last on commit
        Assert.Same(item, grid.CurrentItem);           // and the currency followed it
    }

    [AvaloniaFact]
    public void Enter_after_the_edited_item_left_a_filter_lands_on_the_item_that_took_its_place()
    {
        var grid = EditTestHelpers.Grid();
        var window = EditTestHelpers.Host(grid);
        grid.View.ItemProperties["Age"]!.FilterCriterion = Filter.GreaterThan(20);
        grid.UpdateSourceTrigger = EditUpdateSourceTrigger.CellContentChanged;
        EditTestHelpers.RunJobs();
        grid.MoveCurrentToIndex(0, 2);   // Person 1's Age (21), edited per keystroke
        grid.BeginEdit();
        var item = (EditablePerson)grid.View[0];

        EditTestHelpers.EditorOf(grid, 0, 2).Text = "1";
        EditTestHelpers.RunJobs();

        Assert.True(grid.IsEditingCell);                 // the deferral kept the edit alive
        Assert.Equal(1, item.Age);                       // the value is in the item already
        Assert.Contains(item, grid.View);                // but the view has not re-filtered yet

        EditTestHelpers.Press(grid, window, Key.Return);

        Assert.Equal(-1, grid.View.IndexOf(item));
        // The currency lands on the item that took the place, then Enter walks on per its
        // contract: past that row's last editable cell, into the next record's first editable one.
        Assert.Equal("Person 3", ((EditablePerson)grid.CurrentItem!).Name);
        Assert.Equal((1, 1), (grid.SelectedIndex, grid.CurrentColumnIndex));
    }

    // ---- Programmatic writes -------------------------------------------------------------------------------

    [AvaloniaFact]
    public void TrySetCellValue_edits_through_the_view_transaction()
    {
        var grid = EditTestHelpers.Grid();
        EditTestHelpers.Host(grid);
        var log = new List<string>();
        grid.View.BeginningEdit += (_, _) => log.Add("beginning");
        grid.View.EditCommitted += (_, _) => log.Add("committed");

        Assert.True(grid.TrySetCellValue(1, 1, "Grace"));

        Assert.Equal("Grace", ((EditablePerson)grid.View[1]).Name);
        Assert.Equal(["beginning", "committed"], log);
        Assert.False(grid.IsEditingRow);
    }

    [AvaloniaFact]
    public void TrySetCellValue_during_an_edit_stages_next_to_the_users_values()
    {
        var grid = EditTestHelpers.Grid();
        EditTestHelpers.Host(grid);
        grid.MoveCurrentToIndex(0, 1);
        grid.BeginEdit();
        var item = (EditablePerson)grid.View[0];
        EditTestHelpers.EditorOf(grid, 0, 1).Text = "Ada";

        Assert.True(grid.TrySetCellValue(0, 2, 42));

        Assert.Equal(21, item.Age);                 // nothing committed yet
        Assert.True(grid.IsEditingCell);            // the user's edit is intact

        Assert.True(grid.EndEdit());
        Assert.Equal(42, item.Age);
        Assert.Equal("Ada", item.Name);
    }

    [AvaloniaFact]
    public void TrySetCellValue_refuses_a_read_only_cell()
    {
        var grid = EditTestHelpers.Grid();
        EditTestHelpers.Host(grid);

        Assert.False(grid.TrySetCellValue(0, 0, 99));
        Assert.False(grid.View.IsEditingItem);
    }
}
