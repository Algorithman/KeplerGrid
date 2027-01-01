using System.Collections.ObjectModel;
using System.IO;
using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using KeplerGrid.Print;
using Xunit;

namespace KeplerGrid.Tests.Avalonia;

/// <summary>
/// The XPS export end-to-end over a hosted grid: the package is real OPC (content types,
/// start-part relationship, a FixedPage part per page), the page markup carries the page size,
/// vector paths and shaped text, and embedded fonts de-obfuscate with the part name's GUID
/// (§9.1.7.3).
/// </summary>
public class XpsTests
{
    public sealed class Person
    {
        public string Name { get; set; } = "";
        public int Age { get; set; }
    }

    private const string GlyphSpec = @"(?:\(\d+:\d+\))?\d+(?:,\d+(?:,[-+0-9.eE]+,[-+0-9.eE]+)?)?";

    private static (KeplerGrid Grid, Window Window) Host(int people = 60)
    {
        var grid = new KeplerGrid();
        grid.Columns.Add(new Column { FieldName = "Name", Width = new GridLength(120) });
        grid.Columns.Add(new Column { FieldName = "Age", Width = new GridLength(80) });
        var items = new ObservableCollection<Person>(
            System.Linq.Enumerable.Range(1, people).Select(i => new Person { Name = $"Person {i}", Age = 20 + i % 50 }));
        grid.ItemsSource = items;
        var window = new Window { Width = 460, Height = 320, Content = grid };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (grid, window);
    }

    private static ZipArchive Export(int people, PrintSettings? settings = null, XpsExportOptions? options = null)
    {
        var (grid, _) = Host(people);
        using var stream = new MemoryStream();
        grid.ExportToXps(stream, settings, options);
        return new ZipArchive(new MemoryStream(stream.ToArray()), ZipArchiveMode.Read);
    }

    private static XName Xps(string name) => XName.Get(name, "http://schemas.microsoft.com/xps/2005/06");

    [AvaloniaFact]
    public void ExportToXps_writes_an_opc_package_with_a_part_per_page()
    {
        var (grid, _) = Host(people: 60);
        var paginator = new KeplerGridPaginator(grid, new PrintSettings { PageSize = new Size(600, 300) });
        using var stream = new MemoryStream();
        grid.ExportToXps(stream, paginator.Settings);

        using var zip = new ZipArchive(new MemoryStream(stream.ToArray()), ZipArchiveMode.Read);
        var names = zip.Entries.Select(e => e.FullName).ToArray();

        Assert.Equal("[Content_Types].xml", names[0]);
        Assert.Contains("_rels/.rels", names);
        Assert.Contains("FixedDocumentSequence.fdseq", names);
        Assert.Contains("Documents/1/FixedDocument.fdoc", names);
        Assert.Equal(paginator.PageCount,
            names.Count(n => Regex.IsMatch(n, @"^Documents/1/Pages/FixedPage_\d+\.fpage$")));

        // The declared content types cover the parts the package ships.
        var types = XElement.Load(zip.Entries.First(e => e.FullName == "[Content_Types].xml").Open());
        var declared = types.Elements(XName.Get("Default", "http://schemas.openxmlformats.org/package/2006/content-types"))
            .ToDictionary(e => (string)e.Attribute("Extension")!, e => (string)e.Attribute("ContentType")!);
        Assert.Equal("application/vnd.ms-package.xps-fixedpage+xml", declared["fpage"]);
        Assert.Equal("application/vnd.ms-package.obfuscated-opentype", declared["odttf"]);
    }

    [AvaloniaFact]
    public void The_fixed_page_carries_the_page_size_vector_paths_and_shaped_text()
    {
        var settings = new PrintSettings { PageSize = new Size(600, 300), Title = "People" };
        using var zip = Export(people: 10, settings);
        var page = XElement.Load(zip.Entries.First(e => e.FullName == "Documents/1/Pages/FixedPage_1.fpage").Open());

        Assert.Equal("600", page.Attribute("Width")!.Value);
        Assert.Equal("300", page.Attribute("Height")!.Value);

        var paths = page.Descendants(Xps("Path")).ToList();
        var glyphs = page.Descendants(Xps("Glyphs")).ToList();
        Assert.True(paths.Count > 5);   // page background, header band, gridlines
        Assert.True(glyphs.Count > 5);  // header, every cell, the footer band
        Assert.All(paths, p => Assert.NotEmpty((string)p.Attribute("Data")!));
        Assert.All(glyphs, g => Assert.Matches($"{GlyphSpec}(?:;{GlyphSpec})*", (string)g.Attribute("Indices")!));

        // The footer prints the title and the page marker; the header band prints the column titles.
        var text = string.Concat(glyphs.Select(g => (string?)g.Attribute("UnicodeString") ?? ""));
        Assert.Contains("People", text);
        Assert.Contains("Page 1 of", text);
        Assert.Contains("Name", text);
    }

    [AvaloniaFact]
    public void The_embedded_font_deobfuscates_with_the_part_name_guid()
    {
        using var zip = Export(people: 5);
        var fonts = zip.Entries.Where(e => e.FullName.StartsWith("Documents/1/Resources/Fonts/")).ToArray();

        Assert.NotEmpty(fonts);
        foreach (var font in fonts)
        {
            var guid = Guid.Parse(Path.GetFileNameWithoutExtension(font.FullName));
            using var reader = new BinaryReader(font.Open());
            var bytes = reader.ReadBytes((int)font.Length);

            // The same XOR the writer applied — symmetric because the consumer derives the key
            // from the part name's GUID segment (§9.1.7.3).
            XpsPageWriter.Obfuscate(bytes, guid);

            var magic = Convert.ToHexString(bytes, 0, 4);   // sfnt tags read big-endian: 00010000, OTTO, ttcf
            Assert.True(
                magic == "00010000" || magic == "4F54544F" || magic == "74746366",
                $"de-obfuscated font {font.FullName} has no valid sfnt header; magic={Convert.ToHexString(bytes, 0, 16)}");
        }
    }

    [AvaloniaFact]
    public void Every_font_reference_is_related_to_its_page_as_a_required_resource()
    {
        using var zip = Export(people: 5);
        foreach (var page in zip.Entries.Where(e => Regex.IsMatch(e.FullName, @"^Documents/1/Pages/FixedPage_\d+\.fpage$")))
        {
            var markup = XElement.Load(page.Open());
            var rels = XElement.Load(zip.Entries.First(
                e => e.FullName == $"Documents/1/Pages/_rels/{Path.GetFileName(page.FullName)}.rels").Open());
            var relationships = rels.Elements(
                XName.Get("Relationship", "http://schemas.openxmlformats.org/package/2006/relationships"));

            var targets = relationships
                .Where(r => (string)r.Attribute("Type")! == "http://schemas.microsoft.com/xps/2005/06/required-resource")
                .Select(r => Resolve("/" + page.FullName, (string)r.Attribute("Target")!))
                .ToHashSet();

            foreach (var fontUri in markup.Descendants(Xps("Glyphs"))
                         .Select(g => (string)g.Attribute("FontUri")!))
            {
                Assert.True(targets.Contains(fontUri),
                    $"{page.FullName} uses {fontUri} without a required-resource relationship; targets=[{string.Join(", ", targets)}]");
                Assert.Contains(zip.Entries, e => "/" + e.FullName == fontUri);
            }
        }
    }

    /// <summary>Resolves a relationship target (e.g. "../Resources/Fonts/x.odttf") against its source part's URI.</summary>
    private static string Resolve(string sourcePart, string target)
    {
        var segments = sourcePart.Split('/', StringSplitOptions.RemoveEmptyEntries).ToList();
        segments.RemoveAt(segments.Count - 1);  // the part name → its directory
        foreach (var segment in target.Split('/'))
        {
            if (segment == "..")
            {
                segments.RemoveAt(segments.Count - 1);
            }
            else if (segment != "." && segment.Length > 0)
            {
                segments.Add(segment);
            }
        }

        return "/" + string.Join("/", segments);
    }

    [AvaloniaFact]
    public void The_progress_callback_fires_once_per_page_and_counts_up()
    {
        var (grid, _) = Host(people: 60);
        var paginator = new KeplerGridPaginator(grid, new PrintSettings { PageSize = new Size(600, 300) });
        var calls = new List<(int Current, int Total)>();
        using var stream = new MemoryStream();
        grid.ExportToXps(stream, paginator.Settings,
            new XpsExportOptions { Progress = (current, total) => calls.Add((current, total)) });

        Assert.Equal(paginator.PageCount, calls.Count);
        Assert.Equal((paginator.PageCount, paginator.PageCount), calls[^1]);
        Assert.Equal(Enumerable.Range(1, paginator.PageCount).Select(i => (i, paginator.PageCount)), calls);
    }

    [AvaloniaFact]
    public void The_page_range_limits_the_written_pages()
    {
        using var zip = Export(people: 60, new PrintSettings { PageSize = new Size(600, 300), PageRangeFrom = 2, PageRangeTo = 3 });

        Assert.Equal(2, zip.Entries.Count(e => Regex.IsMatch(e.FullName, @"^Documents/1/Pages/FixedPage_\d+\.fpage$")));
    }

    [AvaloniaTheory]
    [InlineData(CompressionLevel.Optimal)]
    [InlineData(CompressionLevel.Fastest)]
    [InlineData(CompressionLevel.NoCompression)]
    public void Every_compression_level_produces_a_valid_package(CompressionLevel compression)
    {
        using var zip = Export(people: 10, options: new XpsExportOptions { Compression = compression });

        var page = XElement.Load(zip.Entries.First(e => e.FullName == "Documents/1/Pages/FixedPage_1.fpage").Open());
        Assert.Equal("816", page.Attribute("Width")!.Value);   // PrintSettings' default page width
    }

    [AvaloniaFact]
    public void ExportToXps_writes_a_file_when_given_a_path()
    {
        var (grid, _) = Host(people: 10);
        var path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".xps");
        try
        {
            grid.ExportToXps(path);

            using var zip = ZipFile.OpenRead(path);
            Assert.Contains(zip.Entries, e => e.FullName == "Documents/1/Pages/FixedPage_1.fpage");
        }
        finally
        {
            File.Delete(path);
        }
    }
}
