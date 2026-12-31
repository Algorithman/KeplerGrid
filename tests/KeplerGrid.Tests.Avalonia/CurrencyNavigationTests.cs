using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using KeplerGrid;
using KeplerGrid.Controls;
using Xunit;

namespace KeplerGrid.Tests.Avalonia;

/// <summary>
/// Currency and navigation: arrows/Tab/PageUp/PageDown/Home/End move the current item per the
/// navigation behavior with the cancelable gate, clicks move the currency too, Space toggles
/// the current row/cell, the selection sync flags shape what a plain move does to the
/// selection, a sort reset keeps the currency on its item, source removals shift it, the row
/// selector selects and marks the current row, and the auto-scroll keeps the current item in
/// view.
/// </summary>
public class CurrencyNavigationTests
{
    private static ObservableCollection<CellRow> CellRows(int count = 6, bool shuffled = false) =>
        new(Enumerable.Range(1, count).Select(i => shuffled
            ? new CellRow { F0 = $"R{count + 1 - i}", F1 = $"V{i}", F2 = $"W{i}", F3 = $"X{i}" }
            : new CellRow { F0 = $"R{i}", F1 = $"V{i}", F2 = $"W{i}", F3 = $"X{i}" }));

    private static KeplerGrid Grid(ObservableCollection<CellRow> rows, int columns = 4)
    {
        var grid = new KeplerGrid();
        foreach (var i in Enumerable.Range(0, columns))
        {
            grid.Columns.Add(new Column { FieldName = $"F{i}", Width = new GridLength(100) });
        }

        grid.ItemsSource = rows;
        return grid;
    }

    private static Window Host(KeplerGrid grid)
    {
        var window = new Window { Width = 400, Height = 160, Content = grid };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static void PressKey(KeplerGrid grid, Window window, Key key, RawInputModifiers modifiers = RawInputModifiers.None, PhysicalKey physical = PhysicalKey.None, string? text = null)
    {
        grid.Focus();
        window.KeyPress(key, modifiers, physical, text);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Click(KeplerGrid grid, Window window, double localX, double localY, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        var point = grid.Rows!.TranslatePoint(new Point(localX, localY), window)!.Value;
        window.MouseDown(point, MouseButton.Left, modifiers);
        window.MouseUp(point, MouseButton.Left, modifiers);
        Dispatcher.UIThread.RunJobs();
    }

    private static double RowY(int index) => index * 24 + 12;   // row centers in presenter space

    private static object? Current(KeplerGrid grid, int row) => grid.View[row];

    private static string[] Ranges(KeplerGrid grid) => grid.SelectedItemRanges.Select(r => r.ToString()).ToArray();

    [AvaloniaFact]
    public void Arrow_down_moves_the_currency_and_the_selection_follows()
    {
        var rows = CellRows();
        var grid = Grid(rows);
        var window = Host(grid);

        var changed = new List<object?>();
        grid.CurrentChanged += (_, e) => changed.Add(e.Item);

        PressKey(grid, window, Key.Down);
        Assert.Same(rows[0], grid.CurrentItem);
        Assert.Equal(["0"], Ranges(grid));
        Assert.Equal([rows[0]], changed);
        Assert.True(grid.Rows!.RealizedRows.Single(r => r.Index == 0).IsCurrent);

        PressKey(grid, window, Key.Down);
        Assert.Same(rows[1], grid.CurrentItem);
        Assert.Equal(["1"], Ranges(grid));
    }

    [AvaloniaFact]
    public void The_first_navigation_key_places_the_currency_on_the_selected_row()
    {
        var rows = CellRows();
        var grid = Grid(rows);
        var window = Host(grid);

        grid.SelectedIndex = 2;   // a programmatic selection carries no currency
        Assert.Null(grid.CurrentItem);

        PressKey(grid, window, Key.Down);
        Assert.Same(rows[2], grid.CurrentItem);   // the key places it, it does not move off first
        Assert.Equal(["2"], Ranges(grid));

        PressKey(grid, window, Key.Down);   // from here on the keys move
        Assert.Same(rows[3], grid.CurrentItem);
        Assert.Equal(["3"], Ranges(grid));
    }

    [AvaloniaFact]
    public void A_plain_move_preserves_an_extended_selection_by_default()
    {
        var rows = CellRows();
        var grid = Grid(rows);
        var window = Host(grid);

        Click(grid, window, 50, RowY(1), RawInputModifiers.Control);
        Click(grid, window, 50, RowY(3), RawInputModifiers.Control);
        Assert.Equal(["1", "3"], Ranges(grid));
        Assert.Same(rows[3], grid.CurrentItem);   // the click moved the currency too

        PressKey(grid, window, Key.Down);
        Assert.Same(rows[4], grid.CurrentItem);   // the currency moves through the selection
        Assert.Equal(["1", "3"], Ranges(grid));
    }

    [AvaloniaFact]
    public void PreserveExtendedSelection_false_collapses_the_selection_onto_the_target()
    {
        var rows = CellRows();
        var grid = Grid(rows);
        grid.PreserveExtendedSelection = false;
        var window = Host(grid);

        Click(grid, window, 50, RowY(1), RawInputModifiers.Control);
        Click(grid, window, 50, RowY(3), RawInputModifiers.Control);

        PressKey(grid, window, Key.Down);
        Assert.Equal(["4"], Ranges(grid));
    }

    [AvaloniaFact]
    public void SynchronizeSelectionWithCurrent_false_moves_the_currency_only()
    {
        var rows = CellRows();
        var grid = Grid(rows);
        grid.SynchronizeSelectionWithCurrent = false;
        var window = Host(grid);

        Click(grid, window, 50, RowY(1));

        PressKey(grid, window, Key.Down);
        Assert.Same(rows[2], grid.CurrentItem);
        Assert.Equal(["1"], Ranges(grid));   // the selection stayed put
    }

    [AvaloniaFact]
    public void Shift_down_extends_the_range_from_the_navigation_anchor()
    {
        var rows = CellRows();
        var grid = Grid(rows);
        var window = Host(grid);

        Click(grid, window, 50, RowY(1));

        PressKey(grid, window, Key.Down, RawInputModifiers.Shift);
        Assert.Equal(["1..2"], Ranges(grid));

        PressKey(grid, window, Key.Down, RawInputModifiers.Shift);
        Assert.Equal(["1..3"], Ranges(grid));
        Assert.Same(rows[3], grid.CurrentItem);
    }

    [AvaloniaFact]
    public void Ctrl_arrows_move_the_currency_without_touching_the_selection()
    {
        var rows = CellRows();
        var grid = Grid(rows);
        var window = Host(grid);

        Click(grid, window, 50, RowY(1));

        PressKey(grid, window, Key.Down, RawInputModifiers.Control);
        Assert.Same(rows[2], grid.CurrentItem);
        Assert.Equal(["1"], Ranges(grid));
    }

    [AvaloniaFact]
    public void RowOnly_ignores_the_horizontal_keys()
    {
        var rows = CellRows();
        var grid = Grid(rows);
        var window = Host(grid);

        Click(grid, window, 150, RowY(1));
        Assert.Null(grid.CurrentColumn);   // row-only currency carries no column

        PressKey(grid, window, Key.Right);
        Assert.Null(grid.CurrentColumn);
        Assert.Same(rows[1], grid.CurrentItem);
    }

    [AvaloniaFact]
    public void CellOnly_moves_cell_to_cell()
    {
        var rows = CellRows();
        var grid = Grid(rows);
        grid.NavigationBehavior = NavigationBehavior.CellOnly;
        var window = Host(grid);

        Click(grid, window, 150, RowY(1));   // row 1, column F1
        Assert.Equal("F1", grid.CurrentColumnFieldName);

        PressKey(grid, window, Key.Right);
        Assert.Equal("F2", grid.CurrentColumnFieldName);
        Assert.Same(rows[1], grid.CurrentItem);

        PressKey(grid, window, Key.Down);
        Assert.Same(rows[2], grid.CurrentItem);
        Assert.Equal("F2", grid.CurrentColumnFieldName);
        Assert.True(grid.Rows!.RealizedRows.Single(r => r.Index == 2).Cells.Single(c => c.Column!.FieldName == "F2").IsCurrent);
    }

    [AvaloniaFact]
    public void Tab_wraps_into_the_next_row()
    {
        var rows = CellRows();
        var grid = Grid(rows);
        grid.NavigationBehavior = NavigationBehavior.CellOnly;
        var window = Host(grid);

        Click(grid, window, 350, RowY(1));   // row 1, last column

        PressKey(grid, window, Key.Tab, physical: PhysicalKey.Tab, text: "\t");
        Assert.Same(rows[2], grid.CurrentItem);
        Assert.Equal("F0", grid.CurrentColumnFieldName);

        PressKey(grid, window, Key.Tab, RawInputModifiers.Shift, PhysicalKey.Tab, "\t");
        Assert.Same(rows[1], grid.CurrentItem);   // Shift+Tab wraps back up
        Assert.Equal("F3", grid.CurrentColumnFieldName);
    }

    [AvaloniaFact]
    public void PageUp_and_PageDown_move_a_viewport_of_rows()
    {
        var rows = CellRows(30);
        var grid = Grid(rows);
        var window = Host(grid);

        grid.MoveCurrentToIndex(5);
        var pageRows = Math.Max(1, (int)(grid.Rows!.Viewport.Height / grid.Rows.RowHeight));

        PressKey(grid, window, Key.PageDown);
        Assert.Same(rows[5 + pageRows], grid.CurrentItem);

        var pageUps = (5 + pageRows - 1) / pageRows + 1;   // past the top: the clamp catches it
        for (var i = 0; i < pageUps; i++)
        {
            PressKey(grid, window, Key.PageUp);
        }

        Assert.Same(rows[0], grid.CurrentItem);   // clamped at the top
    }

    [AvaloniaFact]
    public void Home_and_End_jump_to_the_ends()
    {
        var rows = CellRows(30);
        var grid = Grid(rows);
        var window = Host(grid);

        grid.MoveCurrentToIndex(10);

        PressKey(grid, window, Key.End);
        Assert.Same(rows[^1], grid.CurrentItem);

        PressKey(grid, window, Key.Home);
        Assert.Same(rows[0], grid.CurrentItem);
    }

    [AvaloniaFact]
    public void NavigationBehavior_None_ignores_the_keyboard()
    {
        var rows = CellRows();
        var grid = Grid(rows);
        grid.NavigationBehavior = NavigationBehavior.None;
        var window = Host(grid);

        PressKey(grid, window, Key.Down);
        Assert.Null(grid.CurrentItem);
        Assert.Empty(Ranges(grid));
    }

    [AvaloniaFact]
    public void Space_toggles_the_current_row()
    {
        var rows = CellRows();
        var grid = Grid(rows);
        var window = Host(grid);

        Click(grid, window, 50, RowY(1));
        Assert.Equal(["1"], Ranges(grid));

        PressKey(grid, window, Key.Space, physical: PhysicalKey.Space, text: " ");
        Assert.Empty(Ranges(grid));

        PressKey(grid, window, Key.Space, physical: PhysicalKey.Space, text: " ");
        Assert.Equal(["1"], Ranges(grid));
    }

    [AvaloniaFact]
    public void Space_toggles_the_current_cell_in_cell_unit()
    {
        var rows = CellRows();
        var grid = Grid(rows);
        grid.SelectionUnit = SelectionUnit.Cell;
        var window = Host(grid);

        Click(grid, window, 150, RowY(1));   // cell (1, F1)
        Assert.Single(grid.SelectedCellRanges);

        PressKey(grid, window, Key.Space, physical: PhysicalKey.Space, text: " ");
        Assert.Empty(grid.SelectedCellRanges);

        PressKey(grid, window, Key.Space, physical: PhysicalKey.Space, text: " ");
        Assert.True(grid.SelectedCellRanges[0].Contains(1, 1));
    }

    [AvaloniaFact]
    public void Canceling_CurrentChanging_keeps_the_currency()
    {
        var rows = CellRows();
        var grid = Grid(rows);
        var window = Host(grid);

        Click(grid, window, 50, RowY(1));
        grid.CurrentChanging += (_, e) => e.Cancel = true;

        PressKey(grid, window, Key.Down);
        Assert.Same(rows[1], grid.CurrentItem);
        Assert.Equal(["1"], Ranges(grid));   // the selection sync is skipped with the move
    }

    [AvaloniaFact]
    public void A_sort_reset_keeps_the_currency_on_its_item()
    {
        var rows = CellRows(3, shuffled: true);   // R3, R2, R1
        var grid = Grid(rows, columns: 1);
        var window = Host(grid);

        Click(grid, window, 50, RowY(0));   // currency on R3

        var headers = grid.Headers!;
        var header = headers.TranslatePoint(new Point(50, headers.Bounds.Height / 2), window)!.Value;
        window.MouseDown(header, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(header, MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(["F0"], grid.View.SortDescriptions.Select(d => d.PropertyName));
        Assert.Same(rows[0], grid.CurrentItem);   // the reset remapped the currency by identity
        Assert.Equal(2, grid.View.IndexOf(grid.CurrentItem!));
    }

    [AvaloniaFact]
    public void Removing_items_shifts_the_currency()
    {
        var rows = CellRows(6);
        var grid = Grid(rows);
        var window = Host(grid);

        Click(grid, window, 50, RowY(3));

        rows.RemoveAt(0);
        Dispatcher.UIThread.RunJobs();
        Assert.Same(rows[2], grid.CurrentItem);   // the same item, one row up

        rows.RemoveAt(2);   // remove the current item itself (R4)
        Dispatcher.UIThread.RunJobs();
        Assert.Same(rows[1], grid.CurrentItem);   // the item that took its place (R3)
    }

    [AvaloniaFact]
    public void The_row_selector_selects_and_marks_the_current_row()
    {
        var rows = CellRows();
        var grid = Grid(rows);
        grid.ShowRowSelector = true;
        var window = Host(grid);

        Click(grid, window, 12, RowY(2));   // inside the 24px selector pane

        Assert.Equal(["2"], Ranges(grid));
        Assert.Same(rows[2], grid.CurrentItem);
        Assert.All(grid.Rows!.RealizedRows, row => Assert.Equal(row.Index == 2, row.IsCurrent));

        grid.SelectionUnit = SelectionUnit.Cell;   // the unit switch resets the selection
        Click(grid, window, 12, RowY(4), RawInputModifiers.Control);
        Assert.Equal(["4"], Ranges(grid));   // the selector works on the row dimension
        Assert.Empty(grid.SelectedCellRanges);
    }

    [AvaloniaFact]
    public void Bringing_an_item_into_view_scrolls_to_it()
    {
        var rows = CellRows(40);
        var grid = Grid(rows);
        var window = Host(grid);

        grid.BringItemIntoView(rows[30]);
        Dispatcher.UIThread.RunJobs();

        Assert.True(grid.Rows!.Offset.Y > 0);
        Assert.Contains(grid.Rows.RealizedRows, row => row.Index == 30);
    }

    [AvaloniaFact]
    public void Navigating_past_the_viewport_scrolls_the_current_item_into_view()
    {
        var rows = CellRows(40);
        var grid = Grid(rows);
        var window = Host(grid);

        PressKey(grid, window, Key.End);

        Assert.Same(rows[^1], grid.CurrentItem);
        Assert.True(grid.Rows!.Offset.Y > 0);
        Assert.Contains(grid.Rows.RealizedRows, row => row.Index == 39);
    }

    [AvaloniaFact]
    public void HideSelection_blanks_the_visuals_while_the_grid_is_unfocused()
    {
        var rows = CellRows();
        var grid = Grid(rows);
        grid.HideSelection = true;
        var textBox = new TextBox();
        var layout = new global::Avalonia.Controls.Grid();
        layout.RowDefinitions.Add(new RowDefinition(GridLength.Star));
        layout.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        global::Avalonia.Controls.Grid.SetRow(grid, 0);
        global::Avalonia.Controls.Grid.SetRow(textBox, 1);
        layout.Children.Add(grid);
        layout.Children.Add(textBox);
        var window = new Window { Width = 400, Height = 160, Content = layout };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        grid.Focus();
        Click(grid, window, 50, RowY(1));
        Assert.True(grid.Rows!.RealizedRows.Single(r => r.Index == 1).IsSelected);

        textBox.Focus();
        Dispatcher.UIThread.RunJobs();
        Assert.All(grid.Rows.RealizedRows, row => Assert.False(row.IsSelected));   // visuals blanked

        grid.Focus();
        Dispatcher.UIThread.RunJobs();
        Assert.True(grid.Rows.RealizedRows.Single(r => r.Index == 1).IsSelected);   // and restored
        Assert.Single(grid.SelectedItems);   // the state was never touched
    }

    [AvaloniaFact]
    public void The_current_cell_carries_a_visible_frame_while_not_editing()
    {
        var grid = Grid(CellRows());
        Host(grid);
        grid.Focus();

        grid.MoveCurrentToIndex(1, 2);

        var current = EditTestHelpers.Cell(grid, 1, 2);
        Assert.True(current.IsCurrent);
        Assert.Equal(new Thickness(1), current.BorderThickness);   // the frame is painted
        Assert.NotNull(current.BorderBrush);

        Assert.False(EditTestHelpers.Cell(grid, 1, 0).IsCurrent);   // only the current cell frames
        Assert.False(EditTestHelpers.Cell(grid, 3, 2).IsCurrent);

        grid.MoveCurrentToIndex(3, 0);   // the frame follows the currency
        Assert.False(current.IsCurrent);
        Assert.True(EditTestHelpers.Cell(grid, 3, 0).IsCurrent);
    }

    [AvaloniaFact]
    public void Editing_keeps_the_current_frame_on_the_editing_cell()
    {
        var grid = Grid(CellRows());
        Host(grid);
        grid.Focus();

        grid.MoveCurrentToIndex(1, 2);
        grid.BeginEdit();

        Assert.True(EditTestHelpers.Cell(grid, 1, 2).IsCurrent);
        Assert.Equal(new Thickness(1), EditTestHelpers.Cell(grid, 1, 2).BorderThickness);

        grid.CancelEdit();
        Assert.False(grid.IsEditingCell);
        Assert.True(EditTestHelpers.Cell(grid, 1, 2).IsCurrent);   // the frame survives the editor swap back
    }
}
