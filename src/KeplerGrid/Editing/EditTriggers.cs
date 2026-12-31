namespace KeplerGrid.Editing;

/// <summary>
/// What makes a cell enter edit mode. Flags combine: the grid default is
/// <see cref="BeginEditCommand"/> | <see cref="ClickOnCurrentCell"/> | <see cref="ActivationGesture"/>.
/// Click and currency triggers need a cell the currency can carry (cell navigation, or the cell
/// selection unit); under row-only navigation with row selection the keyboard and the
/// <see cref="BeginEditCommand"/> API are the way in.
/// </summary>
[Flags]
public enum EditTriggers
{
    /// <summary>Nothing starts an edit; cells edit only through <c>KeplerGrid.BeginEdit()</c>.</summary>
    None = 0,

    /// <summary>F2 (the BeginEdit command) edits the current cell.</summary>
    BeginEditCommand = 1 << 0,

    /// <summary>A click on the cell that is already current edits it.</summary>
    ClickOnCurrentCell = 1 << 1,

    /// <summary>Any click on an editable cell edits it.</summary>
    SingleClick = 1 << 2,

    /// <summary>A cell edits as soon as it becomes current.</summary>
    CellIsCurrent = 1 << 3,

    /// <summary>
    /// The current cell's editor activation gestures start the edit: typing a printable character
    /// (type-to-edit), or the editor's own keys (Space on a check box, F4 or Alt+Down on a combo).
    /// </summary>
    ActivationGesture = 1 << 4,

    /// <summary>A row's first editable cell edits when the row becomes current.</summary>
    RowIsCurrent = 1 << 5,

    /// <summary>Every trigger.</summary>
    All = -1,
}
