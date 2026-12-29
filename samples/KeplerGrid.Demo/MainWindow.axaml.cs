using System;
using System.Collections.ObjectModel;
using Avalonia.Controls;
using KeplerGrid;
using KeplerGrid.Data;

namespace KeplerGrid.Demo;

public partial class MainWindow : Window
{
    private static readonly string[] Departments = ["Engineering", "Sales", "Support", "Finance", "People"];
    private static readonly string[] FirstNames =
        ["Alex", "Brigitte", "Chen", "Dana", "Elias", "Farah", "Gustav", "Hana", "Ivan", "Jule", "Kim", "Lena"];
    private static readonly string[] LastNames =
        ["Bauer", "Costa", "Dietrich", "Eriksen", "Fischer", "Garcia", "Hoffmann", "Ito", "Jansen", "Keller"];

    public MainWindow()
    {
        InitializeComponent();
        BuildColumns();
        Grid.ItemsSource = GenerateEmployees(4_000);

        Grid.AfterSelectionChanged += (_, _) => UpdateStatus();
        Grid.CurrentChanged += (_, _) => UpdateStatus();
        Grid.View.CollectionChanged += (_, _) => UpdateStatus();   // sort and filter changes re-render the rows
        UpdateStatus();
    }

    private void BuildColumns()
    {
        Grid.Columns.Add(new Column { FieldName = nameof(SampleEmployee.Id), Width = new GridLength(60) });
        Grid.Columns.Add(new Column { FieldName = nameof(SampleEmployee.Name), Width = new GridLength(180) });
        Grid.Columns.Add(new Column { FieldName = nameof(SampleEmployee.Department), Width = new GridLength(120) });
        Grid.Columns.Add(new Column { FieldName = nameof(SampleEmployee.Age), Width = new GridLength(60) });
        Grid.Columns.Add(new Column { FieldName = nameof(SampleEmployee.Salary), Width = new GridLength(90) });
        Grid.Columns.Add(new Column { FieldName = nameof(SampleEmployee.HiredOn), Width = new GridLength(110) });
        Grid.Columns.Add(new Column { FieldName = nameof(SampleEmployee.Remote), Width = new GridLength(70) });
        Grid.Columns.Add(new Column { FieldName = nameof(SampleEmployee.Email), Width = new GridLength(2, GridUnitType.Star) });
    }

    private static ObservableCollection<SampleEmployee> GenerateEmployees(int count)
    {
        var random = new Random(20261229);   // deterministic: the demo shows the same data every run
        var employees = new ObservableCollection<SampleEmployee>();
        for (var i = 0; i < count; i++)
        {
            var first = FirstNames[random.Next(FirstNames.Length)];
            var last = LastNames[random.Next(LastNames.Length)];
            employees.Add(new SampleEmployee
            {
                Id = i + 1,
                Name = $"{first} {last}",
                Department = Departments[random.Next(Departments.Length)],
                Age = 22 + random.Next(39),
                Salary = 40_000 + random.Next(801) * 100,
                HiredOn = new DateTime(2011, 1, 1).AddDays(random.Next(365 * 15)),
                Remote = random.Next(3) == 0,
                Email = $"{first}.{last}@keplergrid.dev".ToLowerInvariant(),
            });
        }

        return employees;
    }

    private void UpdateStatus()
    {
        var current = Grid.CurrentItem is SampleEmployee employee
            ? $" · current: #{employee.Id} {employee.Name}"
            : "";
        var filter = Grid.View.IsFiltered
            ? $" · filter: {Grid.View.Count:N0} of {Grid.View.AllItems.Count:N0} rows"
            : "";
        if (Grid.SelectionUnit == SelectionUnit.Cell)
        {
            var cells = Grid.SelectedCellRanges.Sum(r => r.Rows.Count * r.Columns.Count);
            Status.Text = $"{cells:N0} cells selected ({Grid.SelectedItems.Count:N0} rows involved){current}{filter}";
        }
        else
        {
            Status.Text = $"{Grid.SelectedItems.Count:N0} rows selected{current}{filter}";
        }
    }

    private void OnUnitChanged(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        Grid.SelectionUnit = UnitCells.IsChecked == true ? SelectionUnit.Cell : SelectionUnit.Row;
        UpdateStatus();
    }

    private void OnModeChanged(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        Grid.SelectionMode = SingleModeCheck.IsChecked == true ? SelectionMode.Single : SelectionMode.Extended;
    }

    private void OnManagerChanged(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        Grid.ShowColumnManager = ManagerCheck.IsChecked == true;

    private void OnFreezeChanged(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        Grid.FixedColumnCount = FreezeCheck.IsChecked == true ? 1 : 0;

    private void OnSortIndexChanged(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        Grid.ShowSortIndex = SortIndexCheck.IsChecked == true;

    private void OnRowSelectorChanged(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        Grid.ShowRowSelector = RowSelectorCheck.IsChecked == true;

    private void OnFilterRowChanged(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        Grid.ShowFilterRow = FilterRowCheck.IsChecked == true;
        UpdateStatus();
    }

    private void OnGroupChanged(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        Grid.GroupDescriptions.Clear();
        if (GroupCheck.IsChecked == true)
        {
            Grid.GroupDescriptions.Add(new GroupDescription(nameof(SampleEmployee.Department)) { InitiallyExpanded = true });
        }

        UpdateStatus();
    }
}

/// <summary>The demo's sample row: a mix of shapes so sorting shows typed comparisons.</summary>
public class SampleEmployee
{
    public int Id { get; set; }

    public string Name { get; set; } = "";

    public string Department { get; set; } = "";

    public int Age { get; set; }

    public int Salary { get; set; }

    public DateTime HiredOn { get; set; }

    public bool Remote { get; set; }

    public string Email { get; set; } = "";
}
