using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using KeplerGrid;

namespace KeplerGrid.Controls;

/// <summary>
/// One recycled header: shows its column's <see cref="Column.EffectiveTitle"/>, carries its
/// <see cref="Column.Tooltip"/>, and hosts the resize grips on both edges (either grip resizes
/// its column; dragging converts a star width to absolute pixels, clamped to Min/MaxWidth — the
/// same behaviour as every classic grid). Headers are pooled and rebound by
/// <see cref="Refresh"/> — never assume an instance keeps the column it was created for.
/// </summary>
public class HeaderContainer : Panel
{
    /// <summary>The width of each resize grip's hit area.</summary>
    public const double GripWidth = 6;

    private readonly ContentPresenter _title = new() { VerticalContentAlignment = VerticalAlignment.Center };
    private readonly Border _leftGrip = CreateGrip();
    private readonly Border _rightGrip = CreateGrip();
    private bool _resizing;
    private double _resizeStartWidth;
    private double _resizeStartX;
    private bool _resizeIsRightEdge;

    /// <summary>The column this header currently displays; <see langword="null"/> while pooled.</summary>
    public Column? Column { get; internal set; }

    /// <summary>The header's position and width in its region's coordinates. Managed by the strip.</summary>
    internal double RegionX { get; set; }

    internal double RegionWidth { get; set; }

    public HeaderContainer()
    {
        // Hit-testable but invisible until the theme paints the header: presses on the header
        // body (drag-reorder now, sort clicks in M12) must land on the header, not fall through
        // to whatever sits behind the grid.
        Background = Brushes.Transparent;
        Children.Add(_title);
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
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var titleWidth = Math.Max(0, availableSize.Width - 2 * GripWidth);
        _title.Measure(new Size(titleWidth, availableSize.Height));
        _leftGrip.Measure(new Size(GripWidth, availableSize.Height));
        _rightGrip.Measure(new Size(GripWidth, availableSize.Height));

        var width = double.IsFinite(availableSize.Width)
            ? _title.DesiredSize.Width + 2 * GripWidth
            : double.PositiveInfinity;
        return new Size(width, _title.DesiredSize.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var titleWidth = Math.Max(0, finalSize.Width - 2 * GripWidth);
        _title.Arrange(new Rect(GripWidth, 0, titleWidth, finalSize.Height));
        _leftGrip.Arrange(new Rect(0, 0, GripWidth, finalSize.Height));
        _rightGrip.Arrange(new Rect(finalSize.Width - GripWidth, 0, GripWidth, finalSize.Height));

        return finalSize;
    }

    // ---- Resizing -----------------------------------------------------------------------------

    private void OnGripPressed(object? sender, PointerPressedEventArgs e)
    {
        if (Column is null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        // Either grip resizes its own column; the left grip drags the left boundary, so its
        // delta inverts. A star column becomes absolute at its current laid-out width.
        _resizeStartWidth = Bounds.Width;
        _resizeStartX = e.GetPosition(this).X;
        _resizeIsRightEdge = ReferenceEquals(sender, _rightGrip);
        _resizing = true;
        e.Pointer.Capture((IInputElement)sender!);
        e.Handled = true;
    }

    private void OnGripMoved(object? sender, PointerEventArgs e)
    {
        if (!_resizing || Column is null)
        {
            return;
        }

        var delta = e.GetPosition(this).X - _resizeStartX;
        SetResizedWidth(_resizeIsRightEdge ? _resizeStartWidth + delta : _resizeStartWidth - delta);
        e.Handled = true;
    }

    private void OnGripReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_resizing)
        {
            return;
        }

        _resizing = false;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    private void OnGripCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        _resizing = false;
    }

    private void SetResizedWidth(double target)
    {
        var column = Column!;
        var min = Math.Max(0, column.MinWidth);
        var max = Math.Max(min, column.MaxWidth);
        column.Width = new GridLength(Math.Clamp(target, min, max));
    }
}
