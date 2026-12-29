using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using KeplerGrid;

namespace KeplerGrid.Controls;

/// <summary>
/// The rows surface of the grid: realizes only the rows the viewport needs and recycles their
/// containers through a pool, following the plan of <see cref="ViewportPlanner"/>; every realized
/// row in turn realizes its cells for the visible column window against shared per-column pools
/// (<see cref="CellPools"/>). Rows have a uniform <see cref="RowHeight"/>; scrolling is logical
/// (<see cref="ILogicalScrollable"/>), so a <see cref="ScrollViewer"/> moves the window without
/// ever laying out uncounted rows.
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

    /// <summary>The currently realized row containers.</summary>
    public IReadOnlyCollection<RowContainer> RealizedRows => _containers.Values;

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

    /// <summary>Re-stamps every realized row's (and, in cell unit, cell's) selection flag.</summary>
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
    }

    private void ApplySelectionVisuals(RowContainer row, SelectionModel selection)
    {
        if (SelectionUnit == SelectionUnit.Row)
        {
            row.IsSelected = selection.IsRowSelected(row.Index);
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
            cell.IsSelected = cell.Column is { } column
                && selection.IsCellSelected(row.Index, columns.IndexOf(column));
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
        foreach (RowContainer row in Children)
        {
            row.Arrange(new Rect(0, row.Index * RowHeight, _columnsWidth, RowHeight));
        }

        return finalSize;
    }

    private void ExecutePlan(IRowProvider provider, int first, int count, double rowHeight, bool slotsChanged)
    {
        var slots = _slots;
        var plan = ViewportPlanner.Plan(FirstIndex, _containers.Count, first, count, provider.Count);

        foreach (var index in plan.Release)
        {
            var container = _containers[index];
            _containers.Remove(index);
            container.ReleaseCells(_cellPools);
            Children.Remove(container);
            ResetRow(container);
            _pool.Push(container);
        }

        foreach (var index in plan.Realize)
        {
            if (!_pool.TryPop(out var container))
            {
                container = new RowContainer();
            }

            container.Index = index;
            container.Item = provider.GetItem(index);
            container.UpdateCells(slots, _visibleIndexes, _fixedCount, _fixedWidth, Offset.X, _cellPools);
            provider.BindRow(container, index);
            container.InvalidateMeasure();
            container.Measure(new Size(_columnsWidth, rowHeight));

            _containers[index] = container;
            Children.Add(container);
        }

        // Kept rows re-plan their cells: a horizontal scroll changes the visible column set of
        // every row (and the scroll region positions), and the provider rebinds only rows whose
        // cells actually changed. When the slot layout itself moved (a reorder, width edit or
        // fixed-count change), kept rows re-measure so their cells re-arrange even though no
        // cell was added or released.
        foreach (var index in plan.Keep)
        {
            var container = _containers[index];
            var changed = container.UpdateCells(slots, _visibleIndexes, _fixedCount, _fixedWidth, Offset.X, _cellPools);
            if (changed)
            {
                provider.BindRow(container, container.Index);
            }

            if (changed || slotsChanged)
            {
                // Invalidate first: a row whose layout inputs moved must re-measure and mark its
                // arrange dirty, or the next arrange pass skips the identical rect and the cells
                // keep their old positions.
                container.InvalidateMeasure();
                container.Measure(new Size(_columnsWidth, rowHeight));
            }
        }

        FirstIndex = first;

        // Fresh containers start without state; stamp the selection on whatever is realized.
        RefreshSelectionVisuals();
    }

    private void ReleaseAll()
    {
        foreach (var container in _containers.Values)
        {
            container.ReleaseCells(_cellPools);
            ResetRow(container);
            _pool.Push(container);
        }

        _containers.Clear();
        Children.Clear();
        FirstIndex = 0;
    }

    private static void ResetRow(RowContainer container)
    {
        container.Item = null;
        container.Index = -1;
        container.IsSelected = false;
    }

    private void OnEffectiveViewportChanged(object? sender, EffectiveViewportChangedEventArgs e)
    {
        if (e.EffectiveViewport.Size != _viewport)
        {
            _viewport = e.EffectiveViewport.Size;
            InvalidateMeasure();
        }
    }

    private int RowCount => RowProvider?.Count ?? 0;

    // ---- Logical scrolling -------------------------------------------------------------------

    public Size Extent => new(_columnsWidth, RowCount * RowHeight);

    public Size Viewport => _viewport;

    public bool CanHorizontallyScroll { get; set; }

    public bool CanVerticallyScroll { get; set; } = true;

    public bool IsLogicalScrollEnabled => true;

    public Size ScrollSize => new(1, RowHeight);

    public Size PageScrollSize => new(_viewport.Width, _viewport.Height);

    public event EventHandler? ScrollInvalidated;

    public void RaiseScrollInvalidated(EventArgs e) => ScrollInvalidated?.Invoke(this, e);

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
