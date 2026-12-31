using System.Collections.ObjectModel;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using KeplerGrid;
using KeplerGrid.Controls;
using KeplerGrid.Data;
using Xunit;

namespace KeplerGrid.Tests.Avalonia;

/// <summary>
/// The themes. Every state-driven visual is a styled property fed from a theme dictionary, so a
/// theme restyles the grid through styles and follows the window's theme variant at runtime:
/// the default theme (included by the test application) reproduces the built-in look in light
/// and dark, and the classic theme — applied to a single window here — recreates the classic
/// grids: gray group-by bar, pink filter row, blue bold headers with the sorted column in lime,
/// alternating rows under grid lines inside a frame.
/// </summary>
public class ThemeTests
{
    public sealed class ThemeRow
    {
        public string Name { get; set; } = "";

        public int Age { get; set; }

        public string? City { get; set; }
    }

    private static ObservableCollection<ThemeRow> People() => new(
    [
        new ThemeRow { Name = "Anna", Age = 30, City = "Berlin" },
        new ThemeRow { Name = "Bob", Age = 40, City = "Amsterdam" },
        new ThemeRow { Name = "Celine", Age = 50, City = null },
        new ThemeRow { Name = "Dana", Age = 35, City = "Berlin" },
    ]);

    private static KeplerGrid Grid(ObservableCollection<ThemeRow> people, bool filterRow = false)
    {
        var grid = new KeplerGrid { ShowFilterRow = filterRow, ApplyFilterDelay = 0 };
        grid.Columns.Add(new Column { FieldName = "Name", Width = new GridLength(120) });
        grid.Columns.Add(new Column { FieldName = "Age", Width = new GridLength(80) });
        grid.Columns.Add(new Column { FieldName = "City", Width = new GridLength(140) });
        grid.ItemsSource = people;
        return grid;
    }

    private static readonly Uri ThemesBase = new("avares://KeplerGrid.Themes/");

    private static StyleInclude Include(string name) => new(ThemesBase) { Source = new Uri(ThemesBase, $"Themes/{name}.axaml") };

    /// <summary>Hosts the grid in a window that carries <paramref name="theme"/> — window-scoped, so other tests are unaffected.</summary>
    private static Window Host(KeplerGrid grid, string theme, ThemeVariant? variant = null)
    {
        var window = new Window { Width = 520, Height = 400, Content = grid };
        window.Styles.Add(Include(theme));
        if (variant is not null)
        {
            window.RequestedThemeVariant = variant;
        }

        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static Color ColorOf(IBrush? brush) => Assert.IsAssignableFrom<ISolidColorBrush>(brush).Color;

    /// <summary>Asserts the node-title style in <paramref name="theme"/>: the detail configuration's row title renders with the theme's size (all three themes restyle it).</summary>
    private static void AssertNodeTitleStyled(string theme)
    {
        var grid = Grid(People());
        grid.View.DetailDescriptions.Add(new PropertyDetailDescription("City"));
        var configuration = new DetailConfiguration("City") { Title = "City detail" };
        grid.DetailConfigurations.Add(configuration);
        var window = Host(grid, theme);
        var title = ((Visual)window.Content!).GetVisualDescendants().OfType<TextBlock>()
            .Single(t => t.Classes.Contains("kg-groupby-node-title"));
        Assert.Equal("City detail", title.Text);
        Assert.Equal(11, title.FontSize);   // the theme's style reached the title (plain is ~12 inherited)
    }

    // ---- The default theme (included by the test application) ---------------------------------

    [AvaloniaFact]
    public void The_default_theme_feeds_the_selection_and_popup_brushes()
    {
        var grid = Grid(People());
        var window = new Window { Width = 520, Height = 400, Content = grid };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(Color.FromArgb(0x26, 0x00, 0x6C, 0xE0), ColorOf(grid.Rows!.RealizedRows.First().SelectedBackground));
        Assert.Equal(Color.FromRgb(0xFA, 0xFA, 0xFA), ColorOf(grid.Headers!.PopupBackground));
        Assert.Equal(Color.FromRgb(0x80, 0x80, 0x80), ColorOf(grid.GroupByArea!.Background));
        Assert.Equal(Color.FromRgb(0xDD, 0xDD, 0xDD), ColorOf(grid.GroupByArea.ChipBackground));
        Assert.Equal(Color.FromArgb(0xFF, 0x00, 0x6C, 0xE0), ColorOf(grid.Headers.RealizedHeaders.First().FilterActiveForeground));
    }

    [AvaloniaFact]
    public void The_default_theme_follows_the_variant()
    {
        var grid = Grid(People());
        var window = new Window { Width = 520, Height = 400, Content = grid };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        window.RequestedThemeVariant = ThemeVariant.Dark;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(Color.FromRgb(0x2B, 0x2B, 0x2B), ColorOf(grid.Headers!.PopupBackground));
        Assert.Equal(Color.FromRgb(0x3A, 0x3A, 0x3A), ColorOf(grid.GroupByArea!.Background));
    }

    // ---- The classic theme ----------------------------------------------------------------------

    [AvaloniaFact]
    public void The_classic_theme_recreates_the_classic_look()
    {
        var grid = Grid(People(), filterRow: true);
        grid.View.SortDescriptions.Add(new SortDescription("Name", SortDirection.Ascending));
        var window = Host(grid, "ClassicTheme");

        // Frame, rows and lines
        Assert.Equal(Colors.White, ColorOf(grid.Background));
        Assert.Equal(Color.FromRgb(0x80, 0x80, 0x80), ColorOf(grid.BorderBrush));
        Assert.Equal(new Thickness(1), grid.BorderThickness);
        Assert.True(grid.AlternatingRows);
        Assert.Equal(Colors.White, ColorOf(grid.RowBackground));
        Assert.Equal(Color.FromRgb(0xE0, 0xF5, 0xF3), ColorOf(grid.RowBackgroundAlternate));
        Assert.Equal(Color.FromRgb(0xC0, 0xC0, 0xC0), ColorOf(grid.GridLinesBrush));
        Assert.Equal(new Thickness(6, 0, 4, 0), grid.CellPadding);
        Assert.Equal(26, grid.Rows!.RowHeight);

        // The group-by bar, the filter row, the header strip
        Assert.Equal(Color.FromRgb(0xD4, 0xD0, 0xC8), ColorOf(grid.GroupByArea!.Background));
        Assert.Equal(Color.FromRgb(0xF8, 0xC4, 0xCA), ColorOf(grid.FilterRow!.Background));
        Assert.Equal(Color.FromRgb(0xC4, 0xD9, 0xF0), ColorOf(grid.Headers!.Background));
        Assert.Equal(36, grid.Headers.HeaderHeight);

        // The sorted column: lime, bold title, glyph pinned to the bottom-right
        var header = grid.Headers.RealizedHeaders.Single(h => h.Column!.FieldName == "Name");
        Assert.Equal(SortDirection.Ascending, header.SortDirection);
        Assert.Equal(Color.FromRgb(0x00, 0xD0, 0x00), ColorOf(header.Background));
        Assert.Equal(VerticalAlignment.Bottom, header.SortGlyphVerticalAlignment);
        var title = header.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Classes.Contains("kg-header-title"));
        Assert.Equal(FontWeight.Bold, title.FontWeight);

        // The default cell text follows the padding; the selection is the classic blue
        var cellText = grid.Rows.RealizedRows.First().GetVisualDescendants().OfType<TextBlock>().First(t => t.Classes.Contains("kg-cell-text"));
        Assert.Equal(new Thickness(6, 0, 4, 0), cellText.Margin);
        Assert.Equal(Color.FromRgb(0xCF, 0xE2, 0xF7), ColorOf(grid.Rows.RealizedRows.First().SelectedBackground));
        Assert.Equal(Color.FromRgb(0x31, 0x6A, 0xC5), ColorOf(grid.Rows.RealizedRows.First().CurrentBorderBrush));
    }

    [AvaloniaFact]
    public void The_classic_theme_has_a_dark_counterpart()
    {
        var grid = Grid(People(), filterRow: true);
        var window = Host(grid, "ClassicTheme", ThemeVariant.Dark);

        Assert.Equal(Color.FromRgb(0x1E, 0x1E, 0x1E), ColorOf(grid.Background));
        Assert.Equal(Color.FromRgb(0x2E, 0x4A, 0x6B), ColorOf(grid.Headers!.Background));
        Assert.Equal(Color.FromRgb(0x5A, 0x2E, 0x34), ColorOf(grid.FilterRow!.Background));

        window.RequestedThemeVariant = ThemeVariant.Light;   // switched live
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(Colors.White, ColorOf(grid.Background));
        Assert.Equal(Color.FromRgb(0xC4, 0xD9, 0xF0), ColorOf(grid.Headers.Background));
    }

    // ---- Alternating rows and grid lines are grid features, with or without a theme ------------------

    [AvaloniaFact]
    public void Alternating_rows_paint_on_odd_item_positions_only_while_toggled()
    {
        var grid = Grid(People());
        var window = new Window { Width = 520, Height = 400, Content = grid };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var rows = grid.Rows!.RealizedRows.OrderBy(r => r.Bounds.Y).ToArray();
        Assert.Equal(4, rows.Length);
        Assert.Null(grid.RowBackgroundAlternate);
        Assert.False(grid.AlternatingRows);

        grid.RowBackgroundAlternate = Brushes.Lavender;
        Assert.False(grid.AlternatingRows);                       // the brush alone does not alternate
        grid.AlternatingRows = true;
        Assert.True(rows[1].AlternatingRows);
        Assert.Equal(Brushes.Lavender, rows[1].RowBackgroundAlternate);   // inherited by the rows
        Assert.Equal(Brushes.Lavender, rows[3].RowBackgroundAlternate);
    }

    [AvaloniaFact]
    public void Grid_lines_are_inherited_by_every_surface()
    {
        var grid = Grid(People(), filterRow: true);
        var window = new Window { Width = 520, Height = 400, Content = grid };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        Assert.Null(grid.GridLinesBrush);
        grid.GridLinesBrush = Brushes.Silver;

        var row = grid.Rows!.RealizedRows.First();
        Assert.Same(Brushes.Silver, row.GridLinesBrush);
        Assert.Same(Brushes.Silver, grid.Headers!.RealizedHeaders.First().GridLinesBrush);
        Assert.Same(Brushes.Silver, grid.FilterRow!.GridLinesBrush);
    }

    // ---- The classic look renders with every surface on --------------------------------------------

    [AvaloniaFact]
    public void The_classic_look_renders_with_every_surface_on()
    {
        var grid = Grid(People(), filterRow: true);
        grid.View.SortDescriptions.Add(new SortDescription("Name", SortDirection.Ascending));
        grid.GroupDescriptions.Add(new GroupDescription("City") { InitiallyExpanded = true });
        grid.ShowRowSelector = true;
        grid.FixedColumnCount = 1;
        var window = Host(grid, "ClassicTheme");
        grid.SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs();

        // The rows paint their backdrops, lines and frames through chrome layers; a frame proves
        // the layers render with the row and group row containers styled.
        Assert.NotNull(window.CaptureRenderedFrame());
        Assert.Equal(3, grid.Rows!.RealizedGroupRows.Count);
        Assert.Equal(4, grid.Rows.RealizedRows.Count);
    }

    // ---- Editing -------------------------------------------------------------------------------

    [AvaloniaFact]
    public void The_default_theme_sits_editors_flat_in_the_row()
    {
        var grid = Grid(People());
        grid.CellPadding = new Thickness(6, 1);
        Host(grid, "DefaultTheme");
        grid.MoveCurrentToIndex(0, 0);
        grid.BeginEdit();
        Dispatcher.UIThread.RunJobs();

        var box = Assert.IsType<TextBox>(KeplerGrid.FindEditorControl(grid.Rows!.CellAt(0, 0)!));
        Assert.Equal(new Thickness(0), box.BorderThickness);           // no chrome of its own: the cell frames it
        Assert.Equal(new Thickness(6, 1), box.Padding);                  // the viewer's padding, so the text does not shift
        Assert.Equal(0, box.MinHeight);
        Assert.True(box.Bounds.Height <= grid.Rows!.RowHeight);
    }

    [AvaloniaFact]
    public void The_classic_theme_frames_the_edited_cell_in_its_text_color()
    {
        var grid = Grid(People());
        Host(grid, "ClassicTheme");
        grid.MoveCurrentToIndex(0, 0);
        grid.BeginEdit();
        Dispatcher.UIThread.RunJobs();

        var cell = grid.Rows!.CellAt(0, 0)!;
        Assert.Equal(Color.FromArgb(0xFF, 0x00, 0x00, 0x00), Assert.IsType<SolidColorBrush>(cell.CurrentBorderBrush).Color);
        var box = Assert.IsType<TextBox>(KeplerGrid.FindEditorControl(cell));
        Assert.Equal(12, box.FontSize);
    }

    [AvaloniaFact]
    public void The_default_theme_styles_the_groupby_node_title()
    {
        AssertNodeTitleStyled("DefaultTheme");
    }

    [AvaloniaFact]
    public void The_classic_theme_styles_the_groupby_node_title()
    {
        AssertNodeTitleStyled("ClassicTheme");
    }

    [AvaloniaFact]
    public void The_zune_theme_styles_the_groupby_node_title()
    {
        AssertNodeTitleStyled("ZuneTheme");
    }
}
