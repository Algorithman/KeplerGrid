using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Media;
using KeplerGrid;

namespace KeplerGrid.Controls;

/// <summary>
/// One recycled row visual inside a <see cref="RowsPresenter"/>. Containers are pooled and
/// rebound as the viewport moves — an instance never keeps the item it was created for. The
/// row hosts two clipped regions: the fixed cells (screen-static) and the scroll cells
/// (shifted by the horizontal offset); cells realize into their region against the visible
/// column set, identified by column. The presenter fills the content through
/// <see cref="IRowProvider.BindRow"/>.
/// </summary>
public class RowContainer : Panel
{
    /// <summary>A clipped region of the row that arranges its cells at their region positions.</summary>
    private sealed class CellRegionPanel : Panel
    {
        protected override Size MeasureOverride(Size availableSize)
        {
            var width = 0d;
            var height = 0d;
            foreach (CellContainer cell in Children)
            {
                cell.Measure(availableSize);
                width = Math.Max(width, cell.RegionX + cell.RegionWidth);
                height = Math.Max(height, cell.DesiredSize.Height);
            }

            return new Size(width, height);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            foreach (CellContainer cell in Children)
            {
                cell.Arrange(new Rect(cell.RegionX, 0, cell.RegionWidth, finalSize.Height));
            }

            return finalSize;
        }
    }

    /// <summary>The selected-row backdrop painted behind the cells until the theme styles it (M17).</summary>
    private static readonly IBrush SelectionBrush = new SolidColorBrush(Color.FromArgb(0x26, 0x00, 0x6C, 0xE0));

    private readonly Border _selectorPane = new() { Background = Brushes.Transparent, Width = 0, ClipToBounds = true };
    private readonly TextBlock _selectorGlyph = new()
    {
        Text = "▶",
        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
        IsVisible = false,
    };
    private readonly CellRegionPanel _fixedCells = new();
    private readonly CellRegionPanel _scrollCells = new();
    private readonly Dictionary<Column, CellContainer> _cells = new();
    private double _fixedWidth;
    private double _offsetX;

    /// <summary>The row position this container currently displays; <c>-1</c> while pooled.</summary>
    public int Index { get; internal set; } = -1;

    /// <summary>
    /// The view index of the item this row displays — the identity of the visual row under
    /// grouping, where visual positions shift with the interleaved group headers; <c>-1</c>
    /// while pooled. Managed by the presenter.
    /// </summary>
    public int ItemIndex { get; internal set; } = -1;

    /// <summary>The item this container currently displays; <see langword="null"/> while pooled.</summary>
    public object? Item { get; internal set; }

    /// <summary>Whether the row is part of the grid's selection; the presenter drives it — recycled containers are re-stamped on realize.</summary>
    public bool IsSelected
    {
        get;
        internal set
        {
            if (field == value)
            {
                return;
            }

            field = value;
            Background = value ? SelectionBrush : null;
        }
    }

    /// <summary>Whether the row is the grid's current row; the selector pane shows the marker. The presenter drives it.</summary>
    public bool IsCurrent
    {
        get;
        internal set
        {
            if (field == value)
            {
                return;
            }

            field = value;
            _selectorGlyph.IsVisible = value;
        }
    }

    /// <summary>The row-selector pane's width; 0 hides it. Managed by the presenter.</summary>
    internal double SelectorWidth
    {
        get => _selectorPane.Width;
        set
        {
            if (_selectorPane.Width != value)
            {
                _selectorPane.Width = value;
                InvalidateMeasure();
            }
        }
    }

    /// <summary>The currently realized cells of this row, fixed and scroll regions combined.</summary>
    public IReadOnlyList<CellContainer> Cells =>
        _fixedCells.Children.OfType<CellContainer>().Concat(_scrollCells.Children.OfType<CellContainer>()).ToList();

    public RowContainer()
    {
        // The regions clip themselves; the row is translated vertically by the presenter's
        // scroll transform and must not clip its own overflowing cells.
        _fixedCells.ClipToBounds = true;
        _scrollCells.ClipToBounds = true;
        _selectorPane.Child = _selectorGlyph;
        Children.Add(_selectorPane);
        Children.Add(_fixedCells);
        Children.Add(_scrollCells);
    }

    /// <summary>
    /// Reconciles the row's cells with the visible slot <paramref name="visibleIndexes"/>
    /// (fixed and scroll regions combined), identified by column. Returns
    /// <see langword="true"/> when any cell was added or released, i.e. the row needs its
    /// content refreshed through the provider.
    /// </summary>
    public bool UpdateCells(
        IReadOnlyList<ColumnSlot> slots,
        IReadOnlyList<int> visibleIndexes,
        int fixedCount,
        double fixedWidth,
        double offsetX,
        CellPools pools)
    {
        _fixedWidth = fixedWidth;
        _offsetX = offsetX;

        var visibleColumns = new HashSet<Column>();
        foreach (var index in visibleIndexes)
        {
            visibleColumns.Add(slots[index].Column);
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
            var region = (Panel)cell.Parent!;
            region.Children.Remove(cell);
            pools.Return(column, cell);
        }

        var added = 0;
        foreach (var index in visibleIndexes)
        {
            var slot = slots[index];
            var isFixed = index < fixedCount;
            var home = HomePanel(isFixed);

            if (!_cells.TryGetValue(slot.Column, out var cell))
            {
                cell = pools.Get(slot.Column);
                cell.Column = slot.Column;
                cell.ContentTemplate = slot.Column.EffectiveCellTemplate;
                _cells[slot.Column] = cell;
                home.Children.Add(cell);
                added++;
            }
            else if (!ReferenceEquals(cell.Parent, home))
            {
                // The fixed boundary moved over the column: it changes regions.
                ((Panel)cell.Parent!).Children.Remove(cell);
                home.Children.Add(cell);
            }

            Place(cell, slot, isFixed, fixedWidth, offsetX);
        }

        // The regions re-place their cells at the new region coordinates — without invalidating
        // them, their arrange stays valid and the identical arrange rect skips the re-placement.
        _fixedCells.InvalidateMeasure();
        _scrollCells.InvalidateMeasure();

        return added > 0 || released.Count > 0;
    }

    private Panel HomePanel(bool fixedRegion) => fixedRegion ? _fixedCells : _scrollCells;

    private static void Place(CellContainer cell, ColumnSlot slot, bool fixedRegion, double fixedWidth, double offsetX)
    {
        cell.RegionX = fixedRegion ? slot.X : slot.X - fixedWidth - offsetX;
        cell.RegionWidth = slot.Width;
    }

    /// <summary>Returns every cell to the pools: the row leaves for the row pool empty.</summary>
    public void ReleaseCells(CellPools pools)
    {
        foreach (var (column, cell) in _cells)
        {
            ((Panel)cell.Parent!).Children.Remove(cell);
            pools.Return(column, cell);
        }

        _cells.Clear();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var selectorWidth = _selectorPane.Width;
        _selectorPane.Measure(new Size(selectorWidth, availableSize.Height));
        _fixedCells.Measure(availableSize);
        _scrollCells.Measure(availableSize);
        return new Size(
            selectorWidth + _fixedWidth + _scrollCells.DesiredSize.Width,
            Math.Max(_fixedCells.DesiredSize.Height, _scrollCells.DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var selectorWidth = _selectorPane.Width;
        var scrollWidth = Math.Max(0, finalSize.Width - selectorWidth - _fixedWidth);
        _selectorPane.Arrange(new Rect(0, 0, selectorWidth, finalSize.Height));
        _fixedCells.Arrange(new Rect(selectorWidth, 0, _fixedWidth, finalSize.Height));
        _scrollCells.Arrange(new Rect(selectorWidth + _fixedWidth, 0, scrollWidth, finalSize.Height));

        return finalSize;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new RowContainerAutomationPeer(this);
}
