using System;
using System.IO;

namespace KeplerGrid.Export;

/// <summary>
/// The abstract file exporter: exports EVERY view item (grouped structure included,
/// expansion state ignored) through the pure <see cref="ExportModelBuilder"/>; the concrete
/// exporters render the model. Selection-based copying lives in the clipboard. Options mirror
/// </summary>
public abstract class GridExporter
{
    private readonly KeplerGrid? _grid;

    /// <summary>Creates the exporter over the grid; a null grid supports pure model-rendering (tests) — only <see cref="BuildModel"/> then fails.</summary>
    protected GridExporter(KeplerGrid? grid)
    {
        _grid = grid;
    }

    /// <summary>The grid being exported.</summary>
    protected KeplerGrid? Grid => _grid;

    /// <summary>How many detail levels below the masters render; 0 exports the masters alone. Default 0.</summary>
    public int DetailDepth { get; set; }

    /// <summary>Whether the column-header row is emitted. Default true.</summary>
    public bool IncludeColumnHeaders { get; set; } = true;

    /// <summary>Whether detail rows re-emit their master's values in the master slots (nested mode). Default false.</summary>
    public bool RepeatParentData { get; set; }

    /// <summary>Whether the header row shows field names instead of column titles. Default false.</summary>
    public bool UseFieldNamesInHeader { get; set; }

    /// <summary>How many group levels emit their stat rows after the group. Default 0.</summary>
    public int StatFunctionDepth { get; set; }

    /// <summary>Whether the root stat row is emitted. Default true.</summary>
    public bool IncludeRootStatRow { get; set; } = true;

    /// <summary>The options as the builder consumes them.</summary>
    internal GridExporterOptions Options => new()
    {
        DetailDepth = DetailDepth,
        IncludeColumnHeaders = IncludeColumnHeaders,
        RepeatParentData = RepeatParentData,
        UseFieldNamesInHeader = UseFieldNamesInHeader,
        StatFunctionDepth = StatFunctionDepth,
        IncludeRootStatRow = IncludeRootStatRow,
    };

    /// <summary>Builds the export model (creating and disposing the detail child views it needs).</summary>
    protected ExportModel BuildModel()
    {
        if (_grid is null)
        {
            throw new InvalidOperationException("This exporter was created without a grid and cannot build a model; render a model instead.");
        }

        var builder = new ExportModelBuilder(_grid.CreateExportInputs(Options));
        try
        {
            return builder.Build();
        }
        finally
        {
            builder.Dispose();
        }
    }

    /// <summary>Exports to a file (created/truncated; the concrete exporter owns the encoding).</summary>
    public virtual void Export(string fileName)
    {
        using var stream = new FileStream(fileName, FileMode.Create, FileAccess.Write, FileShare.None);
        Export(stream);
    }

    /// <summary>Exports to a stream (the caller owns it).</summary>
    public abstract void Export(Stream stream);
}
