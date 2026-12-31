namespace KeplerGrid.Settings;

/// <summary>
/// The host-provided seam the grid persists through: the grid hands the repository a settings
/// payload and reads it back with the same key. Implementations decide where the payload lives
/// (a file, isolated storage, a database row).
/// </summary>
public interface ISettingsRepository
{
    /// <summary>Reads the payload stored under <paramref name="key"/>, or <see langword="null"/> when none exists.</summary>
    string? Load(string key);

    /// <summary>Writes the payload under <paramref name="key"/>.</summary>
    void Save(string key, string settings);
}

/// <summary>Which parts of the grid's state <see cref="KeplerGrid.SaveUserSettings"/> and <see cref="KeplerGrid.LoadUserSettings"/> touch.</summary>
[Flags]
public enum UserSettingsScope
{
    None = 0,

    /// <summary>Column widths, including the width unit (pixel or star).</summary>
    ColumnWidths = 1 << 0,

    /// <summary>Column display order.</summary>
    ColumnPositions = 1 << 1,

    /// <summary>Column visibility.</summary>
    ColumnVisibility = 1 << 2,

    /// <summary>Column title overrides.</summary>
    ColumnTitles = 1 << 3,

    /// <summary>The fixed-column count.</summary>
    FixedColumns = 1 << 4,

    /// <summary>The multi-sort: descriptions in order, each with its direction.</summary>
    Sorting = 1 << 5,

    /// <summary>The group descriptions, in level order.</summary>
    Grouping = 1 << 6,

    /// <summary>Per-column filter criteria and auto-filter values, plus the combine modes.</summary>
    Filters = 1 << 7,

    /// <summary>The stat cells: property, function, format, culture, label and placement.</summary>
    StatCells = 1 << 8,

    /// <summary>Everything.</summary>
    All = ColumnWidths | ColumnPositions | ColumnVisibility | ColumnTitles | FixedColumns | Sorting | Grouping | Filters | StatCells,
}
