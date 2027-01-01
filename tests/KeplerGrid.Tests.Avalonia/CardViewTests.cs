using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using KeplerGrid;
using KeplerGrid.Controls;
using KeplerGrid.Data;
using Xunit;

namespace KeplerGrid.Tests.Avalonia;

/// <summary>
/// The card view over a hosted grid: the rows surface flows cards into bands (wrapping at the
/// viewport width), every card carries a field per visible column, hit-testing maps card
/// points back onto (row, column), empty fields gate away with HideEmptyCells, compact-card
/// resize stores per-item sizes, and the table-only surfaces hide while a card mode is on.
/// </summary>
public class CardViewTests
{
    public sealed class Person
    {
        public string Name { get; set; } = "";
        public int Age { get; set; }
        public override string ToString() => Name;
    }

    private static (KeplerGrid Grid, Window Window, ObservableCollection<Person> Items) Host(
        int people, CardViewMode mode = CardViewMode.Card)
    {
        var grid = new KeplerGrid { Width = 460, Height = 400, CardView = mode };
        grid.Columns.Add(new Column { FieldName = "Name", Width = new GridLength(120) });
        grid.Columns.Add(new Column { FieldName = "Age", Width = new GridLength(80) });
        var items = new ObservableCollection<Person>(
            System.Linq.Enumerable.Range(1, people).Select(i => new Person { Name = $"Person {i}", Age = 20 + i % 50 }));
        grid.ItemsSource = items;
        var window = new Window { Width = 500, Height = 440, Content = grid };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (grid, window, items);
    }

    private static void Click(Window window, Point point)
    {
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void Card_mode_flows_cards_into_bands_and_hides_the_table_surfaces()
    {
        var (grid, _, _) = Host(people: 10);
        var rows = grid.Rows!;
        var headers = grid.Headers!;

        // 460 px of viewport at a 220 px card width: two cards per band.
        Assert.Equal(2 * 220, rows.Extent.Width);
        Assert.Equal(5, rows.CardBandCount);

        // Band 0 holds the first two walk rows side by side; band 1 starts below it.
        Assert.Equal(0, rows.CardRectProbe(0).X);
        Assert.Equal(220, rows.CardRectProbe(1).X);
        Assert.Equal(0, rows.CardRectProbe(1).Y);
        Assert.True(rows.CardRectProbe(2).Y >= rows.CardRectProbe(0).Height);

        // The header strip is a table-only surface.
        Assert.False(headers.IsVisible);

        grid.CardView = CardViewMode.Off;
        Dispatcher.UIThread.RunJobs();
        Assert.True(headers.IsVisible);
    }

    [AvaloniaFact]
    public void Every_card_realizes_a_field_per_visible_column()
    {
        var (grid, _, _) = Host(people: 4);
        var rows = grid.Rows!;

        Assert.Equal(4, rows.RealizedCount);
        foreach (var card in rows.RealizedRows)
        {
            Assert.Equal(2, card.Cells.Count);   // Name + Age fields
        }
    }

    [AvaloniaFact]
    public void Card_hit_testing_maps_fields_back_onto_rows_and_columns()
    {
        var (grid, _, _) = Host(people: 6);
        var rows = grid.Rows!;

        // Card 0's first field (Name): inside the card, below the title band.
        var nameHit = rows.HitTest(new Point(50, 26 + 11));
        Assert.Equal((0, 0), nameHit);

        // Card 1 (the second card of band 0): its second field is Age.
        var ageHit = rows.HitTest(new Point(300, 26 + 22 + 11));
        Assert.NotNull(ageHit);
        Assert.Equal(1, ageHit!.Value.Row);
        Assert.Equal(1, ageHit.Value.Column);

        // The card's last pixel of its last field is still the Age field; the title band is a row-level hit.
        var lastField = rows.HitTest(new Point(50, 26 + 2 * 22 - 1));
        Assert.Equal((0, 1), lastField);
        var titleHit = rows.HitTest(new Point(50, 10));
        Assert.Equal((0, -1), titleHit);
    }

    [AvaloniaFact]
    public void HideEmptyCells_drops_empty_fields_and_keeps_the_card_height()
    {
        var (grid, _, items) = Host(people: 3);
        grid.CardHideEmptyCells = true;
        var empty = new Person { Name = "", Age = 7 };
        items.Add(empty);
        Dispatcher.UIThread.RunJobs();

        var rows = grid.Rows!;
        RowContainer? emptyCard = null;
        foreach (var card in rows.RealizedRows)
        {
            if (ReferenceEquals(card.Item, empty))
            {
                emptyCard = card;
            }
        }

        Assert.NotNull(emptyCard);
        Assert.False(emptyCard!.IsCardFieldVisible(grid.Columns[0]));   // the empty Name field dropped
        Assert.True(emptyCard.IsCardFieldVisible(grid.Columns[1]));

        // The uniform card height is untouched: blank space, not shorter cards.
        Assert.Equal(26 + 2 * 22, rows.CardRectProbe(0).Height);
    }

    [AvaloniaFact]
    public void The_card_title_follows_the_item_and_the_template()
    {
        var (grid, _, items) = Host(people: 3);
        var rows = grid.Rows!;
        var card = rows.RealizedRows.First();

        Assert.Equal(items[0], card.Item);
        Assert.Null(card.CardTitleTemplate);

        var template = new FuncDataTemplate<Person>((person, _) =>
            new TextBlock { Text = "Card: " + (person?.Name ?? "") });
        grid.CardTitleTemplate = template;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(template, rows.RealizedRows.First().CardTitleTemplate);
    }

    [AvaloniaFact]
    public void Compact_card_resize_stores_per_item_sizes_and_resizes_the_band()
    {
        var (grid, _, items) = Host(people: 4, mode: CardViewMode.CompactCard);
        var rows = grid.Rows!;
        var item = items[0];
        var defaultHeight = rows.CardRectProbe(0).Height;

        // The grip drag routes through the grid's per-item size map and re-flows the geometry.
        rows.CardSizeChanged!(item, 300, 200);
        Dispatcher.UIThread.RunJobs();

        var resized = rows.CardRectProbe(0);
        Assert.Equal(300, resized.Width);
        Assert.Equal(200, resized.Height);

        // Band 0 = items 0 and 1: its height grew to the resized card; band 1 moved below it.
        Assert.Equal(200, rows.CardRectProbe(1).Y);
        Assert.True(defaultHeight < 200);

        // A second resize of the same item overwrites; other cards keep their defaults.
        rows.CardSizeChanged!(item, 240, 120);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(240, rows.CardRectProbe(0).Width);
        Assert.Equal(220, rows.CardRectProbe(1).Width);
    }

    [AvaloniaFact]
    public void Grouped_views_render_group_headers_as_full_width_bands()
    {
        var (grid, _, _) = Host(people: 6);
        grid.GroupDescriptions.Add(new GroupDescription("Age"));
        Dispatcher.UIThread.RunJobs();

        var rows = grid.Rows!;
        // The first walk row is the group header: a full-width, non-card band.
        Assert.Equal(0, rows.CardRectProbe(0).X);
        Assert.Equal(rows.Extent.Width, rows.CardRectProbe(0).Width);
    }

    [AvaloniaFact]
    public void Clicking_a_card_field_selects_its_row()
    {
        var (grid, window, items) = Host(people: 6);
        var rows = grid.Rows!;
        var card = rows.RealizedRows.First();

        var point = card.TranslatePoint(new Point(100, 40), window)!.Value;
        Click(window, point);

        Assert.Equal(items[0], grid.SelectedItem);
    }

    [AvaloniaFact]
    public void The_filter_row_hides_over_cards_and_returns_with_the_table()
    {
        var (grid, _, _) = Host(people: 3, mode: CardViewMode.Off);
        grid.ShowFilterRow = true;
        Dispatcher.UIThread.RunJobs();
        Assert.True(grid.FilterRow!.IsVisible);

        grid.CardView = CardViewMode.Card;
        Dispatcher.UIThread.RunJobs();
        Assert.False(grid.FilterRow.IsVisible);

        grid.CardView = CardViewMode.Off;
        Dispatcher.UIThread.RunJobs();
        Assert.True(grid.FilterRow.IsVisible);
    }
}
