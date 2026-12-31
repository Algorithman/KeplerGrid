using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using KeplerGrid;
using KeplerGrid.Controls;
using KeplerGrid.Data;
using KeplerGrid.Editing;
using Xunit;

namespace KeplerGrid.Tests.Avalonia;

/// <summary>A mutable row type the insertion tests create instances of through the view.</summary>
public class InsertionPerson
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
}

/// <summary>A row whose Id is the entity key: read-only while editing, editable on the insertion row.</summary>
public class KeyedInsertionPerson
{
    [GridKey]
    public int Id { get; set; }

    public string Name { get; set; } = "";
}

/// <summary>
/// The insertion row: the blank placeholder row below the data (opt-in via
/// <see cref="KeplerGrid.ShowInsertionRow"/>). It participates in navigation as the walk's
/// tail — the current marker can sit on it, it never selects, and it hides while a new item
/// is pending (the pending item takes its slot), returning when the insertion ends.
/// </summary>
public class InsertionRowTests
{
    private static List<InsertionPerson> People(int count) =>
        Enumerable.Range(1, count).Select(i => new InsertionPerson { Id = i, Name = $"P{i}" }).ToList();

    private static KeplerGrid Grid(int count = 2, NavigationBehavior behavior = NavigationBehavior.CellOnly)
    {
        var grid = new KeplerGrid
        {
            ShowInsertionRow = true,
            NavigationBehavior = behavior,
            ItemsSource = new DataGridCollectionView(People(count)),
        };
        return grid;
    }

    private static Window Host(KeplerGrid grid)
    {
        var window = new Window { Width = 400, Height = 160, Content = grid };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static void PressKey(KeplerGrid grid, Window window, Key key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        grid.Focus();
        window.KeyPress(key, modifiers, PhysicalKey.None, null);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Click(KeplerGrid grid, Window window, double localX, double localY)
    {
        var point = grid.Rows!.TranslatePoint(new Point(localX, localY), window)!.Value;
        window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    private static double RowY(int index) => index * 24 + 12;   // row centers in presenter space

    private static RowContainer Ghost(KeplerGrid grid) =>
        grid.Rows!.RealizedRows.Single(r => r.IsInsertionRow);

    // ---- Rendering -----------------------------------------------------------------------------

    [AvaloniaFact]
    public void ShowInsertionRow_realizes_a_blank_row_below_the_data()
    {
        var grid = Grid();
        Host(grid);

        var ghost = Ghost(grid);
        Assert.Equal(2, ghost.Index);
        Assert.Null(ghost.Item);
        Assert.Equal(-1, ghost.ItemIndex);
        Assert.False(ghost.IsSelected);
    }

    [AvaloniaFact]
    public void Without_the_opt_in_no_insertion_row_shows()
    {
        var grid = Grid();
        grid.ShowInsertionRow = false;
        Host(grid);

        Assert.DoesNotContain(grid.Rows!.RealizedRows, r => r.IsInsertionRow);
        Assert.Equal(2, grid.Rows!.RealizedCount);
    }

    [AvaloniaFact]
    public void A_source_that_cannot_add_shows_no_insertion_row()
    {
        var grid = new KeplerGrid
        {
            ShowInsertionRow = true,
            NavigationBehavior = NavigationBehavior.CellOnly,
            ItemsSource = new DataGridCollectionView(new ReadOnlyCollection<InsertionPerson>(People(2).ToList())),
        };
        Host(grid);

        Assert.DoesNotContain(grid.Rows!.RealizedRows, r => r.IsInsertionRow);
    }

    [AvaloniaFact]
    public void A_read_only_grid_hides_the_insertion_row_until_it_opens_up()
    {
        // The demo's sequence: the grid starts read-only with the insertion row opted in.
        var grid = Grid();
        grid.ReadOnly = true;
        Host(grid);

        Assert.DoesNotContain(grid.Rows!.RealizedRows, r => r.IsInsertionRow);

        grid.ReadOnly = false;
        Dispatcher.UIThread.RunJobs();

        Assert.Contains(grid.Rows!.RealizedRows, r => r.IsInsertionRow);

        grid.ReadOnly = true;   // and it hides again
        Dispatcher.UIThread.RunJobs();
        Assert.DoesNotContain(grid.Rows!.RealizedRows, r => r.IsInsertionRow);
    }

    [AvaloniaFact]
    public void An_empty_view_still_shows_the_insertion_row()
    {
        var grid = Grid(0);
        Host(grid);

        var ghost = Ghost(grid);
        Assert.Equal(0, ghost.Index);
        Assert.Equal(1, grid.Rows!.RealizedCount);
    }

    // ---- Navigation ------------------------------------------------------------------------------

    [AvaloniaFact]
    public void Down_from_the_last_row_moves_the_current_marker_onto_the_insertion_row()
    {
        var grid = Grid();
        var window = Host(grid);
        grid.Focus();
        grid.MoveCurrentToIndex(1);   // the last data row

        PressKey(grid, window, Key.Down);

        Assert.True(Ghost(grid).IsCurrent);
        Assert.False(grid.Rows!.RealizedRows.Single(r => r.Index == 1).IsCurrent);
        Assert.Same(grid.View[1], grid.CurrentItem);   // the real currency did not move

        PressKey(grid, window, Key.Up);   // and Up leaves it again

        Assert.False(Ghost(grid).IsCurrent);
        Assert.True(grid.Rows!.RealizedRows.Single(r => r.Index == 1).IsCurrent);
    }

    [AvaloniaFact]
    public void End_still_targets_the_last_data_row_not_the_insertion_row()
    {
        var grid = Grid();
        var window = Host(grid);
        grid.Focus();

        PressKey(grid, window, Key.End);

        Assert.False(Ghost(grid).IsCurrent);
        Assert.True(grid.Rows!.RealizedRows.Single(r => r.Index == 1).IsCurrent);
    }

    [AvaloniaFact]
    public void An_empty_view_reaches_the_insertion_row_with_Down()
    {
        var grid = Grid(0);
        var window = Host(grid);
        grid.Focus();

        PressKey(grid, window, Key.Down);

        Assert.True(Ghost(grid).IsCurrent);
    }

    [AvaloniaFact]
    public void Left_and_Right_move_the_marker_across_the_insertion_row_cells()
    {
        var grid = Grid();
        var window = Host(grid);
        grid.Focus();
        grid.MoveCurrentToIndex(1, 1);
        PressKey(grid, window, Key.Down);   // the marker sits on the ghost at column 1

        PressKey(grid, window, Key.Left);

        Assert.True(Ghost(grid).IsCurrent);   // the marker stays on the insertion row
        Assert.Equal(0, grid.CurrentColumnIndex);
        Assert.Same(grid.View[1], grid.CurrentItem);   // the real currency did not move

        PressKey(grid, window, Key.Right);
        PressKey(grid, window, Key.Right);

        Assert.True(Ghost(grid).IsCurrent);
        Assert.Equal(1, grid.CurrentColumnIndex);   // clamped at the last column
    }

    [AvaloniaFact]
    public void Shift_Down_past_the_last_row_stops_before_the_insertion_row()
    {
        var grid = Grid();
        var window = Host(grid);
        grid.Focus();
        grid.MoveCurrentToIndex(1);

        PressKey(grid, window, Key.Down, RawInputModifiers.Shift);

        Assert.False(Ghost(grid).IsCurrent);
        var range = Assert.Single(grid.SelectedItemRanges);   // the selection stayed on the row, nothing extended
        Assert.Equal(1, range.From);
        Assert.Equal(1, range.Count);
        Assert.Same(grid.View[1], grid.CurrentItem);
    }

    [AvaloniaFact]
    public void Clicking_the_insertion_row_moves_the_current_marker_but_selects_nothing()
    {
        var grid = Grid(4);
        grid.EditTriggers &= ~Editing.EditTriggers.ClickOnCurrentCell;
        var window = Host(grid);
        grid.Focus();
        Click(grid, window, 50, RowY(4));   // the ghost row

        Assert.True(Ghost(grid).IsCurrent);
        Assert.Empty(grid.SelectedItemRanges);
        Assert.Empty(grid.SelectedItems);
        Assert.False(grid.IsEditingRow);   // a plain click only moves the marker
    }

    [AvaloniaFact]
    public void Clicking_an_already_current_insertion_row_begins_the_insertion()
    {
        var grid = Grid(4);
        var window = Host(grid);
        var view = grid.View;
        grid.Focus();
        Click(grid, window, 50, RowY(4));   // first click: currency
        Click(grid, window, 50, RowY(4));   // second click: the ClickOnCurrentCell trigger

        Assert.True(view.IsAddingNew);
        Assert.True(grid.IsEditingCell);
    }

    // ---- Pending interplay -------------------------------------------------------------------------

    [AvaloniaFact]
    public void The_insertion_row_hides_while_an_item_is_pending_and_returns_when_it_ends()
    {
        var grid = Grid();
        var window = Host(grid);
        var view = grid.View;
        Assert.Equal(3, grid.Rows!.RealizedCount);

        view.AddNew();   // the pending item takes the ghost's slot
        Dispatcher.UIThread.RunJobs();

        Assert.DoesNotContain(grid.Rows!.RealizedRows, r => r.IsInsertionRow);
        Assert.Equal(3, grid.Rows!.RealizedCount);
        Assert.False(grid.Rows!.RealizedRows.Single(r => r.Index == 2).IsInsertionRow);

        view.CancelNew();
        Dispatcher.UIThread.RunJobs();

        var returned = Ghost(grid);
        Assert.False(returned.IsCurrent);
        Assert.Equal(2, returned.Index);
        Assert.Null(returned.Item);
    }

    // ---- The insertion edit ---------------------------------------------------------------------

    [AvaloniaFact]
    public void F2_on_the_insertion_row_creates_the_pending_item_and_edits_it_in_place()
    {
        var grid = Grid();
        var window = Host(grid);
        var view = grid.View;
        grid.Focus();
        grid.MoveCurrentToIndex(1);
        PressKey(grid, window, Key.Down);   // the ghost row is current
        PressKey(grid, window, Key.F2);
        Dispatcher.UIThread.RunJobs();

        Assert.True(view.IsAddingNew);
        Assert.Equal(3, view.Count);                       // the pending item is the row in the slot
        Assert.Equal(3, grid.Rows!.RealizedCount);
        var pendingRow = grid.Rows!.RealizedRows.Single(r => r.Index == 2);
        Assert.False(pendingRow.IsInsertionRow);
        Assert.Same(view.CurrentAddItem, pendingRow.Item);
        Assert.Same(view.CurrentAddItem, grid.CurrentItem);   // the edit rides the real currency
        Assert.True(grid.IsEditingCell);
        Assert.Equal((2, 0), grid.EditingCell);
        var editor = Assert.IsType<TextBox>(KeplerGrid.FindEditorControl(pendingRow.Cells.First()));
        Assert.True(editor.IsFocused);
    }

    [AvaloniaFact]
    public void Typing_over_the_insertion_row_starts_the_insertion_with_the_text()
    {
        var grid = Grid();
        var window = Host(grid);
        var view = grid.View;
        grid.Focus();
        grid.MoveCurrentToIndex(1, 1);   // row 1, the Name column
        PressKey(grid, window, Key.Down);
        window.KeyTextInput("Zed");
        Dispatcher.UIThread.RunJobs();

        Assert.True(view.IsAddingNew);
        Assert.True(grid.IsEditingCell);
        var pendingRow = grid.Rows!.RealizedRows.Single(r => r.Index == 2);
        var editor = Assert.IsType<TextBox>(KeplerGrid.FindEditorControl(pendingRow.Cells.First(c => c.Column!.FieldName == "Name")));
        Assert.Equal("Zed", editor.Text);
    }

    [AvaloniaFact]
    public void Enter_commits_the_typed_row_to_the_source_and_the_ghost_returns()
    {
        var grid = Grid();
        var window = Host(grid);
        var view = grid.View;
        grid.Focus();
        grid.MoveCurrentToIndex(1, 1);
        PressKey(grid, window, Key.Down);
        PressKey(grid, window, Key.F2);
        Dispatcher.UIThread.RunJobs();
        var pendingRow = grid.Rows!.RealizedRows.Single(r => r.Index == 2);
        pendingRow.Cells.First(c => c.Column!.FieldName == "Name").EditValue = "typed";   // the user's input, through the buffer

        PressKey(grid, window, Key.Return);

        Assert.False(view.IsAddingNew);
        Assert.False(grid.IsEditingRow);
        Assert.Equal(3, view.Count);
        Assert.Equal("typed", view.OfType<InsertionPerson>().Single(p => p.Name == "typed").Name);
        var ghost = Ghost(grid);   // the ghost row is back, at the new tail
        Assert.Null(ghost.Item);
        Assert.Equal(3, ghost.Index);
    }

    [AvaloniaFact]
    public void Leaving_an_untouched_insertion_row_discards_it()
    {
        var grid = Grid();
        var window = Host(grid);
        var view = grid.View;
        var canceled = new List<object?>();
        grid.RowEditCanceled += (_, e) => canceled.Add(e.Item);
        grid.Focus();
        grid.MoveCurrentToIndex(1, 1);
        PressKey(grid, window, Key.Down);
        PressKey(grid, window, Key.F2);   // the edit began; nothing typed
        Dispatcher.UIThread.RunJobs();
        Assert.True(grid.IsEditingRow);

        Click(grid, window, 50, RowY(0));   // a data row

        Assert.False(view.IsAddingNew);
        Assert.False(grid.IsEditingRow);
        Assert.Equal(2, view.Count);
        Assert.Single(canceled);   // the discard is a cancel, not a commit
        Assert.Equal(3, grid.Rows!.RealizedCount);   // two items plus the ghost back at the tail
    }

    [AvaloniaFact]
    public void Leaving_a_typed_insertion_row_commits_it()
    {
        var grid = Grid();
        var window = Host(grid);
        var view = grid.View;
        grid.Focus();
        grid.MoveCurrentToIndex(1, 1);
        PressKey(grid, window, Key.Down);
        PressKey(grid, window, Key.F2);
        Dispatcher.UIThread.RunJobs();
        grid.Rows!.RealizedRows.Single(r => r.Index == 2).Cells.First(c => c.Column!.FieldName == "Name").EditValue = "typed";

        Click(grid, window, 50, RowY(0));

        Assert.False(view.IsAddingNew);
        Assert.Equal(3, view.Count);
        Assert.Contains(view.OfType<InsertionPerson>(), p => p.Name == "typed");
    }

    [AvaloniaFact]
    public void Defaults_alone_never_add_an_item()
    {
        var grid = Grid();
        var window = Host(grid);
        var view = grid.View;
        grid.InitializingInsertionRow += (_, e) => ((InsertionPerson)e.Item).Name = "seeded";
        grid.Focus();
        grid.MoveCurrentToIndex(1, 1);
        PressKey(grid, window, Key.Down);
        PressKey(grid, window, Key.F2);
        Dispatcher.UIThread.RunJobs();

        // The default is visible in the editor…
        var pendingRow = grid.Rows!.RealizedRows.Single(r => r.Index == 2);
        var editor = Assert.IsType<TextBox>(KeplerGrid.FindEditorControl(pendingRow.Cells.First(c => c.Column!.FieldName == "Name")));
        Assert.Equal("seeded", editor.Text);

        // …but leaving without typing discards the row.
        Click(grid, window, 50, RowY(0));
        Assert.False(view.IsAddingNew);
        Assert.Equal(2, view.Count);
        Assert.DoesNotContain(view.OfType<InsertionPerson>(), p => p.Name == "seeded");
    }

    [AvaloniaFact]
    public void Escape_discards_the_pending_item_and_restores_the_ghost()
    {
        var grid = Grid();
        var window = Host(grid);
        var view = grid.View;
        grid.Focus();
        grid.MoveCurrentToIndex(1);
        PressKey(grid, window, Key.Down);
        PressKey(grid, window, Key.F2);
        Dispatcher.UIThread.RunJobs();
        grid.Rows!.RealizedRows.Single(r => r.Index == 2).Cells.First().EditValue = "typed";

        PressKey(grid, window, Key.Escape);

        Assert.False(view.IsAddingNew);
        Assert.False(grid.IsEditingRow);
        Assert.Equal(2, view.Count);
        Assert.False(Ghost(grid).IsCurrent);   // the currency left with the discarded row
        Assert.Null(Ghost(grid).Item);
    }

    [AvaloniaFact]
    public void A_key_column_edits_on_the_insertion_row_and_locks_after_the_commit()
    {
        var grid = new KeplerGrid
        {
            ShowInsertionRow = true,
            NavigationBehavior = NavigationBehavior.CellOnly,
            ItemsSource = new DataGridCollectionView(new List<KeyedInsertionPerson> { new() { Id = 1, Name = "Ada" } }),
        };
        var window = Host(grid);
        var view = grid.View;
        Assert.True(grid.IsCellReadOnly(0, 0));   // the key is read-only on existing rows

        grid.Focus();
        PressKey(grid, window, Key.Down);   // the ghost row (the walk's tail)
        PressKey(grid, window, Key.F2);     // the current column is the key column
        Dispatcher.UIThread.RunJobs();

        Assert.True(grid.IsEditingCell);   // the key edits during insertion
        Assert.False(grid.IsCellReadOnly(view.IndexOf(view.CurrentAddItem!), 0));
        var pendingRow = grid.Rows!.RealizedRows.Single(r => r.Index == 1);
        pendingRow.Cells.First().EditValue = 42;

        PressKey(grid, window, Key.Return);

        Assert.False(view.IsAddingNew);
        Assert.Equal(42, ((KeyedInsertionPerson)view[1]).Id);   // the committed row appended after the original
        Assert.True(grid.IsCellReadOnly(1, 0));   // and locks again once committed
    }

    [AvaloniaFact]
    public void A_sorted_view_repositions_the_committed_row_and_the_currency_follows()
    {
        var grid = Grid();
        var window = Host(grid);
        var view = grid.View;
        view.SortDescriptions.Add(new SortDescription("Name", SortDirection.Ascending));
        grid.Focus();
        grid.MoveCurrentToIndex(1, 1);
        PressKey(grid, window, Key.Down);
        PressKey(grid, window, Key.F2);
        Dispatcher.UIThread.RunJobs();
        grid.Rows!.RealizedRows.Single(r => r.Index == 2).Cells.First(c => c.Column!.FieldName == "Name").EditValue = "Aaa";

        PressKey(grid, window, Key.Return);
        Dispatcher.UIThread.RunJobs();

        Assert.False(view.IsAddingNew);
        Assert.Equal(0, view.IndexOf(view.OfType<InsertionPerson>().Single(p => p.Name == "Aaa")));
        // Enter commits and moves down (the row-level contract): the currency leaves the row it
        // committed and lands on the item that now follows it in the sorted view.
        Assert.Equal("P1", ((InsertionPerson)grid.CurrentItem!).Name);
    }

    [AvaloniaFact]
    public void An_externally_started_pending_item_is_adopted_not_recreated()
    {
        var grid = Grid();
        var window = Host(grid);
        var view = grid.View;
        var created = 0;
        view.CreatingNewItem += (_, _) => created++;
        view.AddNew();
        Dispatcher.UIThread.RunJobs();
        grid.Focus();
        grid.MoveCurrentToIndex(2);   // the pending item's row, addressable like any row

        PressKey(grid, window, Key.F2);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(1, created);   // no second AddNew
        Assert.True(grid.IsEditingCell);
        Assert.True(view.IsAddingNew);
    }

    [AvaloniaFact]
    public void OverrideReadOnlyForInsertion_reopens_a_read_only_column_only_for_insertion()
    {
        var grid = Grid();
        var readOnlyColumn = grid.Columns.Single(c => c.FieldName == "Name");
        readOnlyColumn.ReadOnly = true;
        readOnlyColumn.OverrideReadOnlyForInsertion = true;
        var window = Host(grid);
        var view = grid.View;
        Assert.True(grid.IsCellReadOnly(0, 1));   // existing rows cannot edit it

        grid.Focus();
        grid.MoveCurrentToIndex(1);
        PressKey(grid, window, Key.Down);
        grid.BeginInsertionEdit(1);
        Dispatcher.UIThread.RunJobs();

        Assert.True(grid.IsEditingCell);   // the insertion row can
        var pendingRow = grid.Rows!.RealizedRows.Single(r => r.Index == 2);
        pendingRow.Cells.First(c => c.Column == readOnlyColumn).EditValue = "by insertion";
        PressKey(grid, window, Key.Return);

        Assert.False(view.IsAddingNew);
        Assert.Equal("by insertion", ((InsertionPerson)view[2]).Name);
        Assert.True(grid.IsCellReadOnly(0, 1));
    }

    // ---- InsertionMode ---------------------------------------------------------------------------

    [AvaloniaFact]
    public void Continuous_Tab_cycles_an_untouched_row_without_committing()
    {
        var grid = Grid();
        grid.InsertionMode = InsertionMode.Continuous;
        var window = Host(grid);
        var view = grid.View;
        grid.Focus();
        grid.BeginInsertionEdit(1);   // the Name column, the row's last editable cell
        Dispatcher.UIThread.RunJobs();

        PressKey(grid, window, Key.Tab);

        Assert.True(view.IsAddingNew);   // the same pending item continues
        Assert.Equal(3, view.Count);
        Assert.False(grid.IsEditingCell is false);
        Assert.Equal((2, 0), grid.EditingCell);   // the edit cycled to the first editable column
    }

    [AvaloniaFact]
    public void Continuous_Tab_on_a_typed_row_commits_and_starts_a_fresh_insertion()
    {
        var grid = Grid();
        grid.InsertionMode = InsertionMode.Continuous;
        var window = Host(grid);
        var view = grid.View;
        grid.Focus();
        grid.BeginInsertionEdit(1);
        Dispatcher.UIThread.RunJobs();
        grid.Rows!.RealizedRows.Single(r => r.Index == 2).Cells.First(c => c.Column!.FieldName == "Name").EditValue = "first";

        PressKey(grid, window, Key.Tab);

        Assert.True(view.IsAddingNew);   // a NEW pending item is open
        Assert.Equal(4, view.Count);   // P1, P2, the committed row, the fresh pending
        Assert.Equal("first", view.OfType<InsertionPerson>().Single(p => p.Name == "first").Name);
        Assert.Equal((3, 0), grid.EditingCell);   // the wrap column of the fresh row
    }

    [AvaloniaFact]
    public void Continuous_Enter_on_a_typed_row_restarts_at_the_first_editable_column()
    {
        var grid = Grid();
        grid.InsertionMode = InsertionMode.Continuous;
        var window = Host(grid);
        var view = grid.View;
        grid.Focus();
        grid.BeginInsertionEdit(1);
        Dispatcher.UIThread.RunJobs();
        grid.Rows!.RealizedRows.Single(r => r.Index == 2).Cells.First(c => c.Column!.FieldName == "Name").EditValue = "first";

        PressKey(grid, window, Key.Return);

        Assert.True(view.IsAddingNew);
        Assert.Equal(4, view.Count);
        Assert.Equal((3, 0), grid.EditingCell);
    }

    [AvaloniaFact]
    public void Continuous_Enter_on_an_untouched_row_discards_instead_of_restarting()
    {
        var grid = Grid();
        grid.InsertionMode = InsertionMode.Continuous;
        var window = Host(grid);
        var view = grid.View;
        grid.Focus();
        grid.BeginInsertionEdit(1);
        Dispatcher.UIThread.RunJobs();

        PressKey(grid, window, Key.Return);

        Assert.False(view.IsAddingNew);   // nothing was entered: the insertion simply ends
        Assert.Equal(2, view.Count);
        Assert.False(grid.IsEditingRow);
    }

    [AvaloniaFact]
    public void Default_Tab_past_the_last_editable_cell_commits_and_lands_the_ghost()
    {
        var grid = Grid();   // InsertionMode.Default
        var window = Host(grid);
        var view = grid.View;
        grid.Focus();
        grid.BeginInsertionEdit(1);
        Dispatcher.UIThread.RunJobs();
        grid.Rows!.RealizedRows.Single(r => r.Index == 2).Cells.First(c => c.Column!.FieldName == "Name").EditValue = "first";

        PressKey(grid, window, Key.Tab);

        Assert.False(view.IsAddingNew);   // the typed row committed
        Assert.Equal(3, view.Count);
        Assert.True(Ghost(grid).IsCurrent);   // Tab went on to the insertion row
        Assert.False(grid.IsEditingRow);
    }

    [AvaloniaFact]
    public void A_filter_applied_mid_insertion_that_the_item_fails_discards_it()
    {
        // The filter row re-evaluates admission; the fresh item cannot pass yet, so the
        // insertion ends (the grid cancels its edit when the item leaves the view).
        var grid = Grid();
        var window = Host(grid);
        var view = grid.View;
        var canceled = 0;
        grid.RowEditCanceled += (_, _) => canceled++;
        grid.Focus();
        grid.BeginInsertionEdit(1);
        Dispatcher.UIThread.RunJobs();
        Assert.True(grid.IsEditingRow);

        view.ItemProperties["Name"]!.FilterCriterion = Filter.Contains("zz");
        Dispatcher.UIThread.RunJobs();

        Assert.False(view.IsAddingNew);
        Assert.False(grid.IsEditingRow);
        Assert.Equal(1, canceled);
    }
}
