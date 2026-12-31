using KeplerGrid.Data;

namespace KeplerGrid.Controls;

/// <summary>
/// One row of the rows surface's display walk: a data item, a group header, a detail band (a
/// nested grid hosted under an expanded master row), or a flattened detail item (a child row
/// inline under its master, flattened-tree mode). The view's <c>GetVisibleRows</c> walk
/// supplies the items and groups; the grid injects the detail rows after expanded master rows
/// when it materializes this walk.
/// </summary>
public sealed record WalkRow(RowKind Kind, object? Item, Group? Group, int Level, DetailConfiguration? Detail = null)
{
    public bool IsItem => Kind == RowKind.Item;
    public bool IsGroupHeader => Kind == RowKind.GroupHeader;
    public bool IsGroupFooter => Kind == RowKind.GroupFooter;
    public bool IsDetailBand => Kind == RowKind.DetailBand;
    public bool IsDetailItem => Kind == RowKind.DetailItem;
}
