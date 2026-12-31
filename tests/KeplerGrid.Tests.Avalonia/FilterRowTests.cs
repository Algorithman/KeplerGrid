using System;
using System.Collections.ObjectModel;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using KeplerGrid;
using KeplerGrid.Controls;
using KeplerGrid.Data;
using Xunit;

namespace KeplerGrid.Tests.Avalonia;

/// <summary>
/// The filter row: typed expressions parse through the M3 mini-expression language and apply
/// to the view per the apply delay (debounced, immediate, or on focus loss; Enter always
/// applies), a bare value means the property's default operator over the display text (so a
/// foreign key filters through its display values), unparsable text keeps the previous
/// criterion and flags the cell, per-cell and row-wide clears empty their scope, gates hide
/// editors, programmatic criteria seed the editors, and the row follows the horizontal scroll
/// in lockstep with the headers.
/// </summary>
public class FilterRowTests
{
    public sealed class FilterPerson
    {
        public string Name { get; set; } = "";

        public int Age { get; set; }

        public int Department { get; set; }
    }

    private static readonly object[] Departments =
    {
        new { Id = 1, Title = "Engineering" },
        new { Id = 2, Title = "Sales" },
        new { Id = 3, Title = "Support" },
    };

    private static ObservableCollection<FilterPerson> People() => new(
    [
        new FilterPerson { Name = "Alex Bauer", Age = 25, Department = 1 },
        new FilterPerson { Name = "Brigitte Costa", Age = 35, Department = 2 },
        new FilterPerson { Name = "Chen Dietrich", Age = 45, Department = 1 },
        new FilterPerson { Name = "Dana Eriksen", Age = 55, Department = 3 },
        new FilterPerson { Name = "Elias Fischer", Age = 30, Department = 2 },
    ]);

    private static KeplerGrid Grid(ObservableCollection<FilterPerson> people)
    {
        var grid = new KeplerGrid
        {
            ShowFilterRow = true,
            ApplyFilterDelay = 0,
        };
        grid.Columns.Add(new Column { FieldName = "Name", Width = new GridLength(100) });
        grid.Columns.Add(new Column { FieldName = "Age", Width = new GridLength(100) });
        grid.Columns.Add(new Column { FieldName = "Department", Width = new GridLength(100) });
        grid.ItemsSource = people;
        return grid;
    }

    private static Window Host(KeplerGrid grid)
    {
        var window = new Window { Width = 400, Height = 160, Content = grid };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static FilterCell Cell(KeplerGrid grid, string fieldName) =>
        grid.FilterRow!.RealizedCells.Single(c => c.Column!.FieldName == fieldName);

    private static FilterCriterion? Criterion(KeplerGrid grid, string fieldName) =>
        grid.View.ItemProperties[fieldName]!.FilterCriterion;

    [AvaloniaFact]
    public void Typing_an_expression_applies_it_to_the_view()
    {
        var people = People();
        var grid = Grid(people);
        var window = Host(grid);

        Cell(grid, "Age").Text = "> 30";
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(Filter.GreaterThan(30), Criterion(grid, "Age"));
        Assert.Equal(3, grid.View.Count);   // 25 leaves, 35/45/55 stay
        Assert.All(grid.Rows!.RealizedRows, row => Assert.True(((FilterPerson)row.Item!).Age > 30));
    }

    [AvaloniaFact]
    public void A_bare_value_means_contains_on_the_display_text()
    {
        var people = People();
        var grid = Grid(people);
        var window = Host(grid);

        Cell(grid, "Name").Text = "costa";
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(Filter.Contains("costa"), Criterion(grid, "Name"));   // case-insensitive
        Assert.Single(grid.View);
    }

    [AvaloniaFact]
    public void The_property_default_operator_is_honored_for_bare_values()
    {
        var people = People();
        var grid = Grid(people);
        var window = Host(grid);

        grid.View.ItemProperties["Age"]!.DefaultFilterOperator = FilterOperator.GreaterThan;
        Cell(grid, "Age").Text = "30";
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(Filter.GreaterThan(30), Criterion(grid, "Age"));
    }

    [AvaloniaFact]
    public void Expressions_combine_with_and_or_and_not()
    {
        var people = People();
        var grid = Grid(people);
        var window = Host(grid);

        Cell(grid, "Age").Text = "> 25 AND < 50";
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(Filter.And(Filter.GreaterThan(25), Filter.LessThan(50)), Criterion(grid, "Age"));
        Assert.Equal(3, grid.View.Count);   // 30, 35, 45

        Cell(grid, "Name").Text = "costa OR dietrich";
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(Filter.Or(Filter.Contains("costa"), Filter.Contains("dietrich")), Criterion(grid, "Name"));
        Assert.Equal(2, grid.View.Count);   // Costa (35) and Dietrich (45); the And on age still holds

        Cell(grid, "Name").Text = "NOT costa";
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(Filter.Not(Filter.Contains("costa")), Criterion(grid, "Name"));
        Assert.Equal(2, grid.View.Count);   // Elias (30) and Dietrich (45) now
    }

    [AvaloniaFact]
    public void An_invalid_expression_keeps_the_previous_criterion_and_flags_the_cell()
    {
        var people = People();
        var grid = Grid(people);
        var window = Host(grid);

        var cell = Cell(grid, "Age");
        cell.Text = "> 30";
        Dispatcher.UIThread.RunJobs();
        Assert.False(cell.HasParseError);

        cell.Text = "> banana";
        Dispatcher.UIThread.RunJobs();

        Assert.True(cell.HasParseError);
        Assert.Equal(Filter.GreaterThan(30), Criterion(grid, "Age"));   // the previous criterion stays
        Assert.Equal(3, grid.View.Count);

        cell.Text = "";
        Dispatcher.UIThread.RunJobs();
        Assert.False(cell.HasParseError);
        Assert.Null(Criterion(grid, "Age"));
        Assert.Equal(5, grid.View.Count);
    }

    [AvaloniaFact]
    public void A_positive_delay_debounces_the_apply()
    {
        var people = People();
        var grid = Grid(people);
        grid.ApplyFilterDelay = 40;
        var window = Host(grid);

        Cell(grid, "Age").Text = "> 30";
        Dispatcher.UIThread.RunJobs();
        Assert.Null(Criterion(grid, "Age"));   // pending: the timer has not fired
        Assert.Equal(5, grid.View.Count);

        Cell(grid, "Age").Text = "< 50";   // a second change before the fire restarts the timer
        grid.FilterRow!.FlushPendingApply();   // the headless harness does not pump timers
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(Filter.LessThan(50), Criterion(grid, "Age"));   // only the latest text applies
        Assert.Equal(4, grid.View.Count);   // 30, 35, 45 — 55 leaves
    }

    [AvaloniaFact]
    public void A_negative_delay_applies_when_the_editor_loses_focus()
    {
        var people = People();
        var grid = Grid(people);
        grid.ApplyFilterDelay = -1;
        var window = Host(grid);

        var cell = Cell(grid, "Age");
        cell.Text = "> 30";
        Dispatcher.UIThread.RunJobs();
        Assert.Null(Criterion(grid, "Age"));   // typing alone does not apply

        cell.Editor!.Focus();
        Cell(grid, "Name").Editor!.Focus();   // the focus leaves the age editor
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(Filter.GreaterThan(30), Criterion(grid, "Age"));
        Assert.Equal(3, grid.View.Count);
    }

    [AvaloniaFact]
    public void Enter_applies_immediately_regardless_of_the_delay()
    {
        var people = People();
        var grid = Grid(people);   // default 700ms: no debounce fires inside the test
        var window = Host(grid);

        var cell = Cell(grid, "Age");
        cell.Text = "> 30";
        cell.Editor!.Focus();
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(Filter.GreaterThan(30), Criterion(grid, "Age"));
        Assert.Equal(3, grid.View.Count);
    }

    [AvaloniaFact]
    public void The_per_cell_clear_button_removes_the_criterion()
    {
        var people = People();
        var grid = Grid(people);
        var window = Host(grid);

        var cell = Cell(grid, "Age");
        cell.Text = "> 30";
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(3, grid.View.Count);

        var clear = cell.GetVisualDescendants().OfType<Button>().Single();
        var point = clear.TranslatePoint(new Point(clear.Bounds.Width / 2, clear.Bounds.Height / 2), window)!.Value;
        window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(string.Empty, cell.Text);
        Assert.Null(Criterion(grid, "Age"));
        Assert.Equal(5, grid.View.Count);
    }

    [AvaloniaFact]
    public void The_row_wide_clear_button_clears_every_column()
    {
        var people = People();
        var grid = Grid(people);
        var window = Host(grid);

        Cell(grid, "Age").Text = "> 30";
        Cell(grid, "Name").Text = "a";
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(2, grid.View.Count);   // Costa and Dana: past 30 with an "a" in the name
        Assert.True(grid.FilterRow!.HasFilterTexts);

        var clearAll = grid.FilterRow.GetVisualChildren().OfType<Button>().Single();
        var point = clearAll.TranslatePoint(new Point(clearAll.Bounds.Width / 2, clearAll.Bounds.Height / 2), window)!.Value;
        window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.Null(Criterion(grid, "Age"));
        Assert.Null(Criterion(grid, "Name"));
        Assert.All(grid.FilterRow.RealizedCells, cell => Assert.Equal(string.Empty, cell.Text));
        Assert.False(grid.FilterRow.HasFilterTexts);
        Assert.Equal(5, grid.View.Count);
    }

    [AvaloniaFact]
    public void ClearFilter_clears_everything_from_the_grid()
    {
        var people = People();
        var grid = Grid(people);
        var window = Host(grid);

        Cell(grid, "Age").Text = "> 30";
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(3, grid.View.Count);

        grid.ClearFilter();
        Dispatcher.UIThread.RunJobs();

        Assert.Null(Criterion(grid, "Age"));
        Assert.Equal(string.Empty, Cell(grid, "Age").Text);
        Assert.Equal(5, grid.View.Count);
    }

    [AvaloniaFact]
    public void Gated_columns_get_no_editor()
    {
        var people = People();
        var grid = Grid(people);
        grid.Columns["Age"]!.AllowFilter = false;
        grid.View.ItemProperties["Name"]!.AllowAutoFilter = false;
        var window = Host(grid);

        Assert.Single(grid.FilterRow!.RealizedCells);
        Assert.Equal("Department", grid.FilterRow.RealizedCells.Single().Column!.FieldName);
    }

    [AvaloniaFact]
    public void Programmatic_criteria_seed_the_editor()
    {
        var people = People();
        var grid = Grid(people);
        grid.View.SetFilterCriterion("Age", Filter.GreaterThan(30));
        var window = Host(grid);

        var cell = Cell(grid, "Age");
        Assert.Equal(Criterion(grid, "Age")!.ToExpression(), cell.Text);   // "> 30" round-trips

        cell.Text = "< 40";
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(Filter.LessThan(40), Criterion(grid, "Age"));   // typing replaces the seed
    }

    [AvaloniaFact]
    public void A_foreign_key_filters_through_its_display_values()
    {
        var people = People();
        var grid = Grid(people);
        grid.View.ItemProperties["Department"]!.ForeignKeyConfiguration = new ForeignKeyConfiguration
        {
            ItemsSource = Departments,
            ValuePath = "Id",
            DisplayMemberPath = "Title",
        };
        var window = Host(grid);

        Cell(grid, "Department").Text = "engin";   // the user types the display value
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(2, grid.View.Count);
        Assert.All(grid.Rows!.RealizedRows, row => Assert.Equal(1, ((FilterPerson)row.Item!).Department));

        Cell(grid, "Department").Text = "= 2";   // an explicit operator compares the keys
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(2, grid.View.Count);
        Assert.All(grid.Rows!.RealizedRows, row => Assert.Equal(2, ((FilterPerson)row.Item!).Department));
    }

    [AvaloniaFact]
    public void An_explicit_operator_accepts_a_foreign_key_display_value()
    {
        var people = People();
        var grid = Grid(people);
        grid.View.ItemProperties["Department"]!.ForeignKeyConfiguration = new ForeignKeyConfiguration
        {
            ItemsSource = Departments,
            ValuePath = "Id",
            DisplayMemberPath = "Title",
        };
        var window = Host(grid);

        Cell(grid, "Department").Text = "= Sales";   // what the cells show, after an operator
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(Filter.EqualTo(2), Criterion(grid, "Department"));   // the criterion holds the key
        Assert.Equal(2, grid.View.Count);
        Assert.All(grid.Rows!.RealizedRows, row => Assert.Equal(2, ((FilterPerson)row.Item!).Department));
        Assert.False(Cell(grid, "Department").HasParseError);

        Cell(grid, "Department").Text = "= Nobody";   // neither a key nor a display value
        Dispatcher.UIThread.RunJobs();

        Assert.True(Cell(grid, "Department").HasParseError);
        Assert.Equal(Filter.EqualTo(2), Criterion(grid, "Department"));   // the previous criterion stays
    }

    [AvaloniaFact]
    public void A_foreign_key_criterion_seeds_the_editor_with_its_display_value()
    {
        var grid = Grid(People());
        grid.View.ItemProperties["Department"]!.ForeignKeyConfiguration = new ForeignKeyConfiguration
        {
            ItemsSource = Departments,
            ValuePath = "Id",
            DisplayMemberPath = "Title",
        };
        grid.View.SetFilterCriterion("Department", Filter.EqualTo(1));   // programmatic: the key
        var window = Host(grid);

        Assert.Equal("=\"Engineering\"", Cell(grid, "Department").Text);   // the editor shows the title

        Cell(grid, "Department").Text = "= \"Engineering\"";   // applied again: back to the key
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(Filter.EqualTo(1), Criterion(grid, "Department"));
    }

    [AvaloniaFact]
    public void A_custom_filter_editor_template_builds_the_editor()
    {
        var people = People();
        var grid = Grid(people);
        grid.Columns["Age"]!.FilterEditorTemplate = new FuncDataTemplate<FilterCell>((cell, _) =>
        {
            var box = new TextBox { PlaceholderText = "custom placeholder" };
            box.Bind(TextBox.TextProperty, new Binding(nameof(FilterCell.Text))
            {
                Source = cell,
                Mode = BindingMode.TwoWay,
            });
            return box;
        });
        var window = Host(grid);

        var cell = Cell(grid, "Age");
        Assert.Equal("custom placeholder", cell.Editor!.PlaceholderText);

        cell.Text = "> 30";   // a custom editor drives the same cell state
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(Filter.GreaterThan(30), Criterion(grid, "Age"));
        Assert.Equal(3, grid.View.Count);
    }

    [AvaloniaFact]
    public void The_filter_row_follows_the_horizontal_scroll_with_the_headers()
    {
        var people = People();
        var grid = Grid(people);
        var window = Host(grid);

        grid.Columns.Add(new Column { FieldName = "Extra", Width = new GridLength(100) });
        Dispatcher.UIThread.RunJobs();

        grid.Rows!.Offset = new Vector(150, 0);   // the scroll region slides left
        Dispatcher.UIThread.RunJobs();

        foreach (var cell in grid.FilterRow!.RealizedCells)
        {
            var header = grid.Headers!.RealizedHeaders.Single(h => ReferenceEquals(h.Column, cell.Column));
            Assert.Equal(header.Bounds.X, cell.Bounds.X, 5);   // pixel-aligned with the headers
            Assert.Equal(header.Bounds.Width, cell.Bounds.Width, 5);
        }
    }
}
