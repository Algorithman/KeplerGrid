using System;
using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Media;
using KeplerGrid;
using KeplerGrid.Data;

namespace KeplerGrid.Demo;

public partial class MainWindow : Window
{
    /// <summary>The departments lookup. Ids deliberately out of alphabetical order: the grid shows and orders titles.</summary>
    private static readonly Department[] Departments =
    [
        new(1, "People"),
        new(2, "Engineering"),
        new(3, "Sales"),
        new(4, "Support"),
        new(5, "Finance"),
    ];

    private static readonly string[] FirstNames =
        ["Alex", "Brigitte", "Chen", "Dana", "Elias", "Farah", "Gustav", "Hana", "Ivan", "Jule", "Kim", "Lena"];
    private static readonly string[] LastNames =
        ["Bauer", "Costa", "Dietrich", "Eriksen", "Fischer", "Garcia", "Hoffmann", "Ito", "Jansen", "Keller"];

    public MainWindow()
    {
        InitializeComponent();
        BuildColumns();
        Grid.ItemsSource = CreateView(GenerateEmployees(4_000));
        ConfigureDepartmentLookup();

        Grid.AfterSelectionChanged += (_, _) => UpdateStatus();
        Grid.CurrentChanged += (_, _) => UpdateStatus();
        Grid.View.CollectionChanged += (_, _) => UpdateStatus();   // sort and filter changes re-render the rows

        // The picker starts on the classic look; the application included the default one.
        ThemeBox.SelectionChanged += OnThemeChanged;
        ApplyPickerTheme();
        UpdateStatus();
    }

    private void BuildColumns()
    {
        Grid.Columns.Add(new Column { FieldName = nameof(SampleEmployee.Id), Width = new GridLength(60) });
        Grid.Columns.Add(new Column { FieldName = nameof(SampleEmployee.Name), Width = new GridLength(180) });
        Grid.Columns.Add(new Column { FieldName = nameof(SampleEmployee.DepartmentId), Title = "Department", Width = new GridLength(120) });
        Grid.Columns.Add(new Column { FieldName = nameof(SampleEmployee.Age), Width = new GridLength(60) });
        Grid.Columns.Add(new Column { FieldName = nameof(SampleEmployee.Salary), Width = new GridLength(90) });
        Grid.Columns.Add(new Column { FieldName = nameof(SampleEmployee.HiredOn), Width = new GridLength(110) });
        Grid.Columns.Add(new Column { FieldName = nameof(SampleEmployee.Remote), Width = new GridLength(70) });
        Grid.Columns.Add(new Column { FieldName = nameof(SampleEmployee.IsActive), Title = "Active", Width = new GridLength(70), TextAlignment = TextAlignment.Center });
        Grid.Columns.Add(new Column { FieldName = nameof(SampleEmployee.Email), Width = new GridLength(2, GridUnitType.Star) });
    }

    /// <summary>
    /// Builds the view the grid binds to, so item properties can be configured before columns
    /// resolve to them: a property's converter is init-only, so a discovered property is
    /// re-configured with a <c>with</c> clone and put back in its place.
    /// </summary>
    private static DataGridCollectionView CreateView(ObservableCollection<SampleEmployee> employees)
    {
        var view = new DataGridCollectionView(employees);
        ReplaceProperty(view, nameof(SampleEmployee.IsActive), p => p with { Converter = new BoolToCheckMarkConverter() });
        return view;
    }

    private static void ReplaceProperty(DataGridCollectionView view, string name, Func<ItemProperty, ItemProperty> configure)
    {
        var existing = view.ItemProperties[name] ?? throw new InvalidOperationException($"'{name}' is not a property of the view's items.");
        var index = view.ItemProperties.IndexOf(existing);
        view.ItemProperties.Remove(existing);
        view.ItemProperties.Insert(index, configure(existing));
    }

    /// <summary>
    /// The department column stores an id and shows the title — in cells, group headers, the
    /// auto-filter list and the filter row (= Engineering filters on the id). Sorting and grouping
    /// order by the title through the property's comparer.
    /// </summary>
    private void ConfigureDepartmentLookup()
    {
        var property = Grid.View.ItemProperties[nameof(SampleEmployee.DepartmentId)]!;
        property.ForeignKeyConfiguration = new ForeignKeyConfiguration
        {
            ItemsSource = Departments,
            ValuePath = nameof(Department.Id),
            DisplayMemberPath = nameof(Department.Title),
        };
        property.SortComparer = new ForeignKeyDisplayComparer(property.ForeignKeyConfiguration);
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
                DepartmentId = Departments[random.Next(Departments.Length)].Id,
                Age = 22 + random.Next(39),
                Salary = 40_000 + random.Next(801) * 100,
                HiredOn = new DateTime(2011, 1, 1).AddDays(random.Next(365 * 15)),
                Remote = random.Next(3) == 0,
                IsActive = random.Next(4) != 0,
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
            Grid.GroupDescriptions.Add(new GroupDescription(nameof(SampleEmployee.DepartmentId)) { InitiallyExpanded = true });
        }

        UpdateStatus();
    }

    // ---- Themes -------------------------------------------------------------------------------
    //
    // The grid's look is a StyleInclude: KeplerGrid.Themes ships the default look (light/dark)
    // and a classic one. Swapping the include restyles the grid live; the themes' resources come
    // from ThemeDictionaries, so the application's variant picks light or dark.

    /// <summary>Swaps the KeplerGrid theme include for the picker's choice.</summary>
    private void OnThemeChanged(object? sender, Avalonia.Controls.SelectionChangedEventArgs e) => ApplyPickerTheme();

    private void ApplyPickerTheme()
    {
        var classic = ThemeBox.SelectedIndex == 1;
        ApplyTheme(classic ? "ClassicTheme" : "DefaultTheme");
        AlternatingCheck.IsChecked = classic;   // the classic look alternates rows; the default one does not
    }

    /// <summary>
    /// Adds the picker's theme on top of the application's styles (later styles win over the default
    /// theme App.axaml includes), or removes it again for the default look.
    /// </summary>
    private static void ApplyTheme(string name)
    {
        var app = Avalonia.Application.Current
            ?? throw new InvalidOperationException("The theme is applied through the application's styles.");

        if (_pickerTheme is not null)
        {
            app.Styles.Remove(_pickerTheme);
            _pickerTheme = null;
        }

        if (name == "DefaultTheme")
        {
            return;   // App.axaml includes the default theme
        }

        var baseUri = new Uri("avares://KeplerGrid.Themes/");
        _pickerTheme = new Avalonia.Markup.Xaml.Styling.StyleInclude(baseUri) { Source = new Uri(baseUri, $"Themes/{name}.axaml") };
        app.Styles.Add(_pickerTheme);
    }

    private static Avalonia.Markup.Xaml.Styling.StyleInclude? _pickerTheme;

    private void OnDarkChanged(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        Avalonia.Application.Current!.RequestedThemeVariant = DarkCheck.IsChecked == true ? Avalonia.Styling.ThemeVariant.Dark : Avalonia.Styling.ThemeVariant.Default;

    private void OnAlternatingChanged(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        Grid.AlternatingRows = AlternatingCheck.IsChecked == true;
}

/// <summary>The demo's sample row: a mix of shapes so sorting shows typed comparisons.</summary>
public class SampleEmployee
{
    public int Id { get; set; }

    public string Name { get; set; } = "";

    /// <summary>A foreign key into <see cref="MainWindow"/>'s departments lookup: the grid shows the title.</summary>
    public int DepartmentId { get; set; }

    public int Age { get; set; }

    public int Salary { get; set; }

    public DateTime HiredOn { get; set; }

    public bool Remote { get; set; }

    /// <summary>Shown through a converter: a checkmark for true, nothing for false — never the literals "True"/"False".</summary>
    public bool IsActive { get; set; }

    public string Email { get; set; } = "";
}

/// <summary>A lookup-table row of the demo's foreign-key showcase.</summary>
public record Department(int Id, string Title);

/// <summary>
/// The item property's converter for <see cref="SampleEmployee.IsActive"/>: cells, the
/// auto-filter list and text filters all see the converted value, so the checkmark is what
/// everything shows; sorting and typed comparisons keep the raw bool.
/// </summary>
public sealed class BoolToCheckMarkConverter : IValueConverter
{
    public object? Convert(object? value, CultureInfo culture) => value is true ? "✓" : null;

    public object? ConvertBack(object? value, CultureInfo culture) => value is string { Length: > 0 };
}
