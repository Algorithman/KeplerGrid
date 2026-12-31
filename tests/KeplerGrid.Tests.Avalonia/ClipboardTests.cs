using System.Collections.ObjectModel;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using KeplerGrid.Clipboard;
using KeplerGrid.Data;
using Xunit;

namespace KeplerGrid.Tests.Avalonia;

/// <summary>
/// Copying to the clipboard: Ctrl+C puts the selection on the clipboard in every seeded format
/// at once, cells copy their display text (a foreign-key column copies its display value), the
/// row unit copies whole visible rows and the cell unit the selected rectangle — and with
/// AllowDragOut on, dragging selected content out carries the same transfer.
/// </summary>
public class ClipboardTests
{
    private static ObservableCollection<ControlPerson> People() =>
        new(Enumerable.Range(1, 3).Select(i => new ControlPerson { Id = i, Name = $"Person {i}", Age = 20 + i }));

    private static KeplerGrid Grid()
    {
        var grid = new KeplerGrid();
        grid.Columns.Add(new Column { FieldName = "Id", Width = new GridLength(90) });
        grid.Columns.Add(new Column { FieldName = "Name", Width = new GridLength(120) });
        grid.Columns.Add(new Column { FieldName = "Age", Width = new GridLength(90) });
        grid.ItemsSource = People();
        return grid;
    }

    private static Window Host(KeplerGrid grid)
    {
        var window = new Window { Width = 400, Height = 140, Content = grid };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static void Press(KeplerGrid grid, Window window, Key key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        grid.Focus();
        window.KeyPress(key, modifiers, PhysicalKey.None, null);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Click(KeplerGrid grid, Window window, string fieldName, int rowIndex, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        var column = grid.Columns[fieldName]!;
        var cell = grid.Rows!.CellAt(rowIndex, grid.Columns.IndexOf(column))
            ?? throw new InvalidOperationException($"cell {rowIndex}/{fieldName} not realized");
        var point = cell.TranslatePoint(new Point(cell.Bounds.Width / 2, cell.Bounds.Height / 2), window)!.Value;
        window.MouseDown(point, MouseButton.Left, modifiers);
        window.MouseUp(point, MouseButton.Left, modifiers);
        Dispatcher.UIThread.RunJobs();
    }

    private static async System.Threading.Tasks.Task<string> ClipboardText(Window window)
    {
        using var data = await window.Clipboard!.TryGetDataAsync();
        Assert.NotNull(data);
        return await data!.TryGetTextAsync() ?? string.Empty;
    }

    // ---- Copy -----------------------------------------------------------------------------------

    [AvaloniaFact]
    public async System.Threading.Tasks.Task CtrlC_puts_the_selection_on_the_clipboard_in_every_format()
    {
        var grid = Grid();
        var window = Host(grid);

        Click(grid, window, "Name", 1);
        Press(grid, window, Key.C, RawInputModifiers.Control);

        using var data = await window.Clipboard!.TryGetDataAsync();
        Assert.NotNull(data);
        Assert.Contains(DataFormat.Text, data!.Formats);
        Assert.Contains(KeplerGrid.CsvClipboardFormat, data.Formats);
        Assert.Contains(KeplerGrid.HtmlClipboardFormat, data.Formats);
        Assert.Contains("Person 2", await data.TryGetTextAsync());

        // The HTML format rides as UTF-8 CF_HTML bytes with zero-padded offsets: Excel's
        // reader refuses a UTF-16 string payload or space-padded ones.
        var html = data.Items.Single(i => i.Formats.Contains(KeplerGrid.HtmlClipboardFormat));
        var htmlBytes = await html.TryGetValueAsync(KeplerGrid.HtmlClipboardFormat);
        Assert.NotNull(htmlBytes);
        var envelope = System.Text.Encoding.UTF8.GetString(htmlBytes!);
        Assert.StartsWith("Version:0.9\r\nStartHTML:0000000", envelope);
        Assert.Contains("<table>", envelope);
        Assert.Contains("Person 2", envelope);
    }

    [AvaloniaFact]
    public async System.Threading.Tasks.Task Copying_the_row_selection_copies_the_visible_rows_with_a_title_row()
    {
        var grid = Grid();
        var window = Host(grid);

        Click(grid, window, "Name", 1);
        Press(grid, window, Key.C, RawInputModifiers.Control);

        Assert.Equal("Id\tName\tAge\r\n2\tPerson 2\t22", await ClipboardText(window));
    }

    [AvaloniaFact]
    public void Copying_a_cell_selection_copies_the_selected_rectangle_only()
    {
        var grid = Grid();
        grid.SelectionUnit = SelectionUnit.Cell;
        var window = Host(grid);

        Click(grid, window, "Name", 1);   // start the range
        Click(grid, window, "Age", 2, RawInputModifiers.Shift);   // extend to the rectangle

        var transfer = grid.CreateClipboardDataTransfer();
        Assert.NotNull(transfer);
        Assert.Equal("Name\tAge\r\nPerson 2\t22\r\nPerson 3\t23", transfer!.TryGetText());
    }

    [AvaloniaFact]
    public async System.Threading.Tasks.Task Copying_carries_the_display_values_of_foreign_keys()
    {
        var grid = Grid();
        var window = Host(grid);

        // The age column is keyed here: its copy shows the lookup's title, not the number.
        grid.View.ItemProperties["Age"]!.ForeignKeyConfiguration = new ForeignKeyConfiguration
        {
            ItemsSource = new[] { new { Key = 21, Title = "young" }, new { Key = 22, Title = "mature" } },
            ValuePath = "Key",
            DisplayMemberPath = "Title",
        };
        Dispatcher.UIThread.RunJobs();

        Click(grid, window, "Age", 0);   // Person 1, age 21
        Press(grid, window, Key.C, RawInputModifiers.Control);

        var text = await ClipboardText(window);
        Assert.Contains("young", text);
        Assert.DoesNotContain("\t21", text);   // the key never leaks into the copy
    }

    [AvaloniaFact]
    public void Copying_without_a_selection_does_nothing()
    {
        var grid = Grid();
        Host(grid);

        Assert.False(grid.CopyToClipboard());
        Assert.False(grid.CanCopyToClipboard);
    }

    [AvaloniaFact]
    public void A_replaced_exporter_changes_what_the_format_carries()
    {
        var grid = Grid();
        var window = Host(grid);
        grid.ClipboardExporters[KeplerGrid.CsvClipboardFormat] = new CsvClipboardExporter { Separator = ';', IncludeColumnHeaders = false };

        Click(grid, window, "Name", 1);
        var csv = grid.CreateClipboardDataTransfer()!.Items[0].TryGetRaw(KeplerGrid.CsvClipboardFormat) as string;
        Assert.NotNull(csv);
        Assert.DoesNotContain("Id,", csv);   // the header row is gone
        Assert.Contains(";", csv);           // the replacement's separator
    }

    // ---- Drag out -------------------------------------------------------------------------------

    [AvaloniaFact]
    public void Dragging_selected_content_out_carries_the_transfer_when_allowed()
    {
        var grid = Grid();
        grid.AllowDragOut = true;
        var window = Host(grid);

        Click(grid, window, "Name", 1);
        var cell = grid.Rows!.CellAt(1, 1)!;
        var start = cell.TranslatePoint(new Point(cell.Bounds.Width / 2, cell.Bounds.Height / 2), window)!.Value;
        window.MouseDown(start, MouseButton.Left, RawInputModifiers.None);
        window.MouseMove(start + new Point(30, 0), RawInputModifiers.None);
        window.MouseUp(start + new Point(30, 0), MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        // The headless platform has no drag source, so the operation itself degrades — but the
        // gesture carried the same multi-format transfer a copy would.
        Assert.NotNull(grid.LastDragTransfer);
        Assert.Contains(DataFormat.Text, grid.LastDragTransfer!.Formats);
        Assert.Contains("Person 2", grid.LastDragTransfer.TryGetText());
    }

    [AvaloniaFact]
    public void Dragging_selected_content_starts_no_drag_while_drag_out_is_off()
    {
        var grid = Grid();   // AllowDragOut defaults to false
        var window = Host(grid);

        Click(grid, window, "Name", 1);
        var cell = grid.Rows!.CellAt(1, 1)!;
        var start = cell.TranslatePoint(new Point(cell.Bounds.Width / 2, cell.Bounds.Height / 2), window)!.Value;
        window.MouseDown(start, MouseButton.Left, RawInputModifiers.None);
        window.MouseMove(start + new Point(30, 0), RawInputModifiers.None);
        window.MouseUp(start + new Point(30, 0), MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.Null(grid.LastDragTransfer);
        Assert.Single(grid.SelectedItems);   // the gesture stayed a selection gesture
    }
}
