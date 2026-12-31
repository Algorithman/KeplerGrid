using System.Collections.ObjectModel;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using KeplerGrid.Controls;
using KeplerGrid.Data;
using Xunit;
using Setter = Avalonia.Styling.Setter;

namespace KeplerGrid.Tests.Avalonia;

/// <summary>
/// The multi-sort gradient: with a start and an end background configured, a sort's first level
/// paints the start color, the deepest the end color, and the levels between sample the line —
/// by their position in the sort, the "magnitude". Single-level sorts and unsorted headers keep
/// the theme's own brush (simulated here with a style setter, the way the themes apply it).
/// </summary>
public class SortGradientTests
{
    private static readonly Color Start = Color.FromRgb(0x00, 0xD0, 0x00);
    private static readonly Color End = Color.FromRgb(0xD0, 0x00, 0x00);

    private static KeplerGrid Grid(out Window window, out IBrush themeBrush)
    {
        var grid = new KeplerGrid();
        foreach (var i in Enumerable.Range(0, 4))
        {
            grid.Columns.Add(new Column { FieldName = $"F{i}", Width = new GridLength(90) });
        }

        grid.ItemsSource = new ObservableCollection<object>(
            Enumerable.Range(1, 3).Select(i => new { F0 = $"R{i}", F1 = $"R{i}", F2 = $"R{i}", F3 = $"R{i}" }).ToList());

        // The theme's sorted-background setter, the way a theme would apply it: a style value,
        // overridden by the gradient's local values and restored by ClearValue.
        themeBrush = new SolidColorBrush(Colors.Green);
        var style = new Style(s => s.OfType<HeaderContainer>());
        style.Setters.Add(new Setter(HeaderContainer.SortedBackgroundProperty, themeBrush));
        grid.Styles.Add(style);

        window = new Window { Width = 420, Height = 120, Content = grid };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        // The presenter exists once the template applied: the gradient bounds follow.
        grid.Headers!.SortedBackgroundStart = new SolidColorBrush(Start);
        grid.Headers.SortedBackgroundEnd = new SolidColorBrush(End);
        return grid;
    }

    private static HeaderContainer Header(KeplerGrid grid, string fieldName) =>
        grid.Headers!.RealizedHeaders.Single(h => h.Column!.FieldName == fieldName);

    [AvaloniaFact]
    public void Sort_levels_sample_the_start_end_gradient()
    {
        var grid = Grid(out var window, out var themeBrush);

        grid.View.SortDescriptions.Add(new SortDescription("F0", SortDirection.Ascending));
        grid.View.SortDescriptions.Add(new SortDescription("F1", SortDirection.Ascending));
        grid.View.SortDescriptions.Add(new SortDescription("F2", SortDirection.Ascending));
        Dispatcher.UIThread.RunJobs();

        var first = Assert.IsType<SolidColorBrush>(Header(grid, "F0").SortedBackground).Color;
        var middle = Assert.IsType<SolidColorBrush>(Header(grid, "F1").SortedBackground).Color;
        var last = Assert.IsType<SolidColorBrush>(Header(grid, "F2").SortedBackground).Color;

        Assert.Equal(Start, first);                                  // the first level keeps the start
        Assert.Equal(End, last);                                     // the deepest reaches the end
        Assert.Equal((byte)((Start.R + End.R) / 2), middle.R);       // the middle samples the line
        Assert.Equal((byte)((Start.G + End.G) / 2), middle.G);
        Assert.Equal((byte)((Start.B + End.B) / 2), middle.B);
        Assert.Same(themeBrush, Header(grid, "F3").SortedBackground);   // an unsorted header keeps the theme's brush
    }

    [AvaloniaFact]
    public void A_single_level_sort_keeps_the_theme_brush_unchanged()
    {
        var grid = Grid(out var window, out var themeBrush);

        grid.View.SortDescriptions.Add(new SortDescription("F0", SortDirection.Ascending));
        Dispatcher.UIThread.RunJobs();

        Assert.Same(themeBrush, Header(grid, "F0").SortedBackground);   // no local override for one level
    }

    [AvaloniaFact]
    public void Clearing_the_sort_restores_the_theme_brush()
    {
        var grid = Grid(out var window, out var themeBrush);

        grid.View.SortDescriptions.Add(new SortDescription("F0", SortDirection.Ascending));
        grid.View.SortDescriptions.Add(new SortDescription("F1", SortDirection.Ascending));
        Dispatcher.UIThread.RunJobs();
        Assert.NotSame(themeBrush, Header(grid, "F0").SortedBackground);   // the gradient applied

        grid.View.SortDescriptions.Clear();
        Dispatcher.UIThread.RunJobs();

        Assert.Same(themeBrush, Header(grid, "F0").SortedBackground);   // the override dropped
    }
}
