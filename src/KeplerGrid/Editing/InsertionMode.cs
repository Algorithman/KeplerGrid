namespace KeplerGrid.Editing;

/// <summary>How the insertion row behaves when the user leaves its cells.</summary>
public enum InsertionMode
{
    /// <summary>
    /// Tab past the last editable cell (or Enter) ends the insertion: the typed row commits and
    /// the currency moves on — Tab lands on the insertion row again, Enter moves down like on a
    /// data row. Leaving an untouched row discards it.
    /// </summary>
    Default,

    /// <summary>
    /// Back-to-back data entry: Tab cycles within the insertion row and wraps — a touched row
    /// commits on the wrap and a fresh insertion begins at the wrap column (Shift+Tab wraps
    /// backwards); an untouched row just cycles, nothing to commit. Enter on a touched row
    /// commits and restarts the same way; on an untouched row it discards.
    /// </summary>
    Continuous
}
