using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Styling;
using KeplerGrid.Controls;
using KeplerGrid.Data;
using KeplerGrid.Validation;

namespace KeplerGrid;

/// <summary>
/// The validation half of the grid. Two error kinds, with different teeth:
/// <para>
/// <b>Restrictive</b> — rule errors. <see cref="CellValidationRule"/>s attach at grid level
/// (<see cref="CellValidationRules"/>, consulted first) and column level
/// (<c>Column.CellValidationRules</c>); narrowing a rule to particular cells happens through its
/// <see cref="CellValidationContext"/> (the item is in hand), since cell containers are recycled
/// and cannot own persistent state. A restrictive error marks the cell and keeps the row's
/// commit from happening: <see cref="EndEdit"/> returns <see langword="false"/> and the editor
/// stays open with the error shown. Editor errors — input the editor could not turn into a
/// value — are restrictive too and carry the built-in editor rule.
/// </para>
/// <para>
/// <b>Non-restrictive</b> — data-object errors, read from <c>IDataErrorInfo</c> (the indexer
/// per column, <c>Error</c> for the row). They style the cell and row from the first
/// realization on and never block a commit; rule errors win where both exist on one cell.
/// </para>
/// Cells cascade: a push into the item re-validates the row's cells that already show an error,
/// so dependent and calculated columns clear when the value that feeds them is fixed; untouched
/// cells stay quiet until the commit validates the whole row. Every error change passes
/// <see cref="ValidationErrorChanging"/>, which may replace or cancel it.
/// </summary>
public partial class KeplerGrid
{
    /// <summary>
    /// The style the grid applies to cells with a validation error, on top of the theme's
    /// <c>:error</c> visuals. Inherited: a value anywhere above the grid reaches the cells.
    /// <see langword="null"/> for theme visuals only.
    /// </summary>
    public static readonly StyledProperty<Style?> CellErrorStyleProperty =
        AvaloniaProperty.Register<KeplerGrid, Style?>(nameof(CellErrorStyle), inherits: true);

    /// <summary>The grid-level validation rules, consulted before any column's. Narrow to particular cells through the rule's context.</summary>
    public IList<CellValidationRule> CellValidationRules { get; } = new List<CellValidationRule>();

    /// <summary>The style applied to cells with a validation error. See <see cref="CellErrorStyleProperty"/>.</summary>
    public Style? CellErrorStyle
    {
        get => GetValue(CellErrorStyleProperty);
        set => SetValue(CellErrorStyleProperty, value);
    }

    /// <summary>Raised before a validation error appears on (or clears from) a cell or the row: replace it or cancel to keep the previous state.</summary>
    public event EventHandler<CellValidationErrorChangingEventArgs>? ValidationErrorChanging;

    /// <summary>Validation state by item, then column. Restrictive errors exist only while their edit lives.</summary>
    private readonly Dictionary<object, Dictionary<Column, CellValidationError>> _validationErrors = new();

    /// <summary>The row-level <c>IDataErrorInfo.Error</c> text by item.</summary>
    private readonly Dictionary<object, string> _rowErrors = new();

    /// <summary>Items whose data-object errors were read at least once — the pass runs once per item, then only on pushes and edit ends.</summary>
    private readonly HashSet<object> _validatedItems = new();

    // ---- Queries ---------------------------------------------------------------------------------

    /// <summary>The validation error on the cell at <paramref name="row"/>/<paramref name="column"/> (view indexes), or <see langword="null"/>.</summary>
    public CellValidationError? GetValidationError(int row, int column)
    {
        if (row < 0 || row >= _view.Count || column < 0 || column >= Columns.Count)
        {
            return null;
        }

        return _validationErrors.TryGetValue(_view[row]!, out var map) && map.TryGetValue(Columns[column], out var error) ? error : null;
    }

    /// <summary>Whether the cell at <paramref name="row"/>/<paramref name="column"/> shows a validation error.</summary>
    public bool HasValidationError(int row, int column) => GetValidationError(row, column) is not null;

    /// <summary>Whether the cell at <paramref name="row"/>/<paramref name="column"/>'s error blocks the row's commit.</summary>
    public bool IsValidationErrorRestrictive(int row, int column) => GetValidationError(row, column) is { IsRestrictive: true };

    /// <summary>Every validation error of the row at <paramref name="row"/> (view index), cell errors first.</summary>
    public IReadOnlyList<CellValidationError> GetValidationErrors(int row)
    {
        if (row < 0 || row >= _view.Count || !_validationErrors.TryGetValue(_view[row]!, out var map))
        {
            return Array.Empty<CellValidationError>();
        }

        return map.Values.ToArray();
    }

    /// <summary>Whether the row at <paramref name="row"/> (view index) shows any validation error, on its cells or the row itself.</summary>
    public bool HasValidationError(int row) =>
        row >= 0 && row < _view.Count
        && (_validationErrors.ContainsKey(_view[row]!) || _rowErrors.ContainsKey(_view[row]!));

    /// <summary>Whether any error of the row at <paramref name="row"/> blocks the row's commit.</summary>
    public bool IsValidationErrorRestrictive(int row)
    {
        if (row < 0 || row >= _view.Count || !_validationErrors.TryGetValue(_view[row]!, out var map))
        {
            return false;
        }

        return map.Values.Any(e => e.IsRestrictive);
    }

    /// <summary>The row's <c>IDataErrorInfo.Error</c> text, or <see langword="null"/> when the data object reports none.</summary>
    public string? GetRowError(int row) =>
        row >= 0 && row < _view.Count && _rowErrors.TryGetValue(_view[row]!, out var text) ? text : null;

    // ---- The engine ------------------------------------------------------------------------------

    /// <summary>The commit gate: every column of the edited row validates (the active cell with its editor), and any restrictive error refuses the commit.</summary>
    private bool ValidateForCommit(RowEditState state)
    {
        var item = state.Item;

        // Editor-control errors anywhere in the row keep the edit open, flagged on their cell.
        foreach (var cell in EditingRowCells(state))
        {
            if (cell.Column is { } column
                && FindEditorControl(cell) is { } control
                && DataValidationErrors.GetErrors(control)?.Any() == true)
            {
                SetValidationError(item, column, new CellValidationError(
                    CellEditorErrorValidationRule.Instance, column, "An invalid or incomplete value was provided."));
                return false;
            }
        }

        var restrictive = false;
        foreach (var column in Columns)
        {
            if (column.ItemProperty is null)
            {
                continue;
            }

            var editor = state.EditingCell is { } active && ReferenceEquals(active.Column, column)
                && CellFor(_view.IndexOf(item), Columns.IndexOf(column)) is { } cell ? FindEditorControl(cell) : null;
            var error = EvaluateRules(item, column, ValueOf(state, column), editor) ?? GetDataObjectError(item, column);
            SetValidationError(item, column, error);
            restrictive |= error is { IsRestrictive: true };
        }

        if (!restrictive)
        {
            RefreshItemValidation(item);   // the pushed values' data-object picture, without touching rule errors
        }

        RefreshRowError(item);
        // The gate consults the state as it stands: an intercept-cancelled clear, or a
        // handler-replaced error, refuses with everything else.
        return !_validationErrors.TryGetValue(item, out var map) || !map.Values.Any(e => e.IsRestrictive);
    }

    /// <summary>Validates one cell as its edit ends (a push is about to happen): a restrictive error refuses and keeps the editor open.</summary>
    private bool ValidateEndingCell(RowEditState state, Column column, CellContainer? cell)
    {
        if (column.ItemProperty is null)
        {
            return true;
        }

        var isActive = ReferenceEquals(state.EditingCell?.Column, column);
        var editor = isActive && cell is not null ? FindEditorControl(cell) : null;
        var error = EvaluateRules(state.Item, column, ValueOf(state, column), editor) ?? GetDataObjectError(state.Item, column);
        SetValidationError(state.Item, column, error);
        return GetError(state.Item, column) is not { IsRestrictive: true };   // the kept state decides, not the evaluation
    }

    /// <summary>Validates the active cell as its buffer changes — rules run live, so the user sees the error while typing and sees it clear.</summary>
    private void ValidateActiveCell(RowEditState state, CellContainer cell)
    {
        if (cell.Column is not { } column || column.ItemProperty is null)
        {
            return;
        }

        var error = EvaluateRules(state.Item, column, ValueOf(state, column), FindEditorControl(cell)) ?? GetDataObjectError(state.Item, column);
        SetValidationError(state.Item, column, error);
    }

    /// <summary>
    /// Cascades after a value was pushed into the item: the row's cells that already show an
    /// error re-validate, so dependent and calculated columns follow the value that feeds them.
    /// Quiet cells stay quiet — the commit validates the whole row.
    /// </summary>
    private void CascadeAfterPush(RowEditState state, ItemProperty pushed)
    {
        var item = state.Item;
        var pushedIndex = _view.IndexOf(item);
        foreach (var column in Columns)
        {
            if (column.ItemProperty is null || ReferenceEquals(column.ItemProperty, pushed))
            {
                continue;
            }

            if (GetError(item, column) is null)
            {
                continue;
            }

            var editor = state.EditingCell is { } active && ReferenceEquals(active.Column, column)
                && CellFor(pushedIndex, Columns.IndexOf(column)) is { } cell ? FindEditorControl(cell) : null;
            var error = EvaluateRules(item, column, ValueOf(state, column), editor) ?? GetDataObjectError(item, column);
            SetValidationError(item, column, error);
        }
    }

    /// <summary>An edit ended — commit or cancel: restrictive errors are dropped (a commit only happened because none blocked; a cancel restored the values), and the committed values' data-object errors refresh.</summary>
    private void EndItemValidation(object item)
    {
        if (_validationErrors.TryGetValue(item, out var map))
        {
            foreach (var column in map.Where(kv => kv.Value.IsRestrictive).Select(kv => kv.Key).ToList())
            {
                SetValidationError(item, column, null);
            }
        }

        RefreshItemValidation(item);
        StampRow(item);
    }

    /// <summary>The item's data-object errors (<c>IDataErrorInfo</c>), read once on first realization and again on pushes and edit ends. Rule errors are left alone — the editing pipeline owns them.</summary>
    private void RefreshItemValidation(object item)
    {
        foreach (var column in Columns)
        {
            if (column.ItemProperty is null || GetError(item, column) is { IsRestrictive: true })
            {
                continue;
            }

            SetValidationError(item, column, GetDataObjectError(item, column));
        }

        RefreshRowError(item);
    }

    /// <summary>The item left the view: its validation state goes with it.</summary>
    private void DropItemValidation(object item)
    {
        if (_validationErrors.Remove(item) || _rowErrors.Remove(item))
        {
            StampRow(item);
        }

        _validatedItems.Remove(item);
    }

    /// <summary>The view reset or was replaced: nothing it held is worth keeping.</summary>
    private void ClearValidationState()
    {
        _validationErrors.Clear();
        _rowErrors.Clear();
        _validatedItems.Clear();
        StampRealizedRows();
    }

    // ---- Evaluation ------------------------------------------------------------------------------

    /// <summary>The rules' verdict: the built-in editor-error check first, then the grid's rules, then the column's. A throwing rule fails the cell with its exception.</summary>
    private CellValidationError? EvaluateRules(object item, Column column, object? value, Control? editor)
    {
        var culture = CultureInfo.CurrentCulture;
        var context = new CellValidationContext(item, column, editor);

        if (editor is not null)
        {
            var editorResult = CellEditorErrorValidationRule.Instance.Validate(value, culture, context, editor);
            if (!editorResult.IsValid)
            {
                return new CellValidationError(CellEditorErrorValidationRule.Instance, column, editorResult.ErrorContent);
            }
        }

        foreach (var rule in CellValidationRules.Concat(column.CellValidationRules))
        {
            CellValidationResult result;
            try
            {
                result = rule.Validate(value, culture, context);
            }
            catch (Exception ex)
            {
                return new CellValidationError(rule, column, ex.Message, ex, rule.IsRestrictive);
            }

            if (!result.IsValid)
            {
                return new CellValidationError(rule, column, result.ErrorContent, null, rule.IsRestrictive);
            }
        }

        return null;
    }

    /// <summary>The data object's error for one column (<c>IDataErrorInfo</c>'s indexer) — non-restrictive, or <see langword="null"/>.</summary>
    private static CellValidationError? GetDataObjectError(object? item, Column column)
    {
        if (item is not IDataErrorInfo info || string.IsNullOrEmpty(column.FieldName))
        {
            return null;
        }

        var text = info[column.ItemProperty?.Name ?? column.FieldName];
        return string.IsNullOrEmpty(text) ? null : new CellValidationError(null, column, text, null, restrictive: false);
    }

    /// <summary>The value the rules see: the staged buffer while it waits, the item's value otherwise.</summary>
    private static object? ValueOf(RowEditState state, Column column)
    {
        if (column.ItemProperty is { } property && state.Staged.TryGetValue(property, out var staged))
        {
            return staged;
        }

        return column.ItemProperty?.GetValue(state.Item);
    }

    private CellValidationError? GetError(object item, Column column) =>
        _validationErrors.TryGetValue(item, out var map) && map.TryGetValue(column, out var error) ? error : null;

    // ---- State -----------------------------------------------------------------------------------

    /// <summary>
    /// Runs an error change through <see cref="ValidationErrorChanging"/> (a handler may replace
    /// or cancel it) and lands the result in the state. No-op when nothing changes.
    /// </summary>
    private void SetValidationError(object item, Column column, CellValidationError? error)
    {
        var current = GetError(item, column);
        if (SameError(current, error))
        {
            return;
        }

        var args = new CellValidationErrorChangingEventArgs(item, column, error);
        ValidationErrorChanging?.Invoke(this, args);
        if (args.Cancel)
        {
            return;
        }

        error = args.NewValidationError;
        if (error is null)
        {
            if (_validationErrors.TryGetValue(item, out var map))
            {
                map.Remove(column);
                if (map.Count == 0)
                {
                    _validationErrors.Remove(item);
                }
            }
        }
        else
        {
            if (!_validationErrors.TryGetValue(item, out var map))
            {
                map = new Dictionary<Column, CellValidationError>();
                _validationErrors[item] = map;
            }

            map[column] = error;
        }

        StampRow(item);
    }

    /// <summary>The row's <c>IDataErrorInfo.Error</c> re-read; <see langword="null"/> clears it.</summary>
    private void RefreshRowError(object item)
    {
        var next = item is IDataErrorInfo info ? info.Error : null;
        if (string.IsNullOrEmpty(next))
        {
            next = null;
        }

        _rowErrors.TryGetValue(item, out var current);
        if (string.Equals(current, next, StringComparison.Ordinal))
        {
            return;
        }

        var args = new CellValidationErrorChangingEventArgs(item, null,
            next is null ? null : new CellValidationError(null, null, next, null, restrictive: false));
        ValidationErrorChanging?.Invoke(this, args);
        if (args.Cancel)
        {
            return;
        }

        var replacement = args.NewValidationError?.ErrorContent?.ToString();
        if (string.IsNullOrEmpty(replacement))
        {
            _rowErrors.Remove(item);
        }
        else
        {
            _rowErrors[item] = replacement;
        }

        StampRow(item);
    }

    private static bool SameError(CellValidationError? a, CellValidationError? b) =>
        ReferenceEquals(a, b)
        || (a is not null && b is not null
            && ReferenceEquals(a.RuleInError, b.RuleInError)
            && a.IsRestrictive == b.IsRestrictive
            && Equals(a.ErrorContent, b.ErrorContent));

    // ---- Stamping --------------------------------------------------------------------------------

    /// <summary>Stamps the validation state onto every realized row container of <paramref name="item"/>.</summary>
    private void StampRow(object item)
    {
        if (_rowsPresenter is null || _provider?.GetVisualRow(_view.IndexOf(item)) is not { } visual)
        {
            return;
        }

        foreach (var row in _rowsPresenter.RealizedRows.Where(r => r.Index == visual))
        {
            StampValidation(row, item);
        }
    }

    /// <summary>Stamps the validation state onto every realized row — a view reset cleared the state, so the flags follow.</summary>
    private void StampRealizedRows()
    {
        if (_rowsPresenter is null)
        {
            return;
        }

        foreach (var row in _rowsPresenter.RealizedRows)
        {
            if (row.Item is { } item)
            {
                StampValidation(row, item);
            }
        }
    }

    /// <summary>The flags one realized row carries: per cell its error, on the row the aggregate.</summary>
    private void StampValidation(RowContainer row, object item)
    {
        _validationErrors.TryGetValue(item, out var map);
        var hasRowError = _rowErrors.ContainsKey(item);
        var hasAny = hasRowError;
        var restrictive = false;
        CellValidationError? first = null;

        foreach (var cell in row.Cells)
        {
            CellValidationError? error = null;
            if (map is not null && cell.Column is { } column)
            {
                map.TryGetValue(column, out error);
            }

            cell.ValidationError = error;
            hasAny |= error is not null;
            restrictive |= error is { IsRestrictive: true };
            first ??= error;
        }

        row.HasValidationError = hasAny;
        row.IsValidationErrorRestrictive = restrictive;
        row.ValidationError = first;
    }
}
