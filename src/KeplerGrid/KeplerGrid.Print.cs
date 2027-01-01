using System.IO;
using KeplerGrid.Print;

namespace KeplerGrid;

/// <summary>
/// The print surface: <see cref="ShowPrintPreview"/> opens the built-in preview (page
/// navigation, zoom, one/two-page, orientation, save-to-PDF); <see cref="PrintToPdf(Stream)"/>
/// writes the paginated pages straight to a PDF. The paginator itself is public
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
}
