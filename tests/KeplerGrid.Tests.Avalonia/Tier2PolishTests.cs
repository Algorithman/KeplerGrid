using System.Collections.ObjectModel;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Avalonia.Controls.Primitives;
using KeplerGrid.Controls;
using KeplerGrid.Data;
using Xunit;
using Setter = Avalonia.Styling.Setter;

namespace KeplerGrid.Tests.Avalonia;

/// <summary>
/// The Tier-2 polish: the item container style (fixed and per-item via the selector) stamps
/// realized rows, scroll tips surface the row under a dragged vertical thumb, and the Zune
/// theme restyles the grid through its own resource keys.
/// </summary>
public class Tier2PolishTests
{
    private class Row
    {
        public string Name { get; set; } = "";
        public string City { get; set; } = "";
    }

    private static ObservableCollection<Row> People() => new(
    [
        new Row { Name = "Ada", City = "London" },
        new Row { Name = "Grace", City = "Arlington" },
        new Row { Name = "Edsger", City = "Eindhoven" },
    ]);

    private static KeplerGrid Grid()
    {
        var grid = new KeplerGrid();
        grid.Columns.Add(new Column { FieldName = "Name", Width = new GridLength(140) });
        grid.Columns.Add(new Column { FieldName = "City", Width = new GridLength(110) });
        grid.ItemsSource = People();
        return grid;
    }

    private static Window Host(KeplerGrid grid)
    {
        var window = new Window { Width = 400, Height = 160, Content = grid };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    // ---- ItemContainerStyle ---------------------------------------------------------------------

    [AvaloniaFact]
    public void The_item_container_style_applies_to_every_realized_row()
    {
        var grid = Grid();
        var style = new Style(s => s.OfType<RowContainer>());
        style.Setters.Add(new Setter(Control.MinHeightProperty, 30.0));
        grid.ItemContainerStyle = style;
        var window = Host(grid);

        Assert.All(grid.Rows!.RealizedRows.Where(r => r.Item is not null), row => Assert.Same(style, row.AppliedItemStyleSource));
        Assert.All(grid.Rows!.RealizedRows.Where(r => r.Item is not null), row => Assert.Equal(30d, row.MinHeight));   // a style-driven property lands

        grid.ItemContainerStyle = null;   // the style is gone again
        Dispatcher.UIThread.RunJobs();
        Assert.All(grid.Rows!.RealizedRows.Where(r => r.Item is not null), row => Assert.Null(row.AppliedItemStyle));
        Assert.All(grid.Rows!.RealizedRows.Where(r => r.Item is not null), row => Assert.Equal(0d, row.MinHeight));   // back to the default height
    }

    [AvaloniaFact]
    public void The_selector_chooses_the_style_per_item()
    {
        var grid = Grid();
        var highlight = new Style(s => s.OfType<RowContainer>());
        highlight.Setters.Add(new Setter(TextBlock.FontWeightProperty, FontWeight.Bold));
        grid.ItemContainerStyleSelector = (item, _) =>
            item is Row { Name: "Grace" } ? highlight : null;
        var window = Host(grid);

        var graceRow = grid.Rows!.RealizedRows.Single(r => (r.Item as Row)?.Name == "Grace");
        Assert.Same(highlight, graceRow.AppliedItemStyleSource);
        var adaRow = grid.Rows!.RealizedRows.Single(r => (r.Item as Row)?.Name == "Ada");
        Assert.Null(adaRow.AppliedItemStyleSource);
    }

    // ---- Scroll tips ----------------------------------------------------------------------------

    [AvaloniaFact]
    public void Dragging_the_vertical_thumb_surfaces_the_row_preview()
    {
        var grid = Grid();
        var window = Host(grid);
        grid.ShowScrollTips = true;
        Dispatcher.UIThread.RunJobs();

        var scrollViewer = grid.GetVisualDescendants().OfType<ScrollViewer>().Single();
        var scrollBar = scrollViewer.GetVisualDescendants().OfType<ScrollBar>().Single(b => b.Orientation == Orientation.Vertical);

        scrollBar.RaiseEvent(new VectorEventArgs { RoutedEvent = Thumb.DragStartedEvent });
        Dispatcher.UIThread.RunJobs();

        var popup = grid.ScrollTipPopup!;
        Assert.True(popup.IsOpen);

        scrollBar.RaiseEvent(new VectorEventArgs { RoutedEvent = Thumb.DragCompletedEvent });
        Dispatcher.UIThread.RunJobs();

        Assert.False(popup.IsOpen);
    }

    [AvaloniaFact]
    public void The_row_preview_shows_the_first_visible_columns_display_text()
    {
        var grid = Grid();
        var window = Host(grid);
        grid.ShowScrollTips = true;
        Dispatcher.UIThread.RunJobs();

        var scrollViewer = grid.GetVisualDescendants().OfType<ScrollViewer>().Single();
        var scrollBar = scrollViewer.GetVisualDescendants().OfType<ScrollBar>().Single(b => b.Orientation == Orientation.Vertical);

        scrollBar.RaiseEvent(new VectorEventArgs { RoutedEvent = Thumb.DragStartedEvent });
        Dispatcher.UIThread.RunJobs();

        var popup = grid.ScrollTipPopup!;
        var tipText = (popup.Child as Border)!.Child switch
        {
            TextBlock text => text.Text,
            _ => null,
        };
        Assert.Equal("Ada", tipText!);   // the first visible column's display text of the row at the thumb

        scrollBar.RaiseEvent(new VectorEventArgs { RoutedEvent = Thumb.DragCompletedEvent });
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void ShowScrollTips_off_starts_no_preview()
    {
        var grid = Grid();   // ShowScrollTips defaults to false
        var window = Host(grid);

        var scrollViewer = grid.GetVisualDescendants().OfType<ScrollViewer>().Single();
        var scrollBar = scrollViewer.GetVisualDescendants().OfType<ScrollBar>().Single(b => b.Orientation == Orientation.Vertical);
        scrollBar.RaiseEvent(new VectorEventArgs { RoutedEvent = Thumb.DragStartedEvent });
        Dispatcher.UIThread.RunJobs();

        Assert.Null(grid.ScrollTipPopup);   // the gesture never opened a preview
    }

    // ---- Accessibility --------------------------------------------------------------------------

    [AvaloniaFact]
    public async System.Threading.Tasks.Task The_new_surfaces_carry_automation_names()
    {
        var grid = Grid();
        grid.AutoCreateStatCells = true;
        var window = Host(grid);
        grid.OpenSearch();
        Dispatcher.UIThread.RunJobs();

        var searchBox = grid.GetVisualDescendants().OfType<TextBox>().Single(b => b.Name is null);
        Assert.Equal("Search", searchBox.GetValue(AutomationProperties.NameProperty));

        grid.StatCells.Add(new StatCellConfiguration(grid.View.ItemProperties["Name"]!, Stats.Count(grid.View.ItemProperties["Name"]!)) { Label = "Count" });
        Dispatcher.UIThread.RunJobs();
        var statCell = grid.GetVisualDescendants().OfType<StatCell>().First();
        var peer = new ControlAutomationPeer(statCell);
        Assert.Contains("Count: 3", peer.GetName());
    }

    // ---- The Zune theme -------------------------------------------------------------------------

    [AvaloniaFact]
    public void The_zune_theme_restyles_the_grid_through_its_keys()
    {
        var grid = Grid();
        var window = Host(grid);
        window.Styles.Add(new StyleInclude(new Uri("avares://KeplerGrid.Themes/")) { Source = new Uri("avares://KeplerGrid.Themes/Themes/ZuneTheme.axaml") });
        Dispatcher.UIThread.RunJobs();

        // The Zune surface reaches the grid's effective background (the theme styles it).
        var surface = Assert.IsType<SolidColorBrush>(grid.GetValue(KeplerGrid.BackgroundProperty));
        Assert.Equal(Color.Parse("#FF1A1A1A"), surface.Color);
        Assert.True(grid.GetValue(KeplerGrid.AlternatingRowsProperty));   // the theme's own layout default came along
    }
}
