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

/// <summary>
/// Deletion interception: the Delete key is opt-in and its operation runs through the
/// confirmation seam (DeletingSelectedItems), the per-item failure policy (Abort/Retry/Skip)
/// and the completion event — while the currency, an active edit and a pending insertion behave.
/// </summary>
public class DeletionTests
{
    private class Row
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
    }

    private static KeplerGrid Grid(int count = 4)
    {
        var grid = new KeplerGrid
        {
            IsDeleteCommandEnabled = true,
            NavigationBehavior = NavigationBehavior.CellOnly,
            ItemsSource = new DataGridCollectionView(new ObservableCollection<Row>(
                Enumerable.Range(1, count).Select(i => new Row { Id = i, Name = $"R{i}" }).ToList())),
        };
        return grid;
    }

    private static Window Host(KeplerGrid grid)
    {
        var window = new Window { Width = 400, Height = 240, Content = grid };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static void Click(KeplerGrid grid, Window window, double localX, double localY, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        var point = grid.Rows!.TranslatePoint(new Point(localX, localY), window)!.Value;
        window.MouseDown(point, MouseButton.Left, modifiers);
        window.MouseUp(point, MouseButton.Left, modifiers);
        Dispatcher.UIThread.RunJobs();
    }

    private static void PressKey(KeplerGrid grid, Window window, Key key)
    {
        grid.Focus();
        window.KeyPress(key, RawInputModifiers.None, PhysicalKey.None, null);
        Dispatcher.UIThread.RunJobs();
    }

    private static double RowY(int index) => index * 24 + 12;

    private static ObservableCollection<Row> Source(KeplerGrid grid) =>
        (ObservableCollection<Row>)grid.View.Source!;

    // ---- The key ---------------------------------------------------------------------------------

    [AvaloniaFact]
    public void The_Delete_key_is_opt_in_and_does_nothing_while_disabled()
    {
        var grid = Grid();
        grid.IsDeleteCommandEnabled = false;
        var window = Host(grid);
        grid.Focus();
        Click(grid, window, 50, RowY(1));   // select row 1

        PressKey(grid, window, Key.Delete);

        Assert.Equal(4, grid.View.Count);   // nothing was removed
    }

    [AvaloniaFact]
    public void The_Delete_key_removes_the_selected_rows()
    {
        var grid = Grid();
        var window = Host(grid);
        grid.Focus();
        Click(grid, window, 50, RowY(1));
        Click(grid, window, 50, RowY(2), RawInputModifiers.Shift);   // rows 1-2

        PressKey(grid, window, Key.Delete);

        Assert.Equal(2, grid.View.Count);
        Assert.DoesNotContain(grid.View.OfType<Row>(), r => r.Id is 2 or 3);
    }

    // ---- The interception events -----------------------------------------------------------------

    [AvaloniaFact]
    public void DeletingSelectedItems_reports_the_targets_and_can_abort_the_whole_operation()
    {
        var grid = Grid();
        var window = Host(grid);
        var view = grid.View;
        var source = Source(grid);
        IReadOnlyList<object>? reported = null;
        grid.DeletingSelectedItems += (_, e) => reported = e.Items;
        grid.Focus();
        Click(grid, window, 50, RowY(1));
        Click(grid, window, 50, RowY(3), RawInputModifiers.Shift);   // rows 1-3

        // The veto: nothing is touched.
        void Veto(object? _, DeletingSelectedItemsEventArgs e) => e.Cancel = true;
        grid.DeletingSelectedItems += Veto;
        Assert.False(grid.DeleteSelectedItems());
        Assert.Equal(4, view.Count);
        Assert.Equal(4, source.Count);

        // Without the veto the targets are the selected items, in view order.
        grid.DeletingSelectedItems -= Veto;
        Assert.True(grid.DeleteSelectedItems());
        Assert.NotNull(reported);
        Assert.Equal(3, reported!.Count);
        Assert.Single(source);
    }

    [AvaloniaFact]
    public void A_refused_removal_is_skipped_by_default_and_the_rest_continue()
    {
        var grid = Grid();
        var window = Host(grid);
        var source = Source(grid);
        var doomed = source[1];
        var completed = 0;
        grid.SelectedItemsDeleted += (_, _) => completed++;
        var errors = new List<(object Item, DeleteItemErrorAction Action)>();
        grid.View.RemovingItem += (_, e) => e.Cancel = ReferenceEquals(e.Item, doomed);   // the source refuses R2
        grid.DeletingSelectedItemError += (_, e) => errors.Add((e.Item, e.Action));
        grid.Focus();
        grid.SelectAll();

        Assert.True(grid.DeleteSelectedItems());

        Assert.Single(errors);
        Assert.Same(doomed, errors[0].Item);
        Assert.Equal(DeleteItemErrorAction.Skip, errors[0].Action);   // the default
        Assert.Single(source);   // the refused item survived, the rest went
        Assert.Equal(1, completed);
    }

    [AvaloniaFact]
    public void Abort_stops_the_operation_and_raises_no_completion_event()
    {
        var grid = Grid();
        var window = Host(grid);
        var source = Source(grid);
        var completed = 0;
        grid.SelectedItemsDeleted += (_, _) => completed++;
        var doomed = source[1];
        grid.View.RemovingItem += (_, e) => e.Cancel = ReferenceEquals(e.Item, doomed);
        grid.DeletingSelectedItemError += (_, e) => e.Action = DeleteItemErrorAction.Abort;
        grid.Focus();
        grid.SelectAll();

        grid.DeleteSelectedItems();

        Assert.Equal(3, source.Count);   // R1 went, R2 was refused and the abort spared R3 and R4
        Assert.Equal(0, completed);      // an aborted deletion raises no completion event
    }

    [AvaloniaFact]
    public void Retry_retries_the_same_item_and_succeeds_when_the_refusal_is_lifted()
    {
        var grid = Grid();
        var window = Host(grid);
        var source = Source(grid);
        var failures = new List<object>();
        var refusedOnce = new HashSet<object>();
        grid.View.RemovingItem += (_, e) =>
        {
            if (refusedOnce.Add(e.Item))
            {
                e.Cancel = true;   // the first attempt on every item fails
                failures.Add(e.Item);
            }
        };
        grid.DeletingSelectedItemError += (_, e) => e.Action = DeleteItemErrorAction.Retry;
        grid.Focus();
        grid.SelectAll();

        Assert.True(grid.DeleteSelectedItems());

        Assert.Equal(4, failures.Count);   // each item failed exactly once
        Assert.Empty(source);              // and every retry succeeded
    }

    // ---- Interplay ---------------------------------------------------------------------------------

    [AvaloniaFact]
    public void Deleting_the_current_row_moves_the_currency_to_the_previous_row()
    {
        var grid = Grid();
        var window = Host(grid);
        grid.Focus();
        Click(grid, window, 50, RowY(2));
        Assert.Same(grid.View[2], grid.CurrentItem);

        grid.DeleteSelectedItems();

        Assert.Equal(3, grid.View.Count);
        Assert.Same(grid.View[1], grid.CurrentItem);   // the row above takes the currency
    }

    [AvaloniaFact]
    public void Deleting_the_row_under_edit_ends_the_edit_first()
    {
        var grid = Grid();
        var window = Host(grid);
        var view = grid.View;
        var canceled = new List<object?>();
        grid.RowEditCanceled += (_, e) => canceled.Add(e.Item);
        grid.Focus();
        Click(grid, window, 50, RowY(1));
        grid.BeginEdit();
        Assert.True(grid.IsEditingRow);

        grid.DeleteSelectedItems();

        Assert.False(grid.IsEditingRow);
        Assert.Equal(3, view.Count);
        Assert.Single(canceled);
    }

    [AvaloniaFact]
    public void Deleting_the_pending_row_discards_the_insertion()
    {
        var grid = Grid();
        grid.ShowInsertionRow = true;
        var window = Host(grid);
        var view = grid.View;
        var canceled = new List<object?>();
        grid.RowEditCanceled += (_, e) => canceled.Add(e.Item);
        grid.Focus();
        Click(grid, window, 50, RowY(4));   // the ghost row: currency
        Click(grid, window, 50, RowY(4));   // second click: the insertion begins
        Assert.True(grid.IsEditingRow);

        grid.SelectAll();                    // the pending row is a view row; the delete takes it too
        grid.DeleteSelectedItems();

        Assert.False(view.IsAddingNew);
        Assert.False(grid.IsEditingRow);
        Assert.Empty(view);
        Assert.Single(canceled);             // the pending item's end is a cancel, not a commit
    }
}
