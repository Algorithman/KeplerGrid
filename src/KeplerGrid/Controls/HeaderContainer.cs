using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using KeplerGrid;
using KeplerGrid.Data;

namespace KeplerGrid.Controls;

/// <summary>
/// One recycled header: shows its column's <see cref="Column.EffectiveTitle"/>, carries its
/// <see cref="Column.Tooltip"/>, and hosts the resize grips on both edges. Both grips are
/// boundary splitters in the classic sense — they resize the column on their left: the right
/// grip resizes its own column, the left grip the left neighbor (inert on the first visible
/// column). Dragging converts a star width to absolute pixels, clamped to Min/MaxWidth. A
/// plain click on the body is the sort toggle, and the strip pushes the column's current sort
/// state into <see cref="SortDirection"/> and <see cref="SortLevel"/>, which the badge
/// (direction glyph + 1-based order number) renders right-aligned ahead of the grips.
/// Headers are pooled and rebound by <see cref="Refresh"/> — never assume an instance keeps
/// the column it was created for.
/// </summary>
public class HeaderContainer : Panel
{
    /// <summary>The width of each resize grip's hit area.</summary>
    public const double GripWidth = 6;

    public static readonly StyledProperty<SortDirection> SortDirectionProperty =
        AvaloniaProperty.Register<HeaderContainer, SortDirection>(nameof(SortDirection));

    public static readonly StyledProperty<int> SortLevelProperty =
        AvaloniaProperty.Register<HeaderContainer, int>(nameof(SortLevel), defaultValue: -1);

    public static readonly StyledProperty<bool> ShowFilterButtonProperty =
        AvaloniaProperty.Register<HeaderContainer, bool>(nameof(ShowFilterButton));

    public static readonly StyledProperty<bool> IsFilterActiveProperty =
        AvaloniaProperty.Register<HeaderContainer, bool>(nameof(IsFilterActive));

    /// <summary>The header backdrop while its column is sorted; <see langword="null"/> for none. Themeable.</summary>
    public static readonly StyledProperty<IBrush?> SortedBackgroundProperty =
        AvaloniaProperty.Register<HeaderContainer, IBrush?>(nameof(SortedBackground));

    /// <summary>Where the sort glyph sits vertically in the header — a classic look pins it to the bottom. Themeable.</summary>
    public static readonly StyledProperty<VerticalAlignment> SortGlyphVerticalAlignmentProperty =
        AvaloniaProperty.Register<HeaderContainer, VerticalAlignment>(nameof(SortGlyphVerticalAlignment), defaultValue: VerticalAlignment.Center);

    /// <summary>The sort glyph's margin within its badge slot. Themeable.</summary>
    public static readonly StyledProperty<Thickness> SortGlyphMarginProperty =
        AvaloniaProperty.Register<HeaderContainer, Thickness>(nameof(SortGlyphMargin));

    /// <summary>The auto-filter button's foreground while the column has checked values. Themeable.</summary>
    public static readonly StyledProperty<IBrush?> FilterActiveForegroundProperty =
        AvaloniaProperty.Register<HeaderContainer, IBrush?>(nameof(FilterActiveForeground), defaultValue: new SolidColorBrush(Color.FromArgb(0xFF, 0x00, 0x6C, 0xE0)));

    /// <summary>The grid lines, inherited from the grid; the header paints its right line.</summary>
    public static readonly StyledProperty<IBrush?> GridLinesBrushProperty = KeplerGrid.GridLinesBrushProperty.AddOwner<HeaderContainer>();

    /// <summary>The auto-filter button's zone, between the sort badge and the right grip.</summary>
    internal const double FilterButtonWidth = 14;

    static HeaderContainer()
    {
        // Hit-testable but invisible: presses on the header body (sort clicks, drag-reorder) must
        // land on the header, not fall through to whatever sits behind the grid.
        BackgroundProperty.OverrideDefaultValue<HeaderContainer>(Brushes.Transparent);
    }

    private readonly TextBlock _title = new() { VerticalAlignment = VerticalAlignment.Center, Classes = { "kg-header-title" } };
    private readonly TextBlock _sortGlyph = new() { VerticalAlignment = VerticalAlignment.Center, Classes = { "kg-sort-glyph" } };
    private readonly TextBlock _sortLevel = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 0, 0), Classes = { "kg-sort-level" } };
    private readonly Button _filterButton = CreateFilterButton();
    private readonly Border _leftGrip = CreateGrip();
    private readonly Border _rightGrip = CreateGrip();
    private bool _resizing;
    private Column? _resizeTarget;
    private double _resizeStartWidth;
    private Point _resizeStartPointer;

    /// <summary>Paints the header's right grid line, like the cells below it.</summary>
    private readonly ChromeLayer _lines;

    private void PaintLines(DrawingContext context)
    {
        if (GridLinesBrush is { } lines && Bounds.Width > 0 && Bounds.Height > 0)
        {
            GridChrome.PaintLine(context, lines, new Rect(Bounds.Size), bottom: false, right: true);
        }
    }

    /// <summary>The column this header currently displays; <see langword="null"/> while pooled.</summary>
    public Column? Column { get; internal set; }

    /// <summary>
    /// The column the left grip resizes — the previous visible column — and its current
    /// laid-out width; managed by the strip on every reconcile. <see langword="null"/> on the
    /// first visible column, whose left grip is inert.
    /// </summary>
    internal Column? LeftNeighbor { get; set; }

    internal double LeftNeighborWidth { get; set; }

    /// <summary>The header's position and width in its region's coordinates. Managed by the strip.</summary>
    internal double RegionX { get; set; }

    internal double RegionWidth { get; set; }

    /// <summary>
    /// The column's current sort direction as the strip resolved it from the view;
    /// <see cref="SortDirection.None"/> hides the badge.
    /// </summary>
    public SortDirection SortDirection
    {
        get => GetValue(SortDirectionProperty);
        set => SetValue(SortDirectionProperty, value);
    }

    /// <summary>
    /// The 0-based sort level to render as a 1-based order number, or -1 for no number —
    /// set by the strip, which folds <c>ShowSortIndex</c> in here.
    /// </summary>
    public int SortLevel
    {
        get => GetValue(SortLevelProperty);
        set => SetValue(SortLevelProperty, value);
    }

    /// <summary>Whether the auto-filter dropdown button is shown (the column is auto-filterable). Pushed by the strip.</summary>
    public bool ShowFilterButton
    {
        get => GetValue(ShowFilterButtonProperty);
        set => SetValue(ShowFilterButtonProperty, value);
    }

    /// <summary>Whether the column's auto-filter has checked values; tints the button. Pushed by the strip.</summary>
    public bool IsFilterActive
    {
        get => GetValue(IsFilterActiveProperty);
        set => SetValue(IsFilterActiveProperty, value);
    }

    /// <summary>The header backdrop while its column is sorted; <see langword="null"/> for none.</summary>
    public IBrush? SortedBackground
    {
        get => GetValue(SortedBackgroundProperty);
        set => SetValue(SortedBackgroundProperty, value);
    }

    /// <summary>Where the sort glyph sits vertically in the header.</summary>
    public VerticalAlignment SortGlyphVerticalAlignment
    {
        get => GetValue(SortGlyphVerticalAlignmentProperty);
        set => SetValue(SortGlyphVerticalAlignmentProperty, value);
    }

    /// <summary>The sort glyph's margin within its badge slot.</summary>
    public Thickness SortGlyphMargin
    {
        get => GetValue(SortGlyphMarginProperty);
        set => SetValue(SortGlyphMarginProperty, value);
    }

    /// <summary>The auto-filter button's foreground while the column has checked values.</summary>
    public IBrush? FilterActiveForeground
    {
        get => GetValue(FilterActiveForegroundProperty);
        set => SetValue(FilterActiveForegroundProperty, value);
    }

    /// <summary>The grid lines, inherited from the grid.</summary>
    public IBrush? GridLinesBrush
    {
        get => GetValue(GridLinesBrushProperty);
        set => SetValue(GridLinesBrushProperty, value);
    }

    /// <summary>Raised when the auto-filter button is clicked — the strip opens the dropdown.</summary>
    internal event EventHandler? FilterButtonClicked;

    private static Button CreateFilterButton() => new()
    {
        Content = "▼",
        MinWidth = 0,
        MinHeight = 0,
        Padding = new Thickness(0),
        HorizontalContentAlignment = HorizontalAlignment.Center,
        VerticalContentAlignment = VerticalAlignment.Center,
        BorderThickness = new Thickness(0),
        Background = Brushes.Transparent,
        Focusable = false,
        IsVisible = false,
        Classes = { "kg-filter-button" },
    };

    public HeaderContainer()
    {
        _lines = new ChromeLayer(PaintLines);
        Children.Add(_title);
        Children.Add(_sortGlyph);
        Children.Add(_sortLevel);
        Children.Add(_filterButton);
        Children.Add(_leftGrip);
        Children.Add(_rightGrip);
        Children.Add(_lines);
        ApplyChrome();

        foreach (var grip in new[] { _leftGrip, _rightGrip })
        {
            grip.PointerPressed += OnGripPressed;
            grip.PointerMoved += OnGripMoved;
            grip.PointerReleased += OnGripReleased;
            grip.PointerCaptureLost += OnGripCaptureLost;
        }

        // The button consumes its presses so the header's sort click and drag-reorder never
        // see them.
        _filterButton.PointerPressed += (_, e) => e.Handled = true;
        _filterButton.Click += (_, _) => FilterButtonClicked?.Invoke(this, EventArgs.Empty);
    }

    private static Border CreateGrip() => new()
    {
        Background = Brushes.Transparent,   // hit-testable; the theme may show a hover line
        Cursor = new Cursor(StandardCursorType.SizeWestEast),
        Classes = { "kg-grip" },
    };

    /// <summary>The header's title text.</summary>
    public string? Content => _title.Text;

    /// <summary>Rebinds the header to <see cref="Column"/>'s title and tooltip.</summary>
    public void Refresh()
    {
        _title.Text = Column?.EffectiveTitle;
        ToolTip.SetTip(this, Column?.Tooltip);
    }

    internal void Reset()
    {
        Column = null;
        _title.Text = null;
        ToolTip.SetTip(this, null);
        SortDirection = SortDirection.None;
        SortLevel = -1;
        ShowFilterButton = false;
        IsFilterActive = false;
    }

    /// <summary>Applies the themeable chrome to the parts: sorted backdrop, glyph placement, filter accent.</summary>
    private void ApplyChrome()
    {
        if (SortDirection != SortDirection.None && SortedBackground is { } sorted)
        {
            Background = sorted;
        }
        else
        {
            // Clear rather than assign null: a local null would beat the theme's Background setter.
            ClearValue(BackgroundProperty);
        }

        _sortGlyph.VerticalAlignment = SortGlyphVerticalAlignment;
        _sortGlyph.Margin = SortGlyphMargin;

        // Same here: a local null would beat the theme's Foreground setter on the button.
        if (IsFilterActive && FilterActiveForeground is { } accent)
        {
            _filterButton.Foreground = accent;
        }
        else
        {
            _filterButton.ClearValue(Button.ForegroundProperty);
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == SortDirectionProperty || change.Property == SortLevelProperty)
        {
            RefreshSortBadge();
            InvalidateMeasure();
        }

        if (change.Property == SortDirectionProperty || change.Property == IsFilterActiveProperty
            || change.Property == SortedBackgroundProperty || change.Property == SortGlyphVerticalAlignmentProperty
            || change.Property == SortGlyphMarginProperty || change.Property == FilterActiveForegroundProperty)
        {
            ApplyChrome();
        }
        else if (change.Property == ShowFilterButtonProperty)
        {
            _filterButton.IsVisible = ShowFilterButton;
            InvalidateMeasure();
        }
        else if (change.Property == GridLinesBrushProperty)
        {
            _lines.InvalidateVisual();
        }
    }

    private void RefreshSortBadge()
    {
        _sortGlyph.Text = SortDirection switch
        {
            SortDirection.Ascending => "▲",
            SortDirection.Descending => "▼",
            _ => null,
        };
        _sortGlyph.IsVisible = SortDirection != SortDirection.None;
        _sortLevel.Text = SortLevel >= 0 ? (SortLevel + 1).ToString() : null;
        _sortLevel.IsVisible = SortLevel >= 0;
    }

    /// <summary>The width the sort badge occupies right of the title (0 while unsorted).</summary>
    private double SortBadgeWidth()
    {
        var width = 0d;
        if (_sortGlyph.IsVisible) width += _sortGlyph.DesiredSize.Width;
        if (_sortLevel.IsVisible) width += _sortLevel.DesiredSize.Width;
        return width;
    }

    /// <summary>The width of the auto-filter zone between the badge and the right grip (0 while hidden).</summary>
    private double FilterZoneWidth() => ShowFilterButton ? FilterButtonWidth : 0;

    protected override Size MeasureOverride(Size availableSize)
    {
        var titleWidth = Math.Max(0, availableSize.Width - 2 * GripWidth - FilterZoneWidth());
        _title.Measure(new Size(titleWidth, availableSize.Height));
        _sortGlyph.Measure(new Size(double.PositiveInfinity, availableSize.Height));
        _sortLevel.Measure(new Size(double.PositiveInfinity, availableSize.Height));
        _filterButton.Measure(new Size(FilterButtonWidth, availableSize.Height));
        _leftGrip.Measure(new Size(GripWidth, availableSize.Height));
        _rightGrip.Measure(new Size(GripWidth, availableSize.Height));
        _lines.Measure(default);

        var width = double.IsFinite(availableSize.Width)
            ? _title.DesiredSize.Width + 2 * GripWidth + SortBadgeWidth() + FilterZoneWidth()
            : double.PositiveInfinity;
        return new Size(width, _title.DesiredSize.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var badgeWidth = SortBadgeWidth();
        var titleWidth = Math.Max(0, finalSize.Width - 2 * GripWidth - badgeWidth - FilterZoneWidth());
        _title.Arrange(new Rect(GripWidth, 0, titleWidth, finalSize.Height));
        _leftGrip.Arrange(new Rect(0, 0, GripWidth, finalSize.Height));
        _rightGrip.Arrange(new Rect(finalSize.Width - GripWidth, 0, GripWidth, finalSize.Height));
        _lines.Arrange(new Rect(finalSize));

        if (FilterZoneWidth() > 0)
        {
            _filterButton.Arrange(new Rect(finalSize.Width - GripWidth - FilterButtonWidth, 0, FilterButtonWidth, finalSize.Height));
        }

        // The badge right-aligns ahead of the filter zone and the right grip; the number follows the glyph.
        var x = finalSize.Width - GripWidth - FilterZoneWidth();
        if (_sortLevel.IsVisible)
        {
            x -= _sortLevel.DesiredSize.Width;
            _sortLevel.Arrange(new Rect(x, 0, _sortLevel.DesiredSize.Width, finalSize.Height));
        }

        if (_sortGlyph.IsVisible)
        {
            x -= _sortGlyph.DesiredSize.Width;
            _sortGlyph.Arrange(new Rect(x, 0, _sortGlyph.DesiredSize.Width, finalSize.Height));
        }

        return finalSize;
    }

    // ---- Resizing -----------------------------------------------------------------------------

    private void OnGripPressed(object? sender, PointerPressedEventArgs e)
    {
        if (Column is null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        // Both grips are splitters over the boundary on their left: the right grip resizes
        // this header's own column, the left grip the left neighbor. Either way the drag's
        // rightward direction grows the target column. A star column becomes absolute at its
        // current laid-out width.
        _resizeTarget = ReferenceEquals(sender, _rightGrip) ? Column : LeftNeighbor;
        if (_resizeTarget is null)
        {
            return;   // the first visible column has no left neighbor
        }

        _resizeStartWidth = ReferenceEquals(sender, _rightGrip) ? Bounds.Width : LeftNeighborWidth;
        // The pointer is tracked in the window's coordinates: when the left grip resizes the
        // neighbor, this header itself slides with the resized layout, and measuring inside it
        // would feed the drag's own movement back into the delta.
        _resizeStartPointer = PointerInWindow(e);
        _resizing = true;
        e.Pointer.Capture((IInputElement)sender!);
        e.Handled = true;
    }

    private void OnGripMoved(object? sender, PointerEventArgs e)
    {
        if (!_resizing || _resizeTarget is null)
        {
            return;
        }

        var delta = PointerInWindow(e).X - _resizeStartPointer.X;
        SetResizedWidth(_resizeTarget, _resizeStartWidth + delta);
        e.Handled = true;
    }

    private Point PointerInWindow(PointerEventArgs e) =>
        TopLevel.GetTopLevel(this) is { } root ? e.GetPosition(root) : e.GetPosition(this);

    private void OnGripReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_resizing)
        {
            return;
        }

        _resizing = false;
        _resizeTarget = null;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    private void OnGripCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        _resizing = false;
        _resizeTarget = null;
    }

    private void SetResizedWidth(Column column, double target)
    {
        var min = Math.Max(0, column.MinWidth);
        var max = Math.Max(min, column.MaxWidth);
        column.Width = new GridLength(Math.Clamp(target, min, max));
    }
}
