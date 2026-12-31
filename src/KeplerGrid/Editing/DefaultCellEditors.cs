using System.Collections.Concurrent;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Data.Core;
using Avalonia.Input;
using Avalonia.Reactive;
using Avalonia.Threading;
using Avalonia.VisualTree;
using KeplerGrid.Data;

namespace KeplerGrid.Editing;

/// <summary>
/// The editors cells get when a column declares none: chosen by the property's data type, with
/// a foreign key editing as a lookup combo whatever its key type. Every default editor is a
/// shared instance — configure a column with its own <see cref="CellEditor"/> instead of
/// mutating one of these.
/// </summary>
public static class DefaultCellEditors
{
    private static readonly ConcurrentDictionary<(Type, bool Nullable), CellEditor?> ByType = new();
    private static readonly ConditionalWeakTable<ForeignKeyConfiguration, CellEditor> ByForeignKey = new();

    /// <summary>
    /// The default editor for a property of <paramref name="dataType"/> on <paramref name="column"/>,
    /// or <see langword="null"/> when the type has no editor (the cell is read-only). A nullable
    /// type unwraps first but its editor still accepts an empty value; the last resort is a type
    /// converter that round-trips strings.
    /// </summary>
    public static CellEditor? ForType(Type? dataType, Column? column)
    {
        if (dataType is null)
        {
            return null;
        }

        if (column?.ItemProperty?.ForeignKeyConfiguration is { ItemsSource: not null } foreignKey)
        {
            return ByForeignKey.GetValue(foreignKey, static fk => ForeignKeyEditor(fk));
        }

        var nullable = Nullable.GetUnderlyingType(dataType) is not null || column?.ItemProperty?.IsNullable == true;
        return ByType.GetOrAdd((dataType, nullable), static key => Create(key.Item1, key.Nullable));
    }

    private static CellEditor? Create(Type dataType, bool nullable)
    {
        if (dataType == typeof(string))
        {
            return Text(null);
        }

        var underlying = Nullable.GetUnderlyingType(dataType) ?? dataType;
        if (IsNumeric(underlying))
        {
            return Text(new NumericValueConverter(underlying, nullable));
        }

        if (underlying == typeof(bool))
        {
            return CheckBox();
        }

        if (underlying == typeof(DateTime))
        {
            return Date(null);
        }

        if (underlying == typeof(DateTimeOffset))
        {
            return Date(DateTimeOffsetValueConverter.Instance);
        }

        if (underlying.IsEnum && !underlying.IsDefined(typeof(FlagsAttribute), inherit: false))
        {
            return EnumCombo(underlying);
        }

        // Last resort: anything with a converter that round-trips strings (Guid, Uri, ...).
        var converter = TypeDescriptor.GetConverter(underlying);
        if (converter is not null && converter.CanConvertFrom(typeof(string)) && converter.CanConvertTo(typeof(string)))
        {
            return Text(new TypeConverterValueConverter(converter));
        }

        return null;
    }

    private static bool IsNumeric(Type type) =>
        type == typeof(byte) || type == typeof(sbyte)
        || type == typeof(short) || type == typeof(ushort)
        || type == typeof(int) || type == typeof(uint)
        || type == typeof(long) || type == typeof(ulong)
        || type == typeof(float) || type == typeof(double)
        || type == typeof(decimal);

    // ---- Editors --------------------------------------------------------------------------------

    private static CellEditor Text(Avalonia.Data.Converters.IValueConverter? converter) => new()
    {
        EditTemplate = new FuncDataTemplate<object>((_, _) => EditorBox(converter)),
        ActivationGestures = { new TextInputActivationGesture() },
    };

    private static TextBox EditorBox(Avalonia.Data.Converters.IValueConverter? converter)
    {
        var box = new TextBox { Classes = { "kg-editor" } };
        box.Bind(TextBox.TextProperty, new CellEditorBinding { Converter = converter }.Build());
        return box;
    }

    private static CellEditor CheckBox() => new()
    {
        EditTemplate = new FuncDataTemplate<object>((_, _) =>
        {
            var box = new CheckBox { Classes = { "kg-editor" } };
            box.Bind(ToggleButton.IsCheckedProperty, new CellEditorBinding().Build());
            return box;
        }),
        ActivationGestures = { new KeyActivationGesture(Key.Space) },
    };

    private static CellEditor Date(Avalonia.Data.Converters.IValueConverter? converter) => new()
    {
        // The picker parses its text box on Enter; the grid commits after that, not before.
        ProcessesEnterKey = true,

        // A picked date is a complete value: it lands on the item at once.
        PushesImmediately = true,
        EditTemplate = new FuncDataTemplate<object>((_, _) =>
        {
            var picker = new CalendarDatePicker { Classes = { "kg-editor" } };
            picker.Bind(CalendarDatePicker.SelectedDateProperty, new CellEditorBinding { Converter = converter }.Build());

            // The picker syncs its text box on a deferred dispatcher pass, and a day click
            // refocuses the picker right after the calendar hands over the selection: the focus
            // change makes it re-parse the still-stale text on losing focus and revert the pick
            // (Avalonia 12.2.2). With the text kept current, that re-parse changes nothing.
            picker.GetObservable(CalendarDatePicker.SelectedDateProperty).Subscribe(new AnonymousObserver<DateTime?>(value => SyncPickerText(picker, value)));

            // A mouse pick can leave the focus lost with the popup teardown — the next key (the
            // Enter that commits, a Tab) then routes nowhere and the pick never reaches the item.
            // Put it back on the picker's text box when the dropdown closes; when the edit has
            // already ended, the detached picker's focus call is a harmless no-op.
            picker.GetObservable(CalendarDatePicker.IsDropDownOpenProperty).Subscribe(new AnonymousObserver<bool>(open =>
            {
                if (!open)
                {
                    picker.GetVisualDescendants().OfType<TextBox>().FirstOrDefault()?.Focus();
                }
            }));

            // The picker has no keyboard shortcut of its own: the activation gestures open it.
            picker.AddHandler(InputElement.KeyDownEvent, (_, e) =>
            {
                if (e.Key == Key.F4 || (e.Key == Key.Down && e.KeyModifiers == KeyModifiers.Alt))
                {
                    picker.IsDropDownOpen = true;
                    e.Handled = true;
                }
            });

            // The themed popup is light-dismiss, and every control inside it takes focus on
            // press (a day button, a month arrow) — a focus change across the popup's top level
            // closes the light-dismissed popup before the mouse-up can select anything. While a
            // grid edit hosts the picker, dismissal is not the popup's business: a click
            // elsewhere commits the row and takes editor and popup with it, and the picker's
            // own day click, Enter and Escape close it. The template player writes the flag
            // after the TemplateApplied event, so the set posts onto the dispatcher.
            picker.TemplateApplied += (_, _) =>
            {
                Dispatcher.UIThread.Post(() =>
                {
                    foreach (var popup in picker.GetVisualDescendants().OfType<Popup>())
                    {
                        popup.SetCurrentValue(Popup.IsLightDismissEnabledProperty, false);
                    }
                });
            };
            return picker;
        }),
        ActivationGestures =
        {
            new KeyActivationGesture(Key.Down, KeyModifiers.Alt),
            new KeyActivationGesture(Key.F4),
            new TextInputActivationGesture(),
        },
    };

    private static CellEditor EnumCombo(Type enumType) => new()
    {
        // A chosen entry is a complete value: it lands on the item at once.
        PushesImmediately = true,

        EditTemplate = new FuncDataTemplate<object>((_, _) =>
        {
            var combo = new ComboBox { Classes = { "kg-editor" }, ItemsSource = Enum.GetValues(enumType) };
            combo.Bind(SelectingItemsControl.SelectedItemProperty, new CellEditorBinding().Build());
            return combo;
        }),
        ActivationGestures =
        {
            new KeyActivationGesture(Key.Space),
            new KeyActivationGesture(Key.F4),
            new KeyActivationGesture(Key.Down, KeyModifiers.Alt),
        },
    };

    private static CellEditor ForeignKeyEditor(ForeignKeyConfiguration foreignKey) => new()
    {
        // A chosen entry is a complete value: it lands on the item at once.
        PushesImmediately = true,

        EditTemplate = new FuncDataTemplate<object>((_, _) =>
        {
            var combo = new ComboBox { Classes = { "kg-editor" }, ItemsSource = foreignKey.ItemsSource };

            // Without a value binding the selected value is the item itself (ValuePath ".").
            if (foreignKey.ValuePath != ".")
            {
                combo.SelectedValueBinding = new Binding(foreignKey.ValuePath);
            }

            if (foreignKey.DisplayMemberPath != ".")
            {
                combo.ItemTemplate = new FuncDataTemplate<object>((item, _) =>
                {
                    var text = new TextBlock();
                    text.Bind(TextBlock.TextProperty, new Binding(foreignKey.DisplayMemberPath) { Source = item });
                    return text;
                });
            }

            combo.Bind(SelectingItemsControl.SelectedValueProperty, new CellEditorBinding().Build());
            return combo;
        }),
        ActivationGestures =
        {
            new KeyActivationGesture(Key.Space),
            new KeyActivationGesture(Key.F4),
            new KeyActivationGesture(Key.Down, KeyModifiers.Alt),
            new KeyActivationGesture(Key.Up, KeyModifiers.Alt),
        },
    };

    // ---- The date picker's text ----------------------------------------------------------------

    /// <summary>Puts the picker's text box in step with a new selection at once (the picker itself does so on a deferred pass).</summary>
    private static void SyncPickerText(CalendarDatePicker picker, object? selectedDate)
    {
        if (selectedDate is not DateTime day
            || picker.GetVisualDescendants().OfType<TextBox>().FirstOrDefault() is not { } box   // before the template applies the picker seeds it itself
            || FormatDate(picker, day) is not { } text
            || string.Equals(box.Text, text, StringComparison.Ordinal))
        {
            return;
        }

        // Through the picker's own Text: it forwards to the text box, and the parse it then
        // runs finds the text equal to the selection and leaves it alone.
        picker.SetCurrentValue(CalendarDatePicker.TextProperty, text);
    }

    /// <summary>The picker's own text format, replicated: its helper is internal.</summary>
    private static string? FormatDate(CalendarDatePicker picker, DateTime date)
    {
        if (picker.TextConverter is not null)
        {
            return picker.TextConverter.Convert(date, typeof(string), null, CultureInfo.CurrentCulture) as string;
        }

        var format = CurrentDateFormat();
        return picker.SelectedDateFormat switch
        {
            CalendarDatePickerFormat.Short => string.Format(CultureInfo.CurrentCulture, date.ToString(format.ShortDatePattern, format)),
            CalendarDatePickerFormat.Long => string.Format(CultureInfo.CurrentCulture, date.ToString(format.LongDatePattern, format)),
            _ => string.Format(CultureInfo.CurrentCulture, date.ToString(picker.CustomDateFormatString, format)),
        };
    }

    private static DateTimeFormatInfo CurrentDateFormat()
    {
        var culture = CultureInfo.CurrentCulture;
        if (culture.Calendar is GregorianCalendar)
        {
            return culture.DateTimeFormat;
        }

        foreach (System.Globalization.Calendar calendar in culture.OptionalCalendars)
        {
            if (calendar is GregorianCalendar)
            {
                var format = new CultureInfo(culture.Name).DateTimeFormat;
                format.Calendar = calendar;
                return format;
            }
        }

        return DateTimeFormatInfo.InvariantInfo;
    }

    // ---- Converters -----------------------------------------------------------------------------

    /// <summary>
    /// Parses a numeric editor's text in the editor's culture into the property's numeric type.
    /// Text that does not parse is reported as a data-validation error on the editor instead of
    /// reaching the buffer — so an unparseable number keeps the edit open rather than failing at
    /// commit. An empty text is <see langword="null"/> for a nullable property and an error for
    /// a value type.
    /// </summary>
    public sealed class NumericValueConverter : Avalonia.Data.Converters.IValueConverter
    {
        private readonly Type _type;
        private readonly bool _nullable;

        /// <param name="type">The numeric value type (already unwrapped from a <see cref="Nullable{T}"/>).</param>
        /// <param name="nullable">Whether the property accepts <see langword="null"/> (an empty text).</param>
        public NumericValueConverter(Type type, bool nullable)
        {
            _type = Nullable.GetUnderlyingType(type) ?? type;
            _nullable = nullable;
        }

        public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            value is null ? null : System.Convert.ToString(value, culture) ?? string.Empty;

        public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            var text = (value as string)?.Trim() ?? string.Empty;
            if (text.Length == 0)
            {
                return _nullable ? null : Error("A value is required.");
            }

            var floating = _type == typeof(float) || _type == typeof(double);
            var parsed = floating
                ? double.TryParse(text, NumberStyles.Float | NumberStyles.AllowThousands, culture, out var d) ? d : (object?)null
                : decimal.TryParse(text, NumberStyles.Number | NumberStyles.AllowThousands, culture, out var m) ? m : null;
            if (parsed is null)
            {
                return Error($"'{text}' is not a valid {_type.Name}.");
            }

            try
            {
                return System.Convert.ChangeType(parsed, _type, culture);
            }
            catch (Exception ex) when (ex is FormatException or OverflowException or InvalidCastException)
            {
                return Error($"'{text}' is not a valid {_type.Name}.");
            }
        }

        private static BindingNotification Error(string message) =>
            new(new FormatException(message), BindingErrorType.DataValidationError);
    }

    /// <summary>Edits anything with a type converter that goes to and from string (Guid, Uri, ...).</summary>
    public sealed class TypeConverterValueConverter : Avalonia.Data.Converters.IValueConverter
    {
        private readonly TypeConverter _converter;

        public TypeConverterValueConverter(TypeConverter converter) => _converter = converter;

        public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            value is null ? null : _converter.ConvertToString(null, culture, value);

        public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            var text = (value as string)?.Trim();
            if (string.IsNullOrEmpty(text))
            {
                return null;
            }

            try
            {
                return _converter.ConvertFrom(null, culture, text);
            }
            catch (Exception ex) when (ex is FormatException or NotSupportedException or ArgumentException)
            {
                return new BindingNotification(new FormatException($"'{text}' is not a valid {_converter.GetType().Name.Replace("Converter", string.Empty)}.", ex), BindingErrorType.DataValidationError);
            }
        }
    }

    /// <summary>A <c>DateTimeOffset</c> property through the date picker's <c>DateTime?</c>.</summary>
    public sealed class DateTimeOffsetValueConverter : Avalonia.Data.Converters.IValueConverter
    {
        public static readonly DateTimeOffsetValueConverter Instance = new();

        public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            value is DateTimeOffset offset ? offset.DateTime : null;

        public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            value is DateTime date ? new DateTimeOffset(date) : null;
    }
}
