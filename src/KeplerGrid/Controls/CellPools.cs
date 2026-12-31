using System.Collections.Generic;
using KeplerGrid;

namespace KeplerGrid.Controls;

/// <summary>
/// The per-column recycling pools for cells. Cells of one column are interchangeable — same
/// template, same value path — so a released cell is reused by the next row needing that column
/// and templates never churn on scroll. The pools are shared by every realized row.
/// </summary>
public sealed class CellPools
{
    private readonly Dictionary<Column, Stack<CellContainer>> _pools = new();

    /// <summary>Takes a cell for <paramref name="column"/>: a recycled one when pooled, a fresh one otherwise.</summary>
    public CellContainer Get(Column column) =>
        _pools.TryGetValue(column, out var pool) && pool.TryPop(out var cell)
            ? cell
            : new CellContainer();

    /// <summary>Returns a cell of <paramref name="column"/> to its pool, reset for reuse.</summary>
    public void Return(Column column, CellContainer cell)
    {
        cell.Reset();

        if (!_pools.TryGetValue(column, out var pool))
        {
            pool = new Stack<CellContainer>();
            _pools[column] = pool;
        }

        pool.Push(cell);
    }
}
