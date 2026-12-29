namespace KeplerGrid.Controls;

/// <summary>
/// Supplies rows to a <see cref="RowsPresenter"/>: how many there are, what each row shows, and
/// how a container is populated. Implemented over the collection view by the grid; tests provide
/// their own. Containers are recycled — <see cref="BindRow"/> must fully (re)initialize the
/// visible content of whatever container it is handed.
/// </summary>
public interface IRowProvider
{
    /// <summary>The total number of rows, regardless of what is currently realized.</summary>
    int Count { get; }

    /// <summary>The item behind the row at <paramref name="index"/>.</summary>
    object? GetItem(int index);

    /// <summary>
    /// Populates <paramref name="container"/> with the content of row <paramref name="index"/>.
    /// Its <see cref="RowContainer.Item"/> and <see cref="RowContainer.Index"/> are already assigned.
    /// </summary>
    void BindRow(RowContainer container, int index);
}
