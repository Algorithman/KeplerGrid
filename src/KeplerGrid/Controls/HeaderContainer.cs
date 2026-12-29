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

    private readonly ContentPresenter _title = new() { VerticalContentAlignment = VerticalAlignment.Center };
    private readonly TextBlock _sortGlyph = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _sortLevel = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 0, 0) };
    private readonly Border _leftGrip = CreateGrip();
    private readonly Border _rightGrip = CreateGrip();
    private bool _resizing;
    private Column? _resizeTarget;
    private double _resizeStartWidth;
    private double _resizeStartX;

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

    public HeaderContainer()
    {
        // Hit-testable but invisible until the theme paints the header: presses on the header
        // body (sort clicks, drag-reorder) must land on the header, not fall through to
        // whatever sits behind the grid.
        Background = Brushes.Transparent;
        Children.Add(_title);
        Children.Add(_sortGlyph);
        Children.Add(_sortLevel);
        Children.Add(_leftGrip);
        Children.Add(_rightGrip);

        foreach (var grip in new[] { _leftGrip, _rightGrip })
        {
            grip.PointerPressed += OnGripPressed;
            grip.PointerMoved += OnGripMoved;
            grip.PointerReleased += OnGripReleased;
            grip.PointerCaptureLost += OnGripCaptureLost;
        }
    }

    private static Border CreateGrip() => new()
    {
        Background = Brushes.Transparent,   // hit-testable but invisible until the theme styles it
        Cursor = new Cursor(StandardCursorType.SizeWestEast),
    };

    /// <summary>The header's title content.</summary>
    public object? Content => _title.Content;

    /// <summary>Rebinds the header to <see cref="Column"/>'s title and tooltip.</summary>
    public void Refresh()
    {
        _title.Content = Column?.EffectiveTitle;
        ToolTip.SetTip(this, Column?.Tooltip);
    }

    internal void Reset()
    {
        Column = null;
        _title.Content = null;
        ToolTip.SetTip(this, null);
        SortDirection = SortDirection.None;
        SortLevel = -1;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == SortDirectionProperty || change.Property == SortLevelProperty)
        {
            RefreshSortBadge();
            InvalidateMeasure();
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

    protected override Size MeasureOverride(Size availableSize)
    {
        var titleWidth = Math.Max(0, availableSize.Width - 2 * GripWidth);
        _title.Measure(new Size(titleWidth, availableSize.Height));
        _sortGlyph.Measure(new Size(double.PositiveInfinity, availableSize.Height));
        _sortLevel.Measure(new Size(double.PositiveInfinity, availableSize.Height));
        _leftGrip.Measure(new Size(GripWidth, availableSize.Height));
        _rightGrip.Measure(new Size(GripWidth, availableSize.Height));

        var width = double.IsFinite(availableSize.Width)
            ? _title.DesiredSize.Width + 2 * GripWidth + SortBadgeWidth()
            : double.PositiveInfinity;
        return new Size(width, _title.DesiredSize.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var badgeWidth = SortBadgeWidth();
        var titleWidth = Math.Max(0, finalSize.Width - 2 * GripWidth - badgeWidth);
        _title.Arrange(new Rect(GripWidth, 0, titleWidth, finalSize.Height));
        _leftGrip.Arrange(new Rect(0, 0, GripWidth, finalSize.Height));
        _rightGrip.Arrange(new Rect(finalSize.Width - GripWidth, 0, GripWidth, finalSize.Height));

        // The badge right-aligns ahead of the right grip; the number follows the glyph.
        var x = finalSize.Width - GripWidth;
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
        _resizeStartX = e.GetPosition(this).X;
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

        var delta = e.GetPosition(this).X - _resizeStartX;
        SetResizedWidth(_resizeTarget, _resizeStartWidth + delta);
        e.Handled = true;
    }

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
