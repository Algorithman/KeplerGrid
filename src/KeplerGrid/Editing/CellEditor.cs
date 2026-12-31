using Avalonia.Controls.Templates;

namespace KeplerGrid.Editing;

/// <summary>
/// How a column's cells are edited: the template that replaces the viewer while a cell is edited
/// (or displayed as an editor), and the inputs that activate it. The template's data context is
/// the row's item, so a template can bind sibling properties; the edited value itself is reached
/// through <see cref="CellEditorBinding"/>, which binds to the cell's buffer — never to the item
/// directly, so the <c>UpdateSourceTrigger</c> commit timing applies.
/// </summary>
public sealed class CellEditor
{
    /// <summary>
    /// The editor. Built by the content presenter of the cell; its data context is the item, and
    /// the control the user interacts with should be focusable — the grid focuses it when the
    /// edit begins.
    /// </summary>
    public IDataTemplate? EditTemplate { get; set; }

    /// <summary>
    /// The inputs that start the edit on the current cell and are replayed into the editor.
    /// Default editors seed this per type (text: typed text; check box: Space; combo: F4,
    /// Alt+Down, Space; date: Alt+Down, F4, typed text).
    /// </summary>
    public ActivationGestureCollection ActivationGestures { get; } = new();

    /// <summary>
    /// Whether the editor reads Enter and Tab itself before the grid does — for an editor whose
    /// text box defers parsing its input until Enter (the default date picker). The grid lets
    /// those keys through and commits or moves on only after the editor processed them. Leave
    /// off for buttons and combos, which would click or open on Enter: the grid takes Enter first
    /// and commits.
    /// </summary>
    public bool ProcessesEnterKey { get; set; }

    /// <summary>
    /// Whether every buffer change is a complete value that pushes into the item at once,
    /// regardless of the grid's <c>UpdateSourceTrigger</c> — for dropdown gestures: a date
    /// picked from the calendar, a combo entry chosen. Typing editors leave this off; their
    /// buffer changes per keystroke, and the trigger timing applies.
    /// </summary>
    public bool PushesImmediately { get; set; }
}
