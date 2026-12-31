using System.Globalization;
using System.Text;

namespace KeplerGrid.Clipboard;

/// <summary>
/// The selection as an exporter sees it: the columns' titles and the selected rows as display
/// text — the same projection the cells show, so foreign-key columns copy their display values.
/// <see cref="ColumnWidths"/> optionally carries the columns' laid-out widths in pixels; the
/// HTML exporter turns them into column hints, because Excel sizes pasted tables' columns from
/// the HTML and without a hint applies its default width with wrap-text on.
/// </summary>
public sealed class ClipboardExportSelection(
    IReadOnlyList<string> columnTitles,
    IReadOnlyList<IReadOnlyList<string?>> rows,
    IReadOnlyList<double>? columnWidths = null)
{
    /// <summary>The titles of the copied columns, in display order.</summary>
    public IReadOnlyList<string> ColumnTitles { get; } = columnTitles;

    /// <summary>The copied rows, one list of display texts per row.</summary>
    public IReadOnlyList<IReadOnlyList<string?>> Rows { get; } = rows;

    /// <summary>The columns' widths in pixels, when the grid's layout knows them.</summary>
    public IReadOnlyList<double>? ColumnWidths { get; } = columnWidths;
}

/// <summary>
/// Writes the selection into one clipboard format's payload. The grid seeds one exporter per
/// format; replacing an entry in the grid's <c>ClipboardExporters</c> changes what that format
/// carries.
/// </summary>
public abstract class ClipboardExporter
{
    /// <summary>Whether the first payload row carries the columns' titles.</summary>
    public bool IncludeColumnHeaders { get; set; } = true;

    /// <summary>Turns the selection into the format's payload.</summary>
    public abstract string Export(ClipboardExportSelection selection);

    /// <summary>Joins every row with <paramref name="writeRow"/> and the rows with CRLF.</summary>
    protected static string JoinRows(ClipboardExportSelection selection, bool includeHeaders, Func<IReadOnlyList<string?>, string> writeRow)
    {
        var writer = new StringWriter();
        var first = true;
        if (includeHeaders)
        {
            writer.Write(writeRow(selection.ColumnTitles));
            first = false;
        }

        foreach (var row in selection.Rows)
        {
            if (!first)
            {
                writer.Write("\r\n");
            }

            writer.Write(writeRow(row));
            first = false;
        }

        return writer.ToString();
    }
}

/// <summary>CSV with configurable separator and text qualifier: cells carrying the separator, a qualifier or a line break are wrapped and their qualifiers doubled.</summary>
public class CsvClipboardExporter : ClipboardExporter
{
    public char Separator { get; set; } = ',';

    public char TextQualifier { get; set; } = '"';

    public override string Export(ClipboardExportSelection selection) =>
        JoinRows(selection, IncludeColumnHeaders, row => string.Join(Separator.ToString(), row.Select(cell => Quote(cell))));

    private string Quote(string? cell)
    {
        cell ??= string.Empty;
        var needsQuotes = cell.Contains(Separator)
            || (TextQualifier != '\0' && cell.Contains(TextQualifier))
            || cell.Contains('\r')
            || cell.Contains('\n');
        if (!needsQuotes)
        {
            return cell;
        }

        return TextQualifier + cell.Replace(TextQualifier.ToString(), TextQualifier.ToString() + TextQualifier) + TextQualifier;
    }
}

/// <summary>Plain text for pasting into editors: cells joined with tabs, rows with CRLF, nothing quoted or escaped.</summary>
public class UnicodeTextClipboardExporter : ClipboardExporter
{
    public char Separator { get; set; } = '\t';

    public override string Export(ClipboardExportSelection selection) =>
        JoinRows(selection, IncludeColumnHeaders, row => string.Join(Separator.ToString(), row.Select(cell => cell ?? string.Empty)));
}

/// <summary>
/// An HTML table, wrapped in the CF_HTML clipboard envelope the Windows clipboard expects:
/// byte-offset headers ("Version", "StartHTML", "StartFragment", …) around the fragment.
/// </summary>
public class HtmlClipboardExporter : ClipboardExporter
{
    private const string HeaderLines =
        "Version:0.9\r\n" +
        "StartHTML:";

    public override string Export(ClipboardExportSelection selection)
    {
        var table = BuildTable(selection);

        // CF_HTML: ten zero-padded byte offsets. The header's own byte length is constant, so
        // the offsets compute against it and then write into it.
        const string fragmentOpen = "<!--StartFragment-->";
        const string fragmentClose = "<!--EndFragment-->";
        const string tail = "\r\n</body>\r\n</html>";
        const string htmlOpen = "<html><body>\r\n";

        var startHtml =
            "Version:0.9\r\n".Length +
            "StartHTML:".Length + 10 + "\r\n".Length +
            "EndHTML:".Length + 10 + "\r\n".Length +
            "StartFragment:".Length + 10 + "\r\n".Length +
            "EndFragment:".Length + 10 + "\r\n".Length +
            htmlOpen.Length;

        var startFragment = startHtml + fragmentOpen.Length;
        var endFragment = startFragment + Encoding.UTF8.GetByteCount(table);
        var endHtml = endFragment + fragmentClose.Length + tail.Length;

        return "Version:0.9\r\n"
            + "StartHTML:" + Digits(startHtml) + "\r\n"
            + "EndHTML:" + Digits(endHtml) + "\r\n"
            + "StartFragment:" + Digits(startFragment) + "\r\n"
            + "EndFragment:" + Digits(endFragment) + "\r\n"
            + htmlOpen
            + fragmentOpen
            + table
            + fragmentClose
            + tail;
    }

    /// <summary>The offsets are ten zero-padded digits — CF_HTML readers parse them strictly.</summary>
    private static string Digits(int value) => value.ToString("D10");

    /// <summary>The table markup, exposed for tests.</summary>
    internal string BuildTable(ClipboardExportSelection selection)
    {
        var writer = new StringWriter();
        writer.Write("<table>");
        if (selection.ColumnWidths is { } widths)
        {
            // Explicit widths (in points: 96 dpi pixels times 3/4) so Excel sizes the pasted
            // columns as the grid shows them instead of its default with wrap-text on. The
            // decimal point is invariant — the HTML consumer's culture is not ours.
            writer.Write("<colgroup>");
            foreach (var width in widths)
            {
                writer.Write("<col style=\"width:" + (width * 0.75).ToString("0.##", CultureInfo.InvariantCulture) + "pt\">");
            }

            writer.Write("</colgroup>");
        }

        if (IncludeColumnHeaders)
        {
            writer.Write("<thead><tr>");
            foreach (var title in selection.ColumnTitles)
            {
                writer.Write($"<th>{Escape(title)}</th>");
            }

            writer.Write("</tr></thead>");
        }

        writer.Write("<tbody>");
        foreach (var row in selection.Rows)
        {
            writer.Write("<tr>");
            foreach (var cell in row)
            {
                writer.Write($"<td>{Escape(cell ?? string.Empty)}</td>");
            }

            writer.Write("</tr>");
        }

        writer.Write("</tbody></table>");
        return writer.ToString();
    }

    private static string Escape(string text) => text
        .Replace("&", "&amp;")
        .Replace("<", "&lt;")
        .Replace(">", "&gt;");
}
