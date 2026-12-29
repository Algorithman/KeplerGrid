using KeplerGrid.Data;

namespace KeplerGrid.Controls;

/// <summary>
/// The row provider over a <see cref="DataGridCollectionView"/>: rows are the view's items.
/// Binding a row refreshes every realized cell from the row's item, so recycled cells always
/// show their current item — and cells realized mid-flight (a horizontal scroll) pick their
/// content up from the row they landed on.
/// </summary>
public sealed class ViewRowProvider : IRowProvider
{
    private readonly DataGridCollectionView _view;

    public ViewRowProvider(DataGridCollectionView view) => _view = view;

    public int Count => _view.Count;

    public object? GetItem(int index) => _view[index];

    public void BindRow(RowContainer container, int index)
    {
        foreach (var cell in container.Cells)
        {
            cell.UpdateContent(container.Item);
        }
    }
}
