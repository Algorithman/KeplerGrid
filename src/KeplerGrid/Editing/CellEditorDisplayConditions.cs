namespace KeplerGrid.Editing;

/// <summary>
/// When a cell shows its editor instead of its viewer template. Display is not editing: a
/// displayed editor is interactive (clicking or typing into it starts the edit), and an actively
/// edited cell shows its editor regardless of these conditions. Read-only cells and cells without
/// an editor never display one. Set on the grid as the default and on a column to override.
/// </summary>
[Flags]
public enum CellEditorDisplayConditions
{
    /// <summary>The editor shows only while the cell is being edited.</summary>
    None = 0,

    /// <summary>Every editable cell of a row shows its editor while that row is being edited.</summary>
    RowIsBeingEdited = 1 << 0,

    /// <summary>The editor shows while the pointer is over the cell.</summary>
    MouseOverCell = 1 << 1,

    /// <summary>Every editable cell of a row shows its editor while the pointer is over the row.</summary>
    MouseOverRow = 1 << 2,

    /// <summary>Every editable cell of the current row shows its editor.</summary>
    RowIsCurrent = 1 << 3,

    /// <summary>The current cell shows its editor.</summary>
    CellIsCurrent = 1 << 4,

    /// <summary>Every editable cell always shows its editor (spreadsheet-like).</summary>
    Always = 1 << 5,
}
