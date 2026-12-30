using System;
using Avalonia;
using Avalonia.Controls;
using KeplerGrid.Controls;
using KeplerGrid.Data;
using KeplerGrid.Editing;

namespace KeplerGrid;

public partial class KeplerGrid
{
    /// <summary>Whether the insertion row (a blank placeholder row for creating items) shows below the data.</summary>
    public static readonly StyledProperty<bool> ShowInsertionRowProperty =
        AvaloniaProperty.Register<KeplerGrid, bool>(nameof(ShowInsertionRow));

    /// <summary>
    /// Whether the insertion row shows below the data: a blank placeholder for creating a new
    /// item. Editing any of its cells starts the view's new-item transaction; leaving the row
    /// commits when the user typed something and discards otherwise (see <see cref="InsertionMode"/>).
    /// Opt-in, and it shows only while the source can take new items.
    /// </summary>
    public bool ShowInsertionRow
    {
        get => GetValue(ShowInsertionRowProperty);
        set => SetValue(ShowInsertionRowProperty, value);
    }

    /// <summary>Whether the insertion row is currently the "current row" — a UI-only state: it backs no item, so the real currency stays where it was. Any real currency move clears it.</summary>
    private bool _currentInsertionRow;

    /// <summary>Whether the insertion row shows: opted in, the grid writable, the source can take new items, and none is pending — while one is pending, the pending item itself is the row in that slot.</summary>
    private bool GhostRowShown => ShowInsertionRow && !ReadOnly && _view.CanAddNewItems && !_view.IsAddingNew;

    /// <summary>The insertion row's visual position, or <see langword="null"/> when it is not shown.</summary>
    private int? InsertionRowVisual() => _provider is ViewRowProvider viewProvider ? viewProvider.InsertionRowIndex : null;

    /// <summary>Whether the visual row is the insertion row.</summary>
    private bool IsInsertionRow(int visual) => InsertionRowVisual() == visual;

    /// <summary>
    /// Shows or hides the ghost row on the provider and re-realizes when the availability
    /// changed. Called from the property, the view-binding, the view-change handler and the
    /// new-item notifications: a silent commit or cancel raises no view event, so the ghost
    /// would otherwise stay hidden (or linger) after one.
    /// </summary>
    private void UpdateInsertionRowAvailability()
    {
        if (_provider is not ViewRowProvider viewProvider)
        {
            return;
        }

        var shown = GhostRowShown;
        if (viewProvider.GhostRowVisible == shown)
        {
            return;
        }

        viewProvider.GhostRowVisible = shown;
        if (!shown)
        {
            _currentInsertionRow = false;   // the slot the state pointed at is gone
        }

        _rowsPresenter?.InvalidateRows();
        RefreshCurrentVisualRow();
    }

    /// <summary>Makes the insertion row the current row (a UI-only move — no item, no events). The column follows the gesture.</summary>
    private void SetInsertionRowCurrent(int column)
    {
        if (InsertionRowVisual() is null)
        {
            return;   // nothing to make current (hidden, pending, or opted out)
        }

        column = Columns.Count > 0 && column >= 0 ? Math.Clamp(column, 0, Columns.Count - 1) : -1;
        _currentInsertionRow = true;
        _movingCurrency = true;
        try
        {
            SetCurrentValue(CurrentColumnProperty, column >= 0 ? Columns[column] : null);
        }
        finally
        {
            _movingCurrency = false;
        }

        if ((AutoScrollCurrentItem & AutoScrollCurrentItemTriggers.CurrentChanged) != 0 && InsertionRowVisual() is { } visual && _rowsPresenter is not null)
        {
            _rowsPresenter.BringIntoView(visual, NavigationBehavior == NavigationBehavior.RowOnly ? null : column >= 0 ? column : null);
        }

        RefreshCurrentVisualRow();
    }

    /// <summary>The ShowInsertionRow property changed: the ghost row shows or hides.</summary>
    private void OnShowInsertionRowChanged(bool value) => UpdateInsertionRowAvailability();

    /// <summary>Whether an insertion edit is in progress: the edited item is the view's pending new item.</summary>
    public bool IsInserting => IsInsertionEdit;

    /// <summary>How leaving the insertion row's cells behaves: ending the insertion, or cycling and restarting for back-to-back entry.</summary>
    public static readonly StyledProperty<InsertionMode> InsertionModeProperty =
        AvaloniaProperty.Register<KeplerGrid, InsertionMode>(nameof(InsertionMode), InsertionMode.Default);

    /// <summary>How leaving the insertion row's cells behaves — see <see cref="InsertionMode"/>.</summary>
    public InsertionMode InsertionMode
    {
        get => GetValue(InsertionModeProperty);
        set => SetValue(InsertionModeProperty, value);
    }

    /// <summary>
    /// Starts the insertion: creates the pending new item through the view's
    /// <c>AddNew</c> (a pending item the app started is adopted, not re-created) and begins
    /// editing its first — or the given — editable column in the ghost row's slot. The
    /// activating input, when given, replays into the editor once it exists. Returns
    /// <see langword="false"/> when the source cannot take new items, nothing is editable, or a
    /// handler refused.
    /// </summary>
    public bool BeginInsertionEdit(int column = -1, Action<Control?>? replay = null)
    {
        if (ReadOnly || Columns.Count == 0 || column >= Columns.Count)
        {
            return false;
        }

        _inEditOperation = true;
        int row;
        try
        {
            if (!_view.IsAddingNew && !_view.CanAddNewItems)
            {
                return false;
            }

            if (!_view.IsAddingNew && _view.AddNew() is null)
            {
                return false;   // CreatingNewItem refused: no item was created
            }

            row = _view.IndexOf(_view.CurrentAddItem!);
            SetCurrentIndexSilently(row);   // the edit rides the real currency onto the pending row
        }
        finally
        {
            _inEditOperation = false;
        }

        var target = column >= 0 && !IsCellReadOnly(row, column) ? column : FirstEditableColumn(row);
        return target >= 0 && BeginEditInternal(row, target, selectAll: false, preserve: false, null, replay);
    }

    /// <summary>Whether the Delete key removes the selected rows. Opt-in — a grid must never delete on a keypress by surprise. The <see cref="DeletingSelectedItems"/> event confirms each operation.</summary>
    public static readonly StyledProperty<bool> IsDeleteCommandEnabledProperty =
        AvaloniaProperty.Register<KeplerGrid, bool>(nameof(IsDeleteCommandEnabled));

    /// <summary>Whether the Delete key removes the selected rows — see <see cref="IsDeleteCommandEnabledProperty"/>.</summary>
    public bool IsDeleteCommandEnabled
    {
        get => GetValue(IsDeleteCommandEnabledProperty);
        set => SetValue(IsDeleteCommandEnabledProperty, value);
    }

    /// <summary>Raised before the selected items are removed: the confirmation seam. Cancel to abort the whole deletion.</summary>
    public event EventHandler<DeletingSelectedItemsEventArgs>? DeletingSelectedItems;

    /// <summary>Raised per item whose removal failed; set the args' <c>Action</c> to Abort, Retry or Skip (the default).</summary>
    public event EventHandler<DeletingSelectedItemErrorEventArgs>? DeletingSelectedItemError;

    /// <summary>Raised after at least one selected item was removed. Not raised when the deletion was aborted.</summary>
    public event EventHandler<SelectedItemsDeletedEventArgs>? SelectedItemsDeleted;

    /// <summary>
    /// Removes the selected rows from the source: <see cref="DeletingSelectedItems"/> runs first
    /// (cancelable), then each item is removed through the view — a removal that throws or is
    /// refused raises <see cref="DeletingSelectedItemError"/> with the Abort/Retry/Skip decision —
    /// and <see cref="SelectedItemsDeleted"/> closes the operation when anything was removed.
    /// Returns whether at least one item was removed. Deleting the row under edit ends its edit;
    /// deleting the pending new item discards the insertion.
    /// </summary>
    public bool DeleteSelectedItems()
    {
        // By identity, not indexes: every removal shifts the view, so the targets are snapshotted
        // before the loop and resolved per iteration.
        var targets = _selection.SelectedRowIndexes
            .Select(i => i >= 0 && i < _view.Count ? _view[i] : null)
            .Where(item => item is not null)
            .Select(item => item!)
            .Distinct()
            .ToList();
        if (targets.Count == 0 || !_view.CanRemoveItems)
        {
            return false;
        }

        var confirmation = new DeletingSelectedItemsEventArgs(targets);
        DeletingSelectedItems?.Invoke(this, confirmation);
        if (confirmation.Cancel)
        {
            return false;
        }

        List<object> removed = new();
        foreach (var item in targets)
        {
            while (true)
            {
                bool gone;
                Exception? failure = null;
                try
                {
                    gone = _view.Remove(item!);
                    if (!gone)
                    {
                        failure = new InvalidOperationException("The item could not be removed from the source.");
                    }
                }
                catch (Exception ex)
                {
                    gone = false;
                    failure = ex;
                }

                if (gone)
                {
                    removed.Add(item!);
                    break;
                }

                var error = new DeletingSelectedItemErrorEventArgs(item!, failure);
                DeletingSelectedItemError?.Invoke(this, error);
                if (error.Action == DeleteItemErrorAction.Abort)
                {
                    return removed.Count > 0;   // aborted: no completion event
                }

                if (error.Action != DeleteItemErrorAction.Retry)
                {
                    break;   // Skip: give up on this item, continue with the next
                }
            }
        }

        if (removed.Count > 0)
        {
            SelectedItemsDeleted?.Invoke(this, new SelectedItemsDeletedEventArgs(removed));
        }

        return removed.Count > 0;
    }
}
