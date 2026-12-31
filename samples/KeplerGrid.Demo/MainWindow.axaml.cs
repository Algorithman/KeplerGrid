using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.Media;
using KeplerGrid;
using KeplerGrid.Data;
using KeplerGrid.Settings;
using KeplerGrid.Editing;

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
        ConfigureCalculatedColumn();

        // The grid's layout persists across runs through a file next to the executable.
        Grid.SettingsRepository = new FileSettingsRepository("keplergrid-demo-settings.xml");
        Grid.SettingsKey = "demo";
        Grid.LoadUserSettings();
        Closing += (_, _) => Grid.SaveUserSettings();

        // Master-detail: each employee exposes Certifications; expanding a row hosts a nested
        // grid with its own columns (recursive: the nested grid's DetailConfigurations would
        // configure the certifications' own details).
        Grid.View.DetailDescriptions.Add(new PropertyDetailDescription(nameof(SampleEmployee.Certifications)));
        var certificationsConfiguration = new DetailConfiguration("Certifications") { Title = "Certifications", DetailHeight = 140 };
        certificationsConfiguration.Columns.Add(new Column { FieldName = "Name", Width = new GridLength(160) });
        certificationsConfiguration.Columns.Add(new Column { FieldName = "IssuedBy", Title = "Issued by", Width = new GridLength(140) });
        certificationsConfiguration.Columns.Add(new Column { FieldName = "Year", Width = new GridLength(70) });
        Grid.DetailConfigurations.Add(certificationsConfiguration);

        // A stat row under the data: one function per column, computed over the filtered items;
        // the "Statistics…" context-menu entry adds and removes cells.
        Grid.StatCells.Add(new StatCellConfiguration(Grid.View.ItemProperties[nameof(SampleEmployee.Age)]!, Stats.Average(Grid.View.ItemProperties[nameof(SampleEmployee.Age)]!)) { Format = "N1", Label = "Avg age", LabelPlacement = StatLabelPlacement.LabelBesideValue });
        Grid.StatCells.Add(new StatCellConfiguration(Grid.View.ItemProperties[nameof(SampleEmployee.Salary)]!, Stats.Sum(Grid.View.ItemProperties[nameof(SampleEmployee.Salary)]!)) { Format = "N0", Label = "Total salary", LabelPlacement = StatLabelPlacement.LabelBesideValue });

        // Excel prefers the HTML clipboard flavor over plain text when both are present, and
        // its HTML paste turns wrap-text on in every cell. Dropping the format makes Ctrl+C
        // behave like an Excel-to-Excel copy: plain tab-separated text, no wrap, autofit
        // works. (Word and Outlook would paste the table look instead — a matter of taste.)
        Grid.ClipboardExporters.Remove(KeplerGrid.HtmlClipboardFormat);

        Grid.AfterSelectionChanged += (_, _) => UpdateStatus();
        Grid.CurrentChanged += (_, _) => UpdateStatus();
        Grid.View.CollectionChanged += (_, _) => UpdateStatus();   // sort and filter changes re-render the rows
        Grid.CellEditBegun += (_, _) => UpdateStatus();
        Grid.RowEditEnded += (_, _) => UpdateStatus();
        Grid.RowEditCanceled += (_, _) => UpdateStatus();

        // New employees start with a key and a department: the handler writes defaults, which
        // never count as user input — an untouched insertion row is discarded when left.
        Grid.InitializingInsertionRow += (_, e) =>
        {
            if (e.Item is SampleEmployee employee)
            {
                employee.Id = Grid.View.AllItems.OfType<SampleEmployee>().Max(x => x.Id) + 1;
                employee.Name = "New employee";
                employee.DepartmentId = Departments[0].Id;
                employee.HiredOn = DateTime.Today;
            }
        };

        // The picker starts on the classic look; the application included the default one.
        ThemeBox.SelectionChanged += OnThemeChanged;
        InsertionModeBox.SelectionChanged += OnInsertionModeChanged;   // wired here: the XAML's SelectedIndex fires before Grid exists
        ApplyPickerTheme();
        UpdateStatus();
    }

    private void BuildColumns()
    {
        Grid.Columns.Add(new Column { FieldName = nameof(SampleEmployee.Id), Width = new GridLength(60) });
        Grid.Columns.Add(new Column { FieldName = nameof(SampleEmployee.Name), Width = new GridLength(180) });
        Grid.Columns.Add(new Column { FieldName = nameof(SampleEmployee.DepartmentId), Title = "Department", Width = new GridLength(120) });
        Grid.Columns.Add(new Column
        {
            FieldName = nameof(SampleEmployee.Title),
            Width = new GridLength(110),
            CellTemplate = new TitleCellTemplate(),   // icon + name, an icon and color per title
        });
        Grid.Columns.Add(new Column { FieldName = nameof(SampleEmployee.Age), Width = new GridLength(60) });
        Grid.Columns.Add(new Column { FieldName = nameof(SampleEmployee.Salary), Width = new GridLength(90) });
        Grid.Columns.Add(new Column { FieldName = nameof(SampleEmployee.Bonus), Title = "Bonus", Width = new GridLength(80) });
        Grid.Columns.Add(new Column { FieldName = nameof(SampleEmployee.HiredOn), Width = new GridLength(110) });
        Grid.Columns.Add(new Column { FieldName = nameof(SampleEmployee.Remote), Width = new GridLength(70) });
        Grid.Columns.Add(new Column { FieldName = nameof(SampleEmployee.IsActive), Title = "Active", Width = new GridLength(60), TextAlignment = TextAlignment.Center, CellTemplate = new BoolToCheckMarkTemplate() });
        Grid.Columns.Add(new Column { FieldName = "Annual", Title = "Annual", Width = new GridLength(100) });   // calculated: values come from QueryValue; sorts by them too
        Grid.Columns.Add(new Column
        {
            FieldName = nameof(SampleEmployee.Email),
            Width = new GridLength(2, GridUnitType.Star),
            // A custom editor from XAML bound through CellEditorBinding, activated by typing.
            CellEditor = new CellEditor
            {
                EditTemplate = (Avalonia.Controls.Templates.IDataTemplate)this.FindResource("EmailEditorTemplate")!,
                ActivationGestures = { new TextInputActivationGesture() },
            },
        });
    }

    /// <summary>
    /// Builds the view the grid binds to, so item properties can be configured before columns
    /// resolve to them: the active flag's text projection shows a checkmark in the filter row,
    /// the auto-filter list and group headers, while its value stays the raw bool the editor edits.
    /// </summary>
    private static DataGridCollectionView CreateView(ObservableCollection<SampleEmployee> employees)
    {
        var view = new DataGridCollectionView(employees);
        view.ItemProperties[nameof(SampleEmployee.IsActive)]!.DisplayTextConverter = value => value is true ? "✓" : string.Empty;
        return view;
    }

    /// <summary>
    /// A calculated column: values come from <see cref="ItemProperty.QueryValue"/> and nothing commits
    /// them, so the grid shows it as read-only (no editor, no way in).
    /// </summary>
    private void ConfigureCalculatedColumn()
    {
        var annual = ItemProperty.Unbound("Annual", typeof(int));
        annual.QueryValue += (_, e) => e.Value = e.Item is SampleEmployee { Salary: var salary } ? salary * 12 : null;
        Grid.View.ItemProperties.Add(annual);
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
                Title = (EmployeeTitle)random.Next(4),
                Age = 22 + random.Next(39),
                Salary = 40_000 + random.Next(801) * 100,
                Bonus = random.Next(3) == 0 ? null : random.Next(11) * 100,
                HiredOn = new DateTime(2011, 1, 1).AddDays(random.Next(365 * 15)),
                Remote = random.Next(3) == 0,
                IsActive = random.Next(4) != 0,
                Email = $"{first}.{last}@keplergrid.dev".ToLowerInvariant(),
            });
            var employee = employees[^1];
            var certificationCount = random.Next(4);
            for (var c = 0; c < certificationCount; c++)
            {
                employee.Certifications.Add(new Certification
                {
                    Name = $"{(EmployeeTitle)c} certification",
                    IssuedBy = Departments[random.Next(Departments.Length)].Title,
                    Year = 2015 + random.Next(11),
                });
            }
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
        var inserting = Grid.IsInserting ? " · inserting — Enter commits, Escape discards" : "";
        if (Grid.SelectionUnit == SelectionUnit.Cell)
        {
            var cells = Grid.SelectedCellRanges.Sum(r => r.Rows.Count * r.Columns.Count);
            Status.Text = $"{cells:N0} cells selected ({Grid.SelectedItems.Count:N0} rows involved){current}{filter}{inserting}";
        }
        else
        {
            Status.Text = $"{Grid.SelectedItems.Count:N0} rows selected{current}{filter}{inserting}";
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
        var name = ThemeBox.SelectedIndex switch
        {
            1 => "ClassicTheme",
            2 => "ZuneTheme",
            _ => "DefaultTheme",
        };
        ApplyTheme(name);
        AlternatingCheck.IsChecked = ThemeBox.SelectedIndex != 0;   // the classic and zune looks alternate rows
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

    // ---- Editing -------------------------------------------------------------------------------
    //
    // Off, the grid is read-only. On, cells edit by their type: F2 or typing edits the current cell
    // (the first editable one under row-only navigation), Enter commits, Escape restores, Tab walks
    // the editable cells of the row, clicking another row commits. A click on the current cell edits
    // it; "Edit on click" makes any click do so. The currency then carries a column so the click
    // has a cell to edit.

    private void OnEditingChanged(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        var on = EditingCheck.IsChecked == true;
        Grid.ReadOnly = !on;
        Grid.NavigationBehavior = on ? NavigationBehavior.RowOrCell : NavigationBehavior.RowOnly;
        if (!on)
        {
            AddingCheck.IsChecked = false;   // a read-only grid has no insertion row either
        }

        UpdateStatus();
    }

    private void OnEditOnClickChanged(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        Grid.EditTriggers = EditOnClickCheck.IsChecked == true
            ? EditTriggers.BeginEditCommand | EditTriggers.SingleClick | EditTriggers.ActivationGesture
            : EditTriggers.BeginEditCommand | EditTriggers.ClickOnCurrentCell | EditTriggers.ActivationGesture;

    // ---- Adding ---------------------------------------------------------------------------------
    //
    // The insertion row: edit its cells to create an employee (the event above seeds the key and
    // the department). Enter commits, Escape discards, leaving an untouched row throws it away;
    // Continuous cycles Tab within the row and restarts a fresh one on the wrap for back-to-back
    // entry. The Delete key (opt-in) removes the selected rows.

    private void OnAllowAddingChanged(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (AddingCheck.IsChecked == true && EditingCheck.IsChecked != true)
        {
            // Adding implies editing: the ghost row needs a writable grid. The editing handler
            // runs synchronously on this assignment and opens the grid before the line below.
            EditingCheck.IsChecked = true;
        }

        Grid.ShowInsertionRow = AddingCheck.IsChecked == true;
        InsertionModeBox.IsEnabled = Grid.ShowInsertionRow;
    }

    private void OnInsertionModeChanged(object? sender, Avalonia.Controls.SelectionChangedEventArgs e) =>
        Grid.InsertionMode = InsertionModeBox.SelectedIndex == 1 ? InsertionMode.Continuous : InsertionMode.Default;

    private void OnDeleteKeyChanged(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        Grid.IsDeleteCommandEnabled = DeleteKeyCheck.IsChecked == true;
}

/// <summary>The demo's sample row: a mix of shapes so sorting shows typed comparisons. Notifies, so the grid sees edits.</summary>
public class Certification
{
    public string Name { get; set; } = "";
    public string IssuedBy { get; set; } = "";
    public int Year { get; set; }
}

public class SampleEmployee : INotifyPropertyChanged
{
    private string _name = "";
    private int _departmentId;
    private int _age;
    private int _salary;
    private DateTime _hiredOn;
    private bool _remote;
    private bool _isActive;
    private EmployeeTitle _title;
    private int? _bonus;
    private string _email = "";

    public int Id { get; set; }

    public string Name { get => _name; set => Set(ref _name, value); }

    /// <summary>A foreign key into <see cref="MainWindow"/>'s departments lookup: the grid shows the title.</summary>
    public int DepartmentId { get => _departmentId; set => Set(ref _departmentId, value); }

    public int Age { get => _age; set => Set(ref _age, value); }

    public int Salary { get => _salary; set => Set(ref _salary, value); }

    public DateTime HiredOn { get => _hiredOn; set => Set(ref _hiredOn, value); }

    public bool Remote { get => _remote; set => Set(ref _remote, value); }

    /// <summary>Shown as a checkmark (the cell template and the property's display text), edited as a check box.</summary>
    public bool IsActive { get => _isActive; set => Set(ref _isActive, value); }

    /// <summary>An enum: the default editor lists the values in a combo.</summary>
    public EmployeeTitle Title { get => _title; set => Set(ref _title, value); }

    /// <summary>A nullable: an empty editor clears it.</summary>
    public int? Bonus { get => _bonus; set => Set(ref _bonus, value); }

    public string Email { get => _email; set => Set(ref _email, value); }

    /// <summary>The master-detail relation: each employee's certifications (nested grid rows).</summary>
    public List<Certification> Certifications { get; } = new();

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return;
        }

        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}

/// <summary>A lookup-table row of the demo's foreign-key showcase.</summary>
public record Department(int Id, string Title);

public enum EmployeeTitle { Staff, Senior, Lead, Manager }

/// <summary>
/// The viewer for <see cref="EmployeeTitle"/>: a vector icon in front of the title's name —
/// a distinct shape and color per title, so levels read at a glance. The cell template
/// receives the enum value as its data context (the column's display value).
/// </summary>
public sealed class TitleCellTemplate : Avalonia.Controls.Templates.IDataTemplate
{
    private static readonly Dictionary<EmployeeTitle, (string Geometry, IBrush Fill)> Icons = new()
    {
        [EmployeeTitle.Staff] = ("M 4,0 A 4,4 0 1 1 3.99,0 Z", new SolidColorBrush(Color.FromRgb(0x8A, 0x8A, 0x8A))),     // gray circle
        [EmployeeTitle.Senior] = ("M 4,0 L 8,4 L 4,8 L 0,4 Z", new SolidColorBrush(Color.FromRgb(0xE6, 0xA8, 0x17))),    // gold diamond
        [EmployeeTitle.Lead] = ("M 4,0 L 8,8 L 0,8 Z", new SolidColorBrush(Color.FromRgb(0x3B, 0x7D, 0xD8))),            // blue triangle
        [EmployeeTitle.Manager] = ("M 0,0 H 8 V 8 H 0 Z", new SolidColorBrush(Color.FromRgb(0xC7, 0x38, 0xB8))),         // magenta square
    };

    public Avalonia.Controls.Control Build(object? param)
    {
        var panel = new Avalonia.Controls.StackPanel
        {
            Orientation = Avalonia.Layout.Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
        };

        if (param is EmployeeTitle title && Icons.TryGetValue(title, out var icon))
        {
            panel.Children.Add(new Avalonia.Controls.Shapes.Path
            {
                Data = Avalonia.Media.Geometry.Parse(icon.Geometry),
                Fill = icon.Fill,
                Width = 8,
                Height = 8,
                Stretch = Avalonia.Media.Stretch.None,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            });
            panel.Children.Add(new Avalonia.Controls.TextBlock
            {
                Text = title.ToString(),
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            });
        }
        else
        {
            // A null or unknown value shows as plain text.
            panel.Children.Add(new Avalonia.Controls.TextBlock
            {
                Text = param?.ToString() ?? string.Empty,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                Opacity = 0.6,
            });
        }

        return panel;
    }

    public bool Match(object? data) => data is EmployeeTitle;
}

/// <summary>
/// The viewer for <see cref="SampleEmployee.IsActive"/>: a checkmark for true, nothing for false.
/// The editor still gets the raw bool — a viewer template is the way to show a value differently
/// than it is edited.
/// </summary>
public sealed class BoolToCheckMarkTemplate : Avalonia.Controls.Templates.IDataTemplate
{
    public Control? Build(object? param) => param is true
        ? new TextBlock { Text = "✓", HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center }
        : null;

    public bool Match(object? data) => data is bool;
}

/// <summary>The demo's settings seam: an XML file next to the executable.</summary>
public sealed class FileSettingsRepository(string fileName) : ISettingsRepository
{
    private string Path => System.IO.Path.Combine(AppContext.BaseDirectory, fileName);

    public string? Load(string key) => File.Exists(Path) ? File.ReadAllText(Path) : null;

    public void Save(string key, string settings) => File.WriteAllText(Path, settings);
}
