using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using KeplerGrid;
using KeplerGrid.Data;

namespace KeplerGrid.Controls;

/// <summary>
/// The header strip above the rows: realizes one header per visible column, laid out by the
/// same <see cref="ColumnLayout"/> as the cells, and following the rows' horizontal offset —
/// the grid keeps <see cref="Offset"/> in sync with the rows surface. With
/// <see cref="ColumnLayoutPanel.FixedColumnCount"/> the strip splits into a fixed region
/// (screen-static) and a clipped scroll region; the splitter between them drags the fixed
/// boundary with drop marks. Dragging a header body past the <see cref="DragThreshold"/>
/// reorders the column on release; a plain click toggles the column's sort through the
/// <see cref="View"/> (additive — an unsorted column joins the multi-sort as its last level)
/// and the strip pushes every realized header's sort state for the badge; the resize grips
/// consume their own presses, so the interactions never collide. With the sticky-header
/// milestone the strip is already pinned vertically; its containers are recycled.
/// </summary>
public class HeadersPresenter : ColumnLayoutPanel
{
    public static readonly StyledProperty<double> HeaderHeightProperty =
        AvaloniaProperty.Register<HeadersPresenter, double>(nameof(HeaderHeight), defaultValue: 26);

    public static readonly StyledProperty<Vector> OffsetProperty =
        AvaloniaProperty.Register<HeadersPresenter, Vector>(nameof(Offset));

    public static readonly StyledProperty<DataGridCollectionView?> ViewProperty =
        AvaloniaProperty.Register<HeadersPresenter, DataGridCollectionView?>(nameof(View));

    public static readonly StyledProperty<bool> ShowSortIndexProperty =
        AvaloniaProperty.Register<HeadersPresenter, bool>(nameof(ShowSortIndex), defaultValue: true);

    /// <summary>The auto-filter popup's surface. Themeable.</summary>
    /// <summary>The background a primary sorted header paints: the gradient's start.</summary>
    public static readonly StyledProperty<IBrush?> SortedBackgroundStartProperty =
        AvaloniaProperty.Register<HeadersPresenter, IBrush?>(nameof(SortedBackgroundStart));

    /// <summary>The background the deepest sort level paints: the gradient's end. Intermediate levels sample the line between start and end.</summary>
    public static readonly StyledProperty<IBrush?> SortedBackgroundEndProperty =
        AvaloniaProperty.Register<HeadersPresenter, IBrush?>(nameof(SortedBackgroundEnd));

    public static readonly StyledProperty<IBrush?> PopupBackgroundProperty =
        AvaloniaProperty.Register<HeadersPresenter, IBrush?>(nameof(PopupBackground), defaultValue: new SolidColorBrush(Color.FromRgb(0xFA, 0xFA, 0xFA)));

    /// <summary>The auto-filter popup's border brush. Themeable.</summary>
    public static readonly StyledProperty<IBrush?> PopupBorderBrushProperty =
        AvaloniaProperty.Register<HeadersPresenter, IBrush?>(nameof(PopupBorderBrush), defaultValue: new SolidColorBrush(Color.FromRgb(0xCC, 0xCC, 0xCC)));

    /// <summary>The auto-filter popup's border thickness. Themeable.</summary>
    public static readonly StyledProperty<Thickness> PopupBorderThicknessProperty =
        AvaloniaProperty.Register<HeadersPresenter, Thickness>(nameof(PopupBorderThickness), defaultValue: new Thickness(1));

    /// <summary>The column-reorder drop mark. Themeable.</summary>
    public static readonly StyledProperty<IBrush?> DropMarkBrushProperty =
        AvaloniaProperty.Register<HeadersPresenter, IBrush?>(nameof(DropMarkBrush), defaultValue: Brushes.Gray);

    /// <summary>The auto-filter popup's surface.</summary>
    public IBrush? PopupBackground
    {
        get => GetValue(PopupBackgroundProperty);
        set => SetValue(PopupBackgroundProperty, value);
    }

    /// <summary>The gradient's start: the primary sort level's background.</summary>
    public IBrush? SortedBackgroundStart
    {
        get => GetValue(SortedBackgroundStartProperty);
        set => SetValue(SortedBackgroundStartProperty, value);
    }

    /// <summary>The gradient's end: the deepest sort level's background.</summary>
    public IBrush? SortedBackgroundEnd
    {
        get => GetValue(SortedBackgroundEndProperty);
        set => SetValue(SortedBackgroundEndProperty, value);
    }

    /// <summary>The auto-filter popup's border brush.</summary>
    public IBrush? PopupBorderBrush
    {
        get => GetValue(PopupBorderBrushProperty);
        set => SetValue(PopupBorderBrushProperty, value);
    }

    /// <summary>The auto-filter popup's border thickness.</summary>
    public Thickness PopupBorderThickness
    {
        get => GetValue(PopupBorderThicknessProperty);
        set => SetValue(PopupBorderThicknessProperty, value);
    }

    /// <summary>The column-reorder drop mark.</summary>
    public IBrush? DropMarkBrush
    {
        get => GetValue(DropMarkBrushProperty);
        set => SetValue(DropMarkBrushProperty, value);
    }

    /// <summary>Horizontal movement before a header press becomes a drag. Below it, a press-release is a plain click.</summary>
    public const double DragThreshold = 4;

    /// <summary>The width of the drop mark.</summary>
    public const double DropMarkWidth = 2;

    /// <summary>The width of the fixed-column splitter's hit area.</summary>
    public const double SplitterWidth = 5;

    private IReadOnlyList<ColumnSlot> _slots = EmptySlots;
    private int _fixedCount;
    private double _fixedWidth;
    private double _columnsWidth;
    private readonly Dictionary<Column, HeaderContainer> _headers = new();
    private readonly Stack<HeaderContainer> _pool = new();
    private readonly Border _dropMark = CreateDropMark();
    private readonly Border _splitter = CreateSplitter();
    private Popup? _filterPopup;
    private Column? _activeFilterColumn;
    private HeaderContainer? _dragHeader;
    private Column? _dragColumn;
    private Point _dragOrigin;
    private bool _dragging;
    private int _dropIndex;
    private bool _splitterDragging;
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

    /// <summary>
    /// The collection view the headers sort against; set by the grid. A plain header click
    /// toggles the column's sort through it, and every sort change (from clicks or programmatic
    /// edits alike) refreshes the realized headers' badges.
    /// </summary>
    public DataGridCollectionView? View
    {
        get => GetValue(ViewProperty);
        set => SetValue(ViewProperty, value);
    }

    /// <summary>Whether sorted headers show their 1-based order number next to the direction glyph.</summary>
    public bool ShowSortIndex
    {
        get => GetValue(ShowSortIndexProperty);
        set => SetValue(ShowSortIndexProperty, value);
    }

    /// <summary>The currently realized header containers.</summary>
    public IReadOnlyCollection<HeaderContainer> RealizedHeaders => _headers.Values;

    /// <summary>The open auto-filter dropdown popup, or <see langword="null"/> while closed.</summary>
    public Popup? FilterPopup => _filterPopup;

    /// <summary>The column whose auto-filter dropdown is open, or <see langword="null"/>.</summary>
    public Column? ActiveFilterColumn => _activeFilterColumn;

    /// <summary><see langword="true"/> while a drag is showing the drop mark.</summary>
    public bool IsDropMarkVisible => _dropMark.IsVisible;

    /// <summary>The drop boundary index of the active drag; <see langword="null"/> when not dragging.</summary>
    public int? ActiveDropIndex => _dragging || _splitterDragging ? _dropIndex : null;

    /// <summary>
    /// The grid relays header drags to the group-by area: set, the callback is asked on every
    /// drag move whether the pointer is over the group-by area (then the strip suppresses its
    /// own reorder mark), and again on release — a <see langword="true"/> answer consumes the
    /// drop as a grouping change instead of a column reorder.
    /// </summary>
    internal Func<Column, Point, bool>? HeaderDragPreview { get; set; }

    internal Func<Column, Point, bool>? HeaderDragDropped { get; set; }

    /// <summary>
    /// A right-click landed on a header: the grid's context surface. Receives the column (or
    /// <see langword="null"/> off a header's managed area) and the header control to anchor a
    /// context menu on; the press is consumed either way.
    /// </summary>
    internal Action<Column?, Control?>? HeaderRightClicked { get; set; }

    /// <summary>
    /// The overlay panel the drag ghost floats in — the grid's top layer, above headers, rows
    /// and the group-by area. <see langword="null"/> renders no ghost.
    /// </summary>
    internal Panel? DragGhostLayer { get; set; }

    private HeaderRegionPanel _fixedHeaders = new();
    private HeaderRegionPanel _scrollHeaders = new();

    public HeadersPresenter()
    {
        _fixedHeaders.ClipToBounds = true;
        _scrollHeaders.ClipToBounds = true;
        _dropMark.Background = DropMarkBrush;

        Children.Add(_fixedHeaders);
        Children.Add(_scrollHeaders);
        Children.Add(_dropMark);
        Children.Add(_splitter);

        _splitter.PointerPressed += OnSplitterPressed;
        _splitter.PointerMoved += OnSplitterMoved;
        _splitter.PointerReleased += OnSplitterReleased;
        _splitter.PointerCaptureLost += OnSplitterCaptureLost;
    }

    private static Border CreateDropMark() => new()
    {
        Width = DropMarkWidth,
        IsVisible = false,
        IsHitTestVisible = false,
        Classes = { "kg-headers-dropmark" },
    };

    private static Border CreateSplitter() => new()
    {
        Width = SplitterWidth,
        Background = Brushes.Transparent,   // hit-testable; a theme may draw the fixed-column grip
        Cursor = new Cursor(StandardCursorType.SizeWestEast),
        ZIndex = int.MaxValue,
        Classes = { "kg-splitter" },
    };

    /// <summary>A region of the strip that arranges its headers at their region positions.</summary>
    private sealed class HeaderRegionPanel : Panel
    {
        protected override Size MeasureOverride(Size availableSize)
        {
            var width = 0d;
            var height = 0d;
            foreach (HeaderContainer header in Children)
            {
                header.Measure(availableSize);
                width = Math.Max(width, header.RegionX + header.RegionWidth);
                height = Math.Max(height, header.DesiredSize.Height);
            }

            return new Size(width, height);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            foreach (HeaderContainer header in Children)
            {
                header.Arrange(new Rect(header.RegionX, 0, header.RegionWidth, finalSize.Height));
            }

            return finalSize;
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == HeaderHeightProperty || change.Property == OffsetProperty)
        {
            InvalidateMeasure();
        }
        else if (change.Property == DropMarkBrushProperty)
        {
            _dropMark.Background = DropMarkBrush;
        }
        else if (change.Property == ViewProperty)
        {
            HookSortNotifications(change.OldValue as DataGridCollectionView, change.NewValue as DataGridCollectionView);
            ApplySortState();
        }
        else if (change.Property == ShowSortIndexProperty)
        {
            ApplySortState();
        }
    }

    /// <summary>Follows the view's sort criteria so click and programmatic edits both refresh the badges.</summary>
    private void HookSortNotifications(DataGridCollectionView? oldView, DataGridCollectionView? newView)
    {
        if (ReferenceEquals(oldView, newView))
        {
            return;
        }

        // Touching SortDescriptions materializes the lazily created collection.
        oldView?.SortDescriptions.CollectionChanged -= OnViewSortChanged;
        newView?.SortDescriptions.CollectionChanged += OnViewSortChanged;
    }

    private void OnViewSortChanged(object? sender, NotifyCollectionChangedEventArgs e) => ApplySortState();

    /// <summary>Pushes each realized header's current sort state (direction, order number) from the view.</summary>
    private void ApplySortState()
    {
        foreach (var header in _headers.Values)
        {
            SetSortState(header);
        }
    }

    private void SetSortState(HeaderContainer header)
    {
        var fieldName = header.Column?.FieldName ?? string.Empty;
        header.SortDirection = View?.GetSortDirection(fieldName) ?? SortDirection.None;
        var level = View?.SortIndex[fieldName] ?? -1;
        header.SortLevel = ShowSortIndex ? level : -1;
        ApplySortGradient(header, level);
    }

    /// <summary>
    /// Samples the sort background off the start→end gradient by the level's depth: the first
    /// level paints the start color, the deepest the end color, the ones between the line
    /// between them. Single-level sorts keep the theme's start color; unsorted headers drop the
    /// local override so the theme's setter rules again.
    /// </summary>
    private void ApplySortGradient(HeaderContainer header, int level)
    {
        if (header.SortDirection == SortDirection.None || level < 0)
        {
            header.ClearValue(HeaderContainer.SortedBackgroundProperty);
            return;
        }

        var count = View?.SortDescriptions.Count ?? 0;
        var start = (SortedBackgroundStart as SolidColorBrush)?.Color;
        var end = (SortedBackgroundEnd as SolidColorBrush)?.Color;
        if (count <= 1 || start is null || end is null)
        {
            return;   // a single level, or no gradient configured: the theme's brush stays
        }

        var t = Math.Clamp((double)level / (count - 1), 0, 1);
        header.SortedBackground = new SolidColorBrush(LerpColor(start.Value, end.Value, t));
    }

    private static Color LerpColor(Color from, Color to, double t) => Color.FromRgb(
        (byte)Math.Round(from.R + (to.R - from.R) * t),
        (byte)Math.Round(from.G + (to.G - from.G) * t),
        (byte)Math.Round(from.B + (to.B - from.B) * t));

    // ---- Auto-filter dropdown ------------------------------------------------------------------

    /// <summary>Pushes each realized header's filter-button visibility and active tint from the column gates.</summary>
    private void ApplyFilterState()
    {
        foreach (var header in _headers.Values)
        {
            var column = header.Column;
            var property = column?.FieldName is { } fieldName ? View?.ItemProperties[fieldName] : null;
            header.ShowFilterButton = column is not null && column.IsAutoFilterable(View);
            header.IsFilterActive = property is not null && property.AutoFilterValues.Count > 0;
        }
    }

    private void OnFilterButtonClicked(object? sender, EventArgs e)
    {
        if (sender is not HeaderContainer header)
        {
            return;
        }

        if (ReferenceEquals(_activeFilterColumn, header.Column))
        {
            CloseFilterPopup();   // the light dismiss may already have closed it; a second click stays closed
            return;
        }

        OpenFilterDropdown(header);
    }

    /// <summary>Opens the auto-filter dropdown for <paramref name="header"/>'s column, closing any open one.</summary>
    private void OpenFilterDropdown(HeaderContainer header)
    {
        var column = header.Column;
        if (column is null || View is null || !column.IsAutoFilterable(View))
        {
            return;
        }

        var property = View.ItemProperties[column.FieldName!]!;
        CloseFilterPopup();

        var dropdown = new AutoFilterDropdown(View, property, column);
        var host = new Border
        {
            Background = PopupBackground,
            BorderBrush = PopupBorderBrush,
            BorderThickness = PopupBorderThickness,
            MinWidth = 150,
            Child = dropdown,
            Classes = { "kg-filter-popup" },
        };

        _filterPopup = new Popup
        {
            PlacementTarget = header,
            Placement = PlacementMode.Bottom,
            IsLightDismissEnabled = true,
            Child = host,
        };
        _filterPopup.Closed += (_, _) => ApplyFilterState();

        // A popup only opens when it is part of a rooted tree.
        Children.Add(_filterPopup);
        _filterPopup.IsOpen = true;
        _activeFilterColumn = column;
    }

    /// <summary>Closes the open auto-filter dropdown, if any.</summary>
    public void CloseFilterPopup()
    {
        if (_filterPopup is null)
        {
            return;
        }

        _filterPopup.IsOpen = false;
        Children.Remove(_filterPopup);
        _filterPopup = null;
        _activeFilterColumn = null;
        ApplyFilterState();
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
        _fixedCount = Math.Clamp(FixedColumnCount, 0, _slots.Count);
        _fixedWidth = ColumnLayout.FixedWidth(_slots, _fixedCount);
        _columnsWidth = ColumnLayout.TotalWidth(_slots);

        ReconcileHeaders(viewportWidth);

        foreach (var header in _headers.Values)
        {
            header.Measure(new Size(_columnsWidth, headerHeight));
        }

        _fixedHeaders.Measure(new Size(_fixedWidth, headerHeight));
        _scrollHeaders.Measure(new Size(_columnsWidth, headerHeight));
        _splitter.Measure(new Size(SplitterWidth, headerHeight));
        _dropMark.Measure(new Size(DropMarkWidth, headerHeight));

        return new Size(_columnsWidth, headerHeight);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        _fixedHeaders.Arrange(new Rect(0, 0, _fixedWidth, finalSize.Height));
        _scrollHeaders.Arrange(new Rect(_fixedWidth, 0, Math.Max(0, finalSize.Width - _fixedWidth), finalSize.Height));
        _splitter.Arrange(new Rect(_fixedWidth - SplitterWidth / 2, 0, SplitterWidth, finalSize.Height));

        if (_dropMark.IsVisible)
        {
            _dropMark.Arrange(new Rect(_dropMarkX, 0, DropMarkWidth, finalSize.Height));
        }

        return finalSize;
    }

    /// <summary>
    /// Reconciles the realized headers with the columns visible on screen (fixed region plus
    /// scroll window), identified by column — the slot list mutates as columns are hidden,
    /// reordered or resized, so positional plans would alias the wrong columns (the same rule
    /// the cells follow).
    /// </summary>
    private void ReconcileHeaders(double viewportWidth)
    {
        var visibleIndexes = ColumnLayout.GetVisibleIndexes(_slots, _fixedCount, Offset.X, viewportWidth);

        var visibleColumns = new HashSet<Column>();
        foreach (var index in visibleIndexes)
        {
            visibleColumns.Add(_slots[index].Column);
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
            UnhookHeader(header);
            ((Panel)header.Parent!).Children.Remove(header);
            header.Reset();
            _pool.Push(header);
        }

        foreach (var index in visibleIndexes)
        {
            var slot = _slots[index];
            var isFixed = index < _fixedCount;
            var home = isFixed ? _fixedHeaders : _scrollHeaders;

            if (!_headers.TryGetValue(slot.Column, out var header))
            {
                header = _pool.TryPop(out var pooled) ? pooled : new HeaderContainer();
                header.Column = slot.Column;
                header.Refresh();
                HookHeader(header);
                _headers[slot.Column] = header;
                home.Children.Add(header);
            }
            else if (!ReferenceEquals(header.Parent, home))
            {
                // The fixed boundary moved over the column: it changes regions.
                ((Panel)header.Parent!).Children.Remove(header);
                home.Children.Add(header);
            }

            header.RegionX = isFixed ? slot.X : slot.X - _fixedWidth - Offset.X;
            header.RegionWidth = slot.Width;
            header.LeftNeighbor = index > 0 ? _slots[index - 1].Column : null;
            header.LeftNeighborWidth = index > 0 ? _slots[index - 1].Width : 0;
        }

        // Freshly realized headers pick up the current sort and filter state; already realized
        // ones are refreshed too, which costs a dictionary lookup per header and keeps stale
        // badges from surviving any reconcile.
        ApplySortState();
        ApplyFilterState();

        // Same rule as the rows' regions: refreshed region coordinates need an arrange-invalid
        // panel, or the identical arrange rect skips the re-placement.
        _fixedHeaders.InvalidateMeasure();
        _scrollHeaders.InvalidateMeasure();
    }

    private void HookHeader(HeaderContainer header)
    {
        header.PointerPressed += OnHeaderPressed;
        header.PointerMoved += OnHeaderMoved;
        header.PointerReleased += OnHeaderReleased;
        header.PointerCaptureLost += OnHeaderCaptureLost;
        header.FilterButtonClicked += OnFilterButtonClicked;
    }

    private void UnhookHeader(HeaderContainer header)
    {
        header.PointerPressed -= OnHeaderPressed;
        header.PointerMoved -= OnHeaderMoved;
        header.PointerReleased -= OnHeaderReleased;
        header.PointerCaptureLost -= OnHeaderCaptureLost;
        header.FilterButtonClicked -= OnFilterButtonClicked;
    }

    // ---- Header drag reorder -------------------------------------------------------------------

    private void OnHeaderPressed(object? sender, PointerPressedEventArgs e)
    {
        // The right-click is the header's context surface: the grid decides (its built-in
        // context menu, unless the app's handler cancels). It never starts a drag or a sort.
        if (_dragHeader is null && _dragColumn is null && !_splitterDragging && e.GetCurrentPoint(this).Properties.IsRightButtonPressed)
        {
            // The strip is the anchor, not the header: hiding the right-clicked column
            // releases the header, and an anchored menu would close mid-pass.
            HeaderRightClicked?.Invoke(sender is HeaderContainer pressed ? pressed.Column : null, this);
            e.Handled = true;
            return;
        }

        if (_dragHeader is not null || _dragColumn is not null || _splitterDragging || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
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
            ShowDragGhost(position);
        }

        // Slot coordinates are logical; the pointer position is screen — map through the region
        // the pointer is over, then through the offset for the scroll region.
        var logicalX = position.X < _fixedWidth ? position.X : position.X + Offset.X;
        _dropIndex = GetDropIndex(logicalX);

        MoveDragGhost(position);

        // Over the group-by area? Then it previews there and the strip hides its own mark.
        if (HeaderDragPreview?.Invoke(_dragColumn!, position) == true)
        {
            _dropMark.IsVisible = false;
        }
        else
        {
            UpdateDropMark();
        }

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
        var releasePosition = e.GetPosition(this);
        EndDrag();

        if (wasDragging && column is not null)
        {
            // A drop onto the group-by area groups by the column instead of reordering it.
            if (HeaderDragDropped?.Invoke(column, releasePosition) != true)
            {
                MoveColumn(column, dropIndex);
            }

            e.Handled = true;
            return;
        }

        // A plain click (below the drag threshold) is the sort toggle; handled when it took
        // effect, so cancelable gates and events leave the gesture unconsumed.
        if (column is not null && TryToggleSort(column))
        {
            e.Handled = true;
        }
    }

    /// <summary>
    /// Toggles <paramref name="column"/>'s sort through the view: the additive multi-sort
    /// (<see cref="DataGridCollectionView.ToggleSort"/>) gated by the column's
    /// <see cref="Column.AllowSort"/> — the item property's own gate applies inside the view.
    /// </summary>
    private bool TryToggleSort(Column column)
    {
        if (!column.AllowSort || View is null)
        {
            return false;
        }

        return View.ToggleSort(column.FieldName ?? string.Empty);
    }

    private void OnHeaderCaptureLost(object? sender, PointerCaptureLostEventArgs e) => EndDrag();

    private void EndDrag()
    {
        _dragHeader = null;
        _dragColumn = null;
        _dragging = false;
        _splitterDragging = false;
        _dropMark.IsVisible = false;
        HideDragGhost();
    }

    // ---- Drag ghost -----------------------------------------------------------------------------

    private Border? _dragGhost;
    private Vector _ghostGrab;

    /// <summary>
    /// A copy of the dragged header on a solid, bordered card — built once at drag start and
    /// moved with the pointer. The card carries the header's title (and its sort badge), on the
    /// popup theme's backdrop: headers paint no background of their own, so a raw screenshot
    /// would read as a floating text smear.
    /// </summary>
    private void ShowDragGhost(Point position)
    {
        if (DragGhostLayer is null || _dragHeader is null)
        {
            return;
        }

        var header = _dragHeader;
        var size = header.Bounds.Size;
        if (size.Width <= 0 || size.Height <= 0)
        {
            return;
        }

        // The ghost keeps the grab point under the cursor: the offset from the pointer to the
        // header's top-left at the moment the drag started.
        var headerTopLeft = header.TranslatePoint(new Point(0, 0), this) ?? default;
        _ghostGrab = new Vector(_dragOrigin.X - headerTopLeft.X, _dragOrigin.Y - headerTopLeft.Y);

        var title = new TextBlock
        {
            Text = header.Content,
            VerticalAlignment = VerticalAlignment.Center,
            Classes = { "kg-header-title" },
        };
        var content = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        content.Children.Add(title);
        if (header.SortDirection != Data.SortDirection.None)
        {
            content.Children.Add(new TextBlock
            {
                Text = header.SortDirection == Data.SortDirection.Ascending ? "▲" : "▼",
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 0, 0, 0),
            });
        }

        _dragGhost = new Border
        {
            Background = PopupBackground,
            BorderBrush = PopupBorderBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(3),
            BoxShadow = BoxShadows.Parse("0 3 10 0 #33000000"),
            Opacity = 0.85,
            IsHitTestVisible = false,
            // Explicit size plus the default Stretch alignment centers the card in the layer —
            // pin it to the layer's corner, the transform does the placing.
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Width = size.Width,
            Height = size.Height,
            Padding = new Thickness(8, 2),
            Child = content,
            RenderTransform = new TranslateTransform(),
        };
        DragGhostLayer.Children.Add(_dragGhost);
        MoveDragGhost(position);
    }

    /// <summary>Follows the pointer in the layer's coordinates — raw, the layer's clip handles the edges.</summary>
    private void MoveDragGhost(Point position)
    {
        if (_dragGhost?.RenderTransform is not TranslateTransform translate)
        {
            return;
        }

        var layerPoint = this.TranslatePoint(position, DragGhostLayer!) ?? position;
        translate.X = layerPoint.X - _ghostGrab.X;
        translate.Y = layerPoint.Y - _ghostGrab.Y;
    }

    private void HideDragGhost()
    {
        if (_dragGhost is not null && DragGhostLayer is not null)
        {
            DragGhostLayer.Children.Remove(_dragGhost);
        }

        _dragGhost = null;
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

        _dropIndex = Math.Clamp(_dropIndex, 0, _slots.Count);
        _dropMarkX = BoundaryScreenX(_dropIndex);
        _dropMark.IsVisible = true;
        InvalidateMeasure();
    }

    /// <summary>The screen x of the boundary before visible slot <paramref name="index"/>.</summary>
    private double BoundaryScreenX(int index)
    {
        if (index <= 0 || _slots.Count == 0)
        {
            return 0;
        }

        var slot = _slots[Math.Min(index, _slots.Count) - 1];
        var isFixed = Math.Min(index, _slots.Count) - 1 < _fixedCount;
        return (isFixed ? slot.X : slot.X - Offset.X) + slot.Width;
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

    // ---- Fixed-column splitter ----------------------------------------------------------------

    private void OnSplitterPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        _splitterDragging = true;
        e.Pointer.Capture(_splitter);
        e.Handled = true;
    }

    private void OnSplitterMoved(object? sender, PointerEventArgs e)
    {
        if (!_splitterDragging)
        {
            return;
        }

        var x = e.GetPosition(this).X;
        _dropIndex = NearestBoundary(x);
        UpdateDropMark();
        e.Handled = true;
    }

    private void OnSplitterReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_splitterDragging)
        {
            return;
        }

        var boundary = _dropIndex;
        EndDrag();

        // At least one column stays scrollable.
        FixedColumnCount = Math.Clamp(boundary, 0, Math.Max(0, _slots.Count - 1));
        e.Handled = true;
    }

    private void OnSplitterCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        _splitterDragging = false;
        _dropMark.IsVisible = false;
    }

    /// <summary>The screen boundary closest to <paramref name="x"/>.</summary>
    private int NearestBoundary(double x)
    {
        var best = 0;
        var bestDistance = double.MaxValue;
        for (var k = 0; k <= _slots.Count; k++)
        {
            var distance = Math.Abs(BoundaryScreenX(k) - x);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = k;
            }
        }

        return best;
    }
}
