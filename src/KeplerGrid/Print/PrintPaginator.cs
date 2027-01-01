using KeplerGrid.Export;

namespace KeplerGrid.Print;

/// <summary>One horizontal slice: the columns it shows. The fixed prefix repeats on every slice.</summary>
public sealed record PrintSlicePlan(IReadOnlyList<ExportColumn> Columns);

/// <summary>One vertical band: the model-row indexes it contains (a row never splits across pages).</summary>
public sealed record PrintBandPlan(IReadOnlyList<int> RowIndexes);

/// <summary>One printed page: a band and a slice, with its 1-based position in the full sequence.</summary>
public sealed record PrintPagePlan(PrintBandPlan Band, PrintSlicePlan Slice, int PageNumber, bool IsFirst, bool IsLast);

/// <summary>
/// The pagination plan: column widths, the vertical bands, the horizontal slices and the
/// ordered pages. Pure math over the export model and the text metrics — the renderer turns
/// each page plan into its drawing. The page count is exact (no estimation).
/// </summary>
public sealed record PrintLayout(
    IReadOnlyList<PrintPagePlan> Pages,
    IReadOnlyList<ExportColumn> Columns,
    IReadOnlyList<double> ColumnWidths,
    double RowHeight,
    double HeaderBandHeight,
    double FooterBandHeight,
    int TotalSlotCount);

/// <summary>
/// Plans the printed pages of an export model: columns sized against the imageable width
/// (pixel columns keep their width, the rest share the remainder), sliced horizontally with
/// the fixed prefix repeated on every slice, rows banded vertically (a row never splits),
/// pages ordered per <see cref="PrintSettings.PageOrder"/>, then restricted by the page range.
/// </summary>
internal sealed class PrintPaginator(ExportModel model, PrintSettings settings, IPrintTextMetrics metrics)
{
    private const double CellPadding = 4;

    public PrintLayout Layout { get; } = Plan(model, settings, metrics);

    internal static PrintLayout Plan(ExportModel model, PrintSettings settings, IPrintTextMetrics metrics)
    {
        var columns = model.Columns;
        var area = settings.ImageableArea;

        // Column widths: pixel columns keep theirs, everything else shares the remainder.
        var widths = new double[columns.Count];
        var pixelTotal = 0d;
        var flexible = new List<int>();
        for (var i = 0; i < columns.Count; i++)
        {
            var width = columns[i].SourceColumn?.Width;
            if (width is { IsAbsolute: true })
            {
                widths[i] = Math.Max(24, width.Value.Value);
                pixelTotal += widths[i];
            }
            else
            {
                flexible.Add(i);
            }
        }

        if (flexible.Count > 0)
        {
            var share = Math.Max(40, (area.Width - pixelTotal) / flexible.Count);
            foreach (var i in flexible)
            {
                widths[i] = share;
            }
        }

        // Horizontal slices: the fixed prefix repeats at the start of every slice.
        var fixedCount = Math.Clamp(settings.FixedColumnCount, 0, columns.Count);
        var slices = new List<PrintSlicePlan>();
        var moving = fixedCount;   // the first not-yet-printed non-fixed column
        while (moving < columns.Count || slices.Count == 0)
        {
            var slice = new List<ExportColumn>();
            var budget = area.Width;
            for (var f = 0; f < fixedCount && f < columns.Count; f++)
            {
                slice.Add(columns[f]);
                budget -= widths[f];
            }

            var added = 0;
            while (moving < columns.Count && widths[moving] <= budget + 0.5)
            {
                slice.Add(columns[moving]);
                budget -= widths[moving];
                moving++;
                added++;
            }

            if (added == 0)
            {
                slice.Add(columns[moving]);   // a single oversized column still prints, on its own slice
                moving++;
            }

            slices.Add(new PrintSlicePlan(slice));
            if (moving >= columns.Count)
            {
                break;
            }
        }

        // Row heights: single-line rows (display text trims, never wraps — recorded divergence).
        var headerBand = settings.RepeatColumnHeaders ? metrics.LineHeight + 2 * CellPadding : 0;
        var footerBand = metrics.LineHeight + 2 * CellPadding;
        var rowHeight = metrics.LineHeight + 2 * CellPadding;

        // Vertical bands: rows fill the imageable height minus the repeated bands.
        var availableHeight = Math.Max(rowHeight, area.Height - headerBand - footerBand);
        var bands = new List<PrintBandPlan>();
        var current = new List<int>();
        for (var i = 0; i < model.Rows.Count; i++)
        {
            if (model.Rows[i] is ExportStatRow && !settings.IncludeStatRow)
            {
                continue;
            }

            if (current.Count > 0 && (current.Count + 1) * rowHeight > availableHeight)
            {
                bands.Add(new PrintBandPlan(current));
                current = new List<int>();
            }

            current.Add(i);
        }

        // The stat row joins the last band even when the band is full: totals close the report.
        bands.Add(new PrintBandPlan(current));

        // Pages in the configured order.
        var pages = new List<PrintPagePlan>();
        var ordered = new List<(PrintBandPlan Band, PrintSlicePlan Slice)>();
        if (settings.PageOrder == PrintPageOrder.Horizontal)
        {
            foreach (var band in bands)
            {
                foreach (var slice in slices)
                {
                    ordered.Add((band, slice));
                }
            }
        }
        else
        {
            foreach (var slice in slices)
            {
                foreach (var band in bands)
                {
                    ordered.Add((band, slice));
                }
            }
        }

        var from = Math.Max(1, settings.PageRangeFrom ?? 1);
        var to = Math.Min(ordered.Count, settings.PageRangeTo ?? ordered.Count);
        for (var i = from - 1; i < to; i++)
        {
            var (band, slice) = ordered[i];
            // Document numbering: a restricted export still labels its pages 2..3 of 5 — the
            // header/footer band reflects where the page sits in the whole document.
            pages.Add(new PrintPagePlan(band, slice, i + 1, IsFirst: i == from - 1, IsLast: i == to - 1));
        }

        return new PrintLayout(pages, columns, widths, rowHeight, headerBand, footerBand, model.Columns.Count);
    }
}
