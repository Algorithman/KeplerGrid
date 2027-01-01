using System.IO;
using KeplerGrid.Print;

namespace KeplerGrid;

/// <summary>
/// The print surface: <see cref="ShowPrintPreview"/> opens the built-in preview (page
/// navigation, zoom, one/two-page, orientation, save-to-PDF); <see cref="PrintToPdf(Stream)"/>
/// writes the paginated pages straight to a PDF; <see cref="ExportToXps(Stream)"/> writes them
/// as a vector XPS document. The paginator itself is public
/// (<see cref="Print.KeplerGridPaginator"/>) — custom pipelines consume its page drawings.
/// </summary>
public partial class KeplerGrid
{
    /// <summary>Opens the built-in print preview for the grid (owned by no window; pass an owner for a modal dialog).</summary>
    public void ShowPrintPreview(PrintSettings? settings = null) =>
        new PrintPreviewWindow(this, settings).Show();

    /// <summary>Writes every view item, paginated per <paramref name="settings"/>, as a PDF document.</summary>
    public void PrintToPdf(Stream stream, PrintSettings? settings = null) =>
        PdfPageWriter.Write(stream, new KeplerGridPaginator(this, settings));

    /// <summary>Writes the paginated pages as a PDF file.</summary>
    public void PrintToPdf(string fileName, PrintSettings? settings = null) =>
        PdfPageWriter.Write(fileName, new KeplerGridPaginator(this, settings));

    /// <summary>Writes every view item, paginated per <paramref name="settings"/>, as a vector XPS document (page size, imageable area and page range live in the settings; compression and progress in <paramref name="options"/>).</summary>
    public void ExportToXps(Stream stream, PrintSettings? settings = null, XpsExportOptions? options = null) =>
        XpsPageWriter.Write(stream, new KeplerGridPaginator(this, settings), options);

    /// <summary>Writes the paginated pages as a vector XPS file.</summary>
    public void ExportToXps(string fileName, PrintSettings? settings = null, XpsExportOptions? options = null) =>
        XpsPageWriter.Write(fileName, new KeplerGridPaginator(this, settings), options);
}
