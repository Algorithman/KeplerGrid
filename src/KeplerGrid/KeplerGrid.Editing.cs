using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using KeplerGrid.Controls;
using KeplerGrid.Data;
using KeplerGrid.Editing;

namespace KeplerGrid;

/// <summary>
/// The editing half of the grid. One row edits at a time (<see cref="IsEditingRow"/>), with one
/// of its cells active (<see cref="IsEditingCell"/>). The cell's editor writes into a buffer
/// the grid stages per property; the values reach the item when <see cref="UpdateSourceTrigger"/>
/// prescribes, inside the view's edit transaction (<c>DataGridCollectionView.EditItem</c> /
/// <c>CommitEdit</c> / <c>CancelEdit</c>), which is what Escape restores. While the edit lasts
/// the editing row is pinned by the rows presenter, so scrolling never tears the editor down.
/// </summary>
public partial class KeplerGrid
{
    /// <summary>The grid-level read-only gate: no cell edits. The column and item-property gates apply on top.</summary>
    public static readonly StyledProperty<bool> ReadOnlyProperty =
        AvaloniaProperty.Register<KeplerGrid, bool>(nameof(ReadOnly));

    /// <summary>What starts an edit. Default <see cref="EditTriggers.BeginEditCommand"/> | <see cref="EditTriggers.ClickOnCurrentCell"/> | <see cref="EditTriggers.ActivationGesture"/>.</summary>
    public static readonly StyledProperty<EditTriggers> EditTriggersProperty =
        AvaloniaProperty.Register<KeplerGrid, EditTriggers>(nameof(EditTriggers),
            defaultValue: EditTriggers.BeginEditCommand | EditTriggers.ClickOnCurrentCell | EditTriggers.ActivationGesture);

    /// <summary>When edited values reach the item. Default <see cref="EditUpdateSourceTrigger.RowEndingEdit"/>.</summary>
    public static readonly StyledProperty<EditUpdateSourceTrigger> UpdateSourceTriggerProperty =
        AvaloniaProperty.Register<KeplerGrid, EditUpdateSourceTrigger>(nameof(UpdateSourceTrigger),
            defaultValue: EditUpdateSourceTrigger.RowEndingEdit);

    /// <summary>The grid-level editor selector, asked when a column's own selector has no answer.</summary>
    public static readonly StyledProperty<ICellEditorSelector?> CellEditorSelectorProperty =
        AvaloniaProperty.Register<KeplerGrid, ICellEditorSelector?>(nameof(CellEditorSelector));

    /// <summary>The default display conditions for editors; a column's <see cref="Column.CellEditorDisplayConditions"/> overrides.</summary>
    public static readonly StyledProperty<CellEditorDisplayConditions> CellEditorDisplayConditionsProperty =
        AvaloniaProperty.Register<KeplerGrid, CellEditorDisplayConditions>(nameof(CellEditorDisplayConditions),
            defaultValue: CellEditorDisplayConditions.None);

    /// <summary>
    /// A path on the item that evaluates to a boolean: <see langword="true"/> marks the row
    /// read-only (the row layer of the read-only decision). <see langword="null"/> for no row gate.
    /// </summary>
    public static readonly StyledProperty<string?> RowReadOnlyPathProperty =
        AvaloniaProperty.Register<KeplerGrid, string?>(nameof(RowReadOnlyPath));

    /// <summary>Whether entering edit mode leaves the selection alone (default); off, the edited row (or cell) becomes the selection.</summary>
    public static readonly StyledProperty<bool> PreserveSelectionWhenEnteringEditProperty =
        AvaloniaProperty.Register<KeplerGrid, bool>(nameof(PreserveSelectionWhenEnteringEdit), defaultValue: true);

    /// <summary>Raised before a cell starts editing; cancel to keep it as it is.</summary>
    public event EventHandler<CellEditEventArgs>? CellEditBeginning;

    /// <summary>Raised after a cell started editing and its editor has focus.</summary>
    public event EventHandler<CellEditEventArgs>? CellEditBegun;

    /// <summary>Raised before a cell's edit ends; cancel to keep the editor open (the row edit stays).</summary>
    public event EventHandler<CellEditEventArgs>? CellEditEnding;

    /// <summary>Raised after a cell's edit ended with its value accepted (pushed, or staged for the row's commit).</summary>
    public event EventHandler<CellEditEventArgs>? CellEditEnded;

    /// <summary>Raised after a cell's edit was cancelled.</summary>
    public event EventHandler<CellEditEventArgs>? CellEditCanceled;

    /// <summary>Raised before the view's edit transaction begins for a row; cancel to refuse the edit.</summary>
    public event EventHandler<RowEditEventArgs>? RowEditBeginning;

    /// <summary>Raised after the view's edit transaction began for a row.</summary>
    public event EventHandler<RowEditEventArgs>? RowEditBegun;

    /// <summary>
    /// Raised before an edited row commits — after the active cell's edit ended, before the
    /// staged values are pushed and the view commits. Cancel to refuse the commit: the editor
    /// stays open. Validation rules hook in here.
    /// </summary>
    public event EventHandler<RowEditEventArgs>? RowEditEnding;

    /// <summary>Raised after an edited row committed.</summary>
    public event EventHandler<RowEditEventArgs>? RowEditEnded;

    /// <summary>Raised after an edited row's edit was cancelled (values restored) or abandoned (the item left the view).</summary>
    public event EventHandler<RowEditEventArgs>? RowEditCanceled;

    /// <summary>
    /// Raised once per insertion, right after the pending new item was created and its row edit
    /// began: seed defaults by writing <see cref="InitializingInsertionRowEventArgs.Item"/>
    /// directly. Handler-written values are defaults, not user input — leaving an insertion the
    /// user never touched discards it, so defaults alone never add an item.
    /// </summary>
    public event EventHandler<InitializingInsertionRowEventArgs>? InitializingInsertionRow;

    /// <summary>The edit of one row: the item, the values staged per property, and the active cell.</summary>
    private sealed class RowEditState
    {
        public RowEditState(object item) => Item = item;

        public object Item { get; }

        /// <summary>Edited values not yet pushed into the item, by property.</summary>
        public Dictionary<ItemProperty, object?> Staged { get; } = new();

        /// <summary>
        /// The properties the user actually edited — typed input, a replayed gesture, a
        /// programmatic write. Defaults from the insertion initialization do not count: an
        /// insertion whose set stays empty is discarded when the user leaves it.
        /// </summary>
        public HashSet<ItemProperty> UserTouched { get; } = new();

        /// <summary>The active cell: its row's view index and its column.</summary>
        public (int Row, Column Column)? EditingCell { get; set; }
    }

    private RowEditState? _editState;

    /// <summary>Whether the edited row is the view's pending new item — the insertion row's live edit.</summary>
    private bool IsInsertionEdit => _editState is { } state && _view.IsAddingNew && ReferenceEquals(state.Item, _view.CurrentAddItem);

    /// <summary>Set while an edit operation runs: re-entrant calls (from handlers, from the view's own events) are ignored.</summary>
    private bool _inEditOperation;

    /// <summary>The view's refresh deferral held while values are pushed (sorted, filtered or grouped views only).</summary>
    private IDisposable? _editDeferral;

    /// <summary>
    /// A cell whose edit began before it was realized (the currency just moved to a row still
    /// scrolling into view), by item identity: a refresh that repositions the item between the
    /// schedule and the realization re-resolves its row, so the begin cannot land on whatever
    /// took its index. The activating input waits with it and replays once the editor exists.
    /// </summary>
    private (object Item, int Column)? _pendingBeginEdit;
    private Action<Control?>? _pendingReplay;

    private PropertyAccessor? _rowReadOnlyAccessor;

    /// <summary>The grid-level read-only gate. Default <see langword="false"/>.</summary>
    public bool ReadOnly
    {
        get => GetValue(ReadOnlyProperty);
        set => SetValue(ReadOnlyProperty, value);
    }

    /// <summary>What starts an edit.</summary>
    public EditTriggers EditTriggers
    {
        get => GetValue(EditTriggersProperty);
        set => SetValue(EditTriggersProperty, value);
    }

    /// <summary>When edited values reach the item.</summary>
    public EditUpdateSourceTrigger UpdateSourceTrigger
    {
        get => GetValue(UpdateSourceTriggerProperty);
        set => SetValue(UpdateSourceTriggerProperty, value);
    }

    /// <summary>The grid-level editor selector.</summary>
    public ICellEditorSelector? CellEditorSelector
    {
        get => GetValue(CellEditorSelectorProperty);
        set => SetValue(CellEditorSelectorProperty, value);
    }

    /// <summary>The default display conditions for editors.</summary>
    public CellEditorDisplayConditions CellEditorDisplayConditions
    {
        get => GetValue(CellEditorDisplayConditionsProperty);
        set => SetValue(CellEditorDisplayConditionsProperty, value);
    }

    /// <summary>A path on the item that evaluates to a boolean marking the row read-only.</summary>
    public string? RowReadOnlyPath
    {
        get => GetValue(RowReadOnlyPathProperty);
        set => SetValue(RowReadOnlyPathProperty, value);
    }

    /// <summary>Whether entering edit mode leaves the selection alone. Default <see langword="true"/>.</summary>
    public bool PreserveSelectionWhenEnteringEdit
    {
        get => GetValue(PreserveSelectionWhenEnteringEditProperty);
        set => SetValue(PreserveSelectionWhenEnteringEditProperty, value);
    }

    /// <summary>Whether a row is being edited.</summary>
    public bool IsEditingRow => _editState is not null;

    /// <summary>Whether a cell is active in an editor.</summary>
    public bool IsEditingCell => _editState?.EditingCell is not null;

    /// <summary>The active cell (its row's view index and its column's position), or <see langword="null"/>.</summary>
    public (int Row, int Column)? EditingCell => _editState?.EditingCell is { } cell ? (cell.Row, Columns.IndexOf(cell.Column)) : null;

    /// <summary>The item whose row is being edited, or <see langword="null"/>.</summary>
    public object? EditingItem => _editState?.Item;

    /// <summary>Whether the current cell can start editing (it exists, is editable, has an editor, and is not already editing).</summary>
    public bool CanBeginEdit =>
        _currentIndex >= 0
        && CanEditCell(_currentIndex, CurrentColumnIndex >= 0 ? CurrentColumnIndex : FirstEditableColumn(_currentIndex));

    /// <summary>Whether the cell at <paramref name="row"/>/<paramref name="column"/> can start editing.</summary>
    public bool CanEditCell(int row, int column)
    {
        if (row < 0 || row >= _view.Count || column < 0 || column >= Columns.Count)
        {
            return false;
        }

        if (IsCellReadOnly(row, column))
        {
            return false;
        }

        // The pending new item edits through the insertion transaction (AddNew/CommitNew —
        // EditItem would commit it): a begin is allowed only onto it while its edit is the one
        // in progress, or to adopt it when none is.
        if (_view.IsAddingNew && ReferenceEquals(_view[row], _view.CurrentAddItem)
            && _editState is not null && !ReferenceEquals(_editState.Item, _view.CurrentAddItem))
        {
            return false;
        }

        return true;
    }

    /// <summary>
    /// Starts editing the current cell (the first editable column when the currency carries no
    /// column). Returns whether the edit began or was scheduled: a cell that is not realized yet
    /// (its row is still scrolling into view) begins once it is.
    /// </summary>
    public bool BeginEdit()
    {
        if (_currentInsertionRow)
        {
            // The insertion row is current: begin the insertion instead of the row the real
            // currency still sits on.
            return BeginInsertionEdit(CurrentColumnIndex);
        }

        if (_currentIndex < 0)
        {
            return false;
        }

        var column = CurrentColumnIndex >= 0 ? CurrentColumnIndex : FirstEditableColumn(_currentIndex);
        return column >= 0 && BeginEdit(_currentIndex, column);
    }

    /// <summary>
    /// Starts editing the cell at <paramref name="row"/> (view index) and <paramref name="column"/>
    /// (columns-collection position), making it current first. Returns <see langword="false"/>
    /// when the cell cannot edit, the currency move was cancelled, or a handler refused.
    /// </summary>
    public bool BeginEdit(int row, int column)
    {
        if (row < 0 || column < 0 || column >= Columns.Count)
        {
            return false;
        }

        if (_editState?.EditingCell is { } active && active.Row == row && ReferenceEquals(active.Column, Columns[column]))
        {
            return true;
        }

        return BeginEditInternal(row, column, selectAll: false, preserve: false, null, replay: null);
    }

    /// <summary>
    /// Begins editing on a cell the user activated (a gesture, a click, a key): makes the cell
    /// current, starts the edit with the activation options, and after the editor has focus
    /// hands it the activating input to replay.
    /// </summary>
    private bool BeginEditInternal(int row, int columnIndex, bool selectAll, bool preserve, object? preservedValue, Action<Control?>? replay)
    {
        if (!CanEditCell(row, columnIndex))
        {
            return false;
        }

        if (row != _currentIndex || columnIndex != CurrentColumnIndex)
        {
            // The currency triggers must not re-enter while the cell becomes current.
            _inEditOperation = true;
            try
            {
                if (!MoveCurrent(row, columnIndex, SelectionReason.Programmatic))
                {
                    return false;
                }
            }
            finally
            {
                _inEditOperation = false;
            }
        }

        return BeginEditCore(row, Columns[columnIndex], selectAll, preserve, preservedValue, replay);
    }

    /// <summary>
    /// Commits the edited row: ends the active cell's edit, pushes the staged values into the
    /// item, commits the view's transaction. Returns <see langword="false"/> — with the editor
    /// kept open — when a handler refused (<see cref="RowEditEnding"/>, <see cref="CellEditEnding"/>,
    /// the view's <c>CommittingEdit</c>), a value could not be written, or an editor still
    /// reports an error.
    /// </summary>
    public bool EndEdit()
    {
        if (_inEditOperation)
        {
            return false;
        }

        return EndEditCore();
    }

    /// <summary>Cancels the edited row: the active cell's edit, then the view's transaction, which restores the pre-edit values.</summary>
    public void CancelEdit()
    {
        if (_inEditOperation || _editState is not { } state)
        {
            return;
        }

        var item = state.Item;
        var hadFocus = IsKeyboardFocusWithin;
        var row = _view.IndexOf(item);
        _inEditOperation = true;
        try
        {
            EndCellEdit(commit: false);
            try
            {
                if (_view.IsAddingNew && ReferenceEquals(item, _view.CurrentAddItem))
                {
                    _view.CancelNew();   // the pending item is rolled back, not restored
                }
                else if (_view.IsEditingItem)
                {
                    _view.CancelEdit();
                }
            }
            finally
            {
                DisposeEditDeferral();
                ClearEditState();
                if (_view.IndexOf(item) >= 0)
                {
                    EndItemValidation(item);
                }
                else
                {
                    DropItemValidation(item);
                }
            }

            RowEditCanceled?.Invoke(this, new RowEditEventArgs(item, row));
            RebindRow(item);
            if (hadFocus)
            {
                Focus();
            }
        }
        finally
        {
            _inEditOperation = false;
        }
    }

    /// <summary>
    /// Whether the cell at <paramref name="row"/>/<paramref name="column"/> is read-only: the grid,
    /// the column, the item property (no setter, or a key while editing), the row's
    /// <see cref="RowReadOnlyPath"/>, the view's <c>AllowEdit</c>, or no editor for it.
    /// </summary>
    public bool IsCellReadOnly(int row, int column)
    {
        if (row < 0 || row >= _view.Count || column < 0 || column >= Columns.Count)
        {
            return true;
        }

        var item = _view[row];
        var target = Columns[column];
        var forInsertion = _view.IsAddingNew && ReferenceEquals(item, _view.CurrentAddItem);
        return IsCellReadOnlyCore(target, item, ResolveCellEditor(target, item), forInsertion);
    }

    private bool IsCellReadOnlyCore(Column column, object? item, CellEditor? editor, bool forInsertion = false) =>
        ReadOnly
        || (!forInsertion || !column.OverrideReadOnlyForInsertion) && column.ReadOnly
        || (forInsertion ? !_view.CanAddNewItems : !_view.CanEditItems)
        || column.ItemProperty is not { } property
        || !property.CanWrite(forInsertion)
        || IsRowReadOnly(item)
        || editor?.EditTemplate is null;

    /// <summary>
    /// Writes a cell's value as an edit: through the view's transaction when the row is not
    /// being edited (its events fire, a sorted or filtered view refreshes once), or into the
    /// edit's buffer when it is (the user's other staged values are kept). Returns
    /// <see langword="false"/> when the cell is read-only or the write was refused.
    /// </summary>
    public bool TrySetCellValue(int row, int column, object? value)
    {
        if (IsCellReadOnly(row, column))
        {
            return false;
        }

        var target = Columns[column];
        var property = target.ItemProperty!;
        var item = _view[row]!;

        if (_editState is { } state && ReferenceEquals(state.Item, item))
        {
            _inEditOperation = true;
            try
            {
                state.Staged[property] = value;
                state.UserTouched.Add(property);
                if (UpdateSourceTrigger == EditUpdateSourceTrigger.CellContentChanged && !PushStaged(state, property))
                {
                    return false;
                }

                if (CellFor(row, column) is { } cell && (cell.IsEditing || cell.IsEditorDisplayed))
                {
                    cell.EditValue = value;
                }
            }
            finally
            {
                _inEditOperation = false;
            }

            return true;
        }

        if (_view.IsAddingNew && ReferenceEquals(item, _view.CurrentAddItem))
        {
            // The pending item writes only through the insertion edit's staged buffer — the
            // one-shot transaction below calls EditItem, which would commit the pending item.
            return false;
        }

        _inEditOperation = true;
        try
        {
            EnsureEditDeferral();
            try
            {
                if (!_view.EditItem(item))
                {
                    return false;
                }

                try
                {
                    property.SetValue(item, value);
                }
                catch (Exception ex) when (IsWriteFailure(ex))
                {
                    _view.CancelEdit();
                    return false;
                }

                if (_view.IsEditingItem)
                {
                    try
                    {
                        _view.CommitEdit();
                    }
                    catch (InvalidOperationException)
                    {
                        return false;
                    }
                }

                RebindRow(item);   // an item without change notification needs the row re-read
                return true;
            }
            finally
            {
                DisposeEditDeferral();
            }
        }
        finally
        {
            _inEditOperation = false;
        }
    }

    /// <summary>
    /// The editor a cell of <paramref name="column"/> showing <paramref name="item"/> edits with,
    /// the most specific winning: the column's selector, the column's editor, the grid's selector,
    /// then the default editor for the property's data type. <see langword="null"/> when nothing
    /// applies (the cell is read-only).
    /// </summary>
    public CellEditor? ResolveCellEditor(Column column, object? item) =>
        column.CellEditorSelector?.SelectCellEditor(column, item)
        ?? column.CellEditor
        ?? CellEditorSelector?.SelectCellEditor(column, item)
        ?? DefaultCellEditors.ForType(column.ItemProperty?.DataType, column);

    private static bool IsWriteFailure(Exception ex) =>
        ex is InvalidOperationException or ArgumentException or FormatException or InvalidCastException;

    private bool IsRowReadOnly(object? item)
    {
        if (item is null || string.IsNullOrEmpty(RowReadOnlyPath))
        {
            return false;
        }

        _rowReadOnlyAccessor ??= PropertyAccessor.Create(item.GetType(), PropertyPath.Parse(RowReadOnlyPath));
        return _rowReadOnlyAccessor.GetValue(item) is true;
    }

    private void ValidateRowReadOnlyPath()
    {
        _rowReadOnlyAccessor = null;
        if (string.IsNullOrEmpty(RowReadOnlyPath) || _view.ItemType is null || _view.ItemType == typeof(object))
        {
            return;
        }

        // Throws MissingMemberException with the offending segment: a bad path is a configuration error.
        PropertyAccessor.Create(_view.ItemType, PropertyPath.Parse(RowReadOnlyPath));
    }

    // ---- Beginning -----------------------------------------------------------------------------

    private bool BeginEditCore(int row, Column column, bool selectAll, bool preserve, object? preservedValue, Action<Control?>? replay)
    {
        if (_inEditOperation)
        {
            return false;
        }

        var columnIndex = Columns.IndexOf(column);
        var item = _view[row];
        var property = column.ItemProperty;
        var editor = item is null || property is null ? null : ResolveCellEditor(column, item);
        if (item is null || property is null || editor?.EditTemplate is null)
        {
            return false;
        }

        _inEditOperation = true;
        try
        {
            // Another cell of this row may be active (Tab moved on): its edit ends first.
            if (_editState?.EditingCell is { } prior && !ReferenceEquals(prior.Column, column))
            {
                if (!EndCellEdit(commit: true))
                {
                    return false;
                }
            }

            var cellArgs = new CellEditEventArgs(item, column, row, columnIndex);
            CellEditBeginning?.Invoke(this, cellArgs);
            if (cellArgs.Cancel)
            {
                return false;
            }

            var isInsertion = _view.IsAddingNew && ReferenceEquals(item, _view.CurrentAddItem);
            if (_editState is null || !ReferenceEquals(_editState.Item, item))
            {
                if (_editState is not null && !EndEditCore())
                {
                    return false;   // the previous row's commit was refused: its editor stays
                }

                var rowArgs = new RowEditEventArgs(item, row);
                RowEditBeginning?.Invoke(this, rowArgs);
                if (rowArgs.Cancel)
                {
                    return false;
                }

                if (isInsertion)
                {
                    // The insertion row: the view's new-item transaction is already open —
                    // EditItem would commit the pending item on the spot. The edit rides it.
                }
                else if (!_view.EditItem(item))
                {
                    return false;   // the view's BeginningEdit refused
                }

                _editState = new RowEditState(item);
                _rowsPresenter?.Pin(item, _provider?.GetVisualRow(row));
                if (isInsertion)
                {
                    // Defaults written here are not user input: an untouched insertion discards.
                    InitializingInsertionRow?.Invoke(this, new InitializingInsertionRowEventArgs(item, row));
                }

                RowEditBegun?.Invoke(this, rowArgs);
            }
            else
            {
                row = _view.IndexOf(item);   // the same row; a relay may have moved its index
            }

            var state = _editState;
            if (CellFor(row, columnIndex) is not { } cell)
            {
                // Not realized yet: begin once the row scrolls into view — the activating
                // input waits with it.
                _pendingBeginEdit = (item, columnIndex);
                _pendingReplay = replay;
                BringCellIntoView(row, columnIndex);
                return true;
            }

            cell.EditorTemplate = editor.EditTemplate;
            var seed = state.Staged.TryGetValue(property, out var staged) ? staged : property.GetValue(item);
            var initial = preserve ? preservedValue : seed;
            cell.EditValue = initial;
            cell.EditValueChanged += OnCellEditValueChanged;
            cell.IsEditing = true;
            state.EditingCell = (row, column);

            if (!PreserveSelectionWhenEnteringEdit)
            {
                ReplaceSelectionAt(row, columnIndex);
            }

            var focused = FocusEditor(cell, selectAll);
            RefreshCellStates();   // the row's editing flag and the cells' states follow at once
            CellEditBegun?.Invoke(this, cellArgs);
            replay?.Invoke(focused);

            // The replayed input (or the user's earlier write into a displayed editor) changed
            // the buffer while this operation was guarded, so the change handler stood back:
            // stage what the buffer holds now.
            if (preserve || !object.Equals(cell.EditValue, initial))
            {
                state.Staged[property] = cell.EditValue;
                state.UserTouched.Add(property);
                if (UpdateSourceTrigger == EditUpdateSourceTrigger.CellContentChanged)
                {
                    PushStaged(state, property);
                }
            }

            return true;
        }
        finally
        {
            _inEditOperation = false;
        }
    }

    /// <summary>
    /// Consumes a begin that was scheduled for a cell still being realized, then stamps cell
    /// states onto the realized rows. Called from the rows presenter after every realization pass.
    /// </summary>
    private void OnRowsRealized()
    {
        if (_pendingBeginEdit is { } pending)
        {
            _pendingBeginEdit = null;
            var replay = _pendingReplay;
            _pendingReplay = null;
            if (!_inEditOperation && _view.IndexOf(pending.Item) is { } row && CanEditCell(row, pending.Column))
            {
                BeginEditCore(row, Columns[pending.Column], selectAll: false, preserve: false, null, replay);
            }
        }

        RefreshCellStates();
    }

    // ---- Activation ----------------------------------------------------------------------------

    /// <summary>
    /// The cell the keyboard would activate: the current one, or the row's first editable column
    /// when the currency carries no column (row-only navigation). -1 when nothing is editable.
    /// </summary>
    private int ActivationColumn()
    {
        if (_currentIndex < 0)
        {
            return -1;
        }

        var column = CurrentColumnIndex >= 0 ? CurrentColumnIndex : FirstEditableColumn(_currentIndex);
        return column >= 0 && CanEditCell(_currentIndex, column) ? column : -1;
    }

    /// <summary>The editor that activates on the current cell's keystrokes, or <see langword="null"/> when the trigger or the editor does not allow it.</summary>
    private CellEditor? ActivationEditor(int row, int column) =>
        (EditTriggers & Editing.EditTriggers.ActivationGesture) != 0 && row >= 0 && column >= 0
            ? ResolveCellEditor(Columns[column], _view[row])
            : null;

    /// <summary>Activates the current cell's editor from a key gesture and replays the key into it.</summary>
    private bool ActivateWithKey(int row, int column, KeyEventArgs e)
    {
        if (!BeginEditInternal(row, column, selectAll: false, preserve: false, null, focused => ReplayKey(focused, e)))
        {
            return false;
        }

        return true;
    }

    /// <summary>Activates the current cell's editor from typed text and replays the text into it, replacing its content.</summary>
    private bool ActivateWithText(int row, int column, string? text)
    {
        if (!BeginEditInternal(row, column, selectAll: true, preserve: false, null, focused => ReplayText(focused, text)))
        {
            return false;
        }

        return true;
    }

    /// <summary>
    /// Re-raises a key on the editor's focused control, down then up: F4 or Alt+Down opens a
    /// combo on the way down, Space clicks a check box on the way up (a button presses on the
    /// down stroke and clicks on the up stroke). The user's own key-up that follows is inert.
    /// </summary>
    private static void ReplayKey(Control? focused, KeyEventArgs e)
    {
        if (focused is null || e.Key is Key.None)
        {
            return;
        }

        focused.RaiseEvent(new KeyEventArgs
        {
            RoutedEvent = InputElement.KeyDownEvent,
            Key = e.Key,
            KeyModifiers = e.KeyModifiers,
            PhysicalKey = e.PhysicalKey,
        });

        focused.RaiseEvent(new KeyEventArgs
        {
            RoutedEvent = InputElement.KeyUpEvent,
            Key = e.Key,
            KeyModifiers = e.KeyModifiers,
            PhysicalKey = e.PhysicalKey,
        });
    }

    /// <summary>
    /// Re-raises typed text on the editor's text receiver — the focused control itself, or the
    /// text box inside a composite editor (a date picker's). The content was selected first, so
    /// the text replaces it.
    /// </summary>
    private static void ReplayText(Control? focused, string? text)
    {
        if (focused is null || string.IsNullOrEmpty(text))
        {
            return;
        }

        var receiver = focused as TextBox ?? focused.GetVisualDescendants().OfType<TextBox>().FirstOrDefault() ?? focused;
        receiver.RaiseEvent(new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = text });
    }

    /// <summary>
    /// Moves the edit to the next (or previous) editable column of the row and begins it there —
    /// Tab while editing walks the editable cells. Past the last one, the row commits and the
    /// first editable cell of the row below (above, for Shift+Tab) continues.
    /// </summary>
    private bool TabToNextEditableColumn(bool backwards)
    {
        var row = _currentIndex;
        if (row < 0)
        {
            return false;
        }

        var current = CurrentColumnIndex;
        var next = NextEditableColumn(row, current, backwards);
        if (next >= 0)
        {
            if (!MoveCurrent(row, next, SelectionReason.Keyboard) || !IsEditingRow)
            {
                return true;   // the move refused or committed the row: nothing to continue
            }

            ReplaceSelectionAt(row, next);
            BeginEditInternal(row, next, selectAll: false, preserve: false, null, replay: null);
            return true;
        }

        // No editable column left this way. In Continuous mode the insertion wraps: a touched
        // row commits on the wrap and a fresh insertion begins at the wrap column; an untouched
        // one cycles the same pending item around — nothing to commit. Default falls through:
        // the row ends and the neighbour (the ghost row again, past the committed row) continues.
        if (IsInsertionEdit && InsertionMode == InsertionMode.Continuous && _editState is { } pending)
        {
            var wrap = NextEditableColumn(row, backwards ? Columns.Count : -1, backwards);
            if (wrap < 0)
            {
                return true;   // nothing editable to cycle to
            }

            if (pending.UserTouched.Count == 0)
            {
                if (!MoveCurrent(row, wrap, SelectionReason.Keyboard) || !IsEditingRow)
                {
                    return true;
                }

                ReplaceSelectionAt(row, wrap);
                BeginEditInternal(row, wrap, selectAll: false, preserve: false, null, replay: null);
                return true;
            }

            if (!EndEdit())
            {
                return true;   // the commit was refused: the editor stays
            }

            BeginInsertionEdit(wrap);
            return true;
        }

        // No editable column left this way: commit and carry on in the neighbouring row — if
        // there is one (at the first or last row the move clamps in place and the edit just ends).
        var before = _currentIndex;
        if (!EndEdit())
        {
            return true;
        }

        if (!HandleNavigationKey(backwards ? Key.Up : Key.Down, KeyModifiers.None) || _currentIndex < 0 || _currentIndex == before)
        {
            return true;
        }

        var newRow = _currentIndex;
        var first = NextEditableColumn(newRow, backwards ? Columns.Count : -1, backwards);
        if (first >= 0)
        {
            MoveCurrent(newRow, first, SelectionReason.Keyboard);
            ReplaceSelectionAt(newRow, first);
            BeginEditInternal(newRow, first, selectAll: false, preserve: false, null, replay: null);
        }

        return true;
    }

    private int NextEditableColumn(int row, int from, bool backwards)
    {
        if (backwards)
        {
            for (var i = from - 1; i >= 0; i--)
            {
                if (!IsCellReadOnly(row, i)) return i;
            }
        }
        else
        {
            for (var i = from + 1; i < Columns.Count; i++)
            {
                if (!IsCellReadOnly(row, i)) return i;
            }
        }

        return -1;
    }

    /// <summary>Ends the active cell's edit. Committing pushes its value when the trigger is <see cref="EditUpdateSourceTrigger.CellEndingEdit"/>; the value otherwise waits for the row.</summary>
    private bool EndCellEdit(bool commit)
    {
        if (_editState is not { } state || state.EditingCell is not { } active)
        {
            return true;
        }

        var row = _view.IndexOf(state.Item);
        var columnIndex = Columns.IndexOf(active.Column);
        var property = active.Column.ItemProperty;
        var cell = row >= 0 ? CellFor(row, columnIndex) : null;
        var args = new CellEditEventArgs(state.Item, active.Column, row, columnIndex);

        if (commit)
        {
            CellEditEnding?.Invoke(this, args);
            if (args.Cancel)
            {
                return false;
            }

            if (property is not null && state.Staged.ContainsKey(property)
                && UpdateSourceTrigger == EditUpdateSourceTrigger.CellEndingEdit)
            {
                // The value is about to reach the item: it validates first — a restrictive
                // error refuses and the editor stays open with the error shown.
                if (!ValidateEndingCell(state, active.Column, cell))
                {
                    return false;
                }

                if (!PushStaged(state, property))
                {
                    return false;
                }
            }
        }

        state.EditingCell = null;
        if (cell is not null)
        {
            cell.EditValueChanged -= OnCellEditValueChanged;

            // A value still waiting for the row's commit keeps its editor on display, so the
            // cell does not flash back to the item's old value when the user tabs on. Marked
            // before the edit closes: the cell must never pass through the viewer, which
            // clears the buffer.
            if (commit && property is not null && state.Staged.ContainsKey(property))
            {
                cell.IsEditorDisplayed = true;
            }

            cell.IsEditing = false;
        }

        if (commit)
        {
            CellEditEnded?.Invoke(this, args);
        }
        else
        {
            CellEditCanceled?.Invoke(this, args);
        }

        return true;
    }

    private bool EndEditCore()
    {
        if (_editState is not { } state)
        {
            return true;
        }

        var item = state.Item;
        var hadFocus = IsKeyboardFocusWithin;
        var rowArgs = new RowEditEventArgs(item, _view.IndexOf(item));
        var isInsertion = _view.IsAddingNew && ReferenceEquals(item, _view.CurrentAddItem);
        _inEditOperation = true;
        try
        {
            // The empty commit is discarded: the user never touched the insertion, and defaults
            // written by InitializingInsertionRow (or InitializingNewItem) do not count. The
            // pending item is rolled back like a cancel — nothing is being committed, so the
            // ending gates and pushes are skipped entirely.
            if (isInsertion && state.UserTouched.Count == 0)
            {
                EndCellEdit(commit: false);
                _view.CancelNew();
                DisposeEditDeferral();
                ClearEditState();
                DropItemValidation(item);
                RowEditCanceled?.Invoke(this, rowArgs);
                RebindRow(item);
                if (hadFocus)
                {
                    Focus();
                }

                return true;
            }

            RowEditEnding?.Invoke(this, rowArgs);
            if (rowArgs.Cancel)
            {
                return false;
            }

            // The active cell's gate runs first, but the cell stays open until the commit has
            // succeeded: a refusal anywhere below leaves the editor exactly as it was.
            CellEditEventArgs? cellArgs = null;
            if (state.EditingCell is { } active)
            {
                cellArgs = new CellEditEventArgs(item, active.Column, _view.IndexOf(item), Columns.IndexOf(active.Column));
                CellEditEnding?.Invoke(this, cellArgs);
                if (cellArgs.Cancel)
                {
                    return false;
                }

                if (active.Column.ItemProperty is { } cellProperty
                    && state.Staged.ContainsKey(cellProperty)
                    && UpdateSourceTrigger == EditUpdateSourceTrigger.CellEndingEdit
                    && !PushStaged(state, cellProperty))
                {
                    return false;
                }
            }

            // Row-level validation first: editor-control errors anywhere in the row, then every
            // cell's rules — a restrictive error keeps the edit open with the error shown.
            if (!ValidateForCommit(state))
            {
                return false;
            }

            foreach (var property in state.Staged.Keys.ToList())
            {
                if (!PushStaged(state, property))
                {
                    return false;
                }
            }

            if (isInsertion)
            {
                // The commit must run while the deferral is still open: disposing first would
                // refresh, and the refresh would cancel the still-pending item.
                try
                {
                    _view.CommitNew();
                }
                catch (InvalidOperationException)
                {
                    return false;   // a CommittingNewItem handler refused: the item stays pending
                }
            }
            else if (_view.IsEditingItem)
            {
                try
                {
                    _view.CommitEdit();
                }
                catch (InvalidOperationException)
                {
                    return false;   // a CommittingEdit handler refused: the view keeps the item in edit
                }
            }

            DisposeEditDeferral();
            ClearEditState();
            EndItemValidation(item);   // restrictive errors cannot outlive the edit; the committed values' data-object errors refresh
            if (cellArgs is not null)
            {
                CellEditEnded?.Invoke(this, cellArgs);
            }

            RowEditEnded?.Invoke(this, rowArgs);
            RebindRow(item);
            if (hadFocus)
            {
                Focus();
            }

            return true;
        }
        finally
        {
            _inEditOperation = false;
        }
    }

    private IEnumerable<CellContainer> EditingRowCells(RowEditState state)
    {
        var row = _view.IndexOf(state.Item);
        if (row < 0 || _provider?.GetVisualRow(row) is not { } visual || _rowsPresenter is null)
        {
            yield break;
        }

        foreach (var container in _rowsPresenter.RealizedRows.Where(r => r.Index == visual))
        {
            foreach (var cell in container.Cells)
            {
                yield return cell;
            }
        }
    }

    // ---- Values -------------------------------------------------------------------------------

    /// <summary>The editor wrote its buffer: stage the value, push it now under <see cref="EditUpdateSourceTrigger.CellContentChanged"/>.</summary>
    private void OnCellEditValueChanged(object? sender, EventArgs e)
    {
        if (_inEditOperation || sender is not CellContainer cell)
        {
            return;
        }

        if (cell.IsEditing)
        {
            if (_editState is not { } state || cell.Column?.ItemProperty is not { } property)
            {
                return;
            }

            state.Staged[property] = cell.EditValue;
            state.UserTouched.Add(property);
            // CellContentChanged pushes every change; a dropdown editor's selection is a
            // complete value and pushes regardless of the grid's trigger (typing editors stay
            // trigger-driven — their buffer changes per keystroke).
            var editor = state.EditingCell is { } active ? ResolveCellEditor(active.Column, state.Item) : null;
            if (UpdateSourceTrigger == EditUpdateSourceTrigger.CellContentChanged || editor?.PushesImmediately == true)
            {
                PushStaged(state, property);
            }

            // The rules run live: the user sees the error while typing, and sees it clear.
            ValidateActiveCell(state, cell);
            return;
        }

        // A displayed but inactive editor was written (a check box toggled without taking focus,
        // text typed into an always-on editor): that is the user starting an edit from it.
        if (cell.IsEditorDisplayed && cell.Column is { } column && cell.Item is { } item
            && (EditTriggers & (Editing.EditTriggers.SingleClick | Editing.EditTriggers.ClickOnCurrentCell | Editing.EditTriggers.ActivationGesture)) != 0)
        {
            var row = _view.IndexOf(item);
            var columnIndex = Columns.IndexOf(column);
            var value = cell.EditValue;
            if (row >= 0 && columnIndex >= 0 && BeginEditInternal(row, columnIndex, selectAll: false, preserve: true, value, replay: null))
            {
                return;
            }

            // Refused: the buffer mirrors the item again.
            _inEditOperation = true;
            try
            {
                cell.EditValue = column.ItemProperty?.GetValue(item);
            }
            finally
            {
                _inEditOperation = false;
            }
        }
    }

    /// <summary>The pointer or the keyboard landed in a displayed editor: its cell starts editing (triggers permitting).</summary>
    private void OnRowsGotFocus(object? sender, RoutedEventArgs e)
    {
        if (_inEditOperation || IsEditingCell || _editState is not null && _editState.EditingCell is not null)
        {
            return;
        }

        if (e.Source is not Visual source
            || source.GetVisualAncestors().OfType<CellContainer>().FirstOrDefault() is not { IsEditorDisplayed: true, IsEditing: false } cell
            || cell.Column is not { } column || cell.Item is not { } item)
        {
            return;
        }

        if ((EditTriggers & (Editing.EditTriggers.SingleClick | Editing.EditTriggers.ClickOnCurrentCell | Editing.EditTriggers.ActivationGesture)) == 0)
        {
            return;
        }

        var row = _view.IndexOf(item);
        var columnIndex = Columns.IndexOf(column);
        if (row >= 0 && columnIndex >= 0)
        {
            BeginEditInternal(row, columnIndex, selectAll: false, preserve: false, null, replay: null);
        }
    }

    /// <summary>Pushes a staged value into the item, opening the view's refresh deferral when the view would otherwise move the row.</summary>
    private bool PushStaged(RowEditState state, ItemProperty property)
    {
        if (!state.Staged.TryGetValue(property, out var value))
        {
            return true;
        }

        EnsureEditDeferral();
        try
        {
            var forInsertion = _view.IsAddingNew && ReferenceEquals(state.Item, _view.CurrentAddItem);
            property.SetValue(state.Item, value, forInsertion);   // an insertion may write an OverrideReadOnlyForInsertion property
            state.Staged.Remove(property);
            CascadeAfterPush(state, property);   // dependent cells that already show an error follow the value
            return true;
        }
        catch (Exception ex) when (IsWriteFailure(ex))
        {
            ShowEditError(state, property, ex);
            return false;
        }
    }

    private void ShowEditError(RowEditState state, ItemProperty property, Exception error)
    {
        foreach (var cell in EditingRowCells(state))
        {
            if (ReferenceEquals(cell.Column?.ItemProperty, property) && (cell.IsEditing || cell.IsEditorDisplayed) && FindEditorControl(cell) is { } control)
            {
                DataValidationErrors.SetError(control, error);
                return;
            }
        }
    }

    /// <summary>
    /// Holds the view's refreshes while values are pushed — only when a push could move the row
    /// (a sort on the edited property, a filter it may fail, a group it may change), so the
    /// editor is never torn down under the user and the item-change relay does not cancel the
    /// transaction. Without it, the relay is a cheap in-place rebind.
    /// </summary>
    private void EnsureEditDeferral()
    {
        if (_editDeferral is null && (_view.SortDescriptions.Count > 0 || _view.IsFiltered || _view.IsGrouped))
        {
            _editDeferral = _view.DeferRefresh();
        }
    }

    private void DisposeEditDeferral()
    {
        _editDeferral?.Dispose();
        _editDeferral = null;
    }

    // ---- Ending the state ------------------------------------------------------------------------

    private void ClearEditState()
    {
        if (_editState is not { } state)
        {
            return;
        }

        if (state.EditingCell is { } active)
        {
            var row = _view.IndexOf(state.Item);
            var cell = row >= 0 ? CellFor(row, Columns.IndexOf(active.Column)) : null;
            if (cell is not null)
            {
                cell.EditValueChanged -= OnCellEditValueChanged;
                cell.IsEditing = false;
            }

            state.EditingCell = null;
        }

        _editState = null;
        _pendingBeginEdit = null;
        _pendingReplay = null;
        _rowsPresenter?.Unpin();
        RefreshCellStates();
    }

    /// <summary>
    /// The app drove the view directly (its own <c>EditItem</c>/<c>CommitEdit</c>/<c>CancelEdit</c>):
    /// the edit the grid was showing is over on the view's terms — staged values the view never
    /// saw are dropped, exactly as if the app had written the item itself.
    /// </summary>
    private void OnViewEditCommitted(object? sender, EditCommittedEventArgs e)
    {
        if (_inEditOperation || _editState is not { } state || !ReferenceEquals(state.Item, e.Item))
        {
            return;
        }

        var column = state.EditingCell?.Column;
        ClearEditState();
        EndItemValidation(e.Item);
        RebindRow(e.Item);
        if (column is not null)
        {
            CellEditEnded?.Invoke(this, new CellEditEventArgs(e.Item, column, _view.IndexOf(e.Item), Columns.IndexOf(column)));
        }

        RowEditEnded?.Invoke(this, new RowEditEventArgs(e.Item, _view.IndexOf(e.Item)));
    }

    private void OnViewEditCanceled(object? sender, EditCommittedEventArgs e)
    {
        if (_inEditOperation || _editState is not { } state || !ReferenceEquals(state.Item, e.Item))
        {
            return;
        }

        var column = state.EditingCell?.Column;
        ClearEditState();
        EndItemValidation(e.Item);
        RebindRow(e.Item);
        if (column is not null)
        {
            CellEditCanceled?.Invoke(this, new CellEditEventArgs(e.Item, column, _view.IndexOf(e.Item), Columns.IndexOf(column)));
        }

        RowEditCanceled?.Invoke(this, new RowEditEventArgs(e.Item, _view.IndexOf(e.Item)));
    }

    private void HookEditNotifications(DataGridCollectionView view)
    {
        view.EditCommitted += OnViewEditCommitted;
        view.EditCanceled += OnViewEditCanceled;
        view.NewItemCommitted += OnViewNewItemCommitted;
        view.NewItemCanceled += OnViewNewItemCanceled;
    }

    private void UnhookEditNotifications(DataGridCollectionView view)
    {
        view.EditCommitted -= OnViewEditCommitted;
        view.EditCanceled -= OnViewEditCanceled;
        view.NewItemCommitted -= OnViewNewItemCommitted;
        view.NewItemCanceled -= OnViewNewItemCanceled;
    }

    /// <summary>A pending item was committed (the grid's own commit raised this too): the ghost row returns to its slot.</summary>
    private void OnViewNewItemCommitted(object? sender, NewItemCommittedEventArgs e) => UpdateInsertionRowAvailability();

    /// <summary>A pending item was discarded (refresh, removal, or the view directly): the ghost row returns to its slot.</summary>
    private void OnViewNewItemCanceled(object? sender, EditCommittedEventArgs e) => UpdateInsertionRowAvailability();

    // ---- Cell states ----------------------------------------------------------------------------

    /// <summary>
    /// Stamps the editing-related state onto every realized cell: the row's editing flag, each
    /// cell's editor template and read-only flag, and whether its editor is displayed. The grid
    /// owns the edit buffers, so a displayed cell's buffer is seeded here (the staged value when
    /// one waits for the row's commit, else the item's value).
    /// </summary>
    private void RefreshCellStates()
    {
        if (_rowsPresenter is null)
        {
            return;
        }

        var state = _editState;
        var wasInOperation = _inEditOperation;
        _inEditOperation = true;
        try
        {
            foreach (var row in _rowsPresenter.RealizedRows)
            {
                var item = row.Item;
                if (item is null)
                {
                    continue;
                }

                if (row.Kind == RowKind.DetailItem)
                {
                    // A flattened detail row is display-only in v1: it never edits, carries no
                    // container style, and matches no search (its view index is -1 anyway).
                    row.IsEditing = false;
                    continue;
                }

                var viewIndex = row.ItemIndex;
                var isEditingRow = state is not null && ReferenceEquals(state.Item, item);
                var forInsertion = _view.IsAddingNew && ReferenceEquals(item, _view.CurrentAddItem);
                row.IsEditing = isEditingRow;
                ApplyItemContainerStyle(row, item);

                foreach (var cell in row.Cells)
                {
                    if (cell.Column is not { } column)
                    {
                        continue;
                    }

                    // The search's highlight follows the realization: stamping here keeps new
                    // rows painted as they scroll in.
                    var columnIndex = Columns.IndexOf(column);
                    cell.IsMatch = _searchMatchSet.Contains((viewIndex, columnIndex));
                    cell.IsCurrentMatch = _currentMatchIndex >= 0
                        && _currentMatchIndex < _searchMatches.Count
                        && _searchMatches[_currentMatchIndex] == (viewIndex, columnIndex);

                    var editor = column.ItemProperty is null ? null : ResolveCellEditor(column, item);
                    cell.EditorTemplate = editor?.EditTemplate;
                    cell.IsReadOnly = IsCellReadOnlyCore(column, item, editor, forInsertion);

                    if (cell.IsEditing)
                    {
                        continue;
                    }

                    var staged = isEditingRow && column.ItemProperty is { } p && state!.Staged.ContainsKey(p);
                    var display = !cell.IsReadOnly && editor is not null && (staged || ShouldDisplayEditor(row, cell, viewIndex, column, isEditingRow));
                    if (display != cell.IsEditorDisplayed)
                    {
                        cell.IsEditorDisplayed = display;
                    }

                    if (display)
                    {
                        var value = staged ? state!.Staged[column.ItemProperty!] : column.ItemProperty!.GetValue(item);
                        if (!object.Equals(cell.EditValue, value))
                        {
                            cell.EditValue = value;
                        }
                    }
                }

                // Data-object errors surface from the first realization on; the flags follow.
                if (_validatedItems.Add(item))
                {
                    RefreshItemValidation(item);
                }

                StampValidation(row, item);
            }
        }
        finally
        {
            _inEditOperation = wasInOperation;
        }
    }

    /// <summary>Whether the display conditions show the editor of a cell that is not editing.</summary>
    private bool ShouldDisplayEditor(RowContainer row, CellContainer cell, int viewIndex, Column column, bool isEditingRow)
    {
        var conditions = column.CellEditorDisplayConditions ?? CellEditorDisplayConditions;
        if (conditions == CellEditorDisplayConditions.None)
        {
            return false;
        }

        if ((conditions & CellEditorDisplayConditions.Always) != 0
            || (isEditingRow && (conditions & CellEditorDisplayConditions.RowIsBeingEdited) != 0))
        {
            return true;
        }

        if (row.IsPointerOver && (conditions & CellEditorDisplayConditions.MouseOverRow) != 0)
        {
            return true;
        }

        if (cell.IsPointerOver && (conditions & CellEditorDisplayConditions.MouseOverCell) != 0)
        {
            return true;
        }

        var current = _rowsPresenter?.Current;
        var rowIsCurrent = current is { } c && c.Row == row.Index;
        if (rowIsCurrent && (conditions & CellEditorDisplayConditions.RowIsCurrent) != 0)
        {
            return true;
        }

        return rowIsCurrent
            && current!.Value.Column >= 0
            && ReferenceEquals(Columns[current.Value.Column], column)
            && (conditions & CellEditorDisplayConditions.CellIsCurrent) != 0;
    }

    // ---- Helpers --------------------------------------------------------------------------------

    private int FirstEditableColumn(int row)
    {
        for (var i = 0; i < Columns.Count; i++)
        {
            if (!IsCellReadOnly(row, i))
            {
                return i;
            }
        }

        return -1;
    }

    private CellContainer? CellFor(int row, int columnIndex)
    {
        if (_rowsPresenter is null || columnIndex < 0 || columnIndex >= Columns.Count)
        {
            return null;
        }

        var visual = _provider?.GetVisualRow(row);
        return visual is { } v ? _rowsPresenter.CellAt(v, columnIndex) : null;
    }

    private void BringCellIntoView(int row, int columnIndex)
    {
        if (_provider?.GetVisualRow(row) is { } visual)
        {
            _rowsPresenter?.BringIntoView(visual, columnIndex);
        }
    }

    /// <summary>Re-reads the realized row of <paramref name="item"/> from the item (edit end without change notification).</summary>
    private void RebindRow(object? item)
    {
        if (item is null || _rowsPresenter is null)
        {
            return;
        }

        var row = _view.IndexOf(item);
        if (row >= 0 && _provider?.GetVisualRow(row) is { } visual)
        {
            RefreshItemValidation(item);   // the values changed: the data-object picture follows
            foreach (var container in _rowsPresenter.RealizedRows.Where(r => r.Index == visual))
            {
                _provider?.BindItemRow(container, visual);
                StampValidation(container, item);
            }
        }
    }

    /// <summary>The control the user interacts with inside a cell's editor: its first focusable descendant.</summary>
    internal static Control? FindEditorControl(CellContainer cell) =>
        cell.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c.Focusable);

    /// <summary>Focuses the cell's editor so its template is applied (a TextBox needs its presenter before it accepts text).</summary>
    private Control? FocusEditor(CellContainer cell, bool selectAll)
    {
        if (FindEditorControl(cell) is not { } control)
        {
            return null;
        }

        if (control is TemplatedControl templated)
        {
            templated.ApplyTemplate();
        }

        control.Focus();
        if (selectAll && control is TextBox box)
        {
            box.SelectAll();
        }

        return control;
    }

    // ---- Keys while editing -----------------------------------------------------------------------

    /// <summary>
    /// Whether the active cell's editor reads Enter and Tab itself first (its text box defers
    /// parsing until Enter, like a date picker). The grid lets those keys through to it and
    /// commits or moves on only after the editor processed them.
    /// </summary>
    private bool EditorProcessesEnterKey =>
        _editState?.EditingCell is { } active
        && CellFor(_view.IndexOf(_editState.Item), Columns.IndexOf(active.Column)) is { } cell
        && cell.Column is not null
        && ResolveCellEditor(cell.Column, cell.Item)?.ProcessesEnterKey == true;

    /// <summary>
    /// The keys the grid owns while a cell edits: Enter commits and moves down (Shift: up),
    /// Escape cancels, Tab walks on to the next editable cell, Up and Down commit and move (a
    /// single-line text editor lets them through). Everything else — typing, Delete, arrows inside
    /// the text — is the editor's; navigation keys the editor did not use (the caret is at an
    /// edge) are swallowed, so the focus navigator cannot pull the keyboard out of the editor.
    /// An open editor popup (a combo's dropdown) claims Enter and Escape itself — picking an item,
    /// closing — so none of the grid's keys apply while it is open. A refused commit swallows the
    /// key: the editor stays and the user sees why.
    /// </summary>
    private bool HandleEditingKey(KeyEventArgs e)
    {
        if (EditorPopupIsOpen())
        {
            return false;
        }

        switch (e.Key)
        {
            case Key.Return:   // Key.Enter is its alias
                return CommitAndReturn(up: (e.KeyModifiers & KeyModifiers.Shift) != 0);

            case Key.Up:
            case Key.Down:
                if (e.KeyModifiers != KeyModifiers.None)
                {
                    return false;
                }

                return CommitAndMove(up: e.Key == Key.Up);

            case Key.Escape:
                CancelEdit();
                return true;

            case Key.Tab:
                return TabToNextEditableColumn(backwards: (e.KeyModifiers & KeyModifiers.Shift) != 0);

            default:
                return e.Key is Key.Left or Key.Right or Key.Home or Key.End or Key.PageUp or Key.PageDown;
        }
    }

    /// <summary>
    /// Commits the edited row, then walks on like Tab: the currency moves to the next editable
    /// cell of the row — and past its last one, to the neighbouring row's first (previous row's
    /// last, for Shift+Return). The edit is not reopened; the cell becomes current. Landing past
    /// the last data row is the insertion row's marker. The key is consumed either way.
    /// </summary>
    private bool CommitAndReturn(bool up)
    {
        // Continuous insertion: a touched row commits and the insertion restarts at the wrap
        // column on a fresh pending item. An untouched row discards and falls through — nothing
        // to restart from, and defaults alone never keep an empty row coming.
        var restart = IsInsertionEdit
            && InsertionMode == InsertionMode.Continuous
            && _editState is { } state
            && state.UserTouched.Count > 0
            ? NextEditableColumn(_currentIndex, up ? Columns.Count : -1, up)
            : -1;

        var indexBefore = _currentIndex;
        if (!EndEdit())
        {
            return true;
        }

        if (restart >= 0)
        {
            BeginInsertionEdit(restart);
            return true;
        }

        if (_currentIndex < 0)
        {
            // The edited item left the view (a filter it no longer passes): land on what took
            // its place, then walk on from there.
            var landing = Math.Min(indexBefore, _view.Count - 1);
            if (landing >= 0)
            {
                MoveCurrent(landing, CurrentColumnIndex, SelectionReason.Keyboard);
            }
        }

        MoveToNextEditableCell(up);
        return true;
    }

    /// <summary>Moves the currency to the next (or previous) editable cell — within the row, else wrapping into the neighbouring row.</summary>
    private void MoveToNextEditableCell(bool backwards)
    {
        var row = _currentIndex;
        if (row < 0)
        {
            return;
        }

        var next = NextEditableColumn(row, CurrentColumnIndex, backwards);
        if (next < 0)
        {
            // Past the row's editable cells: the neighbouring row — when there is one. The move
            // may land on the insertion row (past the last data row), which keeps the marker and
            // skips the wrap: the current index stays, so there is nothing left to walk to.
            var before = row;
            if (!HandleNavigationKey(backwards ? Key.Up : Key.Down, KeyModifiers.None)
                || _currentIndex < 0
                || _currentIndex == before)
            {
                return;
            }

            row = _currentIndex;
            next = NextEditableColumn(row, backwards ? Columns.Count : -1, backwards);
        }

        if (next >= 0)
        {
            MoveCurrent(row, next, SelectionReason.Keyboard);
            ReplaceSelectionAt(row, next);   // the keyboard walk collapses the selection onto the landed cell, like Tab
        }
    }

    /// <summary>Commits the edited row, then moves the currency one row down (or up). The key is consumed either way.</summary>
    private bool CommitAndMove(bool up)
    {
        var indexBefore = _currentIndex;
        if (!EndEdit())
        {
            return true;
        }

        if (_currentIndex < 0)
        {
            // The edited item left the view (a filter it no longer passes): land on what took its place.
            var landing = Math.Min(indexBefore, _view.Count - 1);
            if (landing >= 0)
            {
                MoveCurrent(landing, CurrentColumnIndex, SelectionReason.Keyboard);
            }
        }
        else
        {
            HandleNavigationKey(up ? Key.Up : Key.Down, KeyModifiers.None);
        }

        return true;
    }
}
