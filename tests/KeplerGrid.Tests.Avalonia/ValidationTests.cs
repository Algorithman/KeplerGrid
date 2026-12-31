using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.Threading;
using KeplerGrid.Controls;
using KeplerGrid.Data;
using KeplerGrid.Editing;
using KeplerGrid.Validation;
using Xunit;

namespace KeplerGrid.Tests.Avalonia;

/// <summary>
/// An editable item that also reports data-object errors: an empty <see cref="Name"/> and an
/// <see cref="Age"/> under 18 are per-column errors (non-restrictive by nature); a negative
/// age raises the row-level <see cref="Error"/>.
/// </summary>
public class ValidatingPerson : INotifyPropertyChanged, IDataErrorInfo
{
    private string _name;
    private int _age;

    public ValidatingPerson(int id, string name, int age)
    {
        Id = id;
        _name = name;
        _age = age;
    }

    public int Id { get; }

    public string Name
    {
        get => _name;
        set { if (_name != value) { _name = value; OnPropertyChanged(nameof(Name)); } }
    }

    public int Age
    {
        get => _age;
        set { if (_age != value) { _age = value; OnPropertyChanged(nameof(Age)); } }
    }

    public string this[string columnName] =>
        columnName == nameof(Name) && string.IsNullOrWhiteSpace(Name) ? "Name is required"
        : columnName == nameof(Age) && Age >= 0 && Age < 18 ? "Age must be at least 18"
        : "";

    public string Error => Age < 0 ? "The person is invalid" : "";

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>Fails on the value "bad" — the restrictive-rule workhorse of the tests.</summary>
public class NotBadRule : CellValidationRule
{
    public override CellValidationResult Validate(object? value, CultureInfo culture, CellValidationContext context) =>
        Equals(value as string, "bad")
            ? CellValidationResult.Invalid("No bad names")
            : CellValidationResult.Valid;
}

/// <summary>A <see cref="CellEditorValidationRule"/> that records what it saw and passes.</summary>
public class EditorSpyRule : CellEditorValidationRule
{
    public int Runs { get; private set; }

    public Control? LastEditor { get; private set; }

    public override CellValidationResult Validate(object? value, CultureInfo culture, CellValidationContext context, Control? cellEditor)
    {
        Runs++;
        LastEditor = cellEditor;
        return CellValidationResult.Valid;
    }
}

/// <summary>
/// Validation: rule errors are restrictive and keep the editor open, data-object
/// (<c>IDataErrorInfo</c>) errors only style the cell from the first realization on, the row
/// aggregates, errors cascade to dependent cells after a push, and every change passes the
/// intercept.
/// </summary>
public class ValidationTests
{
    internal static class Helpers
    {
        public static ObservableCollection<ValidatingPerson> People(params (int Id, string Name, int Age)[] seed) =>
            new(seed.Select(p => new ValidatingPerson(p.Id, p.Name, p.Age)).ToList());

        public static KeplerGrid Grid(ObservableCollection<ValidatingPerson>? items = null, Action<KeplerGrid>? configure = null)
        {
            var grid = new KeplerGrid
            {
                AutoGenerateColumns = false,
                NavigationBehavior = NavigationBehavior.CellOnly,
                ItemsSource = items ?? People((1, "Person 1", 20), (2, "Person 2", 21), (3, "Person 3", 22)),
            };
            grid.Columns.Add(new Column { FieldName = "Id", Width = new GridLength(100) });
            grid.Columns.Add(new Column { FieldName = "Name", Width = new GridLength(150), CellEditor = EditTestHelpers.TextEditor() });
            grid.Columns.Add(new Column { FieldName = "Age", Width = new GridLength(100), CellEditor = EditTestHelpers.TextEditor() });
            configure?.Invoke(grid);
            return grid;
        }

        public static Window Host(KeplerGrid grid) => EditTestHelpers.Host(grid, 140);

        public static void RunJobs() => Dispatcher.UIThread.RunJobs();

        public static void PressReturn(KeplerGrid grid, Window window) => EditTestHelpers.Press(grid, window, Key.Return);
    }

    // ---- Restrictive rules ---------------------------------------------------------------------

    [AvaloniaFact]
    public void A_restrictive_rule_error_blocks_the_commit_and_keeps_the_editor_open()
    {
        var grid = Helpers.Grid(configure: g => g.Columns["Name"]!.CellValidationRules.Add(new NotBadRule()));
        var window = Helpers.Host(grid);
        var item = (ValidatingPerson)grid.View[0];

        grid.MoveCurrentToIndex(0, 1);
        Assert.True(grid.BeginEdit());
        EditTestHelpers.EditorOf(grid, 0, 1).Text = "bad";
        Helpers.RunJobs();

        // The rules run live: the error is on the cell before any commit is asked for.
        Assert.True(grid.HasValidationError(0, 1));
        Assert.True(grid.IsValidationErrorRestrictive(0, 1));
        Assert.Equal("No bad names", grid.GetValidationError(0, 1)!.ErrorContent);
        Assert.Same(grid.Columns["Name"], grid.GetValidationError(0, 1)!.Column);

        var cell = EditTestHelpers.Cell(grid, 0, 1);
        Assert.True(cell.HasValidationError);
        Assert.True(cell.IsValidationErrorRestrictive);
        Assert.Contains(":error", cell.Classes);

        var row = grid.Rows!.RealizedRows.Single(r => r.ItemIndex == 0);
        Assert.True(row.HasValidationError);
        Assert.True(row.IsValidationErrorRestrictive);
        Assert.Same(grid.GetValidationError(0, 1), row.ValidationError);

        Helpers.PressReturn(grid, window);
        Helpers.RunJobs();

        Assert.True(grid.IsEditingCell);   // the editor stays open
        Assert.Equal("Person 1", item.Name);   // nothing was written

        EditTestHelpers.EditorOf(grid, 0, 1).Text = "good";
        Helpers.RunJobs();
        Assert.False(grid.HasValidationError(0, 1));   // fixing the value clears it live

        Helpers.PressReturn(grid, window);
        Helpers.RunJobs();
        Assert.Equal("good", item.Name);
        Assert.False(grid.IsEditingCell);
        Assert.False(grid.HasValidationError(0, 1));
    }

    [AvaloniaFact]
    public void Grid_rules_run_before_the_column_rules()
    {
        var grid = Helpers.Grid(configure: g =>
        {
            g.CellValidationRules.Add(new NotBadRule());
            g.Columns["Name"]!.CellValidationRules.Add(new FailingRule("column rule"));
        });
        Helpers.Host(grid);

        grid.MoveCurrentToIndex(0, 1);
        Assert.True(grid.BeginEdit());
        EditTestHelpers.EditorOf(grid, 0, 1).Text = "bad";
        Helpers.RunJobs();

        var error = grid.GetValidationError(0, 1)!;
        Assert.IsType<NotBadRule>(error.RuleInError);   // the grid's rule answered first
        Assert.Equal("No bad names", error.ErrorContent);
    }

    [AvaloniaFact]
    public void A_throwing_rule_fails_the_cell_with_its_exception()
    {
        var grid = Helpers.Grid(configure: g => g.Columns["Name"]!.CellValidationRules.Add(new ThrowingRule()));
        Helpers.Host(grid);

        grid.MoveCurrentToIndex(0, 1);
        Assert.True(grid.BeginEdit());
        EditTestHelpers.EditorOf(grid, 0, 1).Text = "whatever";
        Helpers.RunJobs();

        var error = grid.GetValidationError(0, 1)!;
        Assert.NotNull(error.Exception);
        Assert.Equal(ThrowingRule.Message, error.ErrorContent);
        Assert.True(grid.IsValidationErrorRestrictive(0, 1));
    }

    private sealed class FailingRule(string message) : CellValidationRule
    {
        public override CellValidationResult Validate(object? value, CultureInfo culture, CellValidationContext context) =>
            CellValidationResult.Invalid(message);
    }

    private sealed class ThrowingRule : CellValidationRule
    {
        public const string Message = "the rule exploded";

        public override CellValidationResult Validate(object? value, CultureInfo culture, CellValidationContext context) =>
            throw new InvalidOperationException(Message);
    }

    // ---- The rule kinds ------------------------------------------------------------------------

    [AvaloniaFact]
    public void An_event_rule_validates_through_its_handler()
    {
        var rule = new EventCellValidationRule();
        object? received = null;
        rule.Validating += (_, e) =>
        {
            received = e.Value;
            e.Result = CellValidationResult.Invalid("event says no");
        };

        var grid = Helpers.Grid(configure: g => g.Columns["Age"]!.CellValidationRules.Add(rule));
        Helpers.Host(grid);

        grid.MoveCurrentToIndex(0, 2);
        Assert.True(grid.BeginEdit());
        EditTestHelpers.EditorOf(grid, 0, 2).Text = "30";
        Helpers.RunJobs();

        Assert.NotNull(received);
        Assert.True(grid.HasValidationError(0, 2));
        Assert.Equal("event says no", grid.GetValidationError(0, 2)!.ErrorContent);
    }

    [AvaloniaFact]
    public void An_editor_rule_sees_the_editor_control_of_the_active_cell()
    {
        var rule = new EditorSpyRule();
        var grid = Helpers.Grid(configure: g => g.Columns["Name"]!.CellValidationRules.Add(rule));
        Helpers.Host(grid);

        grid.MoveCurrentToIndex(0, 1);
        Assert.True(grid.BeginEdit());
        EditTestHelpers.EditorOf(grid, 0, 1).Text = "Ada";
        Helpers.RunJobs();

        Assert.True(rule.Runs > 0);
        Assert.NotNull(rule.LastEditor);   // the active cell's editor was in hand
        Assert.False(grid.HasValidationError(0, 1));
    }

    [AvaloniaFact]
    public void A_passthrough_rule_runs_the_external_check()
    {
        var grid = Helpers.Grid(configure: g => g.Columns["Name"]!.CellValidationRules.Add(
            new PassthroughCellValidationRule((value, culture) =>
                Equals(value as string, "nope") ? CellValidationResult.Invalid("passthrough refusal") : null)));
        Helpers.Host(grid);

        grid.MoveCurrentToIndex(0, 1);
        Assert.True(grid.BeginEdit());
        EditTestHelpers.EditorOf(grid, 0, 1).Text = "nope";
        Helpers.RunJobs();

        Assert.Equal("passthrough refusal", grid.GetValidationError(0, 1)!.ErrorContent);
        Assert.True(grid.IsValidationErrorRestrictive(0, 1));
    }

    // ---- Data-object errors (IDataErrorInfo) ---------------------------------------------------

    [AvaloniaFact]
    public void IDataErrorInfo_errors_style_the_cell_from_the_first_realization_and_do_not_block()
    {
        var grid = Helpers.Grid(Helpers.People((1, "Person 1", 16)));
        var window = Helpers.Host(grid);

        // Flagged without any edit: the data object says the age is too low.
        Assert.True(grid.HasValidationError(0, 2));
        Assert.False(grid.IsValidationErrorRestrictive(0, 2));
        Assert.Equal("Age must be at least 18", grid.GetValidationError(0, 2)!.ErrorContent);
        Assert.Null(grid.GetValidationError(0, 2)!.RuleInError);

        var cell = EditTestHelpers.Cell(grid, 0, 2);
        Assert.True(cell.HasValidationError);
        Assert.False(cell.IsValidationErrorRestrictive);
        Assert.Contains(":error", cell.Classes);

        // The commit is not blocked: a fix goes through and clears the error.
        grid.MoveCurrentToIndex(0, 2);
        Assert.True(grid.BeginEdit());
        EditTestHelpers.EditorOf(grid, 0, 2).Text = "20";
        Helpers.RunJobs();
        Helpers.PressReturn(grid, window);
        Helpers.RunJobs();

        Assert.Equal(20, ((ValidatingPerson)grid.View[0]).Age);
        Assert.False(grid.HasValidationError(0, 2));
        Assert.False(cell.HasValidationError);
    }

    [AvaloniaFact]
    public void The_row_level_IDataErrorInfo_error_flags_the_row_only()
    {
        var grid = Helpers.Grid(Helpers.People((999, "Person 1", -1)));
        Helpers.Host(grid);

        Assert.Equal("The person is invalid", grid.GetRowError(0));
        Assert.True(grid.HasValidationError(0));
        Assert.True(grid.Rows!.RealizedRows.Single(r => r.ItemIndex == 0).HasValidationError);
        Assert.False(grid.HasValidationError(0, 2));   // the age rule is not attached; the cell itself is clean here
        Assert.False(grid.Rows!.RealizedRows.Single(r => r.ItemIndex == 0).IsValidationErrorRestrictive);
    }

    [AvaloniaFact]
    public void A_restrictive_rule_wins_over_a_data_object_error_on_the_same_cell()
    {
        // Age 16 carries the data-object error; the rule makes it restrictive. The text editor
        // stages a string, so the rule parses.
        var grid = Helpers.Grid(
            Helpers.People((1, "Person 1", 16)),
            g => g.Columns["Age"]!.CellValidationRules.Add(new DelegateRule(DelegateRule.Under18, "too young")));
        var window = Helpers.Host(grid);

        // Before any edit the data-object error shows (non-restrictive).
        Assert.False(grid.IsValidationErrorRestrictive(0, 2));

        grid.MoveCurrentToIndex(0, 2);
        Assert.True(grid.BeginEdit());
        Helpers.PressReturn(grid, window);   // the untouched value fails the rule
        Helpers.RunJobs();

        Assert.True(grid.IsEditingCell);   // blocked now
        Assert.True(grid.IsValidationErrorRestrictive(0, 2));
        Assert.Equal("too young", grid.GetValidationError(0, 2)!.ErrorContent);

        EditTestHelpers.EditorOf(grid, 0, 2).Text = "25";
        Helpers.RunJobs();
        Helpers.PressReturn(grid, window);
        Helpers.RunJobs();
        Assert.False(grid.IsEditingCell);
        Assert.False(grid.HasValidationError(0, 2));
    }

    private sealed class DelegateRule(Func<object?, bool> fails, string message) : CellValidationRule
    {
        public static bool Under18(object? value) => int.TryParse(value?.ToString(), out var age) && age < 18;

        public override CellValidationResult Validate(object? value, CultureInfo culture, CellValidationContext context) =>
            fails(value) ? CellValidationResult.Invalid(message) : CellValidationResult.Valid;
    }

    // ---- Cascade -------------------------------------------------------------------------------

    [AvaloniaFact]
    public void A_push_revalidates_the_dependent_cells_that_already_show_an_error()
    {
        // The Age rule consults the item: under the name "A" an age below 10 is refused.
        var grid = Helpers.Grid(
            Helpers.People((1, "A", 30)),
            g =>
            {
                g.UpdateSourceTrigger = EditUpdateSourceTrigger.CellContentChanged;
                g.Columns["Age"]!.CellValidationRules.Add(new DependentRule());
            });
        Helpers.Host(grid);

        grid.MoveCurrentToIndex(0, 2);
        Assert.True(grid.BeginEdit());
        EditTestHelpers.EditorOf(grid, 0, 2).Text = "5";
        Helpers.RunJobs();
        Assert.True(grid.HasValidationError(0, 2));   // "A" and 5: refused
        Assert.True(grid.IsValidationErrorRestrictive(0, 2));

        // Editing the name to "B" pushes it; the dependent rule error follows and clears —
        // what stays is the data object's own complaint about the age of 5.
        Assert.True(grid.BeginEdit(0, 1));
        EditTestHelpers.EditorOf(grid, 0, 1).Text = "B";
        Helpers.RunJobs();

        Assert.False(grid.IsValidationErrorRestrictive(0, 2));
        Assert.Null(grid.GetValidationError(0, 2)!.RuleInError);
        Assert.Equal("Age must be at least 18", grid.GetValidationError(0, 2)!.ErrorContent);
        Assert.Equal(5, ((ValidatingPerson)grid.View[0]).Age);   // pushed live by CellContentChanged
        Assert.Equal("B", ((ValidatingPerson)grid.View[0]).Name);
    }

    [AvaloniaFact]
    public void Quiet_cells_stay_quiet_while_another_cell_edits()
    {
        // Age 5 fails the age rule, but no edit has validated the age yet — only the
        // data-object error shows.
        var grid = Helpers.Grid(
            Helpers.People((1, "B", 5)),
            g => g.Columns["Age"]!.CellValidationRules.Add(new DelegateRule(v => int.TryParse(v?.ToString(), out var age) && age < 10, "under 10")));
        var window = Helpers.Host(grid);

        Assert.True(grid.HasValidationError(0, 2));
        Assert.Null(grid.GetValidationError(0, 2)!.RuleInError);   // the rule has not run: data-object error only

        grid.MoveCurrentToIndex(0, 1);
        Assert.True(grid.BeginEdit());
        EditTestHelpers.EditorOf(grid, 0, 1).Text = "Someone";
        Helpers.RunJobs();

        Assert.Null(grid.GetValidationError(0, 2)!.RuleInError);   // still quiet: another cell's edit validates nobody

        // The commit validates the whole row: the age fails and the commit is refused.
        Helpers.PressReturn(grid, window);
        Helpers.RunJobs();
        Assert.True(grid.IsEditingCell);
        Assert.IsType<DelegateRule>(grid.GetValidationError(0, 2)!.RuleInError);
        Assert.True(grid.IsValidationErrorRestrictive(0, 2));
    }

    /// <summary>Fails the age while the item's name is "A": a rule that reads its context.</summary>
    private sealed class DependentRule : CellValidationRule
    {
        public override CellValidationResult Validate(object? value, CultureInfo culture, CellValidationContext context)
        {
            var person = context.Item as ValidatingPerson;
            var age = int.TryParse(value?.ToString(), out var parsed) ? parsed : -1;
            return person is not null && person.Name == "A" && age < 10
                ? CellValidationResult.Invalid("A dependent age")
                : CellValidationResult.Valid;
        }
    }

    // ---- The intercept -------------------------------------------------------------------------

    [AvaloniaFact]
    public void ValidationErrorChanging_can_replace_the_error()
    {
        var grid = Helpers.Grid(configure: g => g.Columns["Name"]!.CellValidationRules.Add(new NotBadRule()));
        Helpers.Host(grid);
        grid.ValidationErrorChanging += (_, e) =>
        {
            if (e.NewValidationError is { } error)
            {
                e.NewValidationError = new CellValidationError(error.RuleInError, error.Column, "localisé");
            }
        };

        grid.MoveCurrentToIndex(0, 1);
        Assert.True(grid.BeginEdit());
        EditTestHelpers.EditorOf(grid, 0, 1).Text = "bad";
        Helpers.RunJobs();

        Assert.Equal("localisé", grid.GetValidationError(0, 1)!.ErrorContent);
    }

    [AvaloniaFact]
    public void ValidationErrorChanging_can_cancel_the_change()
    {
        var grid = Helpers.Grid(configure: g => g.Columns["Name"]!.CellValidationRules.Add(new NotBadRule()));
        var window = Helpers.Host(grid);
        grid.ValidationErrorChanging += (_, e) =>
        {
            if (e.NewValidationError is null)
            {
                e.Cancel = true;   // refuse the clear: the previous error state stays
            }
        };

        grid.MoveCurrentToIndex(0, 1);
        Assert.True(grid.BeginEdit());
        EditTestHelpers.EditorOf(grid, 0, 1).Text = "bad";
        Helpers.RunJobs();
        Assert.True(grid.HasValidationError(0, 1));

        EditTestHelpers.EditorOf(grid, 0, 1).Text = "good";
        Helpers.RunJobs();
        Assert.True(grid.HasValidationError(0, 1));   // the clear was refused

        // And a kept restrictive error keeps refusing the commit.
        Helpers.PressReturn(grid, window);
        Helpers.RunJobs();
        Assert.True(grid.IsEditingCell);
    }

    // ---- Error style ---------------------------------------------------------------------------

    [AvaloniaFact]
    public void The_cell_error_style_is_applied_while_the_error_shows_and_removed_after()
    {
        var style = new Style(s => s.OfType<CellContainer>());
        var grid = Helpers.Grid(configure: g =>
        {
            g.Columns["Name"]!.CellValidationRules.Add(new NotBadRule());
            g.CellErrorStyle = style;
        });
        Helpers.Host(grid);
        Assert.DoesNotContain(style, EditTestHelpers.Cell(grid, 0, 1).Styles);

        grid.MoveCurrentToIndex(0, 1);
        Assert.True(grid.BeginEdit());
        EditTestHelpers.EditorOf(grid, 0, 1).Text = "bad";
        Helpers.RunJobs();
        Assert.True(EditTestHelpers.Cell(grid, 0, 1).HasValidationError);
        Assert.Contains(style, EditTestHelpers.Cell(grid, 0, 1).Styles);

        EditTestHelpers.EditorOf(grid, 0, 1).Text = "good";
        Helpers.RunJobs();
        Assert.DoesNotContain(style, EditTestHelpers.Cell(grid, 0, 1).Styles);
    }

    // ---- Insertion -----------------------------------------------------------------------------

    [AvaloniaFact]
    public void A_restrictive_rule_blocks_the_insertion_commit_and_keeps_the_pending_item()
    {
        var items = Helpers.People((1, "Person 1", 20), (2, "Person 2", 21));
        var grid = new KeplerGrid
        {
            AutoGenerateColumns = false,
            ShowInsertionRow = true,
            NavigationBehavior = NavigationBehavior.CellOnly,
            ItemsSource = items,
        };
        grid.Columns.Add(new Column { FieldName = "Id", Width = new GridLength(100) });
        grid.Columns.Add(new Column { FieldName = "Name", Width = new GridLength(150), CellEditor = EditTestHelpers.TextEditor() });
        grid.Columns.Add(new Column { FieldName = "Age", Width = new GridLength(100), CellEditor = EditTestHelpers.TextEditor() });
        grid.Columns["Name"]!.CellValidationRules.Add(new NotBadRule());
        grid.View.NewItemFactory = () => new ValidatingPerson(0, "", 20);   // the test type has no parameterless constructor
        var window = EditTestHelpers.Host(grid, 260);   // tall enough to realize the pending row

        Assert.True(grid.BeginInsertionEdit());   // the pending item takes the ghost row's slot
        Helpers.RunJobs();
        Assert.Equal(2, grid.View.IndexOf(grid.View.CurrentAddItem));

        EditTestHelpers.EditorOf(grid, 2, 1).Text = "bad";
        Helpers.RunJobs();
        Assert.True(grid.HasValidationError(2, 1));
        Assert.True(grid.IsValidationErrorRestrictive(2, 1));

        Helpers.PressReturn(grid, window);
        Helpers.RunJobs();

        Assert.True(grid.View.IsAddingNew);   // the pending item stays
        Assert.Equal(2, items.Count);         // nothing reached the source
        Assert.True(grid.IsEditingCell);      // the editor stays open with the error
        Assert.True(grid.HasValidationError(2, 1));

        EditTestHelpers.EditorOf(grid, 2, 1).Text = "good";
        Helpers.RunJobs();
        Helpers.PressReturn(grid, window);
        Helpers.RunJobs();

        Assert.False(grid.View.IsAddingNew);
        Assert.Equal(3, items.Count);
        Assert.Equal("good", ((ValidatingPerson)grid.View[2]).Name);
        Assert.False(grid.HasValidationError(2, 1));
    }

    // ---- State upkeep --------------------------------------------------------------------------

    [AvaloniaFact]
    public void Removing_the_item_drops_its_validation_state()
    {
        var items = Helpers.People((1, "Person 1", 16));   // a data-object error on the age
        var grid = Helpers.Grid(items);
        Helpers.Host(grid);
        Assert.True(grid.HasValidationError(0, 2));

        grid.View.Remove(grid.View[0]);
        Helpers.RunJobs();

        Assert.False(grid.HasValidationError(0, 2));
        Assert.Empty(grid.GetValidationErrors(0));
    }

    [AvaloniaFact]
    public void An_external_write_refreshes_the_data_object_errors()
    {
        var items = Helpers.People((1, "Person 1", 20), (2, "Person 2", 21));
        var grid = Helpers.Grid(items);
        Helpers.Host(grid);
        Assert.False(grid.HasValidationError(0, 2));

        items[0].Age = 16;   // the app writes the item directly; the change notification relays
        Helpers.RunJobs();

        Assert.True(grid.HasValidationError(0, 2));
        Assert.Equal("Age must be at least 18", grid.GetValidationError(0, 2)!.ErrorContent);
    }
}
