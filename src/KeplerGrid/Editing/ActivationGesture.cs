using System.Collections.ObjectModel;
using System.Linq;
using Avalonia.Input;

namespace KeplerGrid.Editing;

/// <summary>
/// A key or text input that activates a cell's editor. A gesture on the current cell's editor
/// starts the edit (when <see cref="EditTriggers.ActivationGesture"/> is set) and the keystroke is
/// then replayed into the editor: Space toggles a check box, F4 or Alt+Down opens a combo, a typed
/// character replaces a text cell's content.
/// </summary>
public abstract class ActivationGesture
{
    /// <summary>Whether this gesture matches a key press.</summary>
    public virtual bool Matches(KeyEventArgs e) => false;

    /// <summary>Whether this gesture matches text input.</summary>
    public virtual bool Matches(TextInputEventArgs e) => false;
}

/// <summary>A specific key with exactly these modifiers (Alt+Down is <see cref="Key.Down"/> with <see cref="KeyModifiers.Alt"/>).</summary>
public sealed class KeyActivationGesture : ActivationGesture
{
    public KeyActivationGesture(Key key, KeyModifiers modifiers = KeyModifiers.None)
    {
        Key = key;
        Modifiers = modifiers;
    }

    /// <summary>The key that activates the editor.</summary>
    public Key Key { get; }

    /// <summary>The modifiers that must be held; the gesture matches only when they match exactly.</summary>
    public KeyModifiers Modifiers { get; }

    public override bool Matches(KeyEventArgs e) => e.Key == Key && e.KeyModifiers == Modifiers;

    public override string ToString() => Modifiers == KeyModifiers.None ? Key.ToString() : $"{Modifiers}+{Key}";
}

/// <summary>
/// Any printable text activates the editor (type-to-edit). Control characters and Alt
/// combinations are not text input and do not match.
/// </summary>
public sealed class TextInputActivationGesture : ActivationGesture
{
    public override bool Matches(TextInputEventArgs e) =>
        !string.IsNullOrEmpty(e.Text) && e.Text.All(c => !char.IsControl(c));

    public override string ToString() => "TextInput";
}

/// <summary>An editor's activation gestures, in any order; an input activates the editor when any gesture matches.</summary>
public sealed class ActivationGestureCollection : ObservableCollection<ActivationGesture>
{
    /// <summary>Whether any gesture in the collection matches the key press.</summary>
    public bool MatchesKey(KeyEventArgs e) => this.Any(g => g.Matches(e));

    /// <summary>Whether any gesture in the collection matches the text input.</summary>
    public bool MatchesText(TextInputEventArgs e) => this.Any(g => g.Matches(e));

    /// <summary>Whether the editor activates on typed text.</summary>
    public bool HasTextInput => this.OfType<TextInputActivationGesture>().Any();
}
