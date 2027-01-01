using System.Globalization;
using System.Text;
using KeplerGrid;
using KeplerGrid.Data;
using KeplerGrid.Export;
using Xunit;

namespace KeplerGrid.Tests.Export;

/// <summary>
/// Exact payloads from hand-built models (the clipboard exporter test pattern): CSV quoting is
/// intentionally stricter than the clipboard's — strings always qualified, the qualifier
/// doubled inside, non-strings qualified only when their text contains the separator or
/// whitespace. The Excel tests assert structure through XDocument and the formula strings
/// exactly.
/// </summary>
public class CsvExporterTests
{
    private static readonly CsvExporter Csv = new(grid: null);
    private static readonly ExcelExporter Excel = new(grid: null);

    private static List<ExportColumn> NameAgeColumns() =>
    [
        new("Name", "Name", null, null, 0, 0),
        new("Age", "Age", null, null, 1, 1),
    ];

    private static ExportModel NameAgeModel()
    {
        var model = new ExportModel { Columns = NameAgeColumns() };
        model.Rows.Add(new ExportHeaderRow(model.Columns));
        model.Rows.Add(new ExportDataRow(0, null, null, new object?[] { "Ada", 30 }, null));
        model.Rows.Add(new ExportDataRow(0, null, null, new object?[] { "de Ville, Bob", 40.5 }, null));
        return model;
    }

    // ---- CSV --------------------------------------------------------------------------------------

    [Fact]
    public void The_default_payload_qualifies_strings_and_leaves_numbers_plain()
    {
        var exporter = new CsvExporter(null);
        exporter.FormatSettings.Culture = CultureInfo.InvariantCulture;
        var csv = exporter.RenderToString(NameAgeModel());
        Assert.Equal("\"Name\",\"Age\"" + Environment.NewLine + "\"Ada\",30" + Environment.NewLine + "\"de Ville, Bob\",40.5" + Environment.NewLine, csv);
    }

    [Fact]
    public void Strings_embedded_with_the_qualifier_double_it()
    {
        var model = new ExportModel { Columns = [new("Text", "Text", null, null, 0, 0)] };
        model.Rows.Add(new ExportDataRow(0, null, null, new object?[] { "say \"hi\"" }, null));

        Assert.Contains("\"say \"\"hi\"\"\"", Csv.RenderToString(model), StringComparison.Ordinal);
    }

    [Fact]
    public void Options_change_separator_qualifier_and_newline()
    {
        var exporter = new CsvExporter(null);
        exporter.FormatSettings.Separator = ';';
        exporter.FormatSettings.TextQualifier = '\'';
        exporter.FormatSettings.NewLine = "\n";

        var csv = exporter.RenderToString(NameAgeModel());
        Assert.Contains("'Name';'Age'\n", csv, StringComparison.Ordinal);
        Assert.DoesNotContain("\r\n", csv, StringComparison.Ordinal);
    }

    [Fact]
    public void The_qualifier_can_be_disabled()
    {
        var exporter = new CsvExporter(null);
        exporter.FormatSettings.TextQualifier = '\0';

        var csv = exporter.RenderToString(NameAgeModel());
        Assert.Contains("de Ville, Bob", csv, StringComparison.Ordinal);
        Assert.DoesNotContain("\"", csv, StringComparison.Ordinal);
    }

    [Fact]
    public void Group_headers_and_stat_rows_do_not_export()
    {
        var model = NameAgeModel();
        model.Rows.Add(new ExportGroupHeaderRow(0, "Name", "Ada", 1));
        var age = ItemProperty.Unbound("Age", typeof(int));
        model.Rows.Add(new ExportStatRow(0, [new ExportStatCell(1, Stats.Sum(age), "70.5", [(1, 2)])]));

        var csv = Csv.RenderToString(model);
        Assert.Equal(3, csv.Split(Environment.NewLine).Length - 1);   // three rows exactly
        Assert.DoesNotContain("70.5", csv, StringComparison.Ordinal);
    }

    [Fact]
    public void Date_and_number_formats_apply_with_the_explicit_culture()
    {
        var model = new ExportModel
        {
            Columns =
            [
                new("When", "When", null, null, 0, 0),
                new("Value", "Value", null, null, 1, 1),
            ],
        };
        model.Rows.Add(new ExportDataRow(0, null, null, new object?[] { new DateTime(2026, 12, 31), 1234.5 }, null));

        var exporter = new CsvExporter(null);
        exporter.FormatSettings.Culture = CultureInfo.GetCultureInfo("de-DE");
        exporter.FormatSettings.DateTimeFormat = "dd.MM.yyyy";
        exporter.FormatSettings.FloatingPointFormat = "N2";

        var csv = exporter.RenderToString(model);
        Assert.Contains("31.12.2026", csv, StringComparison.Ordinal);
        Assert.Contains("1.234,50", csv, StringComparison.Ordinal);   // N2 grouping under de-DE; qualified (the decimal comma IS the separator)
    }

    // ---- Excel --------------------------------------------------------------------------------------

    [Fact]
    public void The_excel_document_carries_typed_cells_and_a_single_worksheet()
    {
        var xml = Excel.RenderToString(NameAgeModel());
        var doc = System.Xml.Linq.XDocument.Parse(xml);
        var ns = doc.Root!.Name.Namespace;
        Assert.Equal("Workbook", doc.Root.Name.LocalName);
        Assert.Single(doc.Descendants(ns + "Worksheet"));
        var numbers = doc.Descendants(ns + "Data").Where(d => (string?)d.Attribute(ns + "Type") == "Number").ToList();
        Assert.Equal(2, numbers.Count);
        Assert.Equal("30", numbers[0].Value);
        Assert.Equal("40.5", numbers[1].Value);   // the invariant decimal point inside the file
    }

    [Fact]
    public void Datetime_cells_get_the_date_style_and_booleans_the_one_zero()
    {
        var model = new ExportModel
        {
            Columns =
            [
                new("When", "When", null, null, 0, 0),
                new("On", "On", null, null, 1, 1),
            ],
        };
        model.Rows.Add(new ExportDataRow(0, null, null, new object?[] { new DateTime(2026, 12, 31, 12, 0, 0), true }, null));

        var doc = System.Xml.Linq.XDocument.Parse(Excel.RenderToString(model));
        var ns = doc.Root!.Name.Namespace;
        var styled = doc.Descendants(ns + "Cell").Where(c => c.Attribute(ns + "StyleID") is not null).ToList();
        Assert.Single(styled);   // only the DateTime cell carries a style
        Assert.Equal("kgDateTime", (string?)styled[0].Attribute(ns + "StyleID"));
        Assert.Equal("1", doc.Descendants(ns + "Data").Single(d => (string?)d.Attribute(ns + "Type") == "Boolean").Value);
    }

    [Fact]
    public void A_gap_between_cells_gets_ss_index()
    {
        var model = new ExportModel { Columns = [new("A", "A", null, null, 0, 0), new("B", "B", null, null, 1, 1), new("C", "C", null, null, 2, 2)] };
        model.Rows.Add(new ExportDataRow(0, null, null, new object?[] { "x", null, "y" }, null));   // B empty: C's cell needs the gap marker

        var doc = System.Xml.Linq.XDocument.Parse(Excel.RenderToString(model));
        var ns = doc.Root!.Name.Namespace;
        var indexed = doc.Descendants(ns + "Cell").Where(c => c.Attribute(ns + "Index") is not null).ToList();
        Assert.Single(indexed);
        Assert.Equal("3", (string?)indexed[0].Attribute(ns + "Index"));   // 1-based: the third slot
    }

    [Fact]
    public void The_stat_row_exports_a_real_formula_with_r1c1_ranges()
    {
        var model = new ExportModel { Columns = NameAgeColumns() };
        var age = ItemProperty.Unbound("Age", typeof(int));
        model.Rows.Add(new ExportHeaderRow(model.Columns));   // sheet row 0
        model.Rows.Add(new ExportDataRow(0, null, null, new object?[] { "Ada", 30 }, null));   // sheet row 1
        model.Rows.Add(new ExportDataRow(0, null, null, new object?[] { "Bob", 40 }, null));   // sheet row 2
        model.Rows.Add(new ExportStatRow(0, [new ExportStatCell(1, Stats.Sum(age), "70", [(1, 2)])]));   // sheet row 3

        var xml = Excel.RenderToString(model);
        var doc = System.Xml.Linq.XDocument.Parse(xml);
        var ns = doc.Root!.Name.Namespace;
        var formula = (string?)doc.Descendants(ns + "Cell").Single(c => c.Attribute(ns + "Formula") is not null).Attribute(ns + "Formula");
        Assert.Equal("=SUM(R[-2]C:R[-1]C)", formula);
    }

    [Fact]
    public void Two_property_stats_reference_their_own_columns_with_offsets()
    {
        var model = new ExportModel();
        var x = ItemProperty.Unbound("X", typeof(double));
        var y = ItemProperty.Unbound("Y", typeof(double));
        model.Columns =
        [
            new("X", "X", x, null, 0, 0),
            new("Y", "Y", y, null, 1, 1),
        ];
        model.Rows.Add(new ExportHeaderRow(model.Columns));   // sheet row 0
        model.Rows.Add(new ExportDataRow(0, null, null, new object?[] { 1d, 2d }, null));   // sheet row 1
        model.Rows.Add(new ExportDataRow(0, null, null, new object?[] { 3d, 4d }, null));   // sheet row 2
        model.Rows.Add(new ExportStatRow(0, [new ExportStatCell(0, Stats.CorrelationCoefficient(x, y), "1", [(1, 2)])]));   // sheet row 3: the stat sits under X

        var doc = System.Xml.Linq.XDocument.Parse(Excel.RenderToString(model));
        var ns = doc.Root!.Name.Namespace;
        var formula = (string?)doc.Descendants(ns + "Cell").Single(c => c.Attribute(ns + "Formula") is not null).Attribute(ns + "Formula");
        Assert.Equal("=CORREL(R[-2]C:R[-1]C,R[-2]C[1]:R[-1]C[1])", formula);   // the second parameter reads its OWN column
    }

    [Fact]
    public void Standard_deviation_follows_the_sample_flag()
    {
        var age = ItemProperty.Unbound("Age", typeof(int));
        var model = new ExportModel { Columns = [new("Age", "Age", age, null, 0, 0)] };
        model.Rows.Add(new ExportStatRow(0, [new ExportStatCell(0, Stats.StandardDeviation(age, sample: true), "1", [(1, 2)])]));

        Assert.Contains("STDEV(", Excel.RenderToString(model), StringComparison.Ordinal);

        var populationModel = new ExportModel { Columns = [new("Age", "Age", age, null, 0, 0)] };
        populationModel.Rows.Add(new ExportStatRow(0, [new ExportStatCell(0, Stats.StandardDeviation(age, sample: false), "1", [(1, 2)])]));

        Assert.Contains("STDEVP(", Excel.RenderToString(populationModel), StringComparison.Ordinal);
    }

    [Fact]
    public void More_than_thirty_merged_ranges_collapse_into_one_span()
    {
        var age = ItemProperty.Unbound("Age", typeof(int));
        var model = new ExportModel { Columns = [new("Age", "Age", age, null, 0, 0)] };
        var ranges = new List<(int From, int To)>();
        for (var i = 1; i <= 70; i += 2)
        {
            ranges.Add((i, i));   // 35 single member rows interleaved with non-member rows
            model.Rows.Add(new ExportDataRow(0, null, null, new object?[] { i }, null));
            model.Rows.Add(new ExportDataRow(1, null, null, new object?[] { null }, null));
        }

        model.Rows.Add(new ExportStatRow(0, [new ExportStatCell(0, Stats.Sum(age), "?", ranges)]));

        var doc = System.Xml.Linq.XDocument.Parse(Excel.RenderToString(model));
        var ns = doc.Root!.Name.Namespace;
        var formula = (string?)doc.Descendants(ns + "Cell").Single(c => c.Attribute(ns + "Formula") is not null).Attribute(ns + "Formula");
        Assert.Equal("=SUM(R[-69]C:R[-1]C)", formula);   // 35 ranges exceed the 30-parameter cap: the first..last span, gaps included
    }

    [Fact]
    public void Multiline_strings_render_as_cdata_under_the_wrap_style()
    {
        var model = new ExportModel { Columns = [new("Text", "Text", null, null, 0, 0)] };
        model.Rows.Add(new ExportDataRow(0, null, null, new object?[] { "line1" + Environment.NewLine + "line2" }, null));

        var xml = Excel.RenderToString(model);
        Assert.Contains("<![CDATA[", xml, StringComparison.Ordinal);
        Assert.Contains("kgMultiLine", xml, StringComparison.Ordinal);
    }

    [Fact]
    public void Pre_1900_dates_render_an_empty_cell_like_the_reference()
    {
        var model = new ExportModel { Columns = [new("When", "When", null, null, 0, 0)] };
        model.Rows.Add(new ExportDataRow(0, null, null, new object?[] { new DateTime(1899, 6, 1) }, null));

        var doc = System.Xml.Linq.XDocument.Parse(Excel.RenderToString(model));
        var ns = doc.Root!.Name.Namespace;
        Assert.DoesNotContain(doc.Descendants(ns + "Data"), d => (string?)d.Attribute(ns + "Type") == "DateTime");
    }
}
