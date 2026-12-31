using System.Collections.ObjectModel;
using System.Globalization;
using Cal = Avalonia.Controls.Calendar;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using KeplerGrid.Data;
using KeplerGrid.Editing;
using Xunit;

namespace KeplerGrid.Tests.Avalonia;

public record Department(int Id, string Title);

/// <summary>One property per data type the default editors cover.</summary>
public class AllTypesItem
{
    public AllTypesItem(int id, string name, int departmentId)
    {
        Id = id;
        Name = name;
        DepartmentId = departmentId;
    }

    public int Id { get; set; }
    public string Name { get; set; }
    public int? Bonus { get; set; }
    public double Salary { get; set; }
    public bool Active { get; set; }
    public DateTime HiredOn { get; set; } = new(2024, 3, 1);
    public DateTimeOffset? UpdatedOn { get; set; } = new DateTimeOffset(new DateTime(2025, 6, 15, 12, 0, 0), TimeSpan.Zero);
    public Status Status { get; set; } = Status.Draft;
    public Guid Token { get; set; } = Guid.Parse("11111111-2222-3333-4444-555555555555");
    public int DepartmentId { get; set; }
}

/// <summary>
/// The editors cells get by data type when a column declares none: the right control for each
/// type, conversion in both directions, unparseable input keeping the edit open, and the
/// foreign-key combo showing display values while committing keys.
/// </summary>
public class DefaultEditorsTests
{
    public static ObservableCollection<Department> Departments { get; } =
    [
        new(1, "Engineering"),
        new(2, "Design"),
        new(3, "Sales"),
    ];

    private static KeplerGrid Grid(params AllTypesItem[] items)
    {
        items = items.Length > 0 ? items : [new(1, "Ada", 1), new(2, "Grace", 2)];
        var grid = new KeplerGrid
        {
            NavigationBehavior = NavigationBehavior.CellOnly,
            ItemsSource = new DataGridCollectionView(items),
        };
        // The view creates the item properties on construction; the FK lookup is configured on the
        // property before the columns resolve their editors.
        grid.View.ItemProperties["DepartmentId"]!.ForeignKeyConfiguration = new ForeignKeyConfiguration
        {
            ItemsSource = Departments,
            ValuePath = "Id",
            DisplayMemberPath = "Title",
        };
        return grid;
    }

    private static Control? Editor(KeplerGrid grid, int row, string field) =>
        KeplerGrid.FindEditorControl(EditTestHelpers.Cell(grid, row, grid.Columns.IndexOf(grid.Columns[field]!)));

    private static int Column(KeplerGrid grid, string field) => grid.Columns.IndexOf(grid.Columns[field]!);

    [AvaloniaFact]
    public void Auto_generated_columns_edit_with_the_editor_for_their_type()
    {
        var grid = Grid();
        var window = EditTestHelpers.Host(grid);

        var expected = new (string Field, Type Editor)[]
        {
            ("Id", typeof(TextBox)), ("Name", typeof(TextBox)), ("Bonus", typeof(TextBox)), ("Salary", typeof(TextBox)),
            ("Active", typeof(CheckBox)), ("HiredOn", typeof(CalendarDatePicker)), ("UpdatedOn", typeof(CalendarDatePicker)),
            ("Status", typeof(ComboBox)), ("Token", typeof(TextBox)), ("DepartmentId", typeof(ComboBox)),
        };

        foreach (var (field, type) in expected)
        {
            var column = Column(grid, field);
            Assert.False(grid.IsCellReadOnly(0, column));
            Assert.True(grid.BeginEdit(0, column));
            Assert.Equal(type, Editor(grid, 0, field)?.GetType());
            grid.CancelEdit();
        }
    }

    [AvaloniaFact]
    public void The_numeric_editor_converts_text_and_keeps_the_edit_open_on_what_does_not_parse()
    {
        var grid = Grid();
        var window = EditTestHelpers.Host(grid);
        var item = grid.View[0] as AllTypesItem ?? throw new InvalidOperationException();
        var column = Column(grid, "Id");
        grid.MoveCurrentToIndex(0, column);
        grid.BeginEdit();
        var box = Assert.IsType<TextBox>(Editor(grid, 0, "Id"));
        Assert.Equal("1", box.Text);

        box.Text = "abc";
        EditTestHelpers.RunJobs();
        Assert.NotEmpty(DataValidationErrors.GetErrors(box) ?? []);
        Assert.Equal(1, item.Id);

        EditTestHelpers.Press(grid, window, Key.Return);
        Assert.True(grid.IsEditingCell);          // the error blocks the commit
        Assert.Equal(1, item.Id);

        DataValidationErrors.ClearErrors(box);
        box.Text = "42";
        EditTestHelpers.Press(grid, window, Key.Return);
        Assert.False(grid.IsEditingRow);
        Assert.Equal(42, item.Id);
    }

    [AvaloniaFact]
    public void A_nullable_numeric_accepts_an_empty_text()
    {
        var grid = Grid();
        var window = EditTestHelpers.Host(grid);
        var item = (AllTypesItem)grid.View[0];
        item.Bonus = 5;
        var column = Column(grid, "Bonus");
        grid.MoveCurrentToIndex(0, column);
        grid.BeginEdit();
        var box = Assert.IsType<TextBox>(Editor(grid, 0, "Bonus"));
        Assert.Equal("5", box.Text);

        box.Text = "";
        EditTestHelpers.Press(grid, window, Key.Return);

        Assert.False(grid.IsEditingRow);
        Assert.Null(item.Bonus);
    }

    [AvaloniaFact]
    public void The_foreign_key_combo_shows_display_values_and_commits_the_key()
    {
        var grid = Grid();
        var window = EditTestHelpers.Host(grid);
        var item = (AllTypesItem)grid.View[0];
        var column = Column(grid, "DepartmentId");
        grid.MoveCurrentToIndex(0, column);
        grid.BeginEdit();

        var combo = Assert.IsType<ComboBox>(Editor(grid, 0, "DepartmentId"));
        Assert.Same(Departments[0], combo.SelectedItem);                 // DepartmentId 1
        EditTestHelpers.RunJobs();                                       // the combo's template materializes on layout
        var displayed = combo.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
        Assert.Contains("Engineering", displayed);                      // the display member, not the key

        combo.SetCurrentValue(SelectingItemsControl.SelectedItemProperty, Departments[1]);
        EditTestHelpers.Press(grid, window, Key.Return);

        Assert.Equal(2, item.DepartmentId);                              // the key was committed
        Assert.Equal("Design", grid.View.ItemProperties["DepartmentId"]!.GetDisplayText(2));
    }

    [AvaloniaFact]
    public void Alt_Down_opens_the_foreign_key_combo_as_the_edit_begins()
    {
        var grid = Grid();
        var window = EditTestHelpers.Host(grid);
        var column = Column(grid, "DepartmentId");
        grid.MoveCurrentToIndex(0, column);

        EditTestHelpers.Press(grid, window, Key.Down, RawInputModifiers.Alt);

        Assert.True(Assert.IsType<ComboBox>(Editor(grid, 0, "DepartmentId")).IsDropDownOpen);
    }

    [AvaloniaFact]
    public void The_enum_combo_lists_the_values_and_commits_the_choice()
    {
        var grid = Grid();
        var window = EditTestHelpers.Host(grid);
        var item = (AllTypesItem)grid.View[0];
        var column = Column(grid, "Status");
        grid.MoveCurrentToIndex(0, column);
        grid.BeginEdit();

        var combo = Assert.IsType<ComboBox>(Editor(grid, 0, "Status"));
        Assert.Equal(Enum.GetValues(typeof(Status)).Cast<Status>().ToList(), combo.Items!.Cast<Status>().ToList());
        Assert.Equal(Status.Draft, combo.SelectedItem);

        combo.SetCurrentValue(SelectingItemsControl.SelectedItemProperty, Status.Done);
        EditTestHelpers.Press(grid, window, Key.Return);

        Assert.Equal(Status.Done, item.Status);
    }

    [AvaloniaFact]
    public void The_date_picker_shows_the_date_and_commits_a_new_one()
    {
        var grid = Grid();
        var window = EditTestHelpers.Host(grid);
        var item = (AllTypesItem)grid.View[0];
        var column = Column(grid, "HiredOn");
        grid.MoveCurrentToIndex(0, column);
        grid.BeginEdit();

        var picker = Assert.IsAssignableFrom<CalendarDatePicker>(Editor(grid, 0, "HiredOn"));
        Assert.Equal(new DateTime(2024, 3, 1), picker.SelectedDate);

        picker.SetCurrentValue(CalendarDatePicker.SelectedDateProperty, new DateTime(2026, 1, 31));
        EditTestHelpers.Press(grid, window, Key.Return);

        Assert.Equal(new DateTime(2026, 1, 31), item.HiredOn);
    }

    [AvaloniaFact]
    public void Alt_Down_opens_the_date_picker_as_the_edit_begins()
    {
        var grid = Grid();
        var window = EditTestHelpers.Host(grid);
        var column = Column(grid, "HiredOn");
        grid.MoveCurrentToIndex(0, column);

        EditTestHelpers.Press(grid, window, Key.Down, RawInputModifiers.Alt);

        Assert.True(Assert.IsAssignableFrom<CalendarDatePicker>(Editor(grid, 0, "HiredOn")).IsDropDownOpen);
    }

    [AvaloniaFact]
    public void Typing_a_date_into_the_picker_and_pressing_Enter_parses_it_before_the_commit()
    {
        // The picker only parses its text box on Enter; the grid must let the editor read the key
        // first and commit the parsed value, not the value from before the typing.
        var grid = Grid();
        var window = EditTestHelpers.Host(grid);
        var item = (AllTypesItem)grid.View[0];
        var column = Column(grid, "HiredOn");
        grid.MoveCurrentToIndex(0, column);
        grid.BeginEdit();
        EditTestHelpers.RunJobs();
        var picker = Assert.IsAssignableFrom<CalendarDatePicker>(Editor(grid, 0, "HiredOn"));
        var box = picker.GetVisualDescendants().OfType<TextBox>().First();
        box.Focus();
        box.SelectAll();   // the user selects the shown date and types over it
        var typed = new DateTime(2026, 1, 31).ToString("d", CultureInfo.CurrentCulture);
        EditTestHelpers.Type(window, typed);
        Assert.Equal(typed, box.Text);

        EditTestHelpers.Press(grid, window, Key.Return);

        Assert.Equal(new DateTime(2026, 1, 31), item.HiredOn);
        Assert.False(grid.IsEditingRow);
    }

    [AvaloniaFact]
    public void Picking_a_date_from_the_calendar_writes_it_back()
    {
        // The calendar hands the picker its selection through SetCurrentValue; the picker's
        // selection is what the cell buffer is bound to.
        var grid = Grid();
        var window = EditTestHelpers.Host(grid);
        var item = (AllTypesItem)grid.View[0];
        var column = Column(grid, "HiredOn");
        grid.MoveCurrentToIndex(0, column);
        grid.BeginEdit();
        EditTestHelpers.RunJobs();
        var picker = Assert.IsAssignableFrom<CalendarDatePicker>(Editor(grid, 0, "HiredOn"));
        Assert.Equal(new DateTime(2024, 3, 1), item.HiredOn);

        picker.SetCurrentValue(CalendarDatePicker.IsDropDownOpenProperty, true);   // the calendar button
        EditTestHelpers.RunJobs();
        var calendar = window.GetVisualDescendants().OfType<Cal>().Single();

        // What a day click does: the calendar hands over its selection, the picker refocuses
        // itself and closes. The refocus makes the picker re-parse its text on losing focus —
        // the text must already show the picked date by then, or the pick is reverted.
        calendar.SetCurrentValue(Cal.SelectedDateProperty, new DateTime(2024, 3, 15));
        picker.Focus();
        picker.SetCurrentValue(CalendarDatePicker.IsDropDownOpenProperty, false);
        EditTestHelpers.RunJobs();

        Assert.Equal(new DateTime(2024, 3, 15), picker.SelectedDate);
        Assert.Equal(picker.SelectedDate!.Value.ToString("d", CultureInfo.CurrentCulture), picker.GetVisualDescendants().OfType<TextBox>().First().Text);
        Assert.True(grid.IsEditingCell);
        EditTestHelpers.Press(grid, window, Key.Return);
        Assert.Equal(new DateTime(2024, 3, 15), item.HiredOn);
        Assert.False(grid.IsEditingRow);
    }

    [AvaloniaFact]
    public void After_a_pick_the_focus_is_back_in_the_editor_and_the_next_key_commits()
    {
        // The popup teardown can strand the focus outside the grid; the picker puts it back on
        // its text box when the dropdown closes, so the next key (Enter, Tab) reaches the grid
        // and commits the pick.
        var grid = Grid();
        var window = EditTestHelpers.Host(grid);
        var item = (AllTypesItem)grid.View[0];
        var column = Column(grid, "HiredOn");
        grid.MoveCurrentToIndex(0, column);
        grid.BeginEdit();
        EditTestHelpers.RunJobs();
        var picker = Assert.IsAssignableFrom<CalendarDatePicker>(Editor(grid, 0, "HiredOn"));

        picker.SetCurrentValue(CalendarDatePicker.IsDropDownOpenProperty, true);
        EditTestHelpers.RunJobs();
        var calendar = window.GetVisualDescendants().OfType<Cal>().Single();
        calendar.SetCurrentValue(Cal.SelectedDateProperty, new DateTime(2024, 3, 15));
        picker.SetCurrentValue(CalendarDatePicker.IsDropDownOpenProperty, false);   // what a day click's close does
        EditTestHelpers.RunJobs();

        Assert.True(grid.IsKeyboardFocusWithin);   // the grid can hear the next key
        Assert.Equal(new DateTime(2024, 3, 15), item.HiredOn);   // the pick is a complete value: already on the item

        EditTestHelpers.Press(grid, window, Key.Return);
        Assert.Equal(new DateTime(2024, 3, 15), item.HiredOn);   // the row commit changes nothing further
        Assert.False(grid.IsEditingRow);
    }

    [AvaloniaFact]
    public void The_popup_is_not_light_dismissed_while_a_grid_edit_hosts_it()
    {
        // Every control inside the calendar popup takes focus on press, and a light-dismissed
        // popup closes on that focus change — before the mouse-up can even select a day. The
        // grid's editor turns the dismissal off; closing is the picker's and the grid's business.
        var grid = Grid();
        EditTestHelpers.Host(grid);
        grid.MoveCurrentToIndex(0, Column(grid, "HiredOn"));
        grid.BeginEdit();
        EditTestHelpers.RunJobs();
        var picker = Assert.IsAssignableFrom<CalendarDatePicker>(Editor(grid, 0, "HiredOn"));
        picker.ApplyTemplate();

        var popups = picker.GetVisualDescendants().OfType<Popup>().ToList();

        Assert.NotEmpty(popups);
        Assert.All(popups, popup => Assert.False(popup.IsLightDismissEnabled));
    }

    [AvaloniaFact]
    public void A_press_inside_the_open_calendar_does_not_end_the_edit()
    {
        // Pointer presses route through the popup's logical parents, so the grid's press
        // preview sees them. It must not treat a press on the calendar — a day button, a month
        // arrow — as a commit gesture, or the editor closes before the pick lands.
        var grid = Grid();
        var window = EditTestHelpers.Host(grid);
        var item = (AllTypesItem)grid.View[0];
        var column = Column(grid, "HiredOn");
        grid.MoveCurrentToIndex(0, column);
        grid.BeginEdit();
        EditTestHelpers.RunJobs();
        var picker = Assert.IsAssignableFrom<CalendarDatePicker>(Editor(grid, 0, "HiredOn"));

        picker.SetCurrentValue(CalendarDatePicker.IsDropDownOpenProperty, true);
        EditTestHelpers.RunJobs();
        var calendar = window.GetVisualDescendants().OfType<Cal>().Single();

        calendar.RaiseEvent(new PointerPressedEventArgs(
            calendar,
            new Pointer(1, PointerType.Mouse, true),
            window,
            new Point(10, 10),
            1UL,
            new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed),
            KeyModifiers.None));

        Assert.True(grid.IsEditingCell);   // the press did not end the edit
        EditTestHelpers.Press(grid, window, Key.Return);
        Assert.False(grid.IsEditingRow);
    }

    [AvaloniaFact]
    public void A_mouse_pick_writes_the_record_immediately()
    {
        // A picked date is a complete value — it lands on the item the moment it is picked,
        // without waiting for the row to end (typing stays trigger-driven).
        var grid = Grid();
        var window = EditTestHelpers.Host(grid);
        var item = (AllTypesItem)grid.View[0];
        var column = Column(grid, "HiredOn");
        Assert.Equal(new DateTime(2024, 3, 1), item.HiredOn);
        grid.MoveCurrentToIndex(0, column);
        grid.BeginEdit();
        EditTestHelpers.RunJobs();
        var picker = Assert.IsAssignableFrom<CalendarDatePicker>(Editor(grid, 0, "HiredOn"));

        picker.SetCurrentValue(CalendarDatePicker.IsDropDownOpenProperty, true);
        EditTestHelpers.RunJobs();
        var calendar = window.GetVisualDescendants().OfType<Cal>().Single();
        calendar.SetCurrentValue(Cal.SelectedDateProperty, new DateTime(2024, 3, 15));
        EditTestHelpers.RunJobs();

        Assert.Equal(new DateTime(2024, 3, 15), item.HiredOn);
        Assert.True(grid.IsEditingCell);   // the edit stays open for more entry
    }

    [AvaloniaFact]
    public void A_combo_selection_writes_the_record_immediately()
    {
        var grid = Grid();
        var window = EditTestHelpers.Host(grid);
        var item = (AllTypesItem)grid.View[0];
        var column = Column(grid, "Status");
        Assert.Equal(Status.Draft, item.Status);
        grid.MoveCurrentToIndex(0, column);
        grid.BeginEdit();
        var combo = Assert.IsType<ComboBox>(Editor(grid, 0, "Status"));

        combo.SetCurrentValue(SelectingItemsControl.SelectedItemProperty, Status.Done);
        EditTestHelpers.RunJobs();

        Assert.Equal(Status.Done, item.Status);   // without any commit gesture
        Assert.True(grid.IsEditingCell);          // the edit stays open for more entry
    }

    [AvaloniaFact]
    public void Keys_while_a_combo_dropdown_is_open_belong_to_the_dropdown_not_the_row()
    {
        var grid = Grid();
        var window = EditTestHelpers.Host(grid);
        var item = (AllTypesItem)grid.View[0];
        var column = Column(grid, "Status");
        grid.MoveCurrentToIndex(0, column);
        grid.BeginEdit();
        var combo = Assert.IsType<ComboBox>(Editor(grid, 0, "Status"));

        combo.SetCurrentValue(ComboBox.IsDropDownOpenProperty, true);
        EditTestHelpers.Press(grid, window, Key.Return);
        Assert.True(grid.IsEditingRow);                 // Enter is the dropdown's while it is open
        Assert.True(combo.IsDropDownOpen);

        EditTestHelpers.Press(grid, window, Key.Escape);   // closes the dropdown only
        Assert.True(grid.IsEditingRow);
        Assert.False(combo.IsDropDownOpen);

        EditTestHelpers.Press(grid, window, Key.Return);   // now it commits
        Assert.False(grid.IsEditingRow);
        Assert.Equal(Status.Draft, item.Status);
    }

    [AvaloniaFact]
    public void A_date_time_offset_property_edits_through_the_date_picker()
    {
        var grid = Grid();
        var window = EditTestHelpers.Host(grid);
        var item = (AllTypesItem)grid.View[0];
        var column = Column(grid, "UpdatedOn");
        grid.MoveCurrentToIndex(0, column);
        grid.BeginEdit();

        var picker = Assert.IsAssignableFrom<CalendarDatePicker>(Editor(grid, 0, "UpdatedOn"));
        Assert.Equal(new DateTime(2025, 6, 15, 12, 0, 0), picker.SelectedDate);

        picker.SetCurrentValue(CalendarDatePicker.SelectedDateProperty, new DateTime(2026, 2, 2, 8, 0, 0));
        EditTestHelpers.Press(grid, window, Key.Return);

        Assert.Equal(new DateTime(2026, 2, 2, 8, 0, 0), item.UpdatedOn?.DateTime);
    }

    [AvaloniaFact]
    public void The_check_box_editor_commits_its_toggled_state()
    {
        var grid = Grid();
        var window = EditTestHelpers.Host(grid);
        var item = (AllTypesItem)grid.View[0];
        item.Active = false;
        var column = Column(grid, "Active");
        grid.MoveCurrentToIndex(0, column);
        grid.BeginEdit();

        Assert.IsType<CheckBox>(Editor(grid, 0, "Active")).SetCurrentValue(ToggleButton.IsCheckedProperty, true);
        EditTestHelpers.Press(grid, window, Key.Return);

        Assert.True(item.Active);
    }
}
