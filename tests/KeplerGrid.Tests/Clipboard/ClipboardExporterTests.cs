using System.Linq;
using KeplerGrid.Clipboard;
using Xunit;

namespace KeplerGrid.Tests.Clipboard;

/// <summary>
/// The clipboard exporters, headless: CSV quoting and separators, the plain-text flavor, and
/// the HTML table in its CF_HTML envelope with consistent byte offsets.
/// </summary>
public class ClipboardExporterTests
{
    private static ClipboardExportSelection Selection(bool headers = true, IReadOnlyList<double>? widths = null) => new(
        new[] { "Name", "Note" },
        new[]
        {
            (IReadOnlyList<string?>)new[] { "Ada", "first" },
            (IReadOnlyList<string?>)new[] { "Grace, Admiral", "said \"hello\"\r\ntwice" },
            (IReadOnlyList<string?>)new[] { "Edsger <ed>", null },
        },
        widths);

    [Fact]
    public void Csv_quotes_cells_that_carry_the_separator_or_qualifier()
    {
        var payload = new CsvClipboardExporter().Export(Selection());

        // The quoted cell keeps its raw CRLF inside the qualifiers, so the payload is compared
        // whole rather than split.
        Assert.Equal("Name,Note\r\n"
            + "Ada,first\r\n"
            + "\"Grace, Admiral\",\"said \"\"hello\"\"\r\ntwice\"\r\n"
            + "Edsger <ed>,",
            payload);
    }

    [Fact]
    public void Csv_takes_the_separator_and_can_drop_the_header_row()
    {
        var exporter = new CsvClipboardExporter { Separator = ';', IncludeColumnHeaders = false };

        Assert.Equal("Ada;first\r\nGrace, Admiral;\"said \"\"hello\"\"\r\ntwice\"\r\nEdsger <ed>;",
            exporter.Export(Selection()));
    }

    [Fact]
    public void Unicode_text_is_plain_tab_separated()
    {
        var payload = new UnicodeTextClipboardExporter().Export(Selection());

        Assert.Equal("Name\tNote\r\nAda\tfirst\r\nGrace, Admiral\tsaid \"hello\"\r\ntwice\r\nEdsger <ed>\t",
            payload);
    }

    [Fact]
    public void Html_builds_a_table_with_escaped_cells()
    {
        var exporter = new HtmlClipboardExporter();
        var table = exporter.BuildTable(Selection(true));

        Assert.Contains("<table><thead><tr><th>Name</th><th>Note</th></tr></thead>", table);
        Assert.Contains("<td>Ada</td><td>first</td>", table);
        Assert.Contains("<td>Edsger &lt;ed&gt;</td>", table);
        Assert.DoesNotContain("<td>Edsger <ed>", table);
        Assert.DoesNotContain("<col ", table);   // no widths: no hints
    }

    [Fact]
    public void Html_carries_column_width_hints_when_the_layout_knows_them()
    {
        var table = new HtmlClipboardExporter().BuildTable(Selection(true, new[] { 90.0, 120.0 }));

        // Pixels convert to points at 3/4: 90px -> 67.5pt.
        Assert.Contains("<table><colgroup><col style=\"width:67.5pt\"><col style=\"width:90pt\"></colgroup>", table);
    }

    [Fact]
    public void Html_wraps_the_table_in_a_cf_html_envelope_with_consistent_offsets()
    {
        var payload = new HtmlClipboardExporter().Export(Selection());

        Assert.StartsWith("Version:0.9\r\nStartHTML:", payload);
        Assert.Contains("<!--StartFragment-->", payload);
        Assert.Contains("<!--EndFragment-->", payload);

        var startHtml = Parse(payload, "StartHTML");
        var endHtml = Parse(payload, "EndHTML");
        var startFragment = Parse(payload, "StartFragment");
        var endFragment = Parse(payload, "EndFragment");

        // The offsets are zero-padded to ten digits — CF_HTML readers parse them strictly.
        foreach (var field in new[] { "StartHTML", "EndHTML", "StartFragment", "EndFragment" })
        {
            var digits = payload.Substring(payload.IndexOf(field + ":") + field.Length + 1, 10);
            Assert.True(digits.All(char.IsDigit), $"{field} must be zero-padded, was '{digits}'");
        }

        // The offsets are byte offsets into the UTF-8 payload, and the fragment brackets the
        // table: StartFragment points just past the opening comment.
        Assert.Equal(startHtml + "<!--StartFragment-->".Length, startFragment);
        Assert.InRange(endFragment, startFragment, endHtml);
        Assert.Equal(endFragment + "<!--EndFragment-->\r\n</body>\r\n</html>".Length, endHtml);

        // The envelope's byte offsets really frame the fragment: decode the payload's bytes and
        // read back the table.
        var bytes = System.Text.Encoding.UTF8.GetBytes(payload);
        var fragmentText = System.Text.Encoding.UTF8.GetString(bytes, startFragment, endFragment - startFragment);
        Assert.StartsWith("<table>", fragmentText);
        Assert.EndsWith("</table>", fragmentText);
    }

    private static int Parse(string payload, string field)
    {
        var start = payload.IndexOf(field + ":");
        var digits = payload.Substring(start + field.Length + 1, 10);
        return int.Parse(digits);
    }
}
