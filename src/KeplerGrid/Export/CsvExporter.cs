using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace KeplerGrid.Export;

/// <summary>
/// Settings shaping CSV text: <see cref="Culture"/> (null → the machine's current culture —
/// display parity with the grid; the deviation from invariant default is deliberate),
/// and the date/number format strings (applied only when non-empty; floating-point format wins
/// for double/decimal/float).
/// </summary>
public record FormatSettings
{
    /// <summary>The culture values format with; null formats with the current culture.</summary>
    public CultureInfo? Culture { get; set; }

    /// <summary>The standard date-time format string for date values; null leaves the default text.</summary>
    public string? DateTimeFormat { get; set; }

    /// <summary>The standard numeric format string for integer values; null leaves the default text.</summary>
    public string? NumericFormat { get; set; }

    /// <summary>The standard numeric format string for floating-point values; takes precedence over <see cref="NumericFormat"/>. Null leaves the default text.</summary>
    public string? FloatingPointFormat { get; set; }

    /// <summary>The culture a value formats with: <see cref="Culture"/> or the current culture.</summary>
    internal CultureInfo CultureOrCurrent => Culture ?? CultureInfo.CurrentCulture;
}

/// <summary>CSV-specific settings.</summary>
public sealed record CsvFormatSettings : FormatSettings
{
    /// <summary>The field separator. Default ','.</summary>
    public char Separator { get; set; } = ',';

    /// <summary>The text qualifier wrapping strings; doubled inside quoted values. '\0' disables quoting entirely. Default '"'.</summary>
    public char TextQualifier { get; set; } = '"';

    /// <summary>The row separator. Default the platform's newline.</summary>
    public string NewLine { get; set; } = Environment.NewLine;
}

/// <summary>
/// The CSV file exporter. Strings are always qualified (the qualifier doubled inside) —
/// intentionally stricter than the clipboard CSV, which qualifies conditionally; non-string
/// values are qualified only when their text contains the separator or whitespace. Group
/// headers and stat rows do not export; detail fields land at their slots
/// (appended in nested mode, master-mapped in flattened mode). UTF-8: a BOM for the file-name
/// overload, none for the stream overload.
/// </summary>
public class CsvExporter : GridExporter
{
    /// <summary>The CSV text settings.</summary>
    public CsvFormatSettings FormatSettings { get; private set; } = new();

    /// <summary>Creates the exporter over the grid.</summary>
    public CsvExporter(KeplerGrid? grid) : base(grid)
    {
    }

    /// <summary>The row rendering, exposed for pure payload tests.</summary>
    internal string RenderToString(ExportModel model)
    {
        using var stringWriter = new StringWriter();
        RenderRows(stringWriter, model);
        return stringWriter.ToString();
    }

    /// <summary>Exports to a file: UTF-8 with BOM (Excel sniffs the encoding; without it non-ASCII text mojibakes).</summary>
    public override void Export(string fileName)
    {
        using var writer = new StreamWriter(fileName, append: false, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        RenderRows(writer, BuildModel());
        writer.Flush();
    }

    /// <summary>Exports to a stream: UTF-8 without BOM (the caller owns the stream's encoding contract).</summary>
    public override void Export(Stream stream)
    {
        using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), leaveOpen: true);
        RenderRows(writer, BuildModel());
        writer.Flush();
    }

    /// <summary>The model rendering: headers plus data rows; group headers and stat rows do not export.</summary>
    internal void RenderRows(TextWriter writer, ExportModel model)
    {
        foreach (var row in model.Rows)
        {
            switch (row)
            {
                case ExportHeaderRow header:
                    if (IncludeColumnHeaders)
                    {
                        WriteRow(writer, header.Columns.Select(c => (object?)c.Title));
                    }

                    break;
                case ExportDataRow data:
                    WriteRow(writer, data.Values);
                    break;
            }
        }
    }

    private void WriteRow(TextWriter writer, IEnumerable<object?> fields)
    {
        var first = true;
        foreach (var field in fields)
        {
            if (!first)
            {
                writer.Write(FormatSettings.Separator);
            }

            first = false;
            writer.Write(FormatCsvCell(field));
        }

        writer.Write(FormatSettings.NewLine);
    }

    /// <summary>Formats one cell: strings always qualified, others only when their text needs it.</summary>
    private string FormatCsvCell(object? value)
    {
        var text = value switch
        {
            null => string.Empty,
            string s => s,
            DateTime dateTime => FormatSettings.DateTimeFormat is { } format
                ? dateTime.ToString(format, FormatSettings.CultureOrCurrent)
                : dateTime.ToString(FormatSettings.CultureOrCurrent),
            IFormattable formattable when IsFloatingPoint(value) && FormatSettings.FloatingPointFormat is { } format =>
                formattable.ToString(format, FormatSettings.CultureOrCurrent),
            IFormattable formattable when FormatSettings.NumericFormat is { } format =>
                formattable.ToString(format, FormatSettings.CultureOrCurrent),
            IFormattable formattable => formattable.ToString(null, FormatSettings.CultureOrCurrent),
            _ => value.ToString() ?? string.Empty,
        };

        return Quote(text, isText: value is string or null);
    }

    private static bool IsFloatingPoint(object value) =>
        value is double or float or decimal;

    private string Quote(string text, bool isText)
    {
        var qualifier = FormatSettings.TextQualifier;
        if (qualifier == '\0')
        {
            return text;   // quoting disabled entirely
        }

        if (isText)
        {
            return qualifier + text.Replace(qualifier.ToString(), qualifier.ToString() + qualifier.ToString()) + qualifier;
        }

        return text.Contains(FormatSettings.Separator) || text.Any(char.IsWhiteSpace)
            ? qualifier + text.Replace(qualifier.ToString(), qualifier.ToString() + qualifier.ToString()) + qualifier
            : text;
    }
}
