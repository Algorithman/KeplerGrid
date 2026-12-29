using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using KeplerGrid;

namespace KeplerGrid.Controls;

/// <summary>
/// The header strip above the rows: realizes one header per visible column, laid out by the
/// same <see cref="ColumnLayout"/> as the cells, and following the rows' horizontal offset —
/// the grid keeps <see cref="Offset"/> in sync with the rows surface. Dragging a header body
/// past the <see cref="DragThreshold"/> shows a drop mark at the slot boundary and reorders the
/// column on release; the resize grips consume their own presses, so the two interactions never
/// collide. With the sticky-header milestone (M11) the strip becomes pinned while the rows
/// scroll; its containers are already recycled.
/// </summary>
public class HeadersPresenter : ColumnLayoutPanel
{
    public static readonly StyledProperty<double> HeaderHeightProperty =
        AvaloniaProperty.Register<HeadersPresenter, double>(nameof(HeaderHeight), defaultValue: 26);

    public static readonly StyledProperty<Vector> OffsetProperty =
        AvaloniaProperty.Register<HeadersPresenter, Vector>(nameof(Offset));

    /// <summary>Horizontal movement before a header press becomes a drag. Below it, a press-release is a plain click.</summary>
    public const double DragThreshold = 4;

    /// <summary>The width of the drop mark.</summary>
    public const double DropMarkWidth = 2;

    private IReadOnlyList<ColumnSlot> _slots = EmptySlots;
    private (int First, int Count) _window;
    private double _columnsWidth;
    private readonly Dictionary<Column, HeaderContainer> _headers = new();
    private readonly Stack<HeaderContainer> _pool = new();
    private readonly Border _dropMark = CreateDropMark();
    private HeaderContainer? _dragHeader;
    private Column? _dragColumn;
    private Point _dragOrigin;
    private bool _dragging;
    private int _dropIndex;
    private double _dropMarkX;

    /// <summary>The height of the header strip.</summary>
    public double HeaderHeight
    {
        get => GetValue(HeaderHeightProperty);
        set => SetValue(HeaderHeightProperty, value);
    }

    /// <summary>The scroll offset; only the X component is used — the strip never scrolls vertically.</summary>
    public Vector Offset
    {
        get => GetValue(OffsetProperty);
        set => SetValue(OffsetProperty, value);
    }

    /// <summary>The currently realized header containers.</summary>
    public IReadOnlyCollection<HeaderContainer> RealizedHeaders => _headers.Values;

    /// <summary><see langword="true"/> while a header drag is showing the drop mark.</summary>
    public bool IsDropMarkVisible => _dropMark.IsVisible;

    /// <summary>The drop boundary index of the active header drag; <see langword="null"/> when not dragging.</summary>
    public int? ActiveDropIndex => _dragging ? _dropIndex : null;

    public HeadersPresenter()
    {
        Children.Add(_dropMark);
    }

    private static Border CreateDropMark() => new()
    {
        Width = DropMarkWidth,
        Background = Brushes.Gray,   // neutral until the theme styles it (M17)
        IsVisible = false,
        IsHitTestVisible = false,
    };

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == HeaderHeightProperty || change.Property == OffsetProperty)
        {
            InvalidateMeasure();
        }
    }

    protected override void OnColumnPresentationChanged(AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Column.TitleProperty || e.Property == Column.TooltipProperty)
        {
            if (e.Sender is Column column && _headers.TryGetValue(column, out var header))
            {
                header.Refresh();
            }
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var headerHeight = HeaderHeight;
        if (!double.IsFinite(headerHeight) || headerHeight < 0)
        {
            headerHeight = 0;
        }

        var viewportWidth = double.IsFinite(availableSize.Width) ? availableSize.Width : 0;

        _slots = Columns is not null
            ? ColumnLayout.Measure(Columns, viewportWidth)
            : EmptySlots;
        _window = ColumnLayout.GetVisibleRange(_slots, Offset.X, viewportWidth);
        _columnsWidth = ColumnLayout.TotalWidth(_slots);

        ReconcileHeaders();

        foreach (var header in _headers.Values)
        {
            header.Measure(new Size(_columnsWidth, headerHeight));
        }

        _dropMark.Measure(new Size(DropMarkWidth, headerHeight));

        return new Size(_columnsWidth, headerHeight);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        foreach (var child in Children)
        {
            if (child is HeaderContainer header)
            {
                foreach (var slot in _slots)
                {
                    if (ReferenceEquals(slot.Column, header.Column))
                    {
                        header.Arrange(new Rect(slot.X, 0, slot.Width, finalSize.Height));
                        break;
                    }
                }
            }
        }

        if (_dropMark.IsVisible)
        {
            _dropMark.Arrange(new Rect(_dropMarkX, 0, DropMarkWidth, finalSize.Height));
        }

        return finalSize;
    }

    /// <summary>
    /// Reconciles the realized headers with the columns visible in the window, identified by
    /// column — the slot list mutates as columns are hidden, reordered or resized, so positional
    /// plans would alias the wrong columns (the same rule the cells follow).
    /// </summary>
    private void ReconcileHeaders()
    {
        var visibleColumns = new HashSet<Column>();
        for (var i = _window.First; i < _window.First + _window.Count; i++)
        {
            visibleColumns.Add(_slots[i].Column);
        }

        List<Column> released = new();
        foreach (var pair in _headers)
        {
            if (!visibleColumns.Contains(pair.Key))
            {
                released.Add(pair.Key);
            }
        }

        foreach (var column in released)
        {
            var header = _headers[column];
            _headers.Remove(column);
            Children.Remove(header);
            header.Reset();
            _pool.Push(header);
        }

        for (var i = _window.First; i < _window.First + _window.Count; i++)
        {
            var slot = _slots[i];
            if (_headers.ContainsKey(slot.Column))
            {
                continue;
            }

            var header = _pool.TryPop(out var pooled) ? pooled : new HeaderContainer();
            header.Column = slot.Column;
            header.Refresh();
            header.PointerPressed += OnHeaderPressed;
            header.PointerMoved += OnHeaderMoved;
            header.PointerReleased += OnHeaderReleased;
            header.PointerCaptureLost += OnHeaderCaptureLost;
            _headers[slot.Column] = header;
            Children.Add(header);
        }
    }

    // ---- Drag reorder --------------------------------------------------------------------------

    private void OnHeaderPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_dragHeader is not null || _dragColumn is not null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (sender is not HeaderContainer header || header.Column is null)
        {
            return;
        }

        _dragHeader = header;
        _dragColumn = header.Column;
        _dragOrigin = e.GetPosition(this);
        e.Pointer.Capture(header);
    }

    private void OnHeaderMoved(object? sender, PointerEventArgs e)
    {
        if (!ReferenceEquals(_dragHeader, sender) || _dragColumn is null)
        {
            return;
        }

        var position = e.GetPosition(this);
        if (!_dragging)
        {
            if (Math.Abs(position.X - _dragOrigin.X) < DragThreshold)
            {
                return;
            }
            _dragging = true;
        }

        // Slot coordinates are logical; the pointer position is visual — re-associate through
        // the offset so a scroll host translating the strip keeps drops correct (M11).
        _dropIndex = GetDropIndex(position.X + Offset.X);
        UpdateDropMark();
        e.Handled = true;
    }

    private void OnHeaderReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!ReferenceEquals(_dragHeader, sender))
        {
            return;
        }

        var column = _dragColumn;
        var dropIndex = _dropIndex;
        var wasDragging = _dragging;
        EndDrag();

        if (wasDragging && column is not null)
        {
            MoveColumn(column, dropIndex);
            e.Handled = true;   // a plain click below the threshold stays unhandled (M12 sort)
        }
    }

    private void OnHeaderCaptureLost(object? sender, PointerCaptureLostEventArgs e) => EndDrag();

    private void EndDrag()
    {
        _dragHeader = null;
        _dragColumn = null;
        _dragging = false;
        _dropMark.IsVisible = false;
    }

    /// <summary>
    /// The visible slot the drop boundary sits behind: the first half of a slot drops before it,
    /// the second half after it.
    /// </summary>
    private int GetDropIndex(double logicalX)
    {
        for (var i = 0; i < _slots.Count; i++)
        {
            if (logicalX < _slots[i].X + _slots[i].Width / 2)
            {
                return i;
            }
        }

        return _slots.Count;
    }

    private void UpdateDropMark()
    {
        if (_slots.Count == 0)
        {
            _dropMark.IsVisible = false;
            return;
        }

        var index = Math.Clamp(_dropIndex, 0, _slots.Count);
        _dropMarkX = index == 0
            ? _slots[0].X
            : _slots[index - 1].X + _slots[index - 1].Width;
        _dropMark.IsVisible = true;
        InvalidateMeasure();
    }

    /// <summary>
    /// Moves <paramref name="column"/> so it lands at <paramref name="dropIndex"/> in the
    /// visible order. The drop index is computed over the full visible layout — which still
    /// contains the dragged column — so the reduced order shifts by one behind it; the move
    /// happens in the full collection, keeping hidden columns' relative position.
    /// </summary>
    private void MoveColumn(Column column, int dropIndex)
    {
        var columns = Columns;
        if (columns is null)
        {
            return;
        }

        List<Column> visibleOrder = new();
        foreach (var candidate in columns)
        {
            if (candidate.Visible)
            {
                visibleOrder.Add(candidate);
            }
        }

        var draggedIndex = visibleOrder.IndexOf(column);
        if (draggedIndex < 0)
        {
            return;
        }

        var reducedIndex = dropIndex > draggedIndex ? dropIndex - 1 : dropIndex;
        visibleOrder.RemoveAt(draggedIndex);
        if (visibleOrder.Count == 0)
        {
            return;
        }
        reducedIndex = Math.Clamp(reducedIndex, 0, visibleOrder.Count);

        var anchor = reducedIndex == visibleOrder.Count ? visibleOrder[^1] : visibleOrder[reducedIndex];
        var anchorIndex = columns.IndexOf(anchor);
        var currentIndex = columns.IndexOf(column);
        if (anchorIndex > currentIndex)
        {
            anchorIndex--;   // the dragged column leaves before the anchor
        }

        var target = reducedIndex == visibleOrder.Count ? anchorIndex + 1 : anchorIndex;
        if (target != currentIndex)
        {
            columns.Move(currentIndex, target);
        }
    }
}
