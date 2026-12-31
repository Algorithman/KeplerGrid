using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Data;
using KeplerGrid.Data;
using KeplerGrid.Editing;
using Xunit;

namespace KeplerGrid.Tests.Editing;

[Flags]
public enum Permissions { Read = 1, Write = 2 }

public sealed class Opaque { }

/// <summary>
/// The default editor table — which editor a data type gets, and how the converters behind the
/// text-based ones behave. The controls themselves are exercised in the Avalonia test project.
/// </summary>
public class DefaultCellEditorsTests
{
    private static Type TypeOf(string name) => typeof(Sample).GetProperty(name)!.PropertyType;

    private sealed record Department(int Id, string Title);

    private sealed class Sample
    {
        public string Text { get; set; } = "";
        public int Count { get; set; }
        public int? MaybeCount { get; set; }
        public double Ratio { get; set; }
        public decimal Amount { get; set; }
        public bool Flag { get; set; }
        public DateTime At { get; set; }
        public DateTimeOffset Offset { get; set; }
        public DayOfWeek Day { get; set; }
        public Permissions Permissions { get; set; }
        public Guid Token { get; set; }
        public Opaque Opaque { get; set; } = new();
    }

    [Fact]
    public void Every_type_with_an_editor_gets_one_with_a_template()
    {
        foreach (var name in new[] { "Text", "Count", "MaybeCount", "Ratio", "Amount", "Flag", "At", "Offset", "Day", "Permissions", "Token" })
        {
            var editor = DefaultCellEditors.ForType(TypeOf(name), null);
            Assert.NotNull(editor);
            Assert.NotNull(editor!.EditTemplate);
        }
    }

    [Fact]
    public void A_type_without_a_string_converter_has_no_editor()
    {
        Assert.Null(DefaultCellEditors.ForType(typeof(Opaque), null));
        Assert.Null(DefaultCellEditors.ForType(null, null));
    }

    [Fact]
    public void A_flags_enum_falls_back_to_text_while_a_plain_enum_gets_a_combo()
    {
        Assert.NotSame(
            DefaultCellEditors.ForType(typeof(DayOfWeek), null),
            DefaultCellEditors.ForType(typeof(Permissions), null));

        Assert.True(DefaultCellEditors.ForType(typeof(DayOfWeek), null)!.ActivationGestures.MatchesKey(new Avalonia.Input.KeyEventArgs { Key = Avalonia.Input.Key.F4 }));
        Assert.True(DefaultCellEditors.ForType(typeof(Permissions), null)!.ActivationGestures.HasTextInput);
    }

    [Fact]
    public void Text_and_numeric_editors_activate_on_typed_text_and_the_check_box_on_space()
    {
        Assert.True(DefaultCellEditors.ForType(typeof(string), null)!.ActivationGestures.HasTextInput);
        Assert.True(DefaultCellEditors.ForType(typeof(int), null)!.ActivationGestures.HasTextInput);
        Assert.False(DefaultCellEditors.ForType(typeof(bool), null)!.ActivationGestures.HasTextInput);
        Assert.True(DefaultCellEditors.ForType(typeof(bool), null)!.ActivationGestures.MatchesKey(new Avalonia.Input.KeyEventArgs { Key = Avalonia.Input.Key.Space }));
    }

    [Fact]
    public void The_combo_and_date_editors_open_on_their_gestures()
    {
        var combo = DefaultCellEditors.ForType(typeof(DayOfWeek), null)!.ActivationGestures;
        Assert.True(combo.MatchesKey(new Avalonia.Input.KeyEventArgs { Key = Avalonia.Input.Key.Down, KeyModifiers = Avalonia.Input.KeyModifiers.Alt }));
        Assert.True(combo.MatchesKey(new Avalonia.Input.KeyEventArgs { Key = Avalonia.Input.Key.F4 }));

        var date = DefaultCellEditors.ForType(typeof(DateTime), null)!.ActivationGestures;
        Assert.True(date.MatchesKey(new Avalonia.Input.KeyEventArgs { Key = Avalonia.Input.Key.Down, KeyModifiers = Avalonia.Input.KeyModifiers.Alt }));
        Assert.True(date.HasTextInput);
    }

    [Fact]
    public void Editors_are_shared_per_type()
    {
        Assert.Same(DefaultCellEditors.ForType(typeof(int), null), DefaultCellEditors.ForType(typeof(int), null));
        Assert.NotSame(DefaultCellEditors.ForType(typeof(int), null), DefaultCellEditors.ForType(typeof(int?), null));   // the converters differ
    }

    [Fact]
    public void A_foreign_key_property_gets_a_lookup_combo_whatever_its_key_type()
    {
        var column = new Column { FieldName = "DepartmentId" };
        column.ItemProperty = ItemProperty.Unbound("DepartmentId", typeof(int));
        column.ItemProperty.ForeignKeyConfiguration = new ForeignKeyConfiguration
        {
            ItemsSource = new ObservableCollection<Department> { new(1, "Engineering") },
            ValuePath = "Id",
            DisplayMemberPath = "Title",
        };

        var editor = DefaultCellEditors.ForType(typeof(int), column);

        Assert.NotSame(DefaultCellEditors.ForType(typeof(int), null), editor);   // the combo, not the numeric box
        Assert.Same(editor, DefaultCellEditors.ForType(typeof(int), column));
    }

    // ---- Converters ----------------------------------------------------------------------------

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    [Fact]
    public void The_numeric_converter_parses_in_the_culture_into_the_property_type()
    {
        var toInt = new DefaultCellEditors.NumericValueConverter(typeof(int), nullable: false);
        Assert.Equal(42, toInt.ConvertBack("42", typeof(object), null, Invariant));
        Assert.Equal("42", toInt.Convert(42, typeof(string), null, Invariant));
        Assert.Equal(-7L, new DefaultCellEditors.NumericValueConverter(typeof(long), nullable: false).ConvertBack("-7", typeof(object), null, Invariant));
        Assert.Equal(1.5d, new DefaultCellEditors.NumericValueConverter(typeof(double), nullable: false).ConvertBack("1.5", typeof(object), null, Invariant));
        Assert.Equal(1.5m, new DefaultCellEditors.NumericValueConverter(typeof(decimal), nullable: true).ConvertBack("1.5", typeof(object), null, Invariant));
    }

    [Fact]
    public void The_numeric_converter_reports_unparseable_text_as_a_data_validation_error()
    {
        var toInt = new DefaultCellEditors.NumericValueConverter(typeof(int), nullable: false);
        var result = toInt.ConvertBack("abc", typeof(object), null, Invariant);
        var notification = Assert.IsType<BindingNotification>(result);
        Assert.Equal(BindingErrorType.DataValidationError, notification.ErrorType);
        Assert.NotNull(notification.Error);
    }

    [Fact]
    public void An_empty_numeric_text_is_null_for_a_nullable_and_an_error_for_a_value_type()
    {
        Assert.Null(new DefaultCellEditors.NumericValueConverter(typeof(int), nullable: true).ConvertBack("", typeof(object), null, Invariant));
        Assert.IsType<BindingNotification>(new DefaultCellEditors.NumericValueConverter(typeof(int), nullable: false).ConvertBack("  ", typeof(object), null, Invariant));
    }

    [Fact]
    public void The_date_time_offset_converter_round_trips_through_the_pickers_date()
    {
        var converter = DefaultCellEditors.DateTimeOffsetValueConverter.Instance;
        var offset = new DateTimeOffset(2026, 12, 30, 10, 30, 0, TimeSpan.FromHours(2));

        var shown = (DateTime?)converter.Convert(offset, typeof(DateTime?), null, Invariant);
        Assert.Equal(offset.DateTime, shown);
        Assert.Equal(new DateTime(2026, 12, 30, 10, 30, 0), ((DateTimeOffset?)converter.ConvertBack(shown, typeof(object), null, Invariant))?.DateTime);
        Assert.Null(converter.Convert(null, typeof(DateTime?), null, Invariant));
    }

    [Fact]
    public void The_type_converter_converter_round_trips_a_guid_and_rejects_garbage()
    {
        var converter = new DefaultCellEditors.TypeConverterValueConverter(System.ComponentModel.TypeDescriptor.GetConverter(typeof(Guid)));
        var guid = Guid.NewGuid();

        Assert.Equal(guid.ToString(), converter.Convert(guid, typeof(string), null, Invariant));
        Assert.Equal(guid, converter.ConvertBack(guid.ToString(), typeof(object), null, Invariant));
        Assert.IsType<BindingNotification>(converter.ConvertBack("not-a-guid", typeof(object), null, Invariant));
        Assert.Null(converter.ConvertBack("", typeof(object), null, Invariant));
    }
}
