using System.Collections.ObjectModel;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Avalonia.Threading;
using KeplerGrid.Controls;
using KeplerGrid.Data;
using Xunit;

namespace KeplerGrid.Tests.Avalonia;

/// <summary>
/// The advanced filter tool window: the header context menu offers "Advanced filter…" per the
/// mode and the column's gate, the window loads the column's criterion tree (leaves editing
/// through the column's own cell editor), Apply writes the built criterion into the view and
/// clears the column's auto-filter values in Always mode, placeholders pass custom criteria
/// through, and Cancel touches nothing.
/// </summary>
public class AdvancedFilterTests
{
    private class Row
    {
        public string Name { get; set; } = "";
        public int Age { get; set; }
    }

    private static ObservableCollection<Row> People() =>
        new(Enumerable.Range(1, 4).Select(i => new Row { Name = $"Person {i}", Age = 15 + i * 5 }).ToList());

    private static KeplerGrid Grid()
    {
        var grid = new KeplerGrid();
        grid.Columns.Add(new Column { FieldName = "Name", Width = new GridLength(150) });
        grid.Columns.Add(new Column { FieldName = "Age", Width = new GridLength(100) });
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

    private static AdvancedFilterEditor EditorOf(KeplerGrid grid) =>
        grid.AdvancedFilterWindow!.GetVisualDescendants().OfType<AdvancedFilterEditor>().Single();

    /// <summary>The window is the test's own second window — the headless framework does not close it, and an open TextBox's caret timer hangs the next test.</summary>
    private static void CloseFilter(KeplerGrid grid)
    {
        grid.AdvancedFilterWindow?.Close();
        Dispatcher.UIThread.RunJobs();
    }

    // ---- Entry ---------------------------------------------------------------------------------

    [AvaloniaFact]
    public void The_header_menu_offers_the_advanced_filter_entry()
    {
        var grid = Grid();
        var window = Host(grid);

        RightClickHeader(grid, window, "Age");

        var entry = MenuEntry(grid, "Advanced filter…");
        entry.Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.NotNull(grid.AdvancedFilterWindow);
        Assert.True(grid.AdvancedFilterWindow!.IsVisible);
        Assert.Contains("Age", grid.AdvancedFilterWindow.Title);
        CloseFilter(grid);
    }

    [AvaloniaFact]
    public void AdvancedFilterMode_None_hides_the_entry()
    {
        var grid = Grid();
        grid.AdvancedFilterMode = AdvancedFilterMode.None;
        var window = Host(grid);

        RightClickHeader(grid, window, "Age");

        Assert.DoesNotContain(grid.HeaderContextMenu!.Items.OfType<MenuItem>(), i => Equals(i.Header, "Advanced filter…"));
        Assert.False(grid.CanShowAdvancedFilter);
    }

    [AvaloniaFact]
    public void A_column_marked_unavailable_is_not_offered()
    {
        var grid = Grid();
        grid.View.ItemProperties["Age"]!.AllowAdvancedFilter = false;
        var window = Host(grid);

        RightClickHeader(grid, window, "Age");

        Assert.DoesNotContain(grid.HeaderContextMenu!.Items.OfType<MenuItem>(), i => Equals(i.Header, "Advanced filter…"));
        grid.ShowAdvancedFilter(grid.Columns["Age"]!);   // and the direct call refuses too
        Assert.Null(grid.AdvancedFilterWindow);
    }

    // ---- Editing and apply ---------------------------------------------------------------------

    [AvaloniaFact]
    public void The_leaf_edits_its_operand_through_the_column_cell_editor()
    {
        var grid = Grid();
        var window = Host(grid);
        RightClickHeader(grid, window, "Name");
        MenuEntry(grid, "Advanced filter…").Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();

        var editor = EditorOf(grid);
        var host = editor.GetVisualDescendants().OfType<CellContainer>().Single();
        Assert.True(host.IsEditing);
        Assert.Equal("Name", host.Column!.FieldName);
        Assert.IsType<TextBox>(KeplerGrid.FindEditorControl(host));   // the column's text editor
    }

    [AvaloniaFact]
    public void Apply_writes_the_built_criterion_into_the_view()
    {
        var grid = Grid();
        var window = Host(grid);
        RightClickHeader(grid, window, "Name");
        MenuEntry(grid, "Advanced filter…").Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();

        var editor = EditorOf(grid);
        var host = editor.GetVisualDescendants().OfType<CellContainer>().Single();
        ((TextBox)KeplerGrid.FindEditorControl(host)!).Text = "2";   // contains "2": Person 2 only

        editor.OkCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.Null(grid.AdvancedFilterWindow);   // applied and closed
        var criterion = grid.View.ItemProperties["Name"]!.FilterCriterion;
        Assert.NotNull(criterion);
        Assert.Equal(Filter.Contains("2"), criterion);

        var names = grid.View.OfType<Row>().Select(r => r.Name).ToList();
        Assert.Equal(new[] { "Person 2" }, names);
        CloseFilter(grid);
    }

    [AvaloniaFact]
    public void Loading_an_existing_criterion_shows_its_tree_and_applies_unchanged()
    {
        var grid = Grid();
        var window = Host(grid);
        var existing = Filter.Or(Filter.GreaterThan(25), Filter.IsNull);
        grid.View.ItemProperties["Age"]!.FilterCriterion = existing;
        grid.View.Refresh();

        RightClickHeader(grid, window, "Age");
        MenuEntry(grid, "Advanced filter…").Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();

        var editor = EditorOf(grid);
        var greaterLeaves = editor.GetVisualDescendants().OfType<ComboBox>()
            .Count(c => c.SelectedItem is ComboBoxItem { Content: string content } && content == "is greater than");
        Assert.Equal(1, greaterLeaves);   // the > 25 leaf is on screen, selected

        editor.OkCommand.Execute(null);   // untouched: the criterion applies back equal
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(existing, grid.View.ItemProperties["Age"]!.FilterCriterion);
        CloseFilter(grid);
    }

    [AvaloniaFact]
    public void A_custom_criterion_loads_as_a_placeholder_and_survives_apply()
    {
        var grid = Grid();
        var window = Host(grid);
        var custom = new NotDisplayableCriterion("the app's own predicate");
        grid.View.ItemProperties["Name"]!.FilterCriterion = custom;

        RightClickHeader(grid, window, "Name");
        MenuEntry(grid, "Advanced filter…").Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();

        var editor = EditorOf(grid);
        Assert.Contains("the app's own predicate", string.Join(" ",
            editor.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text)));

        editor.OkCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Same(custom, grid.View.ItemProperties["Name"]!.FilterCriterion);   // not lost
        CloseFilter(grid);
    }

    [AvaloniaFact]
    public void Cancel_closes_without_touching_the_criterion()
    {
        var grid = Grid();
        var window = Host(grid);
        RightClickHeader(grid, window, "Name");
        MenuEntry(grid, "Advanced filter…").Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();

        var editor = EditorOf(grid);
        ((TextBox)KeplerGrid.FindEditorControl(editor.GetVisualDescendants().OfType<CellContainer>().Single())!).Text = "2";
        editor.CancelCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.Null(grid.AdvancedFilterWindow);
        Assert.Null(grid.View.ItemProperties["Name"]!.FilterCriterion);
        Assert.Equal(4, grid.View.Count);
    }

    // (cancel already closed the window)

    // ---- The mode ------------------------------------------------------------------------------

    [AvaloniaFact]
    public void Applying_in_Always_mode_clears_the_column_auto_filter_values()
    {
        var grid = Grid();
        grid.AdvancedFilterMode = AdvancedFilterMode.Always;
        var window = Host(grid);

        grid.View.ItemProperties["Age"]!.AutoFilterValues.Add(20);
        grid.View.Refresh();
        Assert.Single(grid.View);   // the auto-filter is in force

        RightClickHeader(grid, window, "Age");
        MenuEntry(grid, "Advanced filter…").Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();
        var editor = EditorOf(grid);
        var host = editor.GetVisualDescendants().OfType<CellContainer>().Single();
        ((TextBox)KeplerGrid.FindEditorControl(host)!).Text = "30";

        editor.OkCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.Empty(grid.View.ItemProperties["Age"]!.AutoFilterValues);   // the criterion is the whole filter now
        Assert.Equal("Person 3", grid.View.OfType<Row>().Single().Name);
        CloseFilter(grid);
    }

    [AvaloniaFact]
    public void Applying_in_WithAutoFilter_mode_keeps_the_column_auto_filter_values()
    {
        var grid = Grid();   // the default mode
        var window = Host(grid);

        grid.View.ItemProperties["Age"]!.AutoFilterValues.Add(20);
        grid.View.Refresh();
        Assert.Single(grid.View);

        RightClickHeader(grid, window, "Age");
        MenuEntry(grid, "Advanced filter…").Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();
        var editor = EditorOf(grid);
        var host = editor.GetVisualDescendants().OfType<CellContainer>().Single();
        ((TextBox)KeplerGrid.FindEditorControl(host)!).Text = "20";

        editor.OkCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.Single(grid.View.ItemProperties["Age"]!.AutoFilterValues);   // untouched: both filters gate
        Assert.Equal("Person 1", grid.View.OfType<Row>().Single().Name);
        CloseFilter(grid);
    }
}
