using KeplerGrid.Data;

namespace KeplerGrid.Export;

/// <summary>
/// One exportable column: the field it reads, the title it shows, and the item property that
/// projects values (already resolved against the exporting view — master columns carry the
/// view's property, detail columns the child view's). <see cref="Slot"/> is the column's
/// absolute output position; nested detail columns append past the master's, flattened detail
/// columns reuse the master slots they map onto. <see cref="SourcePosition"/> is the column's
/// position within its owning collection (the master's column list, or the detail
/// configuration's — including non-exportable members, which occupy their position regardless).
/// </summary>
public sealed record ExportColumn(string FieldName, string Title, ItemProperty? ItemProperty, Column? SourceColumn, int Slot, int SourcePosition);

/// <summary>
/// One row of the export. The model's row list index is the sheet row — writers derive
/// addresses (formula ranges, freeze panes) from it directly.
/// </summary>
public abstract record ExportRow;

/// <summary>The column-header row: one <see cref="ExportColumn"/> per slot.</summary>
public sealed record ExportHeaderRow(IReadOnlyList<ExportColumn> Columns) : ExportRow;

/// <summary>
/// A data row: the item (a master view item at level 0, a relation child at deeper levels),
/// its raw typed values indexed by slot, and — for flattened detail rows — the group and
/// detail level it hangs under. <see cref="ParentValues"/> carries the owning master's value
/// row for <c>RepeatParentData</c> (writers re-emit it into the master slots); <see
/// langword="null"/> for master rows.
/// </summary>
public sealed record ExportDataRow(int DetailLevel, object? Item, Group? Group, IReadOnlyList<object?> Values, IReadOnlyList<object?>? ParentValues) : ExportRow;

/// <summary>A group header row (Excel renders it, CSV drops it): the grouping column's title, the displayed key and the member count.</summary>
public sealed record ExportGroupHeaderRow(int Level, string Title, string? DisplayKey, int ItemCount) : ExportRow;

/// <summary>
/// A stat row: one cell per placed stat configuration — the stat's slot, its formatted
/// display value, and the source-row ranges (model row indexes, inclusive) the stat
/// computed over, for writers that emit real formulas.
/// </summary>
public sealed record ExportStatRow(int DetailLevel, IReadOnlyList<ExportStatCell> Cells) : ExportRow;

/// <summary>One stat cell of a <see cref="ExportStatRow"/>.</summary>
public sealed record ExportStatCell(int Slot, StatFunction Function, string? FormattedValue, IReadOnlyList<(int From, int To)> RowRanges);

/// <summary>The whole export: rows in sheet order, plus the slot registry the header row carries.</summary>
public sealed class ExportModel
{
    /// <summary>The rows in sheet order; the list index is the sheet row.</summary>
    public List<ExportRow> Rows { get; } = new();

    /// <summary>The export's columns (the slot registry); set when the header row is emitted.</summary>
    public IReadOnlyList<ExportColumn> Columns { get; internal set; } = Array.Empty<ExportColumn>();
}
