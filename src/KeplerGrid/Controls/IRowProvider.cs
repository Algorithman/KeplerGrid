using KeplerGrid.Data;

namespace KeplerGrid.Controls;

/// <summary>
/// Supplies rows to a <see cref="RowsPresenter"/>: how many there are, what each row shows, and
/// how a container is populated. Implemented over the collection view by the grid; tests provide
/// their own. A provider serves a flat row walk — data items interleaved with group header
/// rows when the view is grouped — and owns the mapping between visual rows and the view's item
/// indexes, since group rows shift every item's visual position. Containers are recycled — the
/// bind methods must fully (re)initialize the visible content of whatever container they are
/// handed.
/// </summary>
public interface IRowProvider
{
    /// <summary>The total number of rows (items plus realized group rows), regardless of what is currently realized.</summary>
    int Count { get; }

    /// <summary>The item behind the row at <paramref name="index"/>; <see langword="null"/> for a group row.</summary>
    object? GetItem(int index);

    /// <summary>The kind of the row at <paramref name="index"/> (a data item, or a group header).</summary>
    RowKind GetRowKind(int index);

    /// <summary>
    /// The view index of the item shown at visual row <paramref name="index"/>, or
    /// <see langword="null"/> for a group row. Without grouping this is the identity mapping.
    /// </summary>
    int? GetItemIndex(int index);

    /// <summary>
    /// The visual row that shows the view item at <paramref name="viewIndex"/>, or
    /// <see langword="null"/> when the walk does not contain it. Without grouping this is the
    /// identity mapping.
    /// </summary>
    int? GetVisualRow(int viewIndex);

    /// <summary>
    /// Populates <paramref name="container"/> with the content of item row
    /// <paramref name="index"/>. Its <see cref="RowContainer.Item"/> and
    /// <see cref="RowContainer.Index"/> are already assigned; the item view index behind it is
    /// available through <see cref="GetItemIndex"/>.
    /// </summary>
    void BindItemRow(RowContainer container, int index);

    /// <summary>
    /// Populates <paramref name="container"/> with the group of row <paramref name="index"/>.
    /// Its <see cref="GroupRowContainer.Index"/> is already assigned; the container's callback
    /// delegates are (re)assigned here, so recycled containers are rewired every realize.
    /// </summary>
    void BindGroupRow(GroupRowContainer container, int index);

    /// <summary>Whether the walk contains detail bands (rows whose height differs from the uniform row height). When <see langword="false"/>, every geometry consumer uses the uniform row height directly.</summary>
    bool HasDetailBands { get; }

    /// <summary>The band's height at <paramref name="index"/> in pixels. Asked only for <see cref="RowKind.DetailBand"/> rows.</summary>
    double GetDetailHeight(int index);

    /// <summary>
    /// Populates <paramref name="container"/> with the detail band of row
    /// <paramref name="index"/>. Its <see cref="DetailBandContainer.Index"/> is already
    /// assigned; recycled containers are re-hosted every realize.
    /// </summary>
    void BindDetailRow(DetailBandContainer container, int index);

    /// <summary>
    /// The per-row column layout of row <paramref name="index"/>, or <see langword="null"/>
    /// when the row uses the presenter's own layout (every master row does). Flattened detail
    /// rows return their configuration's derived layout: the master slots with each mapped
    /// detail column substituted at the same x/width, unmapped slots dropped.
    /// </summary>
    RowLayout? GetRowLayout(int index) => null;

    /// <summary>
    /// The presenter pushes its freshly computed master layout at the start of each measure
    /// pass; derivations derive from it per pass and are never cached across passes (the slot
    /// list itself is re-allocated every pass).
    /// </summary>
    void UpdateColumnLayout(IReadOnlyList<ColumnSlot> slots, IReadOnlyList<int> visibleIndexes, int fixedCount, double fixedWidth, double columnsWidth)
    {
    }
}
