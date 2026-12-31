using System;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace KeplerGrid.Controls;

/// <summary>
/// A non-interactive, zero-measure layer that paints what its owner decides: backdrops,
/// selection overlays, grid lines, frames. Panel, Border and ContentPresenter seal their
/// Render, so the recycled containers host one of these under and/or over their content.
/// The owner arranges it to fill and invalidates it when the painted state changes.
/// </summary>
internal sealed class ChromeLayer : Control
{
    private readonly Action<DrawingContext> _paint;

    public ChromeLayer(Action<DrawingContext> paint)
    {
        _paint = paint;
        IsHitTestVisible = false;
    }

    public override void Render(DrawingContext context) => _paint(context);
}

/// <summary>Chrome painting shared by the layers.</summary>
internal static class GridChrome
{
    private static readonly ConditionalWeakTable<IBrush, Pen> Pens = new();

    /// <summary>Paints a one-pixel line along the bottom and/or right edge of <paramref name="bounds"/>.</summary>
    public static void PaintLine(DrawingContext context, IBrush brush, Rect bounds, bool bottom, bool right)
    {
        if (bottom)
        {
            context.FillRectangle(brush, new Rect(bounds.X, bounds.Bottom - 1, bounds.Width, 1));
        }

        if (right)
        {
            context.FillRectangle(brush, new Rect(bounds.Right - 1, bounds.Y, 1, bounds.Height));
        }
    }

    /// <summary>Paints a one-pixel vertical line at <paramref name="x"/>, one pixel wide, inside the row.</summary>
    public static void PaintVerticalLine(DrawingContext context, IBrush brush, double x, double height) =>
        context.FillRectangle(brush, new Rect(Math.Floor(x), 0, 1, height));

    /// <summary>Paints a one-pixel frame just inside <paramref name="bounds"/>.</summary>
    public static void PaintFrame(DrawingContext context, IBrush brush, Rect bounds)
    {
        var pen = Pens.GetValue(brush, b => new Pen(b, 1));
        context.DrawRectangle(null, pen, new Rect(bounds.X + 0.5, bounds.Y + 0.5, Math.Max(0, bounds.Width - 1), Math.Max(0, bounds.Height - 1)));
    }
}
