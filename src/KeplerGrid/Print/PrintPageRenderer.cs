using System.Globalization;
using Avalonia;
using Avalonia.Media;
using KeplerGrid.Export;

namespace KeplerGrid.Print;

/// <summary>The default text metrics: <see cref="FormattedText"/> at the settings' font size.</summary>
public sealed class FormattedTextMetrics(double fontSize) : IPrintTextMetrics
{
    private static readonly Typeface PrintTypeface = new("Segoe UI");
    private readonly double _fontSize = fontSize;

    /// <summary>The line height of the print font.</summary>
    public double LineHeight =>
        new FormattedText("Ag", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, PrintTypeface, _fontSize, Brushes.Black).Height;

    /// <summary>The rendered width of a text run.</summary>
    public double MeasureWidth(string text) => WidthOf(text);

    /// <summary>Trims a run to fit, with an ellipsis when trimmed.</summary>
    public string Trim(string text, double maxWidth)
    {
        if (WidthOf(text) <= maxWidth)
        {
            return text;
        }

        while (text.Length > 1 && WidthOf(text + "…") > maxWidth)
        {
            text = text[..^1];
        }

        return text + "…";
    }

    private double WidthOf(string text) =>
        new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, PrintTypeface, _fontSize, Brushes.Black).Width;
}

/// <summary>Options seeding the page look from the grid's own presentation settings.</summary>
public sealed record PrintRenderOptions(bool AlternatingRows);

/// <summary>
/// Renders one planned page into a retained <see cref="Drawing"/> (a <see cref="DrawingGroup"/>
/// of portable primitives — the device-agnostic page model the preview replays, the PDF writer
/// rasterizes and the XPS writer serializes). Rows print their display text: cell templates do
/// not print (a recorded divergence from the on-screen look).
/// </summary>
/// <remarks>
/// Shapes are constructed as explicit <see cref="GeometryDrawing"/>s rather than recorded
/// through a DrawingContext: the recording context re-wraps every shape into platform geometry
/// no exporter can read back, while text still goes through the text machinery (which records
/// readable <see cref="GlyphRunDrawing"/>s).
/// </remarks>
public sealed class PrintPageRenderer(PrintSettings settings, IPrintTextMetrics metrics, PrintRenderOptions? options = null)
{
    private const double CellPad = 3;
    private static readonly IBrush HeaderBandBrush = new SolidColorBrush(Color.FromRgb(0xE8, 0xE8, 0xE8));
    private static readonly IBrush AlternateRowBrush = new SolidColorBrush(Color.FromRgb(0xF5, 0xF5, 0xF5));
    private static readonly IBrush TextBrush = Brushes.Black;
    private static readonly IPen GridlinePen = new Pen(new SolidColorBrush(Color.FromRgb(0xC0, 0xC0, 0xC0)), 1);
    private readonly bool _alternatingRows = options?.AlternatingRows ?? false;

    /// <summary>One drawn column of a slice: the column plus its x offset and width inside the slice.</summary>
    private sealed record DrawColumn(ExportColumn Column, double X, double Width);

    /// <summary>Renders the planned page: header band, the band's rows, the footer chrome.</summary>
    public GridPage Render(PrintLayout layout, PrintPagePlan page, ExportModel model, PrintPageContext context)
    {
        var group = new DrawingGroup();
        var children = group.Children;
        AddFill(children, Brushes.White, new Rect(settings.OrientedPageSize));

        var area = settings.ImageableArea;
        var columns = new List<DrawColumn>();
        var x = area.X;
        foreach (var column in page.Slice.Columns)
        {
            var width = ColumnWidthOf(layout, column);
            columns.Add(new DrawColumn(column, x, width));
            x += width;
        }

        var y = area.Y;
        if (settings.RepeatColumnHeaders)
        {
            y = DrawColumnHeaderBand(children, columns, y, layout.HeaderBandHeight);
        }

        var alternate = false;
        foreach (var rowIndex in page.Band.RowIndexes)
        {
            switch (model.Rows[rowIndex])
            {
                case ExportGroupHeaderRow groupRow:
                    y = DrawGroupHeaderRow(children, groupRow, area, y, layout.RowHeight);
                    alternate = false;
                    break;
                case ExportStatRow statRow:
                    y = DrawStatRow(children, statRow, columns, area, y, layout.RowHeight);
                    break;
                case ExportDataRow dataRow:
                    y = DrawDataRow(children, dataRow, columns, area, y, layout.RowHeight, ref alternate);
                    break;
            }
        }

        DrawFooter(children, context, area, layout.FooterBandHeight);

        return new GridPage(settings.OrientedPageSize, group);
    }

    private double ColumnWidthOf(PrintLayout layout, ExportColumn column) =>
        column.SourcePosition < layout.ColumnWidths.Count && column.Slot < layout.ColumnWidths.Count
            ? layout.ColumnWidths[Math.Max(0, Math.Min(layout.ColumnWidths.Count - 1, column.SourcePosition))]
            : 80;

    private double DrawColumnHeaderBand(DrawingCollection children, IReadOnlyList<DrawColumn> columns, double y, double height)
    {
        var width = columns.Count > 0 ? columns[^1].X + columns[^1].Width : 0;
        AddFill(children, HeaderBandBrush, new Rect(columns.Count > 0 ? columns[0].X : 0, y, width, height));
        foreach (var column in columns)
        {
            DrawCellText(children, column.Column.Title, column.X, y, column.Width, height);
        }

        DrawGridlines(children, columns, y, height);
        return y + height;
    }

    private double DrawGroupHeaderRow(DrawingCollection children, ExportGroupHeaderRow groupRow, Rect area, double y, double rowHeight)
    {
        var text = $"{groupRow.Title}: {groupRow.DisplayKey} ({groupRow.ItemCount} {(groupRow.ItemCount == 1 ? "item" : "items")})";
        DrawText(children, text, area.X + 16 * (groupRow.Level + 1), y, area.Width - 16 * (groupRow.Level + 1));
        return y + rowHeight;
    }

    private double DrawStatRow(DrawingCollection children, ExportStatRow statRow, IReadOnlyList<DrawColumn> columns, Rect area, double y, double rowHeight)
    {
        AddFill(children, HeaderBandBrush, new Rect(area.X, y, area.Width, rowHeight));
        foreach (var cell in statRow.Cells)
        {
            var column = columns.FirstOrDefault(c => c.Column.Slot == cell.Slot);
            if (column is not null)
            {
                DrawCellText(children, cell.FormattedValue ?? string.Empty, column.X, y, column.Width, rowHeight);
            }
        }

        return y + rowHeight;
    }

    private double DrawDataRow(DrawingCollection children, ExportDataRow dataRow, IReadOnlyList<DrawColumn> columns, Rect area, double y, double rowHeight, ref bool alternate)
    {
        if (dataRow.DetailLevel == 0 && _alternatingRows && alternate)
        {
            AddFill(children, AlternateRowBrush, new Rect(area.X, y, area.Width, rowHeight));
        }

        var indent = dataRow.DetailLevel >= 1 ? 16 : 0;
        foreach (var column in columns)
        {
            var value = column.Column.Slot < dataRow.Values.Count ? dataRow.Values[column.Column.Slot] : null;
            DrawCellText(children, value?.ToString() ?? string.Empty, column.X + indent, y, column.Width - indent, rowHeight);
        }

        DrawGridlines(children, columns, y, rowHeight);
        alternate = !alternate;
        return y + rowHeight;
    }

    private void DrawFooter(DrawingCollection children, PrintPageContext context, Rect area, double footerHeight)
    {
        var y = area.Bottom - footerHeight;
        DrawText(children, context.Title ?? string.Empty, area.X, y, area.Width * 0.6);
        var pageText = $"Page {context.PageNumber} of {context.PageCount}";
        DrawText(children, pageText, area.Right - metrics.MeasureWidth(pageText) - CellPad, y, metrics.MeasureWidth(pageText) + 2 * CellPad);
    }

    private static void DrawGridlines(DrawingCollection children, IReadOnlyList<DrawColumn> columns, double y, double height)
    {
        if (columns.Count == 0)
        {
            return;
        }

        var first = columns[0].X;
        var last = columns[^1].X + columns[^1].Width;
        foreach (var column in columns)
        {
            AddLine(children, GridlinePen, new Point(column.X + column.Width, y), new Point(column.X + column.Width, y + height));
        }

        AddLine(children, GridlinePen, new Point(first, y + height), new Point(last, y + height));
    }

    private void DrawCellText(DrawingCollection children, string text, double x, double y, double width, double height)
    {
        var trimmed = metrics.Trim(text, Math.Max(4, width - 2 * CellPad));
        DrawText(children, trimmed, x + CellPad, y + (height - metrics.LineHeight) / 2, width - 2 * CellPad);
    }

    private void DrawText(DrawingCollection children, string text, double x, double y, double maxWidth)
    {
        var formatted = new FormattedText(
            metrics.Trim(text, maxWidth),
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface("Segoe UI"),
            settings.FontSize,
            TextBrush);
        RecordText(children, formatted, new Point(x, y));
    }

    /// <summary>Adds a fill as a portable GeometryDrawing (a recording context would hide the shape inside platform geometry).</summary>
    private static void AddFill(DrawingCollection children, IBrush brush, Rect rect) =>
        children.Add(new GeometryDrawing { Brush = brush, Geometry = new RectangleGeometry(rect) });

    private static void AddLine(DrawingCollection children, IPen pen, Point p1, Point p2) =>
        children.Add(new GeometryDrawing { Pen = pen, Geometry = new LineGeometry(p1, p2) });

    /// <summary>
    /// Records the text through the text machinery and grafts the result onto the page: a
    /// translation-wrapped <see cref="GlyphRunDrawing"/> per shaped run, positioned exactly as
    /// DrawText would draw it.
    /// </summary>
    private static void RecordText(DrawingCollection children, FormattedText text, Point origin)
    {
        var recorded = new DrawingGroup();
        using (var ctx = recorded.Open())
        {
            ctx.DrawText(text, origin);
        }

        foreach (var child in recorded.Children)
        {
            children.Add(child);
        }
    }
}
