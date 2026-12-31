using System;
using System.Collections.Generic;
using KeplerGrid;

namespace KeplerGrid.Controls;

/// <summary>
/// One realized column position: the column plus its x offset and computed width in row
/// coordinates. Slots are ordered by display order; <see cref="ColumnSlot.X"/> values are
/// cumulative.
/// </summary>
public readonly record struct ColumnSlot(Column Column, double X, double Width);

/// <summary>
/// A self-contained column layout for one row: a slots list, the visible window into it, and
/// the fixed-region geometry over that list. Master rows use the presenter's own layout;
/// flattened detail rows get a derived one (the master slots with each mapped detail column
/// substituted at the same x/width).
/// </summary>
public sealed record RowLayout(IReadOnlyList<ColumnSlot> Slots, IReadOnlyList<int> VisibleIndexes, int FixedCount, double FixedWidth, double ColumnsWidth);

/// <summary>
/// The column layout engine: turns the grid's columns and the available width into per-column
/// slots. Absolute widths keep their size, star widths share the space left over, and both are
/// clamped to each column's <see cref="Column.MinWidth"/>/<see cref="Column.MaxWidth"/>. Pure
/// logic — the presenter consumes the slots for cell realization and arrangement.
/// </summary>
/// <remarks>
/// Clamping a star column redistributes its freed (or missing) space to the remaining stars
/// exactly. Auto widths behave as one star until content-based sizing arrives.
/// </remarks>
public static class ColumnLayout
{
    /// <summary>Measures the visible columns against <paramref name="availableWidth"/>.</summary>
    public static IReadOnlyList<ColumnSlot> Measure(IEnumerable<Column> columns, double availableWidth)
    {
        List<Column> visible = new();
        foreach (var column in columns)
        {
            if (column.Visible)
            {
                visible.Add(column);
            }
        }

        var widths = new double[visible.Count];
        var isStar = new bool[visible.Count];
        var starShares = new double[visible.Count];
        var fixedTotal = 0d;
        var starTotal = 0d;

        for (var i = 0; i < visible.Count; i++)
        {
            var column = visible[i];
            if (column.Width.IsAbsolute)
            {
                widths[i] = Clamp(column.Width.Value, column);
                fixedTotal += widths[i];
            }
            else
            {
                isStar[i] = true;
                starShares[i] = column.Width.IsStar ? Math.Max(column.Width.Value, 0) : 1;   // Auto behaves as one star until content sizing arrives
                starTotal += starShares[i];
            }
        }

        if (starTotal > 0)
        {
            var remaining = Math.Max(0, availableWidth - fixedTotal);
            List<int> active = new();
            for (var i = 0; i < visible.Count; i++)
            {
                if (isStar[i])
                {
                    active.Add(i);
                }
            }

            DistributeStarWidths(visible, active, starShares, widths, remaining);
        }

        List<ColumnSlot> slots = new(visible.Count);
        var x = 0d;
        for (var i = 0; i < visible.Count; i++)
        {
            slots.Add(new ColumnSlot(visible[i], x, widths[i]));
            x += widths[i];
        }

        return slots;
    }

    /// <summary>The total width a layout occupies.</summary>
    public static double TotalWidth(IReadOnlyList<ColumnSlot> slots)
    {
        if (slots.Count == 0) return 0;
        var last = slots[slots.Count - 1];
        return last.X + last.Width;
    }

    /// <summary>The combined width of the first <paramref name="fixedCount"/> slots.</summary>
    public static double FixedWidth(IReadOnlyList<ColumnSlot> slots, int fixedCount)
    {
        var f = Math.Clamp(fixedCount, 0, slots.Count);
        var width = 0d;
        for (var i = 0; i < f; i++)
        {
            width += slots[i].Width;
        }

        return width;
    }

    /// <summary>
    /// The slot indexes visible on screen with a fixed region: the fixed slots always, plus the
    /// scrollable slots intersecting the scroll window. The scroll window is expressed in full
    /// layout coordinates: it starts after the fixed width and shifts with
    /// <paramref name="offsetX"/>, so at zero offset it sits directly beside the fixed region.
    /// </summary>
    public static IReadOnlyList<int> GetVisibleIndexes(IReadOnlyList<ColumnSlot> slots, int fixedCount, double offsetX, double viewportWidth)
    {
        var f = Math.Clamp(fixedCount, 0, slots.Count);
        List<int> indexes = new();
        for (var i = 0; i < f; i++)
        {
            indexes.Add(i);
        }

        var start = FixedWidth(slots, f) + offsetX;
        var end = start + Math.Max(0, viewportWidth - FixedWidth(slots, f));
        for (var i = f; i < slots.Count; i++)
        {
            var slot = slots[i];
            if (slot.X + slot.Width <= start) continue;   // scrolled out on the left
            if (slot.X >= end) break;                     // not scrolled in yet
            indexes.Add(i);
        }

        return indexes;
    }

    /// <summary>
    /// The contiguous slot range intersecting the horizontal window
    /// [<paramref name="offsetX"/>, <paramref name="offsetX"/> + <paramref name="viewportWidth"/>).
    /// Returns (0, 0) when nothing is visible.
    /// </summary>
    public static (int First, int Count) GetVisibleRange(IReadOnlyList<ColumnSlot> slots, double offsetX, double viewportWidth)
    {
        if (slots.Count == 0 || viewportWidth <= 0)
        {
            return (0, 0);
        }

        var visibleEnd = offsetX + viewportWidth;
        var first = -1;
        var count = 0;

        for (var i = 0; i < slots.Count; i++)
        {
            var slot = slots[i];
            var end = slot.X + slot.Width;
            if (end <= offsetX) continue;              // entirely left of the window
            if (slot.X >= visibleEnd) break;           // entirely right of the window
            if (first < 0) first = i;
            count++;
        }

        return first < 0 ? (0, 0) : (first, count);
    }

    private static double Clamp(double value, Column column)
    {
        var min = Math.Max(0, column.MinWidth);
        var max = Math.Max(min, column.MaxWidth);
        return Math.Clamp(value, min, max);
    }

    /// <summary>
    /// Distributes <paramref name="left"/> width over the star columns, weighted by their star
    /// value and bounded by each column's <see cref="Column.MinWidth"/>/<see cref="Column.MaxWidth"/>.
    /// The exact solution: every active column gets its weighted share; columns whose share
    /// violates a bound are fixed to the bound and their excess (or shortfall) is handed back to
    /// the rest, one clamp per pass until the shares hold.
    /// </summary>
    private static void DistributeStarWidths(
        IReadOnlyList<Column> visible, List<int> active, double[] starShares, double[] widths, double left)
    {
        while (active.Count > 0)
        {
            var weight = 0d;
            foreach (var i in active)
            {
                weight += starShares[i];
            }

            if (weight <= 0)
            {
                // Only zero-weight stars remain: they carry no share, but still take their minimum.
                foreach (var i in active)
                {
                    widths[i] = Clamp(0, visible[i]);
                }

                return;
            }

            var lambda = left / weight;
            List<int> violators = new();
            foreach (var i in active)
            {
                var share = lambda * starShares[i];
                var min = Math.Max(0, visible[i].MinWidth);
                var max = Math.Max(min, visible[i].MaxWidth);
                if (share < min || share > max)
                {
                    violators.Add(i);
                }
            }

            if (violators.Count == 0)
            {
                foreach (var i in active)
                {
                    widths[i] = lambda * starShares[i];
                }

                return;
            }

            foreach (var i in violators)
            {
                widths[i] = Clamp(lambda * starShares[i], visible[i]);
                left -= widths[i];
                active.Remove(i);
            }
        }
    }
}
