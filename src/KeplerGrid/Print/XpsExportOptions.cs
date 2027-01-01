using System.IO.Compression;

namespace KeplerGrid.Print;

/// <summary>
/// Options for the XPS export. Page size, imageable area and page range live in
/// <see cref="PrintSettings"/> — this record carries what is export-specific.
/// </summary>
public sealed record XpsExportOptions
{
    /// <summary>The compression level of the package's zip entries. Default <see cref="CompressionLevel.Optimal"/>.</summary>
    public CompressionLevel Compression { get; init; } = CompressionLevel.Optimal;

    /// <summary>Called after each written page: 1-based <c>currentPage</c> of <c>totalPages</c>, ending at (page count, page count).</summary>
    public XpsExportProgressCallback? Progress { get; init; }
}

/// <summary>Progress callback for <see cref="XpsExportOptions"/>. Fires after each page lands in the package.</summary>
public delegate void XpsExportProgressCallback(int currentPage, int totalPages);
