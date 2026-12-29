using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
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
public class RowsPresenter : Panel, ILogicalScrollable
{
    public static readonly StyledProperty<IRowProvider?> RowProviderProperty =
        AvaloniaProperty.Register<RowsPresenter, IRowProvider?>(nameof(RowProvider));

    public static readonly StyledProperty<double> RowHeightProperty =
        AvaloniaProperty.Register<RowsPresenter, double>(nameof(RowHeight), defaultValue: 24);

    public static readonly StyledProperty<ColumnCollection?> ColumnsProperty =
        AvaloniaProperty.Register<RowsPresenter, ColumnCollection?>(nameof(Columns));

    private static readonly IReadOnlyList<ColumnSlot> EmptySlots = Array.Empty<ColumnSlot>();

    private readonly Dictionary<int, RowContainer> _containers = new();
    private readonly Stack<RowContainer> _pool = new();
    private readonly CellPools _cellPools = new();
    private readonly HashSet<Column> _watchedColumns = new();
    private IReadOnlyList<ColumnSlot> _slots = EmptySlots;
    private (int First, int Count) _columnsWindow;
    private double _columnsWidth;
    private Vector _offset;
    private Size _viewport;

    public RowsPresenter()
    {
        ClipToBounds = true;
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

    /// <summary>The columns defining the cell structure of every row, in display order.</summary>
    public ColumnCollection? Columns
    {
        get => GetValue(ColumnsProperty);
        set => SetValue(ColumnsProperty, value);
    }

    /// <summary>The first realized row index.</summary>
    public int FirstIndex { get; private set; }

    /// <summary>How many rows are currently realized.</summary>
    public int RealizedCount => _containers.Count;

    /// <summary>The currently realized row containers.</summary>
    public IReadOnlyCollection<RowContainer> RealizedRows => _containers.Values;

    /// <summary>
    /// Re-plans against the current provider: call when the row set changed without the provider
    /// being replaced (items added, removed or reset on a live source).
    /// </summary>
    public void InvalidateRows()
    {
        InvalidateMeasure();
        RaiseScrollInvalidated(EventArgs.Empty);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == RowProviderProperty)
        {
            ReleaseAll();
            InvalidateMeasure();
            RaiseScrollInvalidated(EventArgs.Empty);
        }
        else if (change.Property == RowHeightProperty)
        {
            InvalidateMeasure();
            RaiseScrollInvalidated(EventArgs.Empty);
        }
        else if (change.Property == ColumnsProperty)
        {
            if (change.OldValue is ColumnCollection oldColumns)
            {
                oldColumns.CollectionChanged -= OnColumnsChanged;
            }

            UnwatchColumns();

            if (change.NewValue is ColumnCollection newColumns)
            {
                newColumns.CollectionChanged += OnColumnsChanged;
                WatchColumns(newColumns);
            }

            InvalidateMeasure();
            RaiseScrollInvalidated(EventArgs.Empty);
        }
    }

    private void OnColumnsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        switch (e.Action)
        {
            case NotifyCollectionChangedAction.Add:
                WatchColumns(e.NewItems);
                break;
            case NotifyCollectionChangedAction.Remove:
                UnwatchColumns(e.OldItems);
                break;
            case NotifyCollectionChangedAction.Replace:
                UnwatchColumns(e.OldItems);
                WatchColumns(e.NewItems);
                break;
            case NotifyCollectionChangedAction.Reset:
                UnwatchColumns();
                WatchColumns(Columns);
                break;
        }

        InvalidateRows();
    }

    private void WatchColumns(IEnumerable? columns)
    {
        if (columns is null) return;
        foreach (var column in columns.OfType<Column>())
        {
            if (_watchedColumns.Add(column))
            {
                column.PropertyChanged += OnColumnPropertyChanged;
            }
        }
    }

    private void UnwatchColumns(IEnumerable? columns)
    {
        if (columns is null) return;
        foreach (var column in columns.OfType<Column>())
        {
            if (_watchedColumns.Remove(column))
            {
                column.PropertyChanged -= OnColumnPropertyChanged;
            }
        }
    }

    private void UnwatchColumns()
    {
        foreach (var column in _watchedColumns)
        {
            column.PropertyChanged -= OnColumnPropertyChanged;
        }

        _watchedColumns.Clear();
    }

    private void OnColumnPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Column.WidthProperty
            || e.Property == Column.MinWidthProperty
            || e.Property == Column.MaxWidthProperty
            || e.Property == Column.VisibleProperty)
        {
            InvalidateRows();
        }
        else if (e.Property == Column.CellTemplateProperty)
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
                if (cell.Column is { } column && !ReferenceEquals(cell.ContentTemplate, column.CellTemplate))
                {
                    cell.ContentTemplate = column.CellTemplate;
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
            _columnsWindow = (0, 0);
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
        _columnsWindow = ColumnLayout.GetVisibleRange(_slots, _offset.X, viewportWidth);
        _columnsWidth = ColumnLayout.TotalWidth(_slots);

        var (first, count) = ViewportPlanner.ComputeWindow(_offset.Y, viewportHeight, rowHeight, provider.Count);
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
            container.UpdateCells(slots, _columnsWindow, _cellPools);
            provider.BindRow(container, index);
            container.InvalidateMeasure();
            container.Measure(new Size(_columnsWidth, rowHeight));

            _containers[index] = container;
            Children.Add(container);
        }

        // Kept rows re-plan their cells: a horizontal scroll changes the column window of every
        // visible row, and the provider rebinds only rows whose cells actually changed. When the
        // slot layout itself moved (a reorder or width edit), kept rows re-measure so their
        // cells re-arrange to the new positions even though no cell was added or released.
        foreach (var index in plan.Keep)
        {
            var container = _containers[index];
            var changed = container.UpdateCells(slots, _columnsWindow, _cellPools);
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

    public Vector Offset
    {
        get => _offset;
        set
        {
            var clamped = new Vector(
                Math.Clamp(value.X, 0, Math.Max(0, Extent.Width - _viewport.Width)),
                Math.Clamp(value.Y, 0, Math.Max(0, Extent.Height - _viewport.Height)));

            if (clamped == _offset)
            {
                return;
            }

            _offset = clamped;
            InvalidateMeasure();
        }
    }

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
        var visibleTop = _offset.Y;
        var visibleBottom = _offset.Y + _viewport.Height;

        if (rect.Y >= visibleTop && rect.Bottom <= visibleBottom)
        {
            return false;
        }

        Offset = new Vector(_offset.X, rect.Y < visibleTop ? rect.Y : rect.Bottom - _viewport.Height);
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
