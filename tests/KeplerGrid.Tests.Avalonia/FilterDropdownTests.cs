using System;
using System.Collections.ObjectModel;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Data;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using KeplerGrid;
using KeplerGrid.Controls;
using KeplerGrid.Data;
using Xunit;

namespace KeplerGrid.Tests.Avalonia;

/// <summary>
/// The header auto-filter dropdown: the filter button opens a checklist of the column's
/// distinct values (null as an explicit item, foreign keys shown as display values while the
/// keys are checked), checking rows syncs the property's AutoFilterValues live, select-all and
/// clear-all cover the listed values, programmatic values show as checked, the column gates
/// hide the button, a custom item template styles the rows, opening another column replaces
/// the popup, and the button never toggles the sort.
/// </summary>
public class FilterDropdownTests
{
    public sealed class AutoFilterPerson
    {
        public string Name { get; set; } = "";

        public int Age { get; set; }

        public string? City { get; set; }

        public int Department { get; set; }
    }

    private static readonly object[] Departments =
    {
        new { Id = 1, Title = "Engineering" },
        new { Id = 2, Title = "Sales" },
        new { Id = 3, Title = "Support" },
    };

    private static ObservableCollection<AutoFilterPerson> People() => new(
    [
        new AutoFilterPerson { Name = "Anna", Age = 30, City = "Berlin", Department = 1 },
        new AutoFilterPerson { Name = "Bob", Age = 40, City = "Amsterdam", Department = 2 },
        new AutoFilterPerson { Name = "Celine", Age = 50, City = null, Department = 1 },
    ]);

    private static KeplerGrid Grid(ObservableCollection<AutoFilterPerson> people)
    {
        var grid = new KeplerGrid();
        grid.Columns.Add(new Column { FieldName = "Name", Width = new GridLength(100) });
        grid.Columns.Add(new Column { FieldName = "Age", Width = new GridLength(100) });
        grid.Columns.Add(new Column { FieldName = "City", Width = new GridLength(100) });
        grid.ItemsSource = people;
        return grid;
    }

    private static Window Host(KeplerGrid grid)
    {
        var window = new Window { Width = 400, Height = 400, Content = grid };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static HeaderContainer Header(KeplerGrid grid, string fieldName) =>
        grid.Headers!.RealizedHeaders.Single(h => h.Column!.FieldName == fieldName);

    /// <summary>The center of the header's filter button: the zone left of the right grip.</summary>
    private static Point FilterButtonPoint(KeplerGrid grid, Window window, string fieldName)
    {
        var header = Header(grid, fieldName);
        var x = header.Bounds.Width - HeaderContainer.GripWidth - (HeaderContainer.FilterButtonWidth / 2);
        return header.TranslatePoint(new Point(x, header.Bounds.Height / 2), window)!.Value;
    }

    private static void ClickFilterButton(KeplerGrid grid, Window window, string fieldName)
    {
        var point = FilterButtonPoint(grid, window, fieldName);
        window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    private static AutoFilterDropdown Dropdown(KeplerGrid grid) =>
        (AutoFilterDropdown)((Border)grid.Headers!.FilterPopup!.Child!).Child!;

    private static void ClickCommand(AutoFilterDropdown dropdown, string text)
    {
        var button = dropdown.GetVisualDescendants().OfType<Button>().Single(b => (b.Content as string) == text);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void The_filter_button_opens_the_dropdown_with_distinct_values()
    {
        var grid = Grid(People());
        var window = Host(grid);

        Assert.True(Header(grid, "City").ShowFilterButton);   // an auto-filterable column shows the button

        ClickFilterButton(grid, window, "City");

        Assert.True(grid.Headers!.FilterPopup!.IsOpen);
        Assert.Same(grid.Columns["City"], grid.Headers.ActiveFilterColumn);
        Assert.Equal(["Amsterdam", "Berlin", AutoFilterDropdown.NullItemText],
            Dropdown(grid).Rows.Select(r => (string?)r.Content));
    }

    [AvaloniaFact]
    public void Checking_a_value_filters_the_view_immediately()
    {
        var grid = Grid(People());
        var window = Host(grid);

        ClickFilterButton(grid, window, "City");
        var rows = Dropdown(grid).Rows;

        rows[0].IsChecked = true;   // Amsterdam
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(["Amsterdam"], grid.View.ItemProperties["City"]!.AutoFilterValues);
        Assert.Single(grid.View);
        Assert.All(grid.View, item => Assert.Equal("Amsterdam", ((AutoFilterPerson)item).City));

        rows[0].IsChecked = false;
        Dispatcher.UIThread.RunJobs();

        Assert.Empty(grid.View.ItemProperties["City"]!.AutoFilterValues);
        Assert.Equal(3, grid.View.Count);
    }

    [AvaloniaFact]
    public void Null_values_get_an_explicit_item()
    {
        var grid = Grid(People());
        var window = Host(grid);

        ClickFilterButton(grid, window, "City");
        var rows = Dropdown(grid).Rows;

        Assert.Equal(AutoFilterDropdown.NullItemText, rows[^1].Content);

        rows[^1].IsChecked = true;
        Dispatcher.UIThread.RunJobs();

        Assert.Contains(null, (System.Collections.Generic.IEnumerable<object?>)grid.View.ItemProperties["City"]!.AutoFilterValues);
        Assert.Single(grid.View);
        Assert.All(grid.View, item => Assert.Null(((AutoFilterPerson)item).City));
    }

    [AvaloniaFact]
    public void Select_all_and_clear_all_cover_the_listed_values()
    {
        var grid = Grid(People());
        var window = Host(grid);

        ClickFilterButton(grid, window, "City");
        var dropdown = Dropdown(grid);

        ClickCommand(dropdown, "Clear all");
        Assert.Empty(grid.View.ItemProperties["City"]!.AutoFilterValues);
        Assert.All(dropdown.Rows, row => Assert.NotEqual(true, row.IsChecked));

        ClickCommand(dropdown, "Select all");
        Assert.Equal(new object?[] { "Amsterdam", "Berlin", null }, grid.View.ItemProperties["City"]!.AutoFilterValues);
        Assert.All(dropdown.Rows, row => Assert.True(row.IsChecked));
    }

    [AvaloniaFact]
    public void FK_columns_show_display_values_and_check_the_keys()
    {
        var people = People();
        var grid = Grid(people);
        grid.Columns.Add(new Column { FieldName = "Department", Width = new GridLength(100) });
        grid.View.ItemProperties["Department"]!.ForeignKeyConfiguration = new ForeignKeyConfiguration
        {
            ItemsSource = Departments,
            ValuePath = "Id",
            DisplayMemberPath = "Title",
        };
        var window = Host(grid);

        ClickFilterButton(grid, window, "Department");
        var dropdown = Dropdown(grid);

        // The checklist lists the values that occur in the data (the lookup's full set is irrelevant).
        Assert.Equal(["Engineering", "Sales"], dropdown.Rows.Select(r => (string?)r.Content));

        dropdown.Rows[0].IsChecked = true;   // "Engineering"
        Dispatcher.UIThread.RunJobs();

        Assert.Equal([1], grid.View.ItemProperties["Department"]!.AutoFilterValues.Cast<int>());
        Assert.Equal(2, grid.View.Count);
        Assert.All(grid.View, item => Assert.Equal(1, ((AutoFilterPerson)item).Department));
    }

    [AvaloniaFact]
    public void The_checklist_uses_the_property_distinct_values_comparer()
    {
        var people = People();
        people.Add(new AutoFilterPerson { Name = "Dana", Age = 60, City = "BERLIN", Department = 2 });
        var grid = Grid(people);
        var property = grid.View.ItemProperties["City"]!;
        property.DistinctValuesEqualityComparer = StringComparer.OrdinalIgnoreCase;   // one Berlin, not two
        property.AutoFilterValues.Add("berlin");   // programmatic, in yet another case
        var window = Host(grid);

        ClickFilterButton(grid, window, "City");
        var dropdown = Dropdown(grid);

        Assert.Equal(["Amsterdam", "Berlin", "(empty)"], dropdown.Rows.Select(r => (string?)r.Content));

        var berlin = dropdown.Rows[1];
        Assert.True(berlin.IsChecked);   // the comparer finds the programmatic "berlin", as the view's filter does

        berlin.IsChecked = false;   // and unchecking removes that entry, not a "Berlin" that is not there
        Assert.Empty(property.AutoFilterValues);
        Assert.Equal(4, grid.View.Count);
    }

    [AvaloniaFact]
    public void Programmatic_values_show_as_checked_and_mark_the_button_active()
    {
        var grid = Grid(People());
        grid.View.ItemProperties["City"]!.AutoFilterValues.Add("Berlin");
        var window = Host(grid);

        Assert.True(Header(grid, "City").IsFilterActive);

        ClickFilterButton(grid, window, "City");
        var rows = Dropdown(grid).Rows;

        Assert.NotEqual(true, rows[0].IsChecked);   // Amsterdam
        Assert.True(rows[1].IsChecked);             // Berlin
        Assert.NotEqual(true, rows[2].IsChecked);   // (empty)
    }

    [AvaloniaFact]
    public void Gated_columns_have_no_filter_button()
    {
        var grid = Grid(People());
        grid.Columns["City"]!.AllowFilter = false;
        grid.View.ItemProperties["Age"]!.AllowAutoFilter = false;
        var window = Host(grid);

        Assert.False(Header(grid, "City").ShowFilterButton);
        Assert.False(Header(grid, "Age").ShowFilterButton);
        Assert.True(Header(grid, "Name").ShowFilterButton);
    }

    [AvaloniaFact]
    public void A_custom_item_template_renders_the_values()
    {
        var grid = Grid(People());
        grid.Columns["City"]!.AutoFilterItemTemplate = new FuncDataTemplate<string>((text, _) =>
            new TextBlock { Text = text, FontWeight = FontWeight.Bold });
        var window = Host(grid);

        ClickFilterButton(grid, window, "City");

        var rendered = Dropdown(grid).Rows
            .SelectMany(row => row.GetVisualDescendants().OfType<TextBlock>())
            .Where(block => block.FontWeight == FontWeight.Bold)
            .Select(block => block.Text)
            .ToList();
        Assert.Equal(["Amsterdam", "Berlin", AutoFilterDropdown.NullItemText], rendered);   // the "(empty)" row is a string too
    }

    [AvaloniaFact]
    public void Opening_another_column_replaces_the_popup()
    {
        var grid = Grid(People());
        var window = Host(grid);

        ClickFilterButton(grid, window, "City");
        var first = grid.Headers!.FilterPopup;
        Assert.NotNull(first);

        // The light dismiss eats the first outside click (it closes the popup); the second
        // click reaches the new column's button.
        ClickFilterButton(grid, window, "Age");
        ClickFilterButton(grid, window, "Age");

        Assert.NotSame(first, grid.Headers.FilterPopup);
        Assert.Same(grid.Columns["Age"], grid.Headers.ActiveFilterColumn);
        Assert.Single(grid.Headers.Children.OfType<Popup>());   // the old one left the tree
    }

    [AvaloniaFact]
    public void AutoFilterMode_is_mirrored_to_the_view()
    {
        var grid = Grid(People());
        var window = Host(grid);

        grid.AutoFilterMode = AutoFilterMode.Or;
        Assert.Equal(AutoFilterMode.Or, grid.View.AutoFilterMode);

        grid.ItemsSource = People();   // a rebind keeps the mode
        Assert.Equal(AutoFilterMode.Or, grid.View.AutoFilterMode);
    }

    [AvaloniaFact]
    public void Unchecking_every_value_restores_the_button_glyph()
    {
        var grid = Grid(People());
        var window = Host(grid);

        ClickFilterButton(grid, window, "City");
        Dropdown(grid).Rows[0].IsChecked = true;   // Amsterdam
        grid.Headers!.CloseFilterPopup();

        Assert.True(Header(grid, "City").IsFilterActive);

        ClickFilterButton(grid, window, "City");
        ClickCommand(Dropdown(grid), "Clear all");
        grid.Headers.CloseFilterPopup();

        Assert.False(Header(grid, "City").IsFilterActive);
        var button = Header(grid, "City").GetVisualChildren().OfType<Button>().Single();
        Assert.NotNull(button.Foreground);   // a local null would beat the theme and leave the glyph brushless
    }

    [AvaloniaFact]
    public void The_filter_button_does_not_toggle_the_sort()
    {
        var grid = Grid(People());
        var window = Host(grid);

        ClickFilterButton(grid, window, "City");

        Assert.Empty(grid.View.SortDescriptions);
        Assert.True(grid.Headers!.FilterPopup!.IsOpen);   // the click went to the dropdown, not the header body
    }
}
