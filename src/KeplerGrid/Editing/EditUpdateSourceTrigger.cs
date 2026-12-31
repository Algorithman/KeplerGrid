namespace KeplerGrid.Editing;

/// <summary>
/// When an edited cell's value is pushed from the cell's buffer into the data item. Named apart
/// from <c>Avalonia.Data.UpdateSourceTrigger</c>, which governs a single binding rather than the
/// grid's edit transaction.
/// </summary>
public enum EditUpdateSourceTrigger
{
    /// <summary>
    /// Values are pushed when the row edit ends (Enter, the currency leaving the row, a click
    /// elsewhere). The default: Escape can undo every cell edited in the row.
    /// </summary>
    RowEndingEdit,

    /// <summary>A cell's value is pushed when its own edit ends (Tab to the next cell, the currency leaving it).</summary>
    CellEndingEdit,

    /// <summary>Every change of the editor's value is pushed immediately (keystroke-level).</summary>
    CellContentChanged,
}
