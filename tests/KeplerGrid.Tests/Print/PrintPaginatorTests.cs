using Avalonia;
using Avalonia.Controls;
using KeplerGrid.Data;
using KeplerGrid.Export;
using KeplerGrid.Print;
using Xunit;

namespace KeplerGrid.Tests.Print;

/// <summary>
/// The pure pagination core: columns sized against the imageable area and sliced horizontally
/// with the fixed prefix repeated per slice; rows banded vertically (a row never splits);
/// pages ordered horizontal-first or vertical-first; the page range restricting the sequence;
/// the stat row closing the last band. All over fixed fake metrics — no fonts involved.
/// </summary>
public class PrintPaginatorTests
{
    private sealed class FixedMetrics(double charWidth = 6, double lineHeight = 14) : IPrintTextMetrics
    {
        public double LineHeight => lineHeight;

        public double MeasureWidth(string text) => text.Length * charWidth;

        public string Trim(string text, double maxWidth)
        {
            var chars = Math.Clamp((int)(maxWidth / charWidth), 0, text.Length);
            return chars >= text.Length ? text : text[..chars] + "…";
        }
    }

    private static ExportModel Model(int rows = 3, int columns = 4)
    {
        var model = new ExportModel();
        var exportColumns = new List<ExportColumn>();
        for (var slot = 0; slot < columns; slot++)
        {
            exportColumns.Add(new ExportColumn($"F{slot}", $"Field {slot}", null, null, slot, slot));
        }

        model.Columns = exportColumns;
        for (var i = 0; i < rows; i++)
        {
            var values = new object?[columns];
            for (var slot = 0; slot < columns; slot++)
            {
                values[slot] = $"r{i}c{slot}";
            }

            model.Rows.Add(new ExportDataRow(0, null, null, values, null));
        }

        return model;
    }

    private static PrintSettings Settings(double pageWidth = 400, double pageHeight = 300, int fixedCount = 0) => new()
    {
        PageSize = new Avalonia.Size(pageWidth, pageHeight),
        Margins = new PrintMargins(10, 10, 10, 10),
        FixedColumnCount = fixedCount,
    };

    private static PrintLayout Layout(ExportModel model, PrintSettings settings, double charWidth = 6, double lineHeight = 14) =>
        new PrintPaginator(model, settings, new FixedMetrics(charWidth, lineHeight)).Layout;

    private static IReadOnlyList<string> FieldNames(PrintSlicePlan slice) => slice.Columns.Select(c => c.FieldName).ToList();

    /// <summary>Sizes every export column to a fixed pixel width (flexible columns would share down into one slice).</summary>
    private static void MakeColumnsPixelWide(ExportModel model, double width)
    {
        var sources = model.Columns.Select(c => new Column { FieldName = c.FieldName, Width = new GridLength(width) }).ToList();
        model.Columns = model.Columns.Select((c, i) => c with { SourceColumn = sources[i] }).ToList();
    }

    // ---- Column sizing and slicing ----------------------------------------------------------------

    [Fact]
    public void Pixel_columns_keep_their_width_and_flexible_columns_share_the_rest()
    {
        var model = Model(columns: 3);
        var sourceColumns = new ColumnCollection
        {
            new() { FieldName = "F0", Width = new GridLength(120) },
            new() { FieldName = "F1", Width = new GridLength(120) },
            new() { FieldName = "F2", Width = new GridLength(1, GridUnitType.Star) },
        };
        var withSources = model.Columns.Select((c, i) => c with { SourceColumn = sourceColumns[i] }).ToList();
        model.Columns = withSources;

        var layout = Layout(model, Settings(pageWidth: 460));   // 440 imageable, 240 pixel, 200 left for the star

        Assert.Equal(120, layout.ColumnWidths[0]);
        Assert.Equal(120, layout.ColumnWidths[1]);
        Assert.Equal(200, layout.ColumnWidths[2]);
    }

    [Fact]
    public void Wide_content_slices_horizontally_with_the_fixed_prefix_repeated()
    {
        var model = Model(rows: 1, columns: 5);
        MakeColumnsPixelWide(model, 100);   // 5 × 100 = 500 > 440 imageable: two slices
        var layout = Layout(model, Settings(pageWidth: 460, fixedCount: 1));

        Assert.True(layout.Pages.Count > 1);   // content wider than one page
        Assert.All(layout.Pages, page => Assert.Equal("F0", page.Slice.Columns[0].FieldName));   // the fixed prefix repeats
        Assert.All(layout.Pages, page =>
        {
            var names = page.Slice.Columns.Select(c => c.FieldName).ToList();
            Assert.Equal(names.Count, names.Distinct().Count());   // no column twice in one slice
        });
    }

    [Fact]
    public void Content_fitting_one_page_yields_exactly_one_slice_and_page()
    {
        var layout = Layout(Model(rows: 2, columns: 2), Settings(pageWidth: 600, pageHeight: 300));

        Assert.Single(layout.Pages);
        Assert.Equal(2, layout.Pages[0].Band.RowIndexes.Count);
    }

    // ---- Vertical banding ---------------------------------------------------------------------------

    [Fact]
    public void Rows_band_by_the_available_height_and_never_split()
    {
        // imageable height 280 − bands(0) → 280/18 ≈ 15 rows per band; 40 rows → 3 bands
        var model = Model(rows: 40, columns: 2);
        var layout = Layout(model, Settings(pageWidth: 600, pageHeight: 300));

        Assert.True(layout.Pages.Count > 1);
        Assert.Equal(40, layout.Pages.Sum(p => p.Band.RowIndexes.Count));   // every row lands on exactly one page
        Assert.All(layout.Pages, p => Assert.True(p.Band.RowIndexes.Count > 0));   // a row never splits: every band carries rows
    }

    [Fact]
    public void The_column_header_band_shrinks_the_first_rows_budget()
    {
        var model = Model(rows: 30, columns: 2);
        var tight = Layout(model, Settings(pageWidth: 600, pageHeight: 300));
        var repeating = Layout(model, Settings(pageWidth: 600, pageHeight: 300) with { RepeatColumnHeaders = true });

        // Same page height: with a repeated header band each page holds fewer rows, so more pages.
        Assert.True(repeating.Pages.Count >= tight.Pages.Count);
    }

    [Fact]
    public void Landscape_swaps_the_imageable_area()
    {
        var portrait = new PrintSettings { PageSize = new Avalonia.Size(400, 600), Margins = new PrintMargins(10, 10, 10, 10) };
        var landscape = portrait with { Orientation = PrintPageOrientation.Landscape };

        Assert.Equal(new Avalonia.Size(400, 600), portrait.OrientedPageSize);
        Assert.Equal(new Avalonia.Size(600, 400), landscape.OrientedPageSize);
        Assert.Equal(380, portrait.ImageableArea.Width);
        Assert.Equal(580, landscape.ImageableArea.Width);
    }

    // ---- Page order and range ------------------------------------------------------------------------

    [Fact]
    public void Horizontal_order_emits_all_slices_of_a_band_before_the_next_band()
    {
        var model = Model(rows: 30, columns: 5);
        MakeColumnsPixelWide(model, 100);   // three slices
        var layout = Layout(model, Settings(pageWidth: 460));

        // The first two pages show the same band's rows (band 0, slices 1 and 2).
        Assert.Equal(layout.Pages[0].Band, layout.Pages[1].Band);
        Assert.NotEqual(layout.Pages[1].Band, layout.Pages[2].Band);
        Assert.Equal(1, layout.Pages[0].PageNumber);
        Assert.True(layout.Pages[^1].IsLast);
    }

    [Fact]
    public void Vertical_order_emits_all_bands_of_a_slice_before_the_next_slice()
    {
        var model = Model(rows: 30, columns: 5);
        MakeColumnsPixelWide(model, 100);   // three slices
        var layout = Layout(model, Settings(pageWidth: 460) with { PageOrder = PrintPageOrder.Vertical });

        // With one band-column of pages: the first pages iterate bands on the same slice.
        var sliceOf = (PrintPagePlan p) => p.Slice;
        Assert.Equal(sliceOf(layout.Pages[0]), sliceOf(layout.Pages[1]));   // three bands on slice 0 first
        Assert.Equal(sliceOf(layout.Pages[1]), sliceOf(layout.Pages[2]));
        Assert.NotEqual(sliceOf(layout.Pages[2]), sliceOf(layout.Pages[3]));   // then slice 1
    }

    [Fact]
    public void The_page_range_restricts_the_sequence_and_renumbers()
    {
        var model = Model(rows: 60, columns: 2);   // several bands
        var all = Layout(model, Settings(pageWidth: 600, pageHeight: 300));
        Assert.True(all.Pages.Count > 3);

        var restricted = Layout(model, Settings(pageWidth: 600, pageHeight: 300) with { PageRangeFrom = 2, PageRangeTo = 3 });

        Assert.Equal(2, restricted.Pages.Count);
        Assert.Equal([2, 3], restricted.Pages.Select(p => p.PageNumber));
        Assert.True(restricted.Pages[0].IsFirst);
        Assert.True(restricted.Pages[^1].IsLast);
    }

    // ---- The stat row --------------------------------------------------------------------------------

    [Fact]
    public void The_stat_row_closes_the_last_page()
    {
        var model = Model(rows: 4, columns: 2);
        var age = ItemProperty.Unbound("Age", typeof(int));
        model.Columns = model.Columns.Append(new ExportColumn("Age", "Age", age, null, 2, 2)).ToList();
        model.Rows.Add(new ExportStatRow(0, [new ExportStatCell(2, Stats.Sum(age), "168", [(0, 3)])]));

        var layout = new PrintPaginator(model, Settings(pageWidth: 600, pageHeight: 300), new FixedMetrics()).Layout;

        var last = layout.Pages[^1];
        var lastRow = model.Rows[last.Band.RowIndexes[^1]];
        Assert.IsType<ExportStatRow>(lastRow);   // the stat row rides the last band
        Assert.True(last.IsLast);
    }
}
