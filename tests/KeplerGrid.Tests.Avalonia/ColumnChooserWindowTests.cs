using System.Collections.ObjectModel;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using KeplerGrid.Controls;
using KeplerGrid.Data;
using Xunit;

namespace KeplerGrid.Tests.Avalonia;

/// <summary>
/// The header's context surface: a right-click opens the built-in context menu — a check entry
/// per chooser-listed column toggling visibility right away, plus the column chooser that
/// opens the staged window. The app's handler can cancel the whole surface; a right-click on
/// the rows only reports; nothing sorts.
/// </summary>
public class ColumnChooserWindowTests
{
    private class Row
    {
        public string F0 { get; set; } = "";
        public string F1 { get; set; } = "";
        public string F2 { get; set; } = "";
        public string F3 { get; set; } = "";
    }

    private static KeplerGrid Grid()
    {
        var grid = new KeplerGrid { NavigationBehavior = NavigationBehavior.RowOnly };
        foreach (var i in Enumerable.Range(0, 4))
        {
            grid.Columns.Add(new Column { FieldName = $"F{i}", Width = new GridLength(90) });
        }

        grid.ItemsSource = new ObservableCollection<Row>(
            Enumerable.Range(1, 3).Select(i => new Row { F0 = $"R{i}", F1 = $"R{i}", F2 = $"R{i}", F3 = $"R{i}" }));
        return grid;
    }

    private static Window Host(KeplerGrid grid)
    {
        var window = new Window { Width = 400, Height = 140, Content = grid };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static void RightClickHeader(KeplerGrid grid, Window window, string fieldName)
    {
        var header = grid.Headers!.RealizedHeaders.Single(h => h.Column!.FieldName == fieldName);
        var point = header.TranslatePoint(new Point(header.Bounds.Width / 2, header.Bounds.Height / 2), window)!.Value;
        window.MouseDown(point, MouseButton.Right, RawInputModifiers.None);
        window.MouseUp(point, MouseButton.Right, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    private static MenuItem MenuEntry(KeplerGrid grid, string header)
    {
        var menu = grid.HeaderContextMenu ?? throw new InvalidOperationException("no context menu open");
        return menu.Items.OfType<MenuItem>().Single(i => Equals(i.Header, header));
    }

    // ---- Entry --------------------------------------------------------------------------------

    [AvaloniaFact]
    public void A_header_right_click_opens_the_context_menu_not_a_window()
    {
        var grid = Grid();
        var window = Host(grid);

        RightClickHeader(grid, window, "F1");

        Assert.NotNull(grid.HeaderContextMenu);
        Assert.True(grid.HeaderContextMenu!.IsOpen);
        var entries = grid.HeaderContextMenu.Items.OfType<MenuItem>().ToList();
        Assert.Equal(new[] { "F0", "F1", "F2", "F3", "Column chooser…", "Advanced filter…", "Statistics…" }, entries.Select(i => i.Header));
        Assert.All(entries.Take(4), i => Assert.Equal(MenuItemToggleType.CheckBox, i.ToggleType));
        Assert.All(entries.Take(4), i => Assert.True(i.IsChecked));
        Assert.Null(grid.ColumnChooserWindow);   // the window waits for the chooser entry
    }

    [AvaloniaFact]
    public void A_canceled_context_menu_opens_nothing()
    {
        var grid = Grid();
        var window = Host(grid);
        grid.GridContextMenuOpening += (_, e) => e.Cancel = true;

        RightClickHeader(grid, window, "F0");

        Assert.Null(grid.HeaderContextMenu);
        Assert.Null(grid.ColumnChooserWindow);
    }

    [AvaloniaFact]
    public void Columns_marked_ShowInColumnChooser_false_are_not_offered()
    {
        var grid = Grid();
        grid.Columns["F2"]!.ShowInColumnChooser = false;
        var window = Host(grid);

        RightClickHeader(grid, window, "F0");

        var entries = grid.HeaderContextMenu!.Items.OfType<MenuItem>().ToList();
        Assert.Equal(new[] { "F0", "F1", "F3", "Column chooser…", "Advanced filter…", "Statistics…" }, entries.Select(i => i.Header));
    }

    [AvaloniaFact]
    public void A_right_click_never_sorts()
    {
        var grid = Grid();
        var window = Host(grid);

        RightClickHeader(grid, window, "F0");

        Assert.Empty(grid.View.SortDescriptions);
        Assert.Equal(SortDirection.None, grid.Headers!.RealizedHeaders.Single(h => h.Column!.FieldName == "F0").SortDirection);
    }

    // ---- Clear sorting -------------------------------------------------------------------------

    [AvaloniaFact]
    public void Clear_sorting_is_the_first_entry_while_sorting_is_active()
    {
        var grid = Grid();
        var window = Host(grid);
        grid.View.SortDescriptions.Add(new SortDescription("F0", SortDirection.Ascending));
        Dispatcher.UIThread.RunJobs();

        RightClickHeader(grid, window, "F1");

        var entries = grid.HeaderContextMenu!.Items.OfType<MenuItem>().ToList();
        Assert.Equal("Clear sorting", entries[0].Header);   // first line, above the column entries

        entries[0].Command!.Execute(null);
        Assert.Empty(grid.View.SortDescriptions);
        Assert.Equal(SortDirection.None, grid.Headers!.RealizedHeaders.Single(h => h.Column!.FieldName == "F0").SortDirection);
    }

    [AvaloniaFact]
    public void Clear_sorting_is_absent_while_unsorted()
    {
        var grid = Grid();
        var window = Host(grid);

        RightClickHeader(grid, window, "F0");

        Assert.DoesNotContain(grid.HeaderContextMenu!.Items.OfType<MenuItem>(), i => Equals(i.Header, "Clear sorting"));
    }

    // ---- The menu's entries -------------------------------------------------------------------

    [AvaloniaFact]
    public void The_menu_entries_toggle_the_column_visibility_right_away_and_track_it()
    {
        var grid = Grid();
        var window = Host(grid);
        RightClickHeader(grid, window, "F1");
        var target = grid.Columns["F1"]!;
        var entry = MenuEntry(grid, "F1");

        Assert.True(entry.StaysOpenOnClick);   // the menu stays up for several toggles

        entry.Command!.Execute(null);
        Assert.False(target.Visible);   // immediate: the menu is the quick surface
        Dispatcher.UIThread.RunJobs();
        Assert.False(entry.IsChecked);   // the check tracked the column, not the click
        Assert.DoesNotContain(grid.Headers!.RealizedHeaders, h => h.Column == target);
        Assert.True(grid.HeaderContextMenu!.IsOpen);   // still open

        entry.Command!.Execute(null);
        Assert.True(target.Visible);
        Dispatcher.UIThread.RunJobs();
        Assert.True(entry.IsChecked);
    }

    [AvaloniaFact]
    public void The_chooser_entry_opens_a_window_that_lists_the_columns()
    {
        var grid = Grid();
        var window = Host(grid);
        RightClickHeader(grid, window, "F0");

        MenuEntry(grid, "Column chooser…").Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();

        var chooserWindow = grid.ColumnChooserWindow;
        Assert.NotNull(chooserWindow);
        Assert.True(chooserWindow!.IsVisible);

        // The chooser renders its rows: a check box per column (regression: the sections once
        // lived outside the visual tree and the window came up empty).
        var chooser = chooserWindow.GetVisualDescendants().OfType<ColumnChooser>().Single();
        Assert.Equal(4, chooser.GetVisualDescendants().OfType<CheckBox>().Count());
    }

    // ---- The staged window --------------------------------------------------------------------

    [AvaloniaFact]
    public void Ok_applies_the_staged_changes_and_closes()
    {
        var grid = Grid();
        var window = Host(grid);
        grid.ShowColumnChooser();
        var chooser = grid.ColumnChooserWindow!.GetVisualDescendants().OfType<ColumnChooser>().Single();
        var hidden = grid.Columns[1];

        chooser.SetVisible(hidden, false);
        Assert.True(hidden.Visible);   // staging

        chooser.OkCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.False(hidden.Visible);
        Assert.Null(grid.ColumnChooserWindow);
        Assert.DoesNotContain(grid.Headers!.RealizedHeaders, h => h.Column == hidden);   // the strip dropped it
    }

    [AvaloniaFact]
    public void Cancel_discards_the_staged_changes_and_closes()
    {
        var grid = Grid();
        var window = Host(grid);
        grid.ShowColumnChooser();
        var chooser = grid.ColumnChooserWindow!.GetVisualDescendants().OfType<ColumnChooser>().Single();

        chooser.SetVisible(grid.Columns[1], false);
        Assert.True(grid.Columns[1].Visible);
        Assert.True(chooser.MoveUp(grid.Columns[2]));

        chooser.CancelCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.True(grid.Columns[1].Visible);
        Assert.Equal(new[] { "F0", "F1", "F2", "F3" }, grid.Columns.Select(c => c.FieldName));
        Assert.Null(grid.ColumnChooserWindow);
    }

    [AvaloniaFact]
    public void Closing_the_window_directly_discards_too()
    {
        var grid = Grid();
        var window = Host(grid);
        grid.ShowColumnChooser();

        chooser_window(grid).Close();
        Dispatcher.UIThread.RunJobs();

        Assert.Null(grid.ColumnChooserWindow);
    }

    private static Window chooser_window(KeplerGrid grid) => grid.ColumnChooserWindow!;

    // ---- The row surface ----------------------------------------------------------------------

    [AvaloniaFact]
    public void A_row_right_click_reports_the_row_and_opens_nothing()
    {
        var grid = Grid();
        var window = Host(grid);
        var reports = new List<(int Row, object? Item, Column? Column)>();
        grid.GridContextMenuOpening += (_, e) => reports.Add((e.RowIndex, e.Item, e.Column));

        var cell = grid.Rows!.CellAt(1, 1) ?? throw new InvalidOperationException("cell not realized");
        var point = cell.TranslatePoint(new Point(5, 5), window)!.Value;
        window.MouseDown(point, MouseButton.Right, RawInputModifiers.None);
        window.MouseUp(point, MouseButton.Right, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        var report = Assert.Single(reports);
        Assert.Equal(1, report.Row);
        Assert.Same(grid.View[1], report.Item);
        Assert.Null(report.Column);
        Assert.Null(grid.ColumnChooserWindow);
    }

    [AvaloniaFact]
    public void ShowColumnChooser_can_be_called_programmatically()
    {
        var grid = Grid();
        Host(grid);

        grid.ShowColumnChooser();

        Assert.NotNull(grid.ColumnChooserWindow);
        Assert.True(grid.ColumnChooserWindow!.IsVisible);
    }
}
