using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Input;
using KeplerGrid.Controls;
using KeplerGrid.Editing;
using Xunit;

namespace KeplerGrid.Tests.Editing;

/// <summary>
/// The editing model's pure pieces: the trigger and condition flags, the activation gestures an
/// editor declares, and the binding an editor template uses to reach the cell's buffer. No UI —
/// the grid's editing behaviour is exercised in the Avalonia test project.
/// </summary>
public class EditingModelTests
{
    // ---- Flags -------------------------------------------------------------------------------

    [Fact]
    public void EditTriggers_are_distinct_bits()
    {
        var all = new[]
        {
            EditTriggers.BeginEditCommand, EditTriggers.ClickOnCurrentCell, EditTriggers.SingleClick,
            EditTriggers.CellIsCurrent, EditTriggers.ActivationGesture, EditTriggers.RowIsCurrent,
        };

        Assert.Equal(0, (int)EditTriggers.None);
        Assert.Equal(-1, (int)EditTriggers.All);
        Assert.Equal(all.Length, all.Select(t => (int)t).Distinct().Count());
        Assert.All(all, t => Assert.Equal(t, t & EditTriggers.All));
    }

    [Fact]
    public void CellEditorDisplayConditions_are_distinct_bits()
    {
        var all = new[]
        {
            CellEditorDisplayConditions.RowIsBeingEdited, CellEditorDisplayConditions.MouseOverCell,
            CellEditorDisplayConditions.MouseOverRow, CellEditorDisplayConditions.RowIsCurrent,
            CellEditorDisplayConditions.CellIsCurrent, CellEditorDisplayConditions.Always,
        };

        Assert.Equal(0, (int)CellEditorDisplayConditions.None);
        Assert.Equal(all.Length, all.Select(c => (int)c).Distinct().Count());
    }

    // ---- Gestures ----------------------------------------------------------------------------

    [Fact]
    public void KeyActivationGesture_matches_the_key_only_with_exactly_its_modifiers()
    {
        var altDown = new KeyActivationGesture(Key.Down, KeyModifiers.Alt);

        Assert.True(altDown.Matches(Keys(Key.Down, KeyModifiers.Alt)));
        Assert.False(altDown.Matches(Keys(Key.Down)));                                   // no Alt
        Assert.False(altDown.Matches(Keys(Key.Down, KeyModifiers.Alt | KeyModifiers.Shift)));
        Assert.False(altDown.Matches(Keys(Key.Up, KeyModifiers.Alt)));
        Assert.False(altDown.Matches(Text("x")));
    }

    [Fact]
    public void KeyActivationGesture_without_modifiers_does_not_match_a_modified_key()
    {
        var space = new KeyActivationGesture(Key.Space);

        Assert.True(space.Matches(Keys(Key.Space)));
        Assert.False(space.Matches(Keys(Key.Space, KeyModifiers.Control)));
    }

    [Fact]
    public void TextInputActivationGesture_matches_printable_text_only()
    {
        var gesture = new TextInputActivationGesture();

        Assert.True(gesture.Matches(Text("a")));
        Assert.True(gesture.Matches(Text("42")));
        Assert.True(gesture.Matches(Text(" ")));
        Assert.False(gesture.Matches(Text(null)));
        Assert.False(gesture.Matches(Text("")));
        Assert.False(gesture.Matches(Text("\r")));   // Enter is a key, not text
        Assert.False(gesture.Matches(Text("\x01")));
        Assert.False(gesture.Matches(Keys(Key.A)));
    }

    [Fact]
    public void ActivationGestureCollection_matches_when_any_gesture_does()
    {
        var gestures = new ActivationGestureCollection
        {
            new KeyActivationGesture(Key.F4),
            new KeyActivationGesture(Key.Down, KeyModifiers.Alt),
            new TextInputActivationGesture(),
        };

        Assert.True(gestures.MatchesKey(Keys(Key.F4)));
        Assert.True(gestures.MatchesKey(Keys(Key.Down, KeyModifiers.Alt)));
        Assert.False(gestures.MatchesKey(Keys(Key.Down)));
        Assert.True(gestures.MatchesText(Text("q")));
        Assert.True(gestures.HasTextInput);
    }

    [Fact]
    public void An_editor_without_a_text_gesture_does_not_activate_on_typing()
    {
        var gestures = new ActivationGestureCollection { new KeyActivationGesture(Key.Space) };

        Assert.False(gestures.HasTextInput);
        Assert.False(gestures.MatchesText(Text("q")));
    }

    [Fact]
    public void A_fresh_editor_has_no_template_and_no_gestures()
    {
        var editor = new CellEditor();

        Assert.Null(editor.EditTemplate);
        Assert.Empty(editor.ActivationGestures);
    }

    // ---- CellEditorBinding -------------------------------------------------------------------

    [Fact]
    public void CellEditorBinding_binds_two_way_to_the_cell_buffer_through_the_ancestor_cell()
    {
        var binding = Assert.IsType<Binding>(new CellEditorBinding().Build());

        Assert.Equal(nameof(CellContainer.EditValue), binding.Path);
        Assert.Equal(BindingMode.TwoWay, binding.Mode);
        Assert.Equal(RelativeSourceMode.FindAncestor, binding.RelativeSource!.Mode);
        Assert.Equal(typeof(CellContainer), binding.RelativeSource.AncestorType);
    }

    [Fact]
    public void CellEditorBinding_passes_its_converter_options_through()
    {
        var converter = new ToUpperConverter();
        var culture = new System.Globalization.CultureInfo("de-DE");

        var binding = Assert.IsType<Binding>(new CellEditorBinding
        {
            Converter = converter,
            ConverterParameter = 3,
            ConverterCulture = culture,
            StringFormat = "{0:C}",
        }.Build());

        Assert.Same(converter, binding.Converter);
        Assert.Equal(3, binding.ConverterParameter);
        Assert.Equal(culture, binding.ConverterCulture);
        Assert.Equal("{0:C}", binding.StringFormat);
    }

    [Fact]
    public void CellEditorBinding_ProvideValue_returns_the_binding()
    {
        var extension = new CellEditorBinding();

        Assert.IsType<Binding>(extension.ProvideValue(new EmptyServiceProvider()));
    }

    private static KeyEventArgs Keys(Key key, KeyModifiers modifiers = KeyModifiers.None) =>
        new() { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers };

    private static TextInputEventArgs Text(string? text) =>
        new() { RoutedEvent = InputElement.TextInputEvent, Text = text };

    private sealed class EmptyServiceProvider : IServiceProvider
    {
        public object? GetService(Type serviceType) => null;
    }
}

/// <summary>A converter the binding tests can identify by reference.</summary>
public sealed class ToUpperConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture) =>
        value?.ToString()?.ToUpperInvariant();

    public object? ConvertBack(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture) =>
        value?.ToString()?.ToLowerInvariant();
}
