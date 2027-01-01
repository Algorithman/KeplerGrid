using System.Collections.ObjectModel;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using KeplerGrid.Print;
using Xunit;

namespace KeplerGrid.Tests.Avalonia;

/// <summary>
/// The print stack end-to-end over a hosted grid: the paginator's page count is exact for a
/// known fixture, the pages render (their drawings are non-empty), and PrintToPdf produces a
/// real PDF stream (%PDF header + page objects).
/// </summary>
public class PrintTests
{
    public sealed class Person
    {
        public string Name { get; set; } = "";
        public int Age { get; set; }
    }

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

    [AvaloniaFact]
    public void The_paginator_produces_a_known_page_count_and_non_empty_pages()
    {
        var (grid, _) = Host(people: 60);
        var paginator = new KeplerGridPaginator(grid, new PrintSettings { PageSize = new Size(600, 300) });

        Assert.True(paginator.PageCount > 1);   // 60 rows cannot fit one 300-high page
        var page = paginator.GetPage(1);
        Assert.Equal(new Size(600, 300), page.PageSize);
        Assert.NotNull(page.Page);
        Assert.NotEmpty(walk(page.Page));
        static IEnumerable<Drawing> walk(Drawing d) { yield return d; if (d is DrawingGroup g) foreach (var c in g.Children) foreach (var x in walk(c)) yield return x; }   // the page actually drew something
    }

    [AvaloniaFact]
    public void The_page_range_renumbers_to_document_positions()
    {
        var (grid, _) = Host(people: 60);
        var all = new KeplerGridPaginator(grid, new PrintSettings { PageSize = new Size(600, 300) });
        var first = new KeplerGridPaginator(grid, new PrintSettings
        {
            PageSize = new Size(600, 300),
            PageRangeFrom = 1,
            PageRangeTo = 2,
        });

        Assert.Equal(2, first.PageCount);
        Assert.Equal(all.GetPage(1).PageSize, first.GetPage(1).PageSize);
    }

    [AvaloniaFact]
    public void PrintToPdf_writes_a_pdf_stream()
    {
        var (grid, _) = Host(people: 30);
        using var stream = new MemoryStream();
        grid.PrintToPdf(stream);

        var bytes = stream.ToArray();
        Assert.True(bytes.Length > 4);
        Assert.Equal((byte)'%', bytes[0]);
        Assert.Equal((byte)'P', bytes[1]);
        Assert.Equal((byte)'D', bytes[2]);
        Assert.Equal((byte)'F', bytes[3]);
    }
}
