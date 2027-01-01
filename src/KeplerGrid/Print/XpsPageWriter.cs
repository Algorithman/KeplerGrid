using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Xml;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;

namespace KeplerGrid.Print;

/// <summary>
/// Writes a paginator's pages as a vector XPS document: each page's drawing serializes into
/// FixedPage markup — paths and glyphs as vector primitives, fonts embedded as obfuscated
/// OpenType parts (§9.1.7.3) inside an OPC package. The paginator's page size, imageable area
/// and page range come from the paginator's <see cref="PrintSettings"/>; compression and
/// progress are per-export <see cref="XpsExportOptions"/>.
/// </summary>
public static class XpsPageWriter
{
    private const string XpsNamespace = "http://schemas.microsoft.com/xps/2005/06";
    private const string PackageRelationshipNamespace = "http://schemas.openxmlformats.org/package/2006/relationships";
    private const string ContentTypesNamespace = "http://schemas.openxmlformats.org/package/2006/content-types";
    private const string StartPartRelationship = "http://schemas.microsoft.com/xps/2005/06/fixedrepresentation";
    private const string RequiredResourceRelationship = "http://schemas.microsoft.com/xps/2005/06/required-resource";
    private const string XmlNamespace = "http://www.w3.org/XML/1998/namespace";
    private const string FixedDocumentSequencePath = "FixedDocumentSequence.fdseq";
    private const string FixedDocumentPath = "Documents/1/FixedDocument.fdoc";
    private const string FontDirectoryPath = "Documents/1/Resources/Fonts";
    private const string FontResourceDirectory = "Resources/Fonts";  // relative to a page part: "../Resources/Fonts/..."

    /// <summary>Writes the paginator's pages as an XPS document to a stream (the caller owns it). Routed through a temp file so the package lands in one seekable archive.</summary>
    public static void Write(Stream stream, KeplerGridPaginator paginator, XpsExportOptions? options = null)
    {
        var temp = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".xps");
        try
        {
            Write(temp, paginator, options);
            using var file = File.OpenRead(temp);
            file.CopyTo(stream);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    /// <summary>Writes the paginator's pages as an XPS file; <paramref name="options"/>'s progress callback fires once per page.</summary>
    public static void Write(string fileName, KeplerGridPaginator paginator, XpsExportOptions? options = null)
    {
        options ??= new XpsExportOptions();
        var pageCount = paginator.PageCount;
        var fonts = new FontRegistry(options.Compression);

        using (var file = File.Create(fileName))
        using (var zip = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: false))
        {
            WriteContentTypes(zip, options.Compression);
            WritePackageRelationships(zip, options.Compression);
            WriteDocumentSequence(zip, options.Compression);
            WriteFixedDocument(zip, pageCount, options.Compression);

            for (var i = 1; i <= pageCount; i++)
            {
                var page = paginator.GetPage(i);
                var (markup, usedFonts) = MarkupOf(page, fonts);

                // ZipArchive allows one open entry at a time: page markup is built into memory
                // first, the fonts it pulled in are written, then the page entry opens.
                fonts.WritePending(zip);
                WritePage(zip, markup, i, options.Compression);
                WritePageRelationships(zip, usedFonts, i, options.Compression);

                options.Progress?.Invoke(i, pageCount);
            }
        }
    }

    private static void WriteContentTypes(ZipArchive zip, CompressionLevel compression)
    {
        using var entry = zip.CreateEntry("[Content_Types].xml", compression).Open();
        using var writer = XmlWriter.Create(entry, Settings);
        writer.WriteStartElement("Types", ContentTypesNamespace);
        WriteDefaultType(writer, "rels", "application/vnd.openxmlformats-package.relationships+xml");
        WriteDefaultType(writer, "fdseq", "application/vnd.ms-package.xps-fixeddocumentsequence+xml");
        WriteDefaultType(writer, "fdoc", "application/vnd.ms-package.xps-fixeddocument+xml");
        WriteDefaultType(writer, "fpage", "application/vnd.ms-package.xps-fixedpage+xml");
        WriteDefaultType(writer, "odttf", "application/vnd.ms-package.obfuscated-opentype");
        writer.WriteEndElement();
    }

    private static void WriteDefaultType(XmlWriter writer, string extension, string contentType)
    {
        writer.WriteStartElement("Default", ContentTypesNamespace);
        writer.WriteAttributeString("Extension", extension);
        writer.WriteAttributeString("ContentType", contentType);
        writer.WriteEndElement();
    }

    private static void WritePackageRelationships(ZipArchive zip, CompressionLevel compression)
    {
        using var entry = zip.CreateEntry("_rels/.rels", compression).Open();
        using var writer = XmlWriter.Create(entry, Settings);
        writer.WriteStartElement("Relationships", PackageRelationshipNamespace);
        WriteRelationship(writer, "R0", StartPartRelationship, FixedDocumentSequencePath);
        writer.WriteEndElement();
    }

    private static void WriteDocumentSequence(ZipArchive zip, CompressionLevel compression)
    {
        using var entry = zip.CreateEntry(FixedDocumentSequencePath, compression).Open();
        using var writer = XmlWriter.Create(entry, Settings);
        writer.WriteStartElement("FixedDocumentSequence", XpsNamespace);
        writer.WriteStartElement("DocumentReference", XpsNamespace);
        writer.WriteAttributeString("Source", FixedDocumentPath);
        writer.WriteEndElement();
        writer.WriteEndElement();
    }

    private static void WriteFixedDocument(ZipArchive zip, int pageCount, CompressionLevel compression)
    {
        using var entry = zip.CreateEntry(FixedDocumentPath, compression).Open();
        using var writer = XmlWriter.Create(entry, Settings);
        writer.WriteStartElement("FixedDocument", XpsNamespace);
        for (var i = 1; i <= pageCount; i++)
        {
            writer.WriteStartElement("PageContent", XpsNamespace);
            writer.WriteAttributeString("Source", $"Pages/FixedPage_{i}.fpage");
            writer.WriteEndElement();
        }

        writer.WriteEndElement();
    }

    private static void WritePage(ZipArchive zip, string markup, int pageNumber, CompressionLevel compression)
    {
        using var entry = zip.CreateEntry($"Documents/1/Pages/FixedPage_{pageNumber}.fpage", compression).Open();
        using var writer = new StreamWriter(entry, new UTF8Encoding(false));
        writer.Write("<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n");
        writer.Write(markup);
    }

    private static void WritePageRelationships(ZipArchive zip, IReadOnlyList<FontEntry> fonts, int pageNumber, CompressionLevel compression)
    {
        using var entry = zip.CreateEntry($"Documents/1/Pages/_rels/FixedPage_{pageNumber}.fpage.rels", compression).Open();
        using var writer = XmlWriter.Create(entry, Settings);
        writer.WriteStartElement("Relationships", PackageRelationshipNamespace);
        for (var i = 0; i < fonts.Count; i++)
        {
            WriteRelationship(writer, $"R{i}", RequiredResourceRelationship, $"../{FontResourceDirectory}/{fonts[i].Name}");
        }

        writer.WriteEndElement();
    }

    private static void WriteRelationship(XmlWriter writer, string id, string type, string target)
    {
        writer.WriteStartElement("Relationship", PackageRelationshipNamespace);
        writer.WriteAttributeString("Id", id);
        writer.WriteAttributeString("Type", type);
        writer.WriteAttributeString("Target", target);
        writer.WriteEndElement();
    }

    private static XmlWriterSettings Settings => new()
    {
        Indent = true,
        IndentChars = "  ",
        Encoding = new UTF8Encoding(false),
    };

    // Page markup is built over a StringBuilder, whose char-based writer would otherwise emit a
    // utf-16 declaration; fragment conformance skips the declaration and WritePage spells the
    // real (utf-8) one itself.
    private static XmlWriterSettings PageSettings => new()
    {
        Indent = true,
        IndentChars = "  ",
        ConformanceLevel = ConformanceLevel.Fragment,
    };

    // ---------------------------------------------------------------- markup

    private static (string Markup, IReadOnlyList<FontEntry> Fonts) MarkupOf(GridPage page, FontRegistry fonts)
    {
        var used = new List<FontEntry>();
        var buffer = new StringBuilder();
        using (var writer = XmlWriter.Create(buffer, PageSettings))
        {
            writer.WriteStartElement("FixedPage", XpsNamespace);
            writer.WriteAttributeString("Width", Number(page.PageSize.Width));
            writer.WriteAttributeString("Height", Number(page.PageSize.Height));
            writer.WriteAttributeString("xml", "lang", XmlNamespace, "en-US");

            if (page.Page is DrawingGroup { Children: { } children })
            {
                foreach (var child in children)
                {
                    WriteDrawing(writer, child, fonts, used);
                }
            }
            else if (page.Page is not null)
            {
                WriteDrawing(writer, page.Page, fonts, used);
            }

            writer.WriteEndElement();
        }

        return (buffer.ToString(), used.Distinct().ToList());
    }

    private static void WriteDrawing(XmlWriter writer, Drawing? drawing, FontRegistry fonts, List<FontEntry> used)
    {
        switch (drawing)
        {
            case null:
                break;
            case DrawingGroup group:
                WriteGroup(writer, group, fonts, used);
                break;
            case GeometryDrawing geometry:
                WritePath(writer, geometry);
                break;
            case GlyphRunDrawing glyphRun:
                WriteGlyphs(writer, glyphRun, fonts, used);
                break;
            // ImageDrawing and other pixel-backed drawings have no vector counterpart here —
            // the print renderer produces groups, geometry and glyph runs only.
        }
    }

    private static void WriteGroup(XmlWriter writer, DrawingGroup group, FontRegistry fonts, List<FontEntry> used)
    {
        var matrix = group.Transform?.Value;
        var transformed = matrix is { } value && value != Matrix.Identity;
        if (!transformed && group.Opacity >= 1 && group.ClipGeometry is null)
        {
            foreach (var child in group.Children)
            {
                WriteDrawing(writer, child, fonts, used);
            }

            return;
        }

        // Canvas.RenderTransform/Opacity go to attributes; a clip needs a property element,
        // which must precede the content children (§9.3.4, example 9–4).
        writer.WriteStartElement("Canvas", XpsNamespace);
        if (transformed)
        {
            writer.WriteAttributeString("RenderTransform", MatrixMarkup(matrix!.Value));
        }

        if (group.Opacity < 1)
        {
            writer.WriteAttributeString("Opacity", Number(group.Opacity));
        }

        if (group.ClipGeometry is { } clip && GeometryMarkup(clip) is { } figures)
        {
            writer.WriteStartElement("Canvas.Clip");
            writer.WriteStartElement("PathGeometry", XpsNamespace);
            writer.WriteAttributeString("Figures", figures);
            if (clip is PathGeometry { FillRule: FillRule.EvenOdd })
            {
                writer.WriteAttributeString("FillRule", "EvenOdd");
            }

            writer.WriteEndElement();
            writer.WriteEndElement();
        }

        foreach (var child in group.Children)
        {
            WriteDrawing(writer, child, fonts, used);
        }

        writer.WriteEndElement();
    }

    private static void WritePath(XmlWriter writer, GeometryDrawing drawing)
    {
        if (drawing.Geometry is not { } geometry || GeometryMarkup(geometry) is not { } figures)
        {
            return;
        }

        writer.WriteStartElement("Path", XpsNamespace);
        // A non-zero fill rule is the default everywhere — only EvenOdd needs the element form.
        if (geometry is PathGeometry { FillRule: FillRule.EvenOdd })
        {
            writer.WriteStartElement("Path.Data");
            writer.WriteStartElement("PathGeometry", XpsNamespace);
            writer.WriteAttributeString("Figures", figures);
            writer.WriteAttributeString("FillRule", "EvenOdd");
            writer.WriteEndElement();
            writer.WriteEndElement();
        }
        else
        {
            writer.WriteAttributeString("Data", figures);
        }

        WriteBrush(writer, "Fill", "Path.Fill", drawing.Brush);
        WritePen(writer, drawing.Pen);
        writer.WriteEndElement();
    }

    private static void WriteGlyphs(XmlWriter writer, GlyphRunDrawing drawing, FontRegistry fonts, List<FontEntry> used)
    {
        var run = drawing.GlyphRun;
        if (run is null || run.GlyphInfos.Count == 0)
        {
            return;
        }

        var font = fonts.Register(run.GlyphTypeface, used);
        if (font is null)
        {
            return;
        }

        writer.WriteStartElement("Glyphs", XpsNamespace);
        writer.WriteAttributeString("OriginX", Number(run.BaselineOrigin.X));
        writer.WriteAttributeString("OriginY", Number(run.BaselineOrigin.Y));
        writer.WriteAttributeString("FontRenderingEmSize", Number(run.FontRenderingEmSize));
        writer.WriteAttributeString("FontUri", font.Uri);
        WriteTextBrush(writer, drawing.Foreground);
        if ((run.BiDiLevel & 1) != 0)
        {
            writer.WriteAttributeString("BidiLevel", run.BiDiLevel.ToString(CultureInfo.InvariantCulture));
        }

        if (SimulationMarkup(run.GlyphTypeface.FontSimulations) is { } simulation)
        {
            writer.WriteAttributeString("StyleSimulations", simulation);
        }

        var characters = UnicodeMarkup(run.Characters.Span);
        if (characters.Length > 0)
        {
            writer.WriteAttributeString("UnicodeString", characters);
        }

        var indices = IndicesMarkup(run);
        if (indices.Length > 0)
        {
            writer.WriteAttributeString("Indices", indices);
        }

        writer.WriteEndElement();
    }

    // ---------------------------------------------------------------- brushes + pens

    private static void WriteBrush(XmlWriter writer, string attributeName, string elementName, IBrush? brush)
    {
        switch (brush)
        {
            case null:
                break;
            case SolidColorBrush solid:
                writer.WriteAttributeString(attributeName, ColorMarkup(solid.Color));
                break;
            case LinearGradientBrush linear when linear.GradientStops.Count > 0:
                WriteLinearGradientBrush(writer, elementName, linear);
                break;
            case RadialGradientBrush radial when radial.GradientStops.Count > 0:
                WriteRadialGradientBrush(writer, elementName, radial);
                break;
            // Visual/image brushes (and empty gradients) have no counterpart here — skipped, like unsupported drawings.
        }
    }

    private static void WriteTextBrush(XmlWriter writer, IBrush? brush)
    {
        // Glyphs only takes a color fill: a gradient text brush degrades to its first stop's color.
        var color = brush switch
        {
            SolidColorBrush solid => solid.Color,
            GradientBrush { GradientStops.Count: > 0 } gradient => gradient.GradientStops[0].Color,
            _ => (Color?)null,
        };
        if (color is { })
        {
            writer.WriteAttributeString("Fill", ColorMarkup(color.Value));
        }
    }

    private static void WriteLinearGradientBrush(XmlWriter writer, string elementName, LinearGradientBrush linear)
    {
        writer.WriteStartElement(elementName);
        writer.WriteStartElement("LinearGradientBrush", XpsNamespace);
        WriteGradientCommon(writer, linear, IsRelative(linear.StartPoint) || IsRelative(linear.EndPoint));
        writer.WriteAttributeString("StartPoint", PointMarkup(linear.StartPoint.Point));
        writer.WriteAttributeString("EndPoint", PointMarkup(linear.EndPoint.Point));
        WriteGradientStops(writer, linear.GradientStops);
        writer.WriteEndElement();
        writer.WriteEndElement();
    }

    private static void WriteRadialGradientBrush(XmlWriter writer, string elementName, RadialGradientBrush radial)
    {
        writer.WriteStartElement(elementName);
        writer.WriteStartElement("RadialGradientBrush", XpsNamespace);
        WriteGradientCommon(writer, radial, IsRelative(radial.Center) || IsRelative(radial.GradientOrigin) ||
            IsRelative(radial.RadiusX) || IsRelative(radial.RadiusY));
        writer.WriteAttributeString("Center", PointMarkup(radial.Center.Point));
        writer.WriteAttributeString("RadiusX", Number(radial.RadiusX.Scalar));
        writer.WriteAttributeString("RadiusY", Number(radial.RadiusY.Scalar));
        writer.WriteAttributeString("GradientOrigin", PointMarkup(radial.GradientOrigin.Point));
        WriteGradientStops(writer, radial.GradientStops);
        writer.WriteEndElement();
        writer.WriteEndElement();
    }

    private static void WriteGradientCommon(XmlWriter writer, GradientBrush gradient, bool relative)
    {
        // XPS gradients default to absolute mapping; Avalonia's is relative to the bounding box.
        writer.WriteAttributeString("MappingMode", relative ? "RelativeToBoundingBox" : "Absolute");
        if (gradient.SpreadMethod != GradientSpreadMethod.Pad)
        {
            writer.WriteAttributeString("SpreadMethod", gradient.SpreadMethod.ToString());
        }

        if (gradient.Opacity < 1)
        {
            writer.WriteAttributeString("Opacity", Number(gradient.Opacity));
        }
    }

    private static void WriteGradientStops(XmlWriter writer, IReadOnlyList<GradientStop> stops)
    {
        foreach (var stop in stops)
        {
            writer.WriteStartElement("GradientStop", XpsNamespace);
            writer.WriteAttributeString("Color", ColorMarkup(stop.Color));
            writer.WriteAttributeString("Offset", Number(stop.Offset));
            writer.WriteEndElement();
        }
    }

    private static bool IsRelative(RelativePoint point) => point.Unit != RelativeUnit.Absolute;

    private static bool IsRelative(RelativeScalar scalar) => scalar.Unit != RelativeUnit.Absolute;

    private static void WritePen(XmlWriter writer, IPen? pen)
    {
        if (pen is null)
        {
            return;
        }

        WriteBrush(writer, "Stroke", "Path.Stroke", pen.Brush);
        writer.WriteAttributeString("StrokeThickness", Number(pen.Thickness));
        if (pen.LineCap != PenLineCap.Flat)
        {
            var cap = pen.LineCap switch
            {
                PenLineCap.Round => "Round",
                PenLineCap.Square => "Square",
                _ => "Flat",   // Butt closes to the same flat edge XPS's Flat cap draws
            };
            writer.WriteAttributeString("StrokeStartLineCap", cap);
            writer.WriteAttributeString("StrokeEndLineCap", cap);
        }

        if (pen.LineJoin != PenLineJoin.Miter)
        {
            writer.WriteAttributeString("StrokeLineJoin", pen.LineJoin.ToString());
        }

        if (pen.MiterLimit != 10)
        {
            writer.WriteAttributeString("StrokeMiterLimit", Number(pen.MiterLimit));
        }

        // Dash lengths are multiples of the stroke thickness in both Avalonia and XPS.
        if (pen.DashStyle is { } dash && dash.Dashes is { } dashes && dashes.Count > 0)
        {
            writer.WriteAttributeString("StrokeDashArray", string.Join(" ", dashes.Select(Number)));
            if (dash.Offset != 0)
            {
                writer.WriteAttributeString("StrokeDashOffset", Number(dash.Offset));
            }
        }
    }

    // ---------------------------------------------------------------- geometry

    private static string? GeometryMarkup(Geometry? geometry) => geometry switch
    {
        null => null,
        LineGeometry line => $"M {PointMarkup(line.StartPoint)} L {PointMarkup(line.EndPoint)}",
        RectangleGeometry rectangle => RectangleMarkup(rectangle),
        EllipseGeometry ellipse => EllipseMarkup(ellipse),
        PathGeometry path => FiguresMarkup(path),
        // CombinedGeometry / StreamGeometry (and the platform shapes the recording context
        // builds for its convenience helpers) expose no readable segments — they skip.
        _ => null,
    };

    private static string RectangleMarkup(RectangleGeometry rectangle)
    {
        var rect = rectangle.Rect;
        if (rectangle.RadiusX <= 0 || rectangle.RadiusY <= 0)
        {
            return
                $"M {PointMarkup(rect.TopLeft)} L {PointMarkup(rect.TopRight)} " +
                $"L {PointMarkup(rect.BottomRight)} L {PointMarkup(rect.BottomLeft)} Z";
        }

        var rx = Math.Min(rectangle.RadiusX, rect.Width / 2);
        var ry = Math.Min(rectangle.RadiusY, rect.Height / 2);
        string Corner(double x, double y) => $"A {Number(rx)},{Number(ry)} 0 0 1 {Number(x)},{Number(y)}";
        return
            $"M {Number(rect.Left + rx)},{Number(rect.Top)} H {Number(rect.Right - rx)} " +
            $"{Corner(rect.Right, rect.Top + ry)} V {Number(rect.Bottom - ry)} " +
            $"{Corner(rect.Right - rx, rect.Bottom)} H {Number(rect.Left + rx)} " +
            $"{Corner(rect.Left, rect.Bottom - ry)} V {Number(rect.Top + ry)} " +
            $"{Corner(rect.Left + rx, rect.Top)} Z";
    }

    private static string EllipseMarkup(EllipseGeometry ellipse)
    {
        var rx = Math.Max(0, ellipse.RadiusX);
        var ry = Math.Max(0, ellipse.RadiusY);
        var center = ellipse.Center;
        return
            $"M {Number(center.X - rx)},{Number(center.Y)} " +
            $"A {Number(rx)},{Number(ry)} 0 1 1 {Number(center.X + rx)},{Number(center.Y)} " +
            $"A {Number(rx)},{Number(ry)} 0 1 1 {Number(center.X - rx)},{Number(center.Y)} Z";
    }

    private static string FiguresMarkup(PathGeometry geometry)
    {
        var builder = new StringBuilder();
        if (geometry.Figures is not { } figures)
        {
            return string.Empty;
        }

        foreach (var figure in figures)
        {
            if (builder.Length > 0)
            {
                builder.Append(' ');
            }

            builder.Append("M ").Append(PointMarkup(figure.StartPoint));
            if (figure.Segments is not { } segments)
            {
                continue;
            }

            foreach (var segment in segments)
            {
                switch (segment)
                {
                    case LineSegment line:
                        builder.Append(" L ").Append(PointMarkup(line.Point));
                        break;
                    case PolyLineSegment polyline when polyline.Points is { }:
                        foreach (var point in polyline.Points)
                        {
                            builder.Append(" L ").Append(PointMarkup(point));
                        }

                        break;
                    case BezierSegment bezier:
                        builder.Append(" C ").Append(PointMarkup(bezier.Point1))
                            .Append(' ').Append(PointMarkup(bezier.Point2))
                            .Append(' ').Append(PointMarkup(bezier.Point3));
                        break;
                    case PolyBezierSegment bezier when bezier.Points is { }:
                        for (var i = 0; i + 2 < bezier.Points.Count; i += 3)
                        {
                            builder.Append(" C ").Append(PointMarkup(bezier.Points[i]))
                                .Append(' ').Append(PointMarkup(bezier.Points[i + 1]))
                                .Append(' ').Append(PointMarkup(bezier.Points[i + 2]));
                        }

                        break;
                    case QuadraticBezierSegment quadratic:
                        builder.Append(" Q ").Append(PointMarkup(quadratic.Point1))
                            .Append(' ').Append(PointMarkup(quadratic.Point2));
                        break;
                    case ArcSegment arc:
                        var sweep = arc.SweepDirection == SweepDirection.Clockwise ? 1 : 0;
                        builder.Append(" A ").Append(Number(arc.Size.Width)).Append(',').Append(Number(arc.Size.Height))
                            .Append(' ').Append(Number(arc.RotationAngle))
                            .Append(' ').Append(arc.IsLargeArc ? 1 : 0)
                            .Append(' ').Append(sweep)
                            .Append(' ').Append(PointMarkup(arc.Point));
                        break;
                }
            }

            if (figure.IsClosed)
            {
                builder.Append(" Z");
            }
        }

        return builder.ToString();
    }

    // ---------------------------------------------------------------- glyphs + indices

    /// <summary>
    /// Builds the Indices attribute: decimal glyph indices with advances in hundredths of an em,
    /// anchored at the unrounded origin of the subsequent glyph so rounding never accumulates
    /// (§12.1.3, M5.6). Glyphs that share a cluster start group under a "(codeUnits:glyphs)" mapping.
    /// </summary>
    private static string IndicesMarkup(GlyphRun run)
    {
        var glyphs = run.GlyphInfos;
        var em = run.FontRenderingEmSize;
        if (glyphs.Count == 0 || !double.IsFinite(em) || em <= 0)
        {
            return string.Empty;
        }

        // Right-to-left runs measure advances against the direction of advance; without a full
        // bidi layout pass the consumer maps the UnicodeString via the font's cmap instead.
        if ((run.BiDiLevel & 1) != 0)
        {
            return string.Empty;
        }

        var characters = run.Characters.Length > 0 ? run.Characters.Span : default(ReadOnlySpan<char>);
        var builder = new StringBuilder();
        var unroundedOrigin = 0.0;  // exact pen origin after each glyph, in DIPs
        var writtenSum = 0L;        // sum of the advances written so far, in hundredths of an em

        var i = 0;
        while (i < glyphs.Count)
        {
            var clusterStart = glyphs[i].GlyphCluster;
            var groupEnd = i + 1;
            while (groupEnd < glyphs.Count && glyphs[groupEnd].GlyphCluster == clusterStart)
            {
                groupEnd++;
            }

            var glyphCount = groupEnd - i;
            var codeUnitCount = 1;
            if (clusterStart >= 0 && clusterStart < characters.Length)
            {
                var next = groupEnd < glyphs.Count && glyphs[groupEnd].GlyphCluster > clusterStart
                    ? glyphs[groupEnd].GlyphCluster
                    : characters.Length;
                codeUnitCount = Math.Max(1, next - clusterStart);
            }

            if (glyphCount > 1 || codeUnitCount > 1)
            {
                builder.Append('(').Append(codeUnitCount).Append(':').Append(glyphCount).Append(')');
            }

            for (var g = i; g < groupEnd; g++)
            {
                unroundedOrigin += glyphs[g].GlyphAdvance;
                var advance = Math.Max(0, (long)Math.Round(unroundedOrigin / em * 100.0) - writtenSum);
                writtenSum += advance;

                builder.Append(glyphs[g].GlyphIndex.ToString(CultureInfo.InvariantCulture))
                    .Append(',').Append(advance.ToString(CultureInfo.InvariantCulture));
                if (glyphs[g].GlyphOffset is { } offset &&
                    (Math.Abs(offset.X) > double.Epsilon || Math.Abs(offset.Y) > double.Epsilon))
                {
                    builder.Append(',').Append(Number(offset.X / em * 100.0))
                        .Append(',').Append(Number(-offset.Y / em * 100.0));
                }

                builder.Append(';');
            }

            i = groupEnd;
        }

        return builder.ToString(0, builder.Length - 1);  // the trailing separator
    }

    private static string UnicodeMarkup(ReadOnlySpan<char> characters)
    {
        if (characters.IsEmpty)
        {
            return string.Empty;
        }

        // A leading open brace is escaped with a "{}" prefix (§12.1.4, M5.7); the rest is standard XML escaping.
        return characters[0] == '{' ? "{}" + characters.ToString() : characters.ToString();
    }

    private static string? SimulationMarkup(FontSimulations simulations)
    {
        if ((simulations & FontSimulations.Bold) != 0)
        {
            return (simulations & FontSimulations.Oblique) != 0 ? "BoldItalicSimulation" : "BoldSimulation";
        }

        return (simulations & FontSimulations.Oblique) != 0 ? "ItalicSimulation" : null;
    }

    // ---------------------------------------------------------------- fonts

    private sealed record FontEntry(string Name, string Uri, byte[] Bytes);

    /// <summary>Embeds the document's fonts once: obfuscated OpenType parts named after a fresh GUID, written lazily as pages pull them in.</summary>
    private sealed class FontRegistry(CompressionLevel compression)
    {
        private readonly Dictionary<GlyphTypeface, FontEntry?> _fonts = new();
        private readonly Queue<FontEntry> _pending = new();

        public FontEntry? Register(GlyphTypeface typeface, List<FontEntry> used)
        {
            if (!_fonts.TryGetValue(typeface, out var entry))
            {
                entry = CreateEntry(typeface);
                _fonts[typeface] = entry;   // misses are cached too, so a failing face never retries per glyph run
                if (entry is not null)
                {
                    _pending.Enqueue(entry);
                }
            }

            if (entry is not null)
            {
                used.Add(entry);
            }

            return entry;
        }

        public void WritePending(ZipArchive zip)
        {
            while (_pending.TryDequeue(out var entry))
            {
                using var stream = zip.CreateEntry($"{FontDirectoryPath}/{entry.Name}", compression).Open();
                stream.Write(entry.Bytes, 0, entry.Bytes.Length);
            }
        }

        private FontEntry? CreateEntry(GlyphTypeface typeface)
        {
            // The stream is the face the viewer must shape against — without it there is nothing to embed.
            if (!typeface.PlatformTypeface.TryGetStream(out var stream))
            {
                return null;
            }

            byte[] bytes;
            using (stream)
            using (var memory = new MemoryStream())
            {
                stream.CopyTo(memory);
                bytes = memory.ToArray();
            }

            // Restricted-license fonts (fsType & 0x0002) must not be embedded (§9.1.7, table 9–7, M2.42).
            if (IsRestrictedLicense(bytes))
            {
                return null;
            }

            var guid = Guid.NewGuid();
            Obfuscate(bytes, guid);
            var name = $"{guid}.odttf";
            return new FontEntry(name, $"/{FontDirectoryPath}/{name}", bytes);
        }
    }

    /// <summary>
    /// Obfuscates the first 32 bytes in place (§9.1.7.3): XOR with the 16 bytes the part name's
    /// GUID segment spells, reversed — the same array a consumer derives from the name, so the
    /// operation is symmetric.
    /// </summary>
    internal static void Obfuscate(byte[] font, Guid guid)
    {
        var hex = guid.ToString("N");  // the part-name order: B03..B00, B11, B10, B21, B20, B30..B37
        Span<byte> key = stackalloc byte[16];
        for (var i = 0; i < 16; i++)
        {
            key[i] = byte.Parse(hex.AsSpan(30 - i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        }

        for (var i = 0; i < 32 && i < font.Length; i++)
        {
            font[i] ^= key[i % 16];
        }
    }

    /// <summary>Reads the OS/2 table's fsType from a raw OpenType file (TTF, TTC or CFF); a malformed file fails open — embedding proceeds.</summary>
    private static bool IsRestrictedLicense(byte[] font)
    {
        var tableDirectory = 0;
        if (font.Length >= 12 && ReadUint(font, 0) == 0x74746366u)  // 'ttcf': the directory hides behind the collection header
        {
            tableDirectory = (int)ReadUint(font, 12);
        }

        if (font.Length < tableDirectory + 6)
        {
            return false;
        }

        var numTables = ReadUshort(font, tableDirectory + 4);
        for (var i = 0; i < numTables; i++)
        {
            var record = tableDirectory + 12 + i * 16;
            if (record + 16 > font.Length)
            {
                return false;
            }

            if (font[record] == 'O' && font[record + 1] == 'S' && font[record + 2] == '/' && font[record + 3] == '2')
            {
                var offset = (int)ReadUint(font, record + 8);
                return offset + 80 <= font.Length && (ReadUshort(font, offset + 78) & 0x0002) != 0;
            }
        }

        return false;
    }

    private static uint ReadUint(byte[] font, int offset) =>
        (uint)((font[offset] << 24) | (font[offset + 1] << 16) | (font[offset + 2] << 8) | font[offset + 3]);

    private static uint ReadUshort(byte[] font, int offset) =>
        (uint)((font[offset] << 8) | font[offset + 1]);

    // ---------------------------------------------------------------- primitives

    private static string PointMarkup(Point point) => $"{Number(point.X)},{Number(point.Y)}";

    private static string ColorMarkup(Color color) =>
        $"#{color.A:X2}{color.R:X2}{color.G:X2}{color.B:X2}";

    private static string MatrixMarkup(Matrix matrix) =>
        $"{Number(matrix.M11)},{Number(matrix.M12)},{Number(matrix.M21)},{Number(matrix.M22)},{Number(matrix.M31)},{Number(matrix.M32)}";

    private static string Number(double value) =>
        double.IsFinite(value) ? value.ToString("0.####", CultureInfo.InvariantCulture) : "0";
}
