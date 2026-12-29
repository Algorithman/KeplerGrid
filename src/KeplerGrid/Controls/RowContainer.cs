using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using KeplerGrid;

namespace KeplerGrid.Controls;

/// <summary>
/// One recycled row visual inside a <see cref="RowsPresenter"/>. Containers are pooled and
/// rebound as the viewport moves — an instance never keeps the item it was created for. The
/// presenter owns <see cref="Index"/> and <see cref="Item"/>; the provider fills the content
/// through <see cref="IRowProvider.BindRow"/>, and the row realizes its cells against the
/// visible column window: released columns return their cells to the shared per-column pools,
/// realized columns take cells from them — the horizontal <see cref="ViewportPlanner"/> at work
/// once per row.
/// </summary>
public class RowContainer : Panel
{
    private IReadOnlyList<ColumnSlot>? _slots;
    private (int First, int Count) _window;
    private readonly Dictionary<Column, CellContainer> _cells = new();

    /// <summary>The row position this container currently displays; <c>-1</c> while pooled.</summary>
    public int Index { get; internal set; } = -1;

    /// <summary>The item this container currently displays; <see langword="null"/> while pooled.</summary>
    public object? Item { get; internal set; }

    /// <summary>The currently realized cells of this row.</summary>
    public IReadOnlyCollection<CellContainer> Cells => _cells.Values;

    /// <summary>
    /// Reconciles the row's cells with the columns visible in <paramref name="window"/>,
    /// identified by column, not by slot position: the slot list itself mutates as columns are
    /// hidden, reordered or resized, so positional plans would alias the wrong columns. Returns
    /// <see langword="true"/> when any cell was added or released, i.e. the row needs its
    /// content refreshed through the provider.
    /// </summary>
    public bool UpdateCells(IReadOnlyList<ColumnSlot> slots, (int First, int Count) window, CellPools pools)
    {
        _slots = slots;

        var visible = new List<ColumnSlot>();
        var visibleColumns = new HashSet<Column>();
        for (var i = window.First; i < window.First + window.Count; i++)
        {
            visible.Add(slots[i]);
            visibleColumns.Add(slots[i].Column);
        }

        List<Column> released = new();
        foreach (var pair in _cells)
        {
            if (!visibleColumns.Contains(pair.Key))
            {
                released.Add(pair.Key);
            }
        }

        foreach (var column in released)
        {
            var cell = _cells[column];
            _cells.Remove(column);
            Children.Remove(cell);
            pools.Return(column, cell);
        }

        var added = 0;
        foreach (var slot in visible)
        {
            if (_cells.ContainsKey(slot.Column))
            {
                continue;
            }

            var cell = pools.Get(slot.Column);
            cell.Column = slot.Column;
            cell.ContentTemplate = slot.Column.EffectiveCellTemplate;
            _cells[slot.Column] = cell;
            Children.Add(cell);
            added++;
        }

        _window = window;
        return added > 0 || released.Count > 0;
    }

    /// <summary>Returns every cell to the pools: the row leaves for the row pool empty.</summary>
    public void ReleaseCells(CellPools pools)
    {
        foreach (var (column, cell) in _cells)
        {
            Children.Remove(cell);
            pools.Return(column, cell);
        }

        _cells.Clear();
        _window = (0, 0);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new RowContainerAutomationPeer(this);

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (_slots is not null)
        {
            foreach (CellContainer cell in Children)
            {
                foreach (var slot in _slots)
                {
                    if (ReferenceEquals(slot.Column, cell.Column))
                    {
                        cell.Arrange(new Rect(slot.X, 0, slot.Width, finalSize.Height));
                        break;
                    }
                }
            }
        }

        return finalSize;
    }
}
