using System;
using System.Collections.Generic;
using System.Linq;
using KeplerGrid.Data;
using KeplerGrid.Export;

namespace KeplerGrid;

/// <summary>
/// The file-export surface: <see cref="ExportToCsv(System.IO.Stream)"/> and <see
/// cref="ExportToExcel(System.IO.Stream)"/> (with file-name overloads) write every view item —
/// grouped structure, details per <c>DetailDepth</c>, the stat row — through the pure
/// <see cref="ExportModelBuilder"/>; selection-based copying lives in the clipboard
/// (<see cref="KeplerGrid.Clipboard.cs"/>).
/// </summary>
public partial class KeplerGrid
{
    /// <summary>Assembles the pure export inputs from the grid's current state (the builder reads only these; the grid is never mutated).</summary>
    internal ExportInputs CreateExportInputs(GridExporterOptions options) => new(
        _view,
        Columns,
        StatCells.ToList(),
        MasterDetailLayout == MasterDetailLayoutMode.Flatten,
        _detailConfigurations.ToList(),
        DetailConfigurationSelector,
        CreateDetailView,
        options);

    /// <summary>Exports every view item as CSV (comma-separated, headers included; the options live on <see cref="Export.CsvExporter"/>).</summary>
    public void ExportToCsv(Stream stream) => new CsvExporter(this).Export(stream);

    /// <summary>Exports every view item as CSV to a file (UTF-8 with BOM; the options live on <see cref="Export.CsvExporter"/>).</summary>
    public void ExportToCsv(string fileName) => new CsvExporter(this).Export(fileName);

    /// <summary>Exports every view item as SpreadsheetML (Excel XML; the options live on <see cref="Export.ExcelExporter"/> — the stat row exports as real formulas by default).</summary>
    public void ExportToExcel(Stream stream) => new ExcelExporter(this).Export(stream);

    /// <summary>Exports every view item as SpreadsheetML to a file.</summary>
    public void ExportToExcel(string fileName) => new ExcelExporter(this).Export(fileName);
}
