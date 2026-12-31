using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using KeplerGrid;
using KeplerGrid.Data;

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

    /// <summary>The selected-row backdrop, painted over the row backdrop and under the cells. Themeable.</summary>
    public static readonly StyledProperty<IBrush?> SelectedBackgroundProperty =
        AvaloniaProperty.Register<RowContainer, IBrush?>(nameof(SelectedBackground), defaultValue: new SolidColorBrush(Color.FromArgb(0x26, 0x00, 0x6C, 0xE0)));

    /// <summary>The current-row frame; <see langword="null"/> for none (the selector marker still shows).</summary>
    public static readonly StyledProperty<IBrush?> CurrentBorderBrushProperty =
        AvaloniaProperty.Register<RowContainer, IBrush?>(nameof(CurrentBorderBrush));

    /// <summary>The row backdrop, inherited from the grid.</summary>
    public static readonly StyledProperty<IBrush?> RowBackgroundProperty = KeplerGrid.RowBackgroundProperty.AddOwner<RowContainer>();

    /// <summary>The alternate row backdrop, inherited from the grid; paints on odd item positions while alternation is on.</summary>
    public static readonly StyledProperty<IBrush?> RowBackgroundAlternateProperty = KeplerGrid.RowBackgroundAlternateProperty.AddOwner<RowContainer>();

    /// <summary>Whether alternate rows are painted, inherited from the grid.</summary>
    public static readonly StyledProperty<bool> AlternatingRowsProperty = KeplerGrid.AlternatingRowsProperty.AddOwner<RowContainer>();

    /// <summary>The grid lines, inherited from the grid; the row paints its bottom line.</summary>
    public static readonly StyledProperty<IBrush?> GridLinesBrushProperty = KeplerGrid.GridLinesBrushProperty.AddOwner<RowContainer>();

    /// <summary>Whether the row is the one being edited. Drives the <c>:editing</c> pseudo-class; the grid drives it.</summary>
    public static readonly StyledProperty<bool> IsEditingProperty =
        AvaloniaProperty.Register<RowContainer, bool>(nameof(IsEditing));

    private readonly Border _selectorPane = new() { Background = Brushes.Transparent, Width = 0, ClipToBounds = true, Classes = { "kg-row-selector" } };
    private readonly TextBlock _selectorGlyph = new()
    {
        Text = "▶",
        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
        IsVisible = false,
        Classes = { "kg-row-selector-glyph" },
    };
    private readonly Button _detailToggle = new()
    {
        Content = "▶",
        Width = 18,
        Height = 18,
        Padding = new Thickness(1),
        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left,
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
        HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center,
        VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Center,
        Margin = new Thickness(2, 0, 0, 0),
        Background = Brushes.Transparent,
        BorderThickness = new Thickness(0),
        FontSize = 8,
        IsVisible = false,
        Classes = { "kg-detail-toggle" },
    };
    private readonly CellRegionPanel _fixedCells = new();
    private readonly CellRegionPanel _scrollCells = new();
    private readonly Dictionary<Column, CellContainer> _cells = new();
    private int _index = -1;
    private double _fixedWidth;
    private double _offsetX;

    /// <summary>The row-data kind the container was last realized for (Item, DetailItem or InsertionRow). Set at realize, reset into the pool; the keep path detects kind flips under one index.</summary>
    internal RowKind Kind { get; set; } = RowKind.Item;

    private bool _isDetailItem;

    /// <summary>Whether the row shows a flattened detail item (the <c>:detail-item</c> pseudo-class; themes and user styles hook the tree look here).</summary>
    internal bool IsDetailItem
    {
        get => _isDetailItem;
        set
        {
            if (_isDetailItem == value)
            {
                return;
            }

            _isDetailItem = value;
            PseudoClasses.Set(":detail-item", value);
        }
    }

    /// <summary>Extra leading indent for the leftmost cell's content (a flattened detail row steps one level past its master; masters carry the toggle's indent instead).</summary>
    internal double DetailIndent { get; set; }

    static RowContainer()
    {
        // Hit-testable but invisible: the backdrops are painted in Render, so Background stays
        // free for styles.
        BackgroundProperty.OverrideDefaultValue<RowContainer>(Brushes.Transparent);
    }

    /// <summary>The selected-row backdrop.</summary>
    public IBrush? SelectedBackground
    {
        get => GetValue(SelectedBackgroundProperty);
        set => SetValue(SelectedBackgroundProperty, value);
    }

    /// <summary>The current-row frame brush; <see langword="null"/> for none.</summary>
    public IBrush? CurrentBorderBrush
    {
        get => GetValue(CurrentBorderBrushProperty);
        set => SetValue(CurrentBorderBrushProperty, value);
    }

    /// <summary>The row backdrop, inherited from the grid.</summary>
    public IBrush? RowBackground
    {
        get => GetValue(RowBackgroundProperty);
        set => SetValue(RowBackgroundProperty, value);
    }

    /// <summary>The alternate row backdrop, inherited from the grid.</summary>
    public IBrush? RowBackgroundAlternate
    {
        get => GetValue(RowBackgroundAlternateProperty);
        set => SetValue(RowBackgroundAlternateProperty, value);
    }

    /// <summary>Whether alternate rows are painted, inherited from the grid.</summary>
    public bool AlternatingRows
    {
        get => GetValue(AlternatingRowsProperty);
        set => SetValue(AlternatingRowsProperty, value);
    }

    /// <summary>The grid lines, inherited from the grid.</summary>
    public IBrush? GridLinesBrush
    {
        get => GetValue(GridLinesBrushProperty);
        set => SetValue(GridLinesBrushProperty, value);
    }

    /// <summary>The row position this container currently displays; <c>-1</c> while pooled. The parity selects the alternate backdrop.</summary>
    public int Index
    {
        get => _index;
        internal set
        {
            if (_index == value) return;
            _index = value;
            InvalidateChrome();
        }
    }

    /// <summary>
    /// The view index of the item this row displays — the identity of the visual row under
    /// grouping, where visual positions shift with the interleaved group headers; <c>-1</c>
    /// while pooled. Managed by the presenter. Its parity selects the alternate backdrop, so
    /// a row keeps its shade when groups collapse around it.
    /// </summary>
    public int ItemIndex
    {
        get;
        internal set
        {
            if (field == value) return;
            field = value;
            InvalidateChrome();
        }
    } = -1;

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
            InvalidateChrome();
        }
    }

    /// <summary>Whether the row is the grid's current row; the frame and the selector marker show it. The presenter drives it.</summary>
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
            UpdateSelectorGlyph();
            InvalidateChrome();
        }
    }

    /// <summary>The item container style the grid last applied to this row (the per-row clone, removed again when the style changes); the grid manages it.</summary>
    internal Avalonia.Styling.Style? AppliedItemStyle { get; set; }

    /// <summary>The grid-level style the applied clone was built from; the identity marker for re-stamping.</summary>
    internal Avalonia.Styling.Style? AppliedItemStyleSource { get; set; }

    /// <summary>Whether the row is the one being edited. The grid drives it; a theme styles <c>:editing</c>.</summary>
    public bool IsEditing
    {
        get => GetValue(IsEditingProperty);
        set => SetValue(IsEditingProperty, value);
    }

    /// <summary>
    /// Whether this container serves as the grid's insertion row: blank and item-less, styled
    /// through <c>:insertion</c>, its selector pane showing the insertion glyph. The presenter
    /// drives it; the pending new item's real row takes the flag off.
    /// </summary>
    public bool IsInsertionRow
    {
        get;
        internal set
        {
            if (field == value)
            {
                return;
            }

            field = value;
            PseudoClasses.Set(":insertion", value);
            UpdateSelectorGlyph();
            InvalidateChrome();
        }
    }

    /// <summary>Whether the row shows a validation error — any cell's, or the data object's row error. Drives the <c>:error</c> pseudo-class; the grid drives it.</summary>
    public bool HasValidationError
    {
        get;
        internal set
        {
            if (field == value)
            {
                return;
            }

            field = value;
            PseudoClasses.Set(":error", value);
        }
    }

    /// <summary>Whether any of the row's validation errors blocks its commit (a rule error); data-object errors only style.</summary>
    public bool IsValidationErrorRestrictive { get; internal set; }

    /// <summary>The row's first cell validation error, or <see langword="null"/>; the whole set is on the grid's queries. The grid drives it.</summary>
    public Validation.CellValidationError? ValidationError { get; internal set; }

    /// <summary>The selector pane's marker: the current arrow, or the insertion star on an idle insertion row.</summary>
    private void UpdateSelectorGlyph()
    {
        _selectorGlyph.Text = IsInsertionRow && !IsEditing ? "✱" : "▶";
        _selectorGlyph.IsVisible = IsCurrent || (IsInsertionRow && !IsEditing);
    }

    /// <summary>The pointer entered or left one of the row's cells — the presenter relays it so the grid re-evaluates editor display conditions.</summary>
    internal event Action<CellContainer, bool>? CellPointerChanged;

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

    // The row's backdrops paint under the cells, its grid lines and current frame over them.
    private readonly ChromeLayer _backdrop;
    private readonly ChromeLayer _lines;

    public RowContainer()
    {
        // The regions clip themselves; the row is translated vertically by the presenter's
        // scroll transform and must not clip its own overflowing cells.
        _fixedCells.ClipToBounds = true;
        _scrollCells.ClipToBounds = true;
        _selectorPane.Child = _selectorGlyph;
        _backdrop = new ChromeLayer(PaintBackdrop);
        _lines = new ChromeLayer(PaintLines);
        Children.Add(_backdrop);
        Children.Add(_selectorPane);
        Children.Add(_fixedCells);
        Children.Add(_scrollCells);
        Children.Add(_lines);
        Children.Add(_detailToggle);   // floats top-left over the first cell; consumes its own press

        _detailToggle.PointerPressed += (_, e) =>
        {
            if (Item is not null)
            {
                e.Handled = true;   // the toggle click never reaches the selection gesture
            }
        };
        _detailToggle.Click += (_, _) =>
        {
            if (Item is not null)
            {
                DetailToggleRequested?.Invoke(Item);
            }
        };
    }

    /// <summary>The width the floating detail toggle occupies at the row's leading edge.</summary>
    internal const double DetailToggleIndent = 20;

    /// <summary>Raised when the row's detail toggle was clicked, with the row's item. Rewired per bind (the group-toggle pattern).</summary>
    internal Action<object>? DetailToggleRequested { get; set; }

    /// <summary>Shows or hides the row's detail toggle and sets its glyph.</summary>
    internal void SetDetailToggle(bool visible, bool expanded)
    {
        _detailToggle.IsVisible = visible;
        _detailToggle.Content = expanded ? "▼" : "▶";
        UpdateCellIndents();
    }

    /// <summary>
    /// Indents the leftmost realized cell's content past the floating toggle (and releases the
    /// indent everywhere else). Runs at bind time and again whenever the column layout
    /// re-places the cells — the leftmost column changes when the user reorders or hides one.
    /// </summary>
    private void UpdateCellIndents()
    {
        var indent = (_detailToggle.IsVisible ? DetailToggleIndent : 0d) + DetailIndent;
        CellContainer? leftmost = null;
        foreach (var cell in _cells.Values)
        {
            if (leftmost is null || cell.RegionX < leftmost.RegionX)
            {
                leftmost = cell;
            }
        }

        foreach (var cell in _cells.Values)
        {
            if (indent > 0 && ReferenceEquals(cell, leftmost))
            {
                cell.Padding = new Thickness(indent, 0, 0, 0);
            }
            else
            {
                cell.ClearValue(CellContainer.PaddingProperty);   // release: a themed padding would be overridden otherwise
            }
        }
    }

    /// <summary>Base or alternate backdrop, then the selection overlay.</summary>
    private void PaintBackdrop(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            return;
        }

        var position = ItemIndex >= 0 ? ItemIndex : Index;
        var alternate = AlternatingRows && (position & 1) == 1;
        context.FillRectangle((alternate ? RowBackgroundAlternate : null) ?? RowBackground ?? Brushes.Transparent, bounds);

        if (IsSelected && SelectedBackground is { } selected)
        {
            context.FillRectangle(selected, bounds);
        }
    }

    /// <summary>The bottom grid line, a right line per realized cell, and the current-row frame.</summary>
    private void PaintLines(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            return;
        }

        if (GridLinesBrush is { } lines)
        {
            GridChrome.PaintLine(context, lines, bounds, bottom: true, right: false);

            // Cells place themselves in region coordinates; the fixed region starts after the
            // selector pane, the scroll region after the fixed one.
            var selectorWidth = _selectorPane.Width;
            foreach (var cell in _fixedCells.Children.OfType<CellContainer>())
            {
                GridChrome.PaintVerticalLine(context, lines, selectorWidth + cell.RegionX + cell.RegionWidth - 1, bounds.Height);
            }

            foreach (var cell in _scrollCells.Children.OfType<CellContainer>())
            {
                var x = selectorWidth + _fixedWidth + cell.RegionX + cell.RegionWidth - 1;
                if (x >= selectorWidth + _fixedWidth - 1)
                {
                    GridChrome.PaintVerticalLine(context, lines, x, bounds.Height);
                }
            }
        }

        if (IsCurrent && CurrentBorderBrush is { } frame)
        {
            GridChrome.PaintFrame(context, frame, bounds);
        }
    }

    /// <summary>Repaints both layers; called whenever a painted input changed.</summary>
    private void InvalidateChrome()
    {
        _backdrop.InvalidateVisual();
        _lines.InvalidateVisual();
    }

    /// <summary>
    /// Reconciles the row's cells with the visible slot <paramref name="visibleIndexes"/>
    /// (fixed and scroll regions combined), identified by column. A cell that is being edited is
    /// never released — its editor would be torn down mid-edit — but is hidden while its column
    /// is outside the window. Returns <see langword="true"/> when any cell was added or released,
    /// i.e. the row needs its content refreshed through the provider.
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
            if (visibleColumns.Contains(pair.Key))
            {
                pair.Value.IsVisible = true;
                continue;
            }

            if (pair.Value.IsEditing)
            {
                // Kept for its editor; off-window it must not paint over the scrolled content.
                pair.Value.IsVisible = false;
                continue;
            }

            released.Add(pair.Key);
        }

        foreach (var column in released)
        {
            var cell = _cells[column];
            _cells.Remove(column);
            DetachCell(cell);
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
                AttachCell(cell);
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

            cell.IsVisible = true;
            Place(cell, slot, isFixed, fixedWidth, offsetX);
        }

        // The regions re-place their cells at the new region coordinates — without invalidating
        // them, their arrange stays valid and the identical arrange rect skips the re-placement.
        _fixedCells.InvalidateMeasure();
        _scrollCells.InvalidateMeasure();
        _lines.InvalidateVisual();   // the cell lines follow the cells
        UpdateCellIndents();   // the column layout re-placed the cells: the leftmost one may have changed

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
            DetachCell(cell);
            ((Panel)cell.Parent!).Children.Remove(cell);
            pools.Return(column, cell);
        }

        _cells.Clear();
    }

    // Pointer enter/leave of a cell: routed events bubbling from inside an editor count as the
    // cell's own, which is what a mouse-over display condition wants.
    private void AttachCell(CellContainer cell)
    {
        cell.PointerEntered += OnCellPointerEntered;
        cell.PointerExited += OnCellPointerExited;
    }

    private void DetachCell(CellContainer cell)
    {
        cell.PointerEntered -= OnCellPointerEntered;
        cell.PointerExited -= OnCellPointerExited;
    }

    private void OnCellPointerEntered(object? sender, PointerEventArgs e)
    {
        if (sender is CellContainer cell) CellPointerChanged?.Invoke(cell, true);
    }

    private void OnCellPointerExited(object? sender, PointerEventArgs e)
    {
        if (sender is CellContainer cell) CellPointerChanged?.Invoke(cell, false);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var selectorWidth = _selectorPane.Width;
        _backdrop.Measure(default);
        _lines.Measure(default);
        _selectorPane.Measure(new Size(selectorWidth, availableSize.Height));
        _fixedCells.Measure(availableSize);
        _scrollCells.Measure(availableSize);
        _detailToggle.Measure(availableSize);   // floats over the first cell: measured so it renders, but not sized into the row
        return new Size(
            selectorWidth + _fixedWidth + _scrollCells.DesiredSize.Width,
            Math.Max(_fixedCells.DesiredSize.Height, _scrollCells.DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var selectorWidth = _selectorPane.Width;
        var scrollWidth = Math.Max(0, finalSize.Width - selectorWidth - _fixedWidth);
        _backdrop.Arrange(new Rect(finalSize));
        _selectorPane.Arrange(new Rect(0, 0, selectorWidth, finalSize.Height));
        _fixedCells.Arrange(new Rect(selectorWidth, 0, _fixedWidth, finalSize.Height));
        _scrollCells.Arrange(new Rect(selectorWidth + _fixedWidth, 0, scrollWidth, finalSize.Height));
        _lines.Arrange(new Rect(finalSize));
        // The slot is the whole row; the button's Width/Height and Left/Center alignment
        // place the 18×18 toggle over the first cell's leading edge.
        _detailToggle.Arrange(new Rect(finalSize));

        return finalSize;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == SelectedBackgroundProperty || change.Property == RowBackgroundProperty
            || change.Property == RowBackgroundAlternateProperty || change.Property == AlternatingRowsProperty)
        {
            _backdrop.InvalidateVisual();
        }
        else if (change.Property == CurrentBorderBrushProperty || change.Property == GridLinesBrushProperty)
        {
            _lines.InvalidateVisual();
        }
        else if (change.Property == IsEditingProperty)
        {
            PseudoClasses.Set(":editing", change.GetNewValue<bool>());
            UpdateSelectorGlyph();   // an editing insertion row swaps its star for the current arrow
        }
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new RowContainerAutomationPeer(this);
}
