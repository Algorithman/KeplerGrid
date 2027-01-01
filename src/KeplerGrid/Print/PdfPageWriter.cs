using System.IO;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using KeplerGrid.Print;
using SkiaSharp;

namespace KeplerGrid.Print;

/// <summary>
/// Writes a paginator's pages as a PDF: each page's drawing rasterizes at the configured DPI
/// into a bitmap that lands on a Skia PDF page. Rasterized pages are the v1 handoff — vector
/// text in PDFs needs a DrawingContext-over-SKCanvas bridge (deferred; the XPS writer's
/// markup serializer is the vector path for now).
/// </summary>
public static class PdfPageWriter
{
    /// <summary>The rasterization DPI for PDF pages. Default 150 (crisp print quality).</summary>
    public const double DefaultDpi = 150;

    /// <summary>Writes the paginator's pages as a PDF to a stream (the caller owns it). Routed through a temp file: SKDocument's stream constructor needs the disposeManaged knob this SkiaSharp build doesn't expose.</summary>
    public static void Write(Stream stream, KeplerGridPaginator paginator, double dpi = DefaultDpi)
    {
        var temp = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".pdf");
        try
        {
            Write(temp, paginator, dpi);
            using var file = File.OpenRead(temp);
            file.CopyTo(stream);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    /// <summary>Writes the paginator's pages as a PDF file.</summary>
    public static void Write(string fileName, KeplerGridPaginator paginator, double dpi = DefaultDpi)
    {
        using var document = SKDocument.CreatePdf(fileName);
        foreach (var page in paginator.GetAllPages())
        {
            WritePage(document, page, dpi);
        }

        document.Close();
    }

    private static void WritePage(SKDocument document, GridPage page, double dpi)
    {
        var scale = dpi / 96;
        var pixelSize = new PixelSize(
            Math.Max(1, (int)Math.Ceiling(page.PageSize.Width * scale)),
            Math.Max(1, (int)Math.Ceiling(page.PageSize.Height * scale)));

        using (var bitmap = new RenderTargetBitmap(pixelSize, new Vector(dpi, dpi)))
        {
            using (var ctx = bitmap.CreateDrawingContext())
            {
                ctx.FillRectangle(Brushes.White, new Rect(page.PageSize));
                ctx.DrawImage(new Avalonia.Media.DrawingImage { Drawing = page.Page }, new Rect(page.PageSize));
            }

            var pointSize = new SKSize((float)page.PageSize.Width * 72f / 96f, (float)page.PageSize.Height * 72f / 96f);
            using var canvas = document.BeginPage(pointSize.Width, pointSize.Height);
            using var png = new MemoryStream();
            bitmap.Save(png, new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
            using var decoded = SKBitmap.Decode(png.ToArray());
            if (decoded is not null)
            {
                using var image = SKImage.FromBitmap(decoded);
                canvas.DrawImage(image, SKRect.Create(0, 0, pointSize.Width, pointSize.Height));
            }
        }

        document.EndPage();
    }
}
