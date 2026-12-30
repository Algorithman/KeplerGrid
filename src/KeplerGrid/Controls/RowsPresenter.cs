using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using KeplerGrid;
using KeplerGrid.Data;

namespace KeplerGrid.Controls;

/// <summary>
/// The rows surface of the grid: realizes only the rows the viewport needs and recycles their
/// containers through a pool, following the plan of <see cref="ViewportPlanner"/>; every realized
/// row in turn realizes its cells for the visible column window against shared per-column pools
/// (<see cref="CellPools"/>). Rows have a uniform <see cref="RowHeight"/>; scrolling is logical
/// (<see cref="ILogicalScrollable"/>), so a <see cref="ScrollViewer"/> moves the window without
/// ever laying out uncounted rows.
/// <para>
/// The surface also owns the selection gestures over its rows: a plain click selects (replaces
/// in both modes), Ctrl+click toggles, Shift+click selects the anchored range, and dragging
/// rubber-bands the anchor forward with auto-scroll at the viewport edges. The grid relays the
/// selection mode in; the keyboard shortcuts (Ctrl+A) stay on the grid.
/// </para>
/// </summary>
public class RowsPresenter : ColumnLayoutPanel, ILogicalScrollable
{
    public static readonly StyledProperty<IRowProvider?> RowProviderProperty =
        AvaloniaProperty.Register<RowsPresenter, IRowProvider?>(nameof(RowProvider));

    public static readonly StyledProperty<double> RowHeightProperty =
        AvaloniaProperty.Register<RowsPresenter, double>(nameof(RowHeight), defaultValue: 24);

    public static readonly StyledProperty<Vector> OffsetProperty =
        AvaloniaProperty.Register<RowsPresenter, Vector>(nameof(Offset), coerce: CoerceOffset);

    private readonly Dictionary<int, RowContainer> _containers = new();
    private readonly Stack<RowContainer> _pool = new();
    private readonly Dictionary<int, GroupRowContainer> _groupContainers = new();
    private readonly Stack<GroupRowContainer> _groupPool = new();
    private readonly CellPools _cellPools = new();
    private IReadOnlyList<ColumnSlot> _slots = EmptySlots;
    private IReadOnlyList<int> _visibleIndexes = Array.Empty<int>();
    private int _fixedCount;
    private double _fixedWidth;
    private double _columnsWidth;
    private Size _viewport;

    public RowsPresenter()
    {
        EffectiveViewportChanged += OnEffectiveViewportChanged;

        PointerPressed += OnPointerPressed;
        PointerMoved += OnPointerMoved;
        PointerReleased += OnPointerReleased;
        PointerCaptureLost += OnPointerCaptureLost;
    }

    /// <summary>Supplies the rows: how many there are, what each shows, and how containers are populated.</summary>
    public IRowProvider? RowProvider
    {
        get => GetValue(RowProviderProperty);
        set => SetValue(RowProviderProperty, value);
    }

    /// <summary>The uniform height of every row. Variable row heights are not supported yet.</summary>
    public double RowHeight
    {
        get => GetValue(RowHeightProperty);
        set => SetValue(RowHeightProperty, value);
    }

    /// <summary>The logical scroll offset, clamped to the extent.</summary>
    public Vector Offset
    {
        get => GetValue(OffsetProperty);
        set => SetValue(OffsetProperty, value);
    }

    /// <summary>The first realized row index.</summary>
    public int FirstIndex { get; private set; }

    /// <summary>How many rows are currently realized.</summary>
    public int RealizedCount => _containers.Count;

    /// <summary>The currently realized data-row containers (group headers are not included).</summary>
    public IReadOnlyCollection<RowContainer> RealizedRows => _containers.Values;

    /// <summary>The currently realized group header containers.</summary>
    public IReadOnlyCollection<GroupRowContainer> RealizedGroupRows => _groupContainers.Values;

    /// <summary>
    /// Re-realizes the rows against the current provider: call when the row set changed without
    /// the provider being replaced — items added, removed, reordered, or a reset (a sort or
    /// filter change remaps items onto indexes). A kept index can silently alias another item,
    /// so the plan starts clean and the next measure realizes the visible window fresh.
    /// </summary>
    public void InvalidateRows()
    {
        ReleaseAll();
        Offset = Offset;   // re-coerce against the new extent (a shrunken row set)
        InvalidateMeasure();
        RaiseScrollInvalidated(EventArgs.Empty);
    }

    /// <summary>The selection the rows render against; pushed by the grid.</summary>
    internal SelectionModel? Selection { get; set; }

    internal SelectionUnit SelectionUnit { get; set; } = SelectionUnit.Row;

    internal SelectionMode SelectionMode { get; set; } = SelectionMode.Extended;

    /// <summary>
    /// The hit-test column sentinel for presses on the row-selector pane — a selector press
    /// targets the row dimension regardless of the selection unit.
    /// </summary>
    internal const int SelectorColumn = -2;

    /// <summary>The row-selector pane's width; 0 hides it. Pushed by the grid.</summary>
    internal double RowSelectorWidth
    {
        get;
        set
        {
            if (field == value)
            {
                return;
            }

            field = value;
            foreach (var row in _containers.Values)
            {
                row.SelectorWidth = value;
            }

            InvalidateRows();
        }
    }

    /// <summary>
    /// When set, the selection and currency visuals are not painted (the grid drives this from
    /// <c>HideSelection</c> while it does not own keyboard focus); the state behind them is
    /// untouched and re-stamps when the flag clears.
    /// </summary>
    internal bool SelectionSuppressed { get; set; }

    /// <summary>The grid's current row/column (columns collection index; -1 when the currency carries no column); pushed by the grid.</summary>
    internal (int Row, int Column)? Current
    {
        get;
        set
        {
            field = value;
            RefreshCurrentVisuals();
        }
    }

    /// <summary>Raised with the row/column a pointer gesture landed on, so the grid can move its currency.</summary>
    internal event Action<int, int>? Navigated;

    /// <summary>The rows the rubber-band auto-scrolls by per tick at the viewport edges.</summary>
    private const double AutoScrollRowsPerTick = 2;

    /// <summary>Distance from the viewport edge (in pixels) inside which dragging auto-scrolls.</summary>
    private const double AutoScrollMargin = 24;

    private (int Row, int Column)? _pressAnchor;
    private (int Row, int Column)? _selectionAnchor;   // where Shift extends from; moves with every non-shift selection
    private (int Row, int Column)? _lastHit;
    private bool _rubberBanding;
    private Point _lastPointer;
    private DispatcherTimer? _autoScrollTimer;   // null = off; -1 rows/tick = up, +1 = down

    // ---- Selection gestures ------------------------------------------------------------------

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        var point = e.GetCurrentPoint(this);
        if (!point.Properties.IsLeftButtonPressed || Selection is null || RowProvider is null || RowCount == 0)
        {
            return;
        }

        var hit = HitTest(e.GetPosition(this));
        if (hit is not { } visual)
        {
            return;
        }

        // Group rows own their gestures (toggle, body-click selection); the item gestures
        // operate in item-index space, so a group row press is not a selection press.
        var itemIndex = RowProvider.GetItemIndex(visual.Row);
        if (RowProvider.GetRowKind(visual.Row) != RowKind.Item || itemIndex is not { } itemRow)
        {
            return;
        }

        var anchor = (itemRow, visual.Column);
        _pressAnchor = anchor;
        _lastHit = anchor;
        _lastPointer = e.GetPosition(this);
        _rubberBanding = false;
        _autoScrollTimer = null;

        // Shift extends from the previous selection anchor; any other press moves it.
        if ((e.KeyModifiers & KeyModifiers.Shift) == 0)
        {
            _selectionAnchor = anchor;
        }

        e.Pointer.Capture(this);
        e.Handled = true;
    }

    private void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_pressAnchor is not { } anchor || Selection is null)
        {
            return;
        }

        _lastPointer = e.GetPosition(this);
        var hit = HitTest(_lastPointer);
        if (hit is { } visual && RowProvider?.GetItemIndex(visual.Row) is { } itemRow && RowProvider!.GetRowKind(visual.Row) == RowKind.Item)
        {
            _lastHit = (itemRow, visual.Column);   // group rows keep the last item target
        }

        // Shift and Ctrl modify on release; a plain press drag rubber-bands from the anchor.
        var modifiers = e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Shift);
        if (modifiers != 0)
        {
            return;
        }

        if (!_rubberBanding)
        {
            if (_lastHit is not { } last || (last.Row == anchor.Row && last.Column == anchor.Column))
            {
                return;
            }

            _rubberBanding = true;
        }

        ExtendRubberBand(anchor, _lastHit!.Value);
        UpdateAutoScroll(_lastPointer.Y);
        e.Handled = true;
    }

    private void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_pressAnchor is not { } anchor)
        {
            return;
        }

        var hit = HitTest(e.GetPosition(this));
        (int Row, int Column)? target = hit is { } visual
            && RowProvider?.GetItemIndex(visual.Row) is { } itemRow
            && RowProvider!.GetRowKind(visual.Row) == RowKind.Item
                ? (itemRow, visual.Column)
                : _lastHit;
        var modifiers = e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Shift);
        var wasRubberBanding = _rubberBanding;
        StopAutoScroll();
        _rubberBanding = false;
        _pressAnchor = null;
        e.Pointer.Capture(null);

        if (Selection is null)
        {
            return;
        }

        if (modifiers != 0 && target is { } modifiedTarget)
        {
            ApplyModifiedClick(anchor, modifiedTarget, modifiers);
        }
        else if (!wasRubberBanding)
        {
            // A plain click replaces the selection in both modes.
            ApplyClick(target ?? anchor);
        }

        // The grid moves its currency to where the gesture landed (in visual space).
        if (hit is { } navigated)
        {
            Navigated?.Invoke(navigated.Row, navigated.Column);
        }
    }

    /// <summary>Shift extends from the selection anchor, Ctrl toggles (and moves the anchor); anything else replaces.</summary>
    private void ApplyModifiedClick((int Row, int Column) anchor, (int Row, int Column) target, KeyModifiers modifiers)
    {
        var extended = SelectionMode == SelectionMode.Extended;
        var reason = SelectionReason.PointerClick;

        // A selector press operates on the row dimension in both units.
        if (anchor.Column == SelectorColumn || target.Column == SelectorColumn)
        {
            if (extended && (modifiers & KeyModifiers.Shift) != 0)
            {
                var from = _selectionAnchor?.Row ?? anchor.Row;
                Selection!.ReplaceRows(new IndexRange(Math.Min(from, target.Row), Math.Max(from, target.Row)), reason);
            }
            else if (extended && (modifiers & KeyModifiers.Control) != 0)
            {
                Selection!.ToggleRow(target.Row, reason);
                _selectionAnchor = target;
            }
            else
            {
                Selection!.ReplaceRows(target.Row, reason);
            }

            return;
        }

        if (SelectionUnit == SelectionUnit.Row)
        {
            if (extended && (modifiers & KeyModifiers.Shift) != 0)
            {
                var from = _selectionAnchor?.Row ?? anchor.Row;
                Selection!.ReplaceRows(new IndexRange(Math.Min(from, target.Row), Math.Max(from, target.Row)), reason);
            }
            else if (extended && (modifiers & KeyModifiers.Control) != 0)
            {
                Selection!.ToggleRow(target.Row, reason);
                _selectionAnchor = target;
            }
            else
            {
                Selection!.ReplaceRows(target.Row, reason);
            }
        }
        else
        {
            if (anchor.Column < 0 || target.Column < 0)
            {
                return;
            }

            if (extended && (modifiers & KeyModifiers.Shift) != 0)
            {
                var anchorCell = _selectionAnchor ?? anchor;
                Selection!.ReplaceCells(
                    new CellRange(
                        new IndexRange(Math.Min(anchorCell.Row, target.Row), Math.Max(anchorCell.Row, target.Row)),
                        new IndexRange(Math.Min(anchorCell.Column, target.Column), Math.Max(anchorCell.Column, target.Column))),
                    reason);
            }
            else if (extended && (modifiers & KeyModifiers.Control) != 0)
            {
                Selection!.ToggleCell(target.Row, target.Column, reason);
                _selectionAnchor = target;
            }
            else
            {
                Selection!.ReplaceCells(new CellRange(target.Row, target.Column), reason);
            }
        }
    }

    private void OnPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        _pressAnchor = null;
        _rubberBanding = false;
        StopAutoScroll();
    }

    /// <summary>The row/column under a presenter-local point; the row must exist, the column only when over a slot. Presses on the row-selector pane report the <see cref="SelectorColumn"/> sentinel.</summary>
    private (int Row, int Column)? HitTest(Point position)
    {
        if (RowHeight <= 0 || position.Y < 0)
        {
            return null;
        }

        var row = (int)(position.Y / RowHeight);
        if (row >= RowCount)
        {
            return null;
        }

        var column = position.X < RowSelectorWidth ? SelectorColumn : ColumnAt(position.X) ?? -1;
        return (row, column);
    }

    /// <summary>The column collection index of the slot under logical <paramref name="x"/>, or <see langword="null"/>.</summary>
    private int? ColumnAt(double x)
    {
        var logical = x < _fixedWidth ? x : x + Offset.X;
        foreach (var slot in _slots)
        {
            if (logical >= slot.X && logical < slot.X + slot.Width)
            {
                return Columns?.IndexOf(slot.Column) ?? -1;
            }
        }

        return null;
    }

    private void ApplyClick((int Row, int Column) hit)
    {
        if (SelectionUnit == SelectionUnit.Row || hit.Column == SelectorColumn)
        {
            Selection!.ReplaceRows(hit.Row, SelectionReason.PointerClick);
        }
        else if (hit.Column >= 0)
        {
            Selection!.ReplaceCells(new CellRange(hit.Row, hit.Column), SelectionReason.PointerClick);
        }
    }

    private void ExtendRubberBand((int Row, int Column) anchor, (int Row, int Column) target)
    {
        if (SelectionUnit == SelectionUnit.Row
            || anchor.Column == SelectorColumn
            || target.Column == SelectorColumn)
        {
            Selection!.ReplaceRows(
                new IndexRange(Math.Min(anchor.Row, target.Row), Math.Max(anchor.Row, target.Row)),
                SelectionReason.RubberBand);
        }
        else if (anchor.Column >= 0 && target.Column >= 0)
        {
            Selection!.ReplaceCells(
                new CellRange(
                    new IndexRange(Math.Min(anchor.Row, target.Row), Math.Max(anchor.Row, target.Row)),
                    new IndexRange(Math.Min(anchor.Column, target.Column), Math.Max(anchor.Column, target.Column))),
                SelectionReason.RubberBand);
        }
    }

    /// <summary>Starts or retunes the edge auto-scroll while rubber-banding; a pointer inside the viewport stops it.</summary>
    private void UpdateAutoScroll(double pointerY)
    {
        var viewportHeight = _viewport.Height;
        if (viewportHeight <= 0)
        {
            StopAutoScroll();
            return;
        }

        var direction = 0;
        if (pointerY < AutoScrollMargin)
        {
            direction = -1;
        }
        else if (pointerY > viewportHeight - AutoScrollMargin)
        {
            direction = 1;
        }

        if (direction == 0)
        {
            StopAutoScroll();
            return;
        }

        if (_autoScrollTimer is null)
        {
            _autoScrollTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(50), DispatcherPriority.Background, (_, _) => AutoScrollTick());
            _autoScrollTimer.Start();
        }

        _autoScrollTimer.Tag = direction;
    }

    private void AutoScrollTick()
    {
        var direction = (int)(_autoScrollTimer?.Tag ?? 0);
        if (direction == 0 || _pressAnchor is not { } anchor || _lastHit is null)
        {
            StopAutoScroll();
            return;
        }

        Offset = new Vector(Offset.X, Offset.Y + direction * AutoScrollRowsPerTick * RowHeight);

        // The pointer is stationary but the surface moved: the row under it changed (item space).
        var hit = HitTest(_lastPointer);
        (int Row, int Column)? target = hit is { } visual
            && RowProvider?.GetRowKind(visual.Row) == RowKind.Item
            && RowProvider.GetItemIndex(visual.Row) is { } itemRow
                ? (itemRow, visual.Column)
                : _lastHit;
        _lastHit = target!.Value;
        ExtendRubberBand(anchor, target.Value);
    }

    private void StopAutoScroll()
    {
        _autoScrollTimer?.Stop();
        _autoScrollTimer = null;
    }

    /// <summary>Re-stamps every realized row's (and, in cell unit, cell's) selection flag, plus the group markers.</summary>
    internal void RefreshSelectionVisuals()
    {
        var selection = Selection;
        if (selection is null)
        {
            return;
        }

        foreach (var row in _containers.Values)
        {
            ApplySelectionVisuals(row, selection);
        }

        // Group headers re-bind: it recomputes their three-state markers against the selection.
        if (RowProvider is not null)
        {
            foreach (var groupRow in _groupContainers.Values)
            {
                RowProvider.BindGroupRow(groupRow, groupRow.Index);
            }
        }
    }

    private void ApplySelectionVisuals(RowContainer row, SelectionModel selection)
    {
        if (SelectionUnit == SelectionUnit.Row)
        {
            row.IsSelected = !SelectionSuppressed && row.ItemIndex >= 0 && selection.IsRowSelected(row.ItemIndex);
            return;
        }

        row.IsSelected = false;
        var columns = Columns;
        if (columns is null)
        {
            return;
        }

        foreach (var cell in row.Cells)
        {
            cell.IsSelected = !SelectionSuppressed
                && row.ItemIndex >= 0
                && cell.Column is { } column
                && selection.IsCellSelected(row.ItemIndex, columns.IndexOf(column));
        }
    }

    /// <summary>Re-stamps the realized rows'/cells' current flag; suppressed together with the selection visuals.</summary>
    internal void RefreshCurrentVisuals()
    {
        var current = SelectionSuppressed ? null : Current;
        var columns = Columns;
        foreach (var row in _containers.Values)
        {
            var isCurrentRow = current is { } c && c.Row == row.Index;
            row.IsCurrent = isCurrentRow;
            var currentColumn = current is { Row: var r, Column: var col } && col >= 0 && col == r ? col : -1;
            foreach (var cell in row.Cells)
            {
                cell.IsCurrent = isCurrentRow
                    && currentColumn >= 0
                    && cell.Column is { } column
                    && columns is not null
                    && columns.IndexOf(column) == currentColumn;
            }
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == RowProviderProperty)
        {
            ReleaseAll();
            InvalidateRows();
        }
        else if (change.Property == RowHeightProperty)
        {
            InvalidateRows();
        }
        else if (change.Property == OffsetProperty)
        {
            InvalidateMeasure();
            RaiseScrollInvalidated(EventArgs.Empty);   // the ScrollViewer follows externally driven offsets
        }
    }

    private static Vector CoerceOffset(AvaloniaObject sender, Vector value)
    {
        var presenter = (RowsPresenter)sender;
        var extent = presenter.Extent;
        return new Vector(
            Math.Clamp(value.X, 0, Math.Max(0, extent.Width - presenter._viewport.Width)),
            Math.Clamp(value.Y, 0, Math.Max(0, extent.Height - presenter._viewport.Height)));
    }

    protected override void OnScrollMetricsChanged() => RaiseScrollInvalidated(EventArgs.Empty);

    protected override void OnColumnPresentationChanged(AvaloniaPropertyChangedEventArgs e)
    {
        // The template and the text presentation properties all flow through the column's
        // effective template, which is rebuilt on presentation changes; refreshing re-applies
        // the new instance to the realized cells.
        if (e.Property == Column.CellTemplateProperty
            || e.Property == Column.TextAlignmentProperty
            || e.Property == Column.TextTrimmingProperty
            || e.Property == Column.TextWrappingProperty)
        {
            RefreshCellTemplates();
        }
    }

    /// <summary>Applies a changed <see cref="Column.CellTemplate"/> to the already realized cells.</summary>
    private void RefreshCellTemplates()
    {
        foreach (var row in _containers.Values)
        {
            foreach (var cell in row.Cells)
            {
                if (cell.Column is { } column && !ReferenceEquals(cell.ContentTemplate, column.EffectiveCellTemplate))
                {
                    cell.ContentTemplate = column.EffectiveCellTemplate;
                }
            }
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var provider = RowProvider;
        var rowHeight = RowHeight;

        if (provider is null || provider.Count == 0 || !double.IsFinite(rowHeight) || rowHeight <= 0)
        {
            ReleaseAll();
            _slots = EmptySlots;
            _visibleIndexes = Array.Empty<int>();
            _fixedCount = 0;
            _fixedWidth = 0;
            _columnsWidth = 0;
            return default;
        }

        // The effective viewport is authoritative once known; before the first layout pass (or in
        // a manual measure) the available size stands in for it. An infinite height means a
        // ScrollViewer is measuring us for scrolling — the effective viewport arrives with the
        // first layout pass and realizes the rows then.
        var viewportHeight = _viewport.Height > 0 ? _viewport.Height : availableSize.Height;
        if (!double.IsFinite(viewportHeight))
        {
            viewportHeight = 0;
        }

        var viewportWidth = _viewport.Width > 0 ? _viewport.Width : availableSize.Width;
        if (!double.IsFinite(viewportWidth))
        {
            viewportWidth = 0;
        }

        var slots = Columns is not null
            ? ColumnLayout.Measure(Columns, viewportWidth)
            : EmptySlots;
        var slotsChanged = !ReferenceEquals(slots, _slots);
        _slots = slots;
        _fixedCount = Math.Clamp(FixedColumnCount, 0, _slots.Count);
        _fixedWidth = ColumnLayout.FixedWidth(_slots, _fixedCount);
        _visibleIndexes = ColumnLayout.GetVisibleIndexes(_slots, _fixedCount, Offset.X, viewportWidth);
        _columnsWidth = ColumnLayout.TotalWidth(_slots);

        var (first, count) = ViewportPlanner.ComputeWindow(Offset.Y, viewportHeight, rowHeight, provider.Count);
        ExecutePlan(provider, first, count, rowHeight, slotsChanged);

        return new Size(_columnsWidth, count * rowHeight);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        foreach (var child in Children)
        {
            var index = child switch
            {
                RowContainer row => row.Index,
                GroupRowContainer groupRow => groupRow.Index,
                _ => -1,
            };

            if (index >= 0)
            {
                child.Arrange(new Rect(0, index * RowHeight, _columnsWidth, RowHeight));
            }
        }

        return finalSize;
    }

    private void ExecutePlan(IRowProvider provider, int first, int count, double rowHeight, bool slotsChanged)
    {
        var slots = _slots;
        var realized = _containers.Count + _groupContainers.Count;
        var plan = ViewportPlanner.Plan(FirstIndex, realized, first, count, provider.Count);

        foreach (var index in plan.Release)
        {
            if (_containers.Remove(index, out var container))
            {
                container.ReleaseCells(_cellPools);
                Children.Remove(container);
                ResetRow(container);
                _pool.Push(container);
            }
            else if (_groupContainers.Remove(index, out var groupContainer))
            {
                Children.Remove(groupContainer);
                groupContainer.Reset();
                _groupPool.Push(groupContainer);
            }
        }

        foreach (var index in plan.Realize)
        {
            if (provider.GetRowKind(index) == RowKind.Item)
            {
                if (!_pool.TryPop(out var container))
                {
                    container = new RowContainer();
                }

                container.Index = index;
                container.ItemIndex = provider.GetItemIndex(index) ?? -1;
                container.SelectorWidth = RowSelectorWidth;
                container.Item = provider.GetItem(index);
                container.UpdateCells(slots, _visibleIndexes, _fixedCount, _fixedWidth, Offset.X, _cellPools);
                provider.BindItemRow(container, index);

                // Attach before measuring: measuring a detached control applies styling with no
                // style parent and marks it done, so the theme would never reach the row.
                _containers[index] = container;
                Children.Add(container);
                container.InvalidateMeasure();
                container.Measure(new Size(_columnsWidth, rowHeight));
            }
            else
            {
                var container = _groupPool.TryPop(out var pooled) ? pooled : new GroupRowContainer();
                container.Index = index;
                provider.BindGroupRow(container, index);

                _groupContainers[index] = container;
                Children.Add(container);
                container.InvalidateMeasure();
                container.Measure(new Size(_columnsWidth, rowHeight));
            }
        }

        // Kept rows re-plan their cells: a horizontal scroll changes the visible column set of
        // every row (and the scroll region positions), and the provider rebinds only rows whose
        // cells actually changed. When the slot layout itself moved (a reorder, width edit or
        // fixed-count change), kept rows re-measure so their cells re-arrange even though no
        // cell was added or released.
        foreach (var index in plan.Keep)
        {
            if (_containers.TryGetValue(index, out var container))
            {
                var changed = container.UpdateCells(slots, _visibleIndexes, _fixedCount, _fixedWidth, Offset.X, _cellPools);
                if (changed)
                {
                    container.ItemIndex = provider.GetItemIndex(index) ?? -1;
                    provider.BindItemRow(container, index);
                }

                if (changed || slotsChanged)
                {
                    // Invalidate first: a row whose layout inputs moved must re-measure and mark
                    // its arrange dirty, or the next arrange pass skips the identical rect and
                    // the cells keep their old positions.
                    container.InvalidateMeasure();
                    container.Measure(new Size(_columnsWidth, rowHeight));
                }
            }
            else if (_groupContainers.TryGetValue(index, out var groupContainer))
            {
                // The expansion state or the selection marker may have changed under the row.
                provider.BindGroupRow(groupContainer, index);
            }
        }

        FirstIndex = first;

        // Fresh containers start without state; stamp the selection and currency on whatever is realized.
        RefreshSelectionVisuals();
        RefreshCurrentVisuals();
    }

    private void ReleaseAll()
    {
        foreach (var container in _containers.Values)
        {
            container.ReleaseCells(_cellPools);
            ResetRow(container);
            _pool.Push(container);
        }

        foreach (var groupContainer in _groupContainers.Values)
        {
            groupContainer.Reset();
            _groupPool.Push(groupContainer);
        }

        _containers.Clear();
        _groupContainers.Clear();
        Children.Clear();
        FirstIndex = 0;
    }

    private static void ResetRow(RowContainer container)
    {
        container.Item = null;
        container.Index = -1;
        container.ItemIndex = -1;
        container.IsSelected = false;
        container.IsCurrent = false;
    }

    private void OnEffectiveViewportChanged(object? sender, EffectiveViewportChangedEventArgs e)
    {
        if (e.EffectiveViewport.Size != _viewport)
        {
            _viewport = e.EffectiveViewport.Size;
            InvalidateMeasure();
            RaiseScrollInvalidated(EventArgs.Empty);   // the bars re-evaluate: the scrollable viewport moved
        }
    }

    private int RowCount => RowProvider?.Count ?? 0;

    // ---- Logical scrolling -------------------------------------------------------------------

    public Size Extent => new(_columnsWidth, RowCount * RowHeight);

    public Size Viewport => _viewport;

    public bool CanHorizontallyScroll { get; set; }

    public bool CanVerticallyScroll { get; set; } = true;

    public bool IsLogicalScrollEnabled => true;

    /// <summary>
    /// One row horizontally, three rows per wheel notch vertically — the ScrollViewer drives
    /// the wheel over the rows surface from this size (the grid's own wheel handler only serves
    /// the fixed surfaces outside the viewer).
    /// </summary>
    public Size ScrollSize => new(1, RowHeight * 3);

    public Size PageScrollSize => new(_viewport.Width, _viewport.Height);

    public event EventHandler? ScrollInvalidated;

    public void RaiseScrollInvalidated(EventArgs e) => ScrollInvalidated?.Invoke(this, e);

    /// <summary>
    /// Scrolls a row (and optionally a column, a columns-collection index) into the viewport;
    /// the fixed region is always visible, so only scroll-region columns move the offset.
    /// A no-op when the surface has no viewport yet.
    /// </summary>
    internal void BringIntoView(int rowIndex, int? columnIndex)
    {
        if (_viewport.Height <= 0 || RowHeight <= 0 || RowCount == 0)
        {
            return;
        }

        rowIndex = Math.Clamp(rowIndex, 0, RowCount - 1);
        var x = Offset.X;
        var y = Offset.Y;
        var top = rowIndex * RowHeight;
        var bottom = top + RowHeight;
        if (top < y)
        {
            y = top;
        }
        else if (bottom > y + _viewport.Height)
        {
            y = bottom - _viewport.Height;
        }

        if (columnIndex is { } column && _viewport.Width > 0)
        {
            var slotIndex = SlotIndexOfColumn(column);
            if (slotIndex >= _fixedCount)
            {
                var slot = _slots[slotIndex];
                var windowStart = x;
                var windowEnd = x + Math.Max(0, _viewport.Width - _fixedWidth);
                if (slot.X < windowStart)
                {
                    x = slot.X;
                }
                else if (slot.X + slot.Width > windowEnd)
                {
                    x = slot.X + slot.Width - (windowEnd - windowStart);
                }
            }
        }

        if (x != Offset.X || y != Offset.Y)
        {
            Offset = new Vector(x, y);   // the coercion clamps both axes
        }
    }

    /// <summary>The slot index of the column at <paramref name="columnIndex"/> (columns-collection position), or -1.</summary>
    private int SlotIndexOfColumn(int columnIndex)
    {
        if (Columns is null || columnIndex < 0 || columnIndex >= Columns.Count)
        {
            return -1;
        }

        var column = Columns[columnIndex];
        for (var i = 0; i < _slots.Count; i++)
        {
            if (ReferenceEquals(_slots[i].Column, column))
            {
                return i;
            }
        }

        return -1;
    }

    public bool BringIntoView(Control target, Rect targetRect)
    {
        if (_viewport.Height <= 0 || RowHeight <= 0)
        {
            return false;
        }

        var origin = target.TranslatePoint(targetRect.TopLeft, this);
        if (origin is not { } topLeft)
        {
            return false;
        }

        var rect = new Rect(topLeft, targetRect.Size);
        var visibleTop = Offset.Y;
        var visibleBottom = Offset.Y + _viewport.Height;

        if (rect.Y >= visibleTop && rect.Bottom <= visibleBottom)
        {
            return false;
        }

        Offset = new Vector(Offset.X, rect.Y < visibleTop ? rect.Y : rect.Bottom - _viewport.Height);
        return true;
    }

    public Control? GetControlInDirection(NavigationDirection direction, Control? from)
    {
        if (from is not RowContainer row || row.Index < 0 || RowHeight <= 0)
        {
            return null;
        }

        var index = direction switch
        {
            NavigationDirection.Up => row.Index - 1,
            NavigationDirection.Down => row.Index + 1,
            NavigationDirection.PageUp => row.Index - (int)(_viewport.Height / RowHeight),
            NavigationDirection.PageDown => row.Index + (int)(_viewport.Height / RowHeight),
            _ => -1,   // horizontal movement belongs to the cells
        };

        return index >= 0 && index < RowCount && _containers.TryGetValue(index, out var container)
            ? container
            : null;
    }
}
