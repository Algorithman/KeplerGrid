using System;
using System.IO;
using System.Text;
using System.Xml;
using KeplerGrid.Data;

namespace KeplerGrid.Export;

/// <summary>
/// The Excel file exporter: SpreadsheetML 2003 — a single worksheet of inline typed cells
/// (numbers, dates, booleans, strings, multiline strings as CDATA under a wrap-text style),
/// group-header rows, freeze panes over the header row and the grid's fixed columns, and the
/// stat row exported as real Excel formulas (R1C1-relative) by default — computed values are
/// the fallback for functions Excel has no formula for.
/// </summary>
public class ExcelExporter : GridExporter
{
    /// <summary>Whether the stat row exports as real Excel formulas (R1C1-relative, recomputed by Excel). Default true — the roadmap headline; computed values are the fallback for unmapped functions.</summary>
    public bool ExportStatFunctionsAsFormulas { get; set; } = true;

    /// <summary>How many columns stay frozen left of the vertical split (frozen with the header row). Default 0.</summary>
    public int FixedColumnCount { get; set; }

    /// <summary>Excel formulas accept at most 255 arguments.</summary>
    private const int FormulaParameterCap = 30;

    /// <summary>Creates the exporter over the grid.</summary>
    public ExcelExporter(KeplerGrid? grid) : base(grid)
    {
    }

    /// <summary>Exports to a file: UTF-8 with BOM (SpreadsheetML declares encoding, but Excel still sniffs).</summary>
    public override void Export(string fileName)
    {
        using var writer = new StreamWriter(fileName, append: false, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        RenderDocument(writer, BuildModel());
        writer.Flush();
    }

    /// <summary>Exports to a stream: UTF-8 without BOM (the XML declaration carries the encoding).</summary>
    public override void Export(Stream stream)
    {
        using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), leaveOpen: true);
        RenderDocument(writer, BuildModel());
        writer.Flush();
    }

    private void RenderDocument(TextWriter writer, ExportModel model)
    {
        using var xml = XmlWriter.Create(writer, new XmlWriterSettings { Indent = true, CloseOutput = false });
        WriteDocument(xml, model);
        xml.Flush();
    }

    /// <summary>The document rendering, exposed for pure payload tests.</summary>
    internal string RenderToString(ExportModel model)
    {
        using var stringWriter = new StringWriter();
        RenderDocument(stringWriter, model);
        return stringWriter.ToString();
    }

    private void WriteDocument(XmlWriter writer, ExportModel model)
    {
        writer.WriteStartDocument();
        writer.WriteProcessingInstruction("mso-application", "progid=\"Excel.Sheet\"");
        writer.WriteStartElement("ss", "Workbook", "urn:schemas-microsoft-com:office:spreadsheet");
        writer.WriteAttributeString("xmlns", "o", null, "urn:schemas-microsoft-com:office:office");
        writer.WriteAttributeString("xmlns", "x", null, "urn:schemas-microsoft-com:office:excel");
        writer.WriteAttributeString("xmlns", "ss", null, "urn:schemas-microsoft-com:office:spreadsheet");
        writer.WriteAttributeString("xmlns", "html", null, "http://www.w3.org/TR/REC-html40");

        WriteStyles(writer);
        writer.WriteStartElement("ss", "Worksheet", "urn:schemas-microsoft-com:office:spreadsheet");
        writer.WriteAttributeString("ss", "Name", "urn:schemas-microsoft-com:office:spreadsheet", "Sheet1");
        writer.WriteStartElement("ss", "Table", "urn:schemas-microsoft-com:office:spreadsheet");

        foreach (var row in model.Rows)
        {
            switch (row)
            {
                case ExportHeaderRow header:
                    WriteValuesRow(writer, header.Columns.Select(c => (object?)c.Title).ToList(), styleId: null, isFirstDataRow: false);
                    break;
                case ExportGroupHeaderRow group:
                    WriteGroupHeaderRow(writer, group);
                    break;
                case ExportDataRow data:
                    WriteDataRow(writer, data);
                    break;
                case ExportStatRow stat:
                    WriteStatRow(writer, stat, model);
                    break;
            }
        }

        writer.WriteEndElement();   // Table
        WriteFreezePanes(writer, model);
        writer.WriteEndElement();   // Worksheet
        writer.WriteEndElement();   // Workbook
        writer.WriteEndDocument();
    }

    private void WriteStyles(XmlWriter writer)
    {
        writer.WriteStartElement("ss", "Styles", "urn:schemas-microsoft-com:office:spreadsheet");
        writer.WriteStartElement("ss", "Style", "urn:schemas-microsoft-com:office:spreadsheet");
        writer.WriteAttributeString("ss", "ID", "urn:schemas-microsoft-com:office:spreadsheet", "kgDateTime");
        writer.WriteStartElement("ss", "NumberFormat", "urn:schemas-microsoft-com:office:spreadsheet");
        writer.WriteAttributeString("ss", "Format", "urn:schemas-microsoft-com:office:spreadsheet", "General Date");
        writer.WriteEndElement();
        writer.WriteEndElement();

        writer.WriteStartElement("ss", "Style", "urn:schemas-microsoft-com:office:spreadsheet");
        writer.WriteAttributeString("ss", "ID", "urn:schemas-microsoft-com:office:spreadsheet", "kgMultiLine");
        writer.WriteStartElement("ss", "Alignment", "urn:schemas-microsoft-com:office:spreadsheet");
        writer.WriteAttributeString("ss", "WrapText", "urn:schemas-microsoft-com:office:spreadsheet", "1");
        writer.WriteEndElement();
        writer.WriteEndElement();

        writer.WriteEndElement();   // Styles
    }

    private void WriteGroupHeaderRow(XmlWriter writer, ExportGroupHeaderRow group)
    {
        var format = group.ItemCount == 1 ? "{0}: {1} ({2} item)" : "{0}: {1} ({2} items)";
        var text = string.Format(System.Globalization.CultureInfo.CurrentCulture, format, group.Title, group.DisplayKey ?? string.Empty, group.ItemCount);
        writer.WriteStartElement("ss", "Row", "urn:schemas-microsoft-com:office:spreadsheet");
        WriteCell(writer, text, styleId: null, cdata: false);
        writer.WriteEndElement();   // Row
    }

    private void WriteDataRow(XmlWriter writer, ExportDataRow data)
    {
        writer.WriteStartElement("ss", "Row", "urn:schemas-microsoft-com:office:spreadsheet");
        var previousSlot = -1;
        for (var slot = 0; slot < data.Values.Count; slot++)
        {
            var value = data.Values[slot];
            if (value is null)
            {
                continue;   // empty cells are omitted entirely; ss:Index appears only at gaps
            }

            WriteCell(writer, value, styleId: value is DateTime ? "kgDateTime" : null, cdata: value is string s && s.Contains(Environment.NewLine), slot: slot, previousSlot: previousSlot);
            previousSlot = slot;
        }

        writer.WriteEndElement();   // Row
    }

    private void WriteValuesRow(XmlWriter writer, System.Collections.Generic.IReadOnlyList<object?> values, string? styleId, bool isFirstDataRow)
    {
        writer.WriteStartElement("ss", "Row", "urn:schemas-microsoft-com:office:spreadsheet");
        var previousSlot = -1;
        for (var slot = 0; slot < values.Count; slot++)
        {
            var value = values[slot];
            if (value is null)
            {
                continue;
            }

            WriteCell(writer, value, styleId, cdata: value is string s && s.Contains(Environment.NewLine), slot: slot, previousSlot: previousSlot);
            previousSlot = slot;
        }

        writer.WriteEndElement();   // Row
    }

    private void WriteCell(XmlWriter writer, object value, string? styleId, bool cdata, int slot = -1, int previousSlot = -1)
    {
        writer.WriteStartElement("ss", "Cell", "urn:schemas-microsoft-com:office:spreadsheet");
        if (slot >= 0 && slot != previousSlot + 1)
        {
            writer.WriteAttributeString("ss", "Index", "urn:schemas-microsoft-com:office:spreadsheet", (slot + 1).ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        if (styleId is not null)
        {
            writer.WriteAttributeString("ss", "StyleID", "urn:schemas-microsoft-com:office:spreadsheet", styleId);
        }

        WriteData(writer, value, cdata);
        writer.WriteEndElement();   // Cell
    }

    /// <summary>Typed inline data: numbers, dates (SpreadsheetML is 1900-based — earlier dates drop the cell content silently), booleans, strings (CDATA when multiline), errors.</summary>
    private void WriteData(XmlWriter writer, object value, bool cdata)
    {
        writer.WriteStartElement("ss", "Data", "urn:schemas-microsoft-com:office:spreadsheet");
        var type = "String";

        switch (value)
        {
            case DateTime dateTime when dateTime < new DateTime(1900, 1, 1):
                writer.WriteEndElement();   // an empty Cell: SpreadsheetML dates start at 1900
                return;
            case DateTime dateTime:
                type = "DateTime";
                writer.WriteAttributeString("ss", "Type", "urn:schemas-microsoft-com:office:spreadsheet", type);
                writer.WriteString(dateTime.ToString("yyyy'-'MM'-'dd'T'HH':'mm':'ss'.'FFFFFFF", System.Globalization.CultureInfo.InvariantCulture));
                writer.WriteEndElement();
                return;
            case bool flag:
                type = "Boolean";
                writer.WriteAttributeString("ss", "Type", "urn:schemas-microsoft-com:office:spreadsheet", type);
                writer.WriteString(flag ? "1" : "0");
                writer.WriteEndElement();
                return;
            case sbyte or byte or short or ushort or int or uint or long or ulong or float or double or decimal:
                type = "Number";
                writer.WriteAttributeString("ss", "Type", "urn:schemas-microsoft-com:office:spreadsheet", type);
                writer.WriteString(Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture));
                writer.WriteEndElement();
                return;
            case string text when cdata:
                writer.WriteAttributeString("ss", "Type", "urn:schemas-microsoft-com:office:spreadsheet", type);
                writer.WriteCData(text);
                writer.WriteEndElement();
                return;
            case string text:
                writer.WriteAttributeString("ss", "Type", "urn:schemas-microsoft-com:office:spreadsheet", type);
                writer.WriteString(text);
                writer.WriteEndElement();
                return;
            default:
                writer.WriteAttributeString("ss", "Type", "urn:schemas-microsoft-com:office:spreadsheet", type);
                writer.WriteString(value.ToString() ?? string.Empty);
                writer.WriteEndElement();
                return;
        }
    }

    private void WriteStatRow(XmlWriter writer, ExportStatRow stat, ExportModel model)
    {
        var statRowIndex = model.Rows.IndexOf(stat);
        var columns = model.Columns;
        writer.WriteStartElement("ss", "Row", "urn:schemas-microsoft-com:office:spreadsheet");
        var previousSlot = -1;
        foreach (var cell in stat.Cells)
        {
            var formula = ExportStatFunctionsAsFormulas ? FormulaFor(cell, statRowIndex, columns) : null;
            writer.WriteStartElement("ss", "Cell", "urn:schemas-microsoft-com:office:spreadsheet");
            if (cell.Slot != previousSlot + 1)
            {
                writer.WriteAttributeString("ss", "Index", "urn:schemas-microsoft-com:office:spreadsheet", (cell.Slot + 1).ToString(System.Globalization.CultureInfo.InvariantCulture));
            }

            if (formula is not null)
            {
                writer.WriteAttributeString("ss", "Formula", "urn:schemas-microsoft-com:office:spreadsheet", formula);
                writer.WriteStartElement("ss", "Data", "urn:schemas-microsoft-com:office:spreadsheet");
                writer.WriteAttributeString("ss", "Type", "urn:schemas-microsoft-com:office:spreadsheet", "String");
                writer.WriteEndElement();
            }
            else
            {
                writer.WriteStartElement("ss", "Data", "urn:schemas-microsoft-com:office:spreadsheet");
                writer.WriteAttributeString("ss", "Type", "urn:schemas-microsoft-com:office:spreadsheet", "String");
                writer.WriteString(cell.FormattedValue ?? string.Empty);
                writer.WriteEndElement();
            }

            writer.WriteEndElement();   // Cell
            previousSlot = cell.Slot;
        }

        writer.WriteEndElement();   // Row
    }

    /// <summary>
    /// The cell's real Excel formula: R1C1-relative ranges over the stat's source rows, one
    /// parameter per function property (its column offset from the stat cell's own column —
    /// whose two-parameter formulas reference the wrong column). A function without a mapping
    /// falls back to its computed value; more than 30 disjoint ranges  collapse into the
    /// first..last span (Excel's parameter limit).
    /// </summary>
    private static string? FormulaFor(ExportStatCell cell, int statRowIndex, IReadOnlyList<ExportColumn> columns)
    {
        var name = FormulaNameOf(cell.Function);
        if (name is null || cell.Function.Properties.Count == 0)
        {
            return null;   // an unmapped or property-less function (the bare Count) exports its computed value
        }

        var ranges = MergeRanges(cell.RowRanges);
        if (ranges.Count > FormulaParameterCap)
        {
            ranges = [(ranges[0].From, ranges[^1].To)];
        }

        var parameters = new List<string>();
        foreach (var property in cell.Function.Properties)
        {
            var offset = ColumnOffsetOf(columns, property, cell.Slot);
            var references = ranges.Select(range => RangeReference(statRowIndex, range, offset));
            parameters.Add(string.Join(",", references));
        }

        return "=" + string.Format(System.Globalization.CultureInfo.InvariantCulture, name, parameters.Count > 0 ? parameters.ToArray() : [string.Empty]);
    }

    private static string RangeReference(int currentRow, (int From, int To) range, int columnOffset)
    {
        var column = columnOffset == 0 ? "C" : $"C[{columnOffset}]";
        return range.From == range.To
            ? $"R[-{currentRow - range.From}]{column}"
            : $"R[-{currentRow - range.From}]{column}:R[-{currentRow - range.To}]{column}";
    }

    private static string? FormulaNameOf(StatFunction function) => function.Name switch
    {
        "Sum" => "SUM({0})",
        "Average" => "AVERAGE({0})",
        "Count" => "COUNTA({0})",
        "Minimum" => "MIN({0})",
        "Maximum" => "MAX({0})",
        "Median" => "MEDIAN({0})",
        "Mode" => "MODE({0})",
        "StandardDeviation" => function.IsSample ? "STDEV({0})" : "STDEVP({0})",
        "Variance" => function.IsSample ? "VAR({0})" : "VARP({0})",
        "GeometricMean" => "GEOMEAN({0})",
        "HarmonicMean" => "HARMEAN({0})",
        "RootMeanSquare" => "SQRT(SUMSQ({0})/COUNT({0}))",
        "CorrelationCoefficient" => "CORREL({0},{1})",
        "Covariance" => "COVAR({0},{1})",
        _ => null,   // an unmapped function falls back to its computed value
    };

    /// <summary>A parameter property's column offset from the stat cell's own column (by reference, else field name); 0 when unplaceable.</summary>
    private static int ColumnOffsetOf(IReadOnlyList<ExportColumn> columns, ItemProperty property, int statSlot)
    {
        for (var i = 0; i < columns.Count; i++)
        {
            var column = columns[i];
            if (ReferenceEquals(column.ItemProperty, property)
                || string.Equals(column.FieldName, property.Name, StringComparison.OrdinalIgnoreCase))
            {
                return column.Slot - statSlot;
            }
        }

        return 0;
    }

    /// <summary>Sorts and merges touching or overlapping ranges; the sheet rows a scope emitted, in emission order, collapse into their contiguous spans.</summary>
    private static List<(int From, int To)> MergeRanges(IReadOnlyList<(int From, int To)> ranges)
    {
        var sorted = ranges.OrderBy(r => r.From).ToList();
        var merged = new List<(int From, int To)>();
        foreach (var (from, to) in sorted)
        {
            if (merged.Count > 0 && from <= merged[^1].To + 1)
            {
                merged[^1] = (merged[^1].From, Math.Max(merged[^1].To, to));
            }
            else
            {
                merged.Add((from, to));
            }
        }

        return merged;
    }

    private void WriteFreezePanes(XmlWriter writer, ExportModel model)
    {
        var freezeRows = IncludeColumnHeaders ? 1 : 0;
        var freezeColumns = FixedColumnCount;
        if (freezeRows == 0 && freezeColumns == 0)
        {
            return;
        }

        writer.WriteStartElement("x", "WorksheetOptions", "urn:schemas-microsoft-com:office:excel");
        writer.WriteStartElement("x", "FreezePanes", "urn:schemas-microsoft-com:office:excel");
        writer.WriteStartElement("x", "FrozenNoSplit", "urn:schemas-microsoft-com:office:excel");
        writer.WriteEndElement();
        if (freezeRows > 0)
        {
            writer.WriteElementString("x", "SplitHorizontal", "urn:schemas-microsoft-com:office:excel", freezeRows.ToString(System.Globalization.CultureInfo.InvariantCulture));
            writer.WriteElementString("x", "TopRowBottomPane", "urn:schemas-microsoft-com:office:excel", freezeRows.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        if (freezeColumns > 0)
        {
            writer.WriteElementString("x", "SplitVertical", "urn:schemas-microsoft-com:office:excel", freezeColumns.ToString(System.Globalization.CultureInfo.InvariantCulture));
            writer.WriteElementString("x", "LeftColumnRightPane", "urn:schemas-microsoft-com:office:excel", freezeColumns.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        var activePane = freezeRows > 0 && freezeColumns > 0 ? 0 : freezeRows > 0 ? 1 : 2;
        writer.WriteElementString("x", "ActivePane", "urn:schemas-microsoft-com:office:excel", activePane.ToString(System.Globalization.CultureInfo.InvariantCulture));
        writer.WriteEndElement();   // WorksheetOptions — FreezePanes
        writer.WriteEndElement();   // WorksheetOptions
    }
}
