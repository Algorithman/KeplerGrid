using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Templates;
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

    /// <summary>The card frame in card mode (a card paints a border instead of grid lines). Themeable.</summary>
    public static readonly StyledProperty<IBrush?> CardBorderBrushProperty =
        AvaloniaProperty.Register<RowContainer, IBrush?>(nameof(CardBorderBrush), defaultValue: new SolidColorBrush(Color.FromRgb(0xD0, 0xD0, 0xD0)));

    /// <summary>The card frame brush in card mode; <see langword="null"/> for none.</summary>
    public IBrush? CardBorderBrush
    {
        get => GetValue(CardBorderBrushProperty);
        set => SetValue(CardBorderBrushProperty, value);
    }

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

    // The card-mode surface: a title band and vertically stacked fields (label + cell) — the
    // regions above stay for the table layout and hide while a card renders.
    private readonly TextBlock _cardTitleText = new()
    {
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis,
        Margin = new Thickness(6, 0),
        Classes = { "kg-card-title" },
    };
    private readonly ContentPresenter _cardTitlePresenter = new() { Classes = { "kg-card-title" } };
    private readonly StackPanel _cardFields = new();
    private readonly Border _cardGrip = new()
    {
        Width = 8,
        Height = 8,
        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Bottom,
        Margin = new Thickness(0, 0, 2, 2),
        Background = Brushes.Transparent,   // hit-testable; a theme may draw the grip
        Cursor = new Cursor(StandardCursorType.BottomRightCorner),
        IsVisible = false,
        Classes = { "kg-card-grip" },
    };

    /// <summary>One card field: the column's label beside its cell.</summary>
    private sealed class CardFieldRow : Panel
    {
        public readonly TextBlock Label = new()
        {
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(6, 0, 0, 0),
            Classes = { "kg-card-field-label" },
        };

        public readonly CellContainer Cell = null!;

        public CardFieldRow(CellContainer cell)
        {
            Cell = cell;
            Children.Add(Label);
            Children.Add(cell);
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            var labelWidth = Label.Width;
            Label.Measure(new Size(labelWidth, availableSize.Height));
            Cell.Measure(new Size(Math.Max(0, availableSize.Width - labelWidth), availableSize.Height));
            return new Size(availableSize.Width, Math.Max(Label.DesiredSize.Height, Cell.DesiredSize.Height));
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            var labelWidth = Math.Min(Label.Width, finalSize.Width);
            Label.Arrange(new Rect(0, 0, labelWidth, finalSize.Height));
            Cell.Arrange(new Rect(labelWidth, 0, Math.Max(0, finalSize.Width - labelWidth), finalSize.Height));
            return finalSize;
        }
    }

    private readonly Dictionary<Column, CardFieldRow> _fieldRows = new();
    private readonly List<CardFieldRow> _fieldOrder = new();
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

    /// <summary>The currently realized cells of this row: table regions and card fields combined.</summary>
    public IReadOnlyList<CellContainer> Cells =>
        _fixedCells.Children.OfType<CellContainer>()
            .Concat(_scrollCells.Children.OfType<CellContainer>())
            .Concat(_fieldRows.Values.Select(r => r.Cell))
            .ToList();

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

        Children.Add(_cardTitleText);
        Children.Add(_cardTitlePresenter);
        Children.Add(_cardFields);
        Children.Add(_cardGrip);

        _cardGrip.PointerPressed += OnCardGripPressed;
        _cardGrip.PointerMoved += OnCardGripMoved;
        _cardGrip.PointerReleased += OnCardGripReleased;
        _cardGrip.PointerCaptureLost += (_, _) => _cardResizing = false;
    }

    // ---- Card mode ---------------------------------------------------------------------------

    private bool _isCard;

    /// <summary>Whether the row renders as a record card (fields stacked vertically) instead of the table row. The presenter drives it at realize.</summary>
    internal bool IsCard
    {
        get => _isCard;
        set
        {
            if (_isCard == value)
            {
                return;
            }

            _isCard = value;
            PseudoClasses.Set(":card", value);
            ClipToBounds = value;   // a card resized below its content clips; rows must not
            _fixedCells.IsVisible = !value;
            _scrollCells.IsVisible = !value;
            _selectorPane.IsVisible = !value;
            _detailToggle.IsVisible = false;   // re-stamped by SetDetailToggle on the next bind
            _cardFields.IsVisible = value;
            _cardGrip.IsVisible = value && CardResizable;
            _lines.InvalidateVisual();   // a card paints a border, not grid lines
            InvalidateMeasure();
        }
    }

    /// <summary>The card title template (data context: the row's item); <see langword="null"/> shows the item's string. Pushed at realize.</summary>
    internal IDataTemplate? CardTitleTemplate { get; set; }

    /// <summary>The width of a card field's label column. Pushed at realize.</summary>
    internal double CardLabelWidth { get; set; } = 80;

    /// <summary>The height of the card's title band. Pushed at realize.</summary>
    internal double CardTitleHeight { get; set; } = 26;

    /// <summary>The height of one card field row. Pushed at realize.</summary>
    internal double CardFieldHeight { get; set; } = 22;

    /// <summary>Whether the card shows a resize grip (compact-card mode). Pushed at realize.</summary>
    internal bool CardResizable
    {
        get;
        set
        {
            field = value;
            _cardGrip.IsVisible = value && _isCard;
        }
    }

    /// <summary>The size the presenter last placed this card at — the resize grip's start point.</summary>
    internal Size CurrentCardSize { get; set; }

    /// <summary>Raised during a grip drag with the item and the pointer-derived size (unclamped). Rewired per bind.</summary>
    internal Action<object, double, double>? CardResized { get; set; }

    private bool _cardResizing;
    private Point _cardResizeOrigin;
    private Size _cardResizeStart;

    private void OnCardGripPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!IsCard || Item is null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        _cardResizing = true;
        _cardResizeOrigin = e.GetPosition(this);
        _cardResizeStart = CurrentCardSize;
        e.Pointer.Capture(_cardGrip);
        e.Handled = true;
    }

    private void OnCardGripMoved(object? sender, PointerEventArgs e)
    {
        if (!_cardResizing)
        {
            return;
        }

        var position = e.GetPosition(this);
        CardResized?.Invoke(
            Item!,
            _cardResizeStart.Width + (position.X - _cardResizeOrigin.X),
            _cardResizeStart.Height + (position.Y - _cardResizeOrigin.Y));
        e.Handled = true;
    }

    private void OnCardGripReleased(object? sender, PointerReleasedEventArgs e)
    {
        _cardResizing = false;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    /// <summary>
    /// Reconciles the card's fields with the visible slots (all of them — a card shows every
    /// field, no windowing), identified by column; each field is the column's label beside a
    /// pooled cell. Returns <see langword="true"/> when a field was added or released.
    /// </summary>
    public bool UpdateCardCells(IReadOnlyList<ColumnSlot> slots, CellPools pools)
    {
        var changed = false;
        List<Column> released = new();
        foreach (var pair in _fieldRows)
        {
            if (!slots.Any(s => ReferenceEquals(s.Column, pair.Key)))
            {
                released.Add(pair.Key);
            }
        }

        foreach (var column in released)
        {
            var row = _fieldRows[column];
            _fieldRows.Remove(column);
            _fieldOrder.Remove(row);
            DetachCell(row.Cell);
            _cardFields.Children.Remove(row);
            row.Children.Remove(row.Cell);   // detach before the pool: a pooled cell must be parentless
            pools.Return(column, row.Cell);
            changed = true;
        }

        foreach (var slot in slots)
        {
            if (_fieldRows.TryGetValue(slot.Column, out var existing))
            {
                existing.Label.Text = slot.Column.EffectiveTitle;
                existing.Label.Width = Math.Max(0, CardLabelWidth);
                continue;
            }

            var cell = pools.Get(slot.Column);
            cell.Column = slot.Column;
            AttachCell(cell);
            var row = new CardFieldRow(cell)
            {
                Height = CardFieldHeight,
                Label =
                {
                    Text = slot.Column.EffectiveTitle,
                    Width = Math.Max(0, CardLabelWidth),
                },
            };
            _fieldRows[slot.Column] = row;
            _fieldOrder.Add(row);
            _cardFields.Children.Add(row);
            changed = true;
        }

        // The fields follow the slots' display order; the rows keep their identity across passes.
        for (var i = 0; i < _fieldOrder.Count && i < slots.Count; i++)
        {
            if (!ReferenceEquals(_fieldOrder[i].Cell.Column, slots[i].Column))
            {
                var row = _fieldRows[slots[i].Column];
                _fieldOrder.Remove(row);
                _fieldOrder.Insert(i, row);
            }
        }

        return changed;
    }

    /// <summary>
    /// Applies the empty-field gate after a bind: with <paramref name="hideEmpty"/> on, a field
    /// whose cell content is empty drops out of the card. Cards keep their uniform height —
    /// the freed space stays blank below the last field.
    /// </summary>
    public void ApplyCardFields(bool hideEmpty)
    {
        foreach (var row in _fieldOrder)
        {
            row.IsVisible = !hideEmpty || !IsEmptyContent(row.Cell.Content);
        }
    }

    private static bool IsEmptyContent(object? content) =>
        content is null || (content is string text && text.Length == 0);

    /// <summary>Whether the card field of <paramref name="column"/> is currently shown; for tests and tooling.</summary>
    internal bool IsCardFieldVisible(Column column) =>
        _fieldRows.TryGetValue(column, out var row) && row.IsVisible;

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

    /// <summary>The bottom grid line, a right line per realized cell, and the current-row frame; cards paint a border instead.</summary>
    private void PaintLines(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            return;
        }

        if (_isCard)
        {
            if (CardBorderBrush is { } cardBorder)
            {
                GridChrome.PaintFrame(context, cardBorder, bounds);
            }

            if (IsCurrent && CurrentBorderBrush is { } current)
            {
                GridChrome.PaintFrame(context, current, bounds);
            }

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

        foreach (var (column, row) in _fieldRows)
        {
            DetachCell(row.Cell);
            _cardFields.Children.Remove(row);
            row.Children.Remove(row.Cell);   // detach before the pool: a pooled cell must be parentless
            pools.Return(column, row.Cell);
        }

        _fieldRows.Clear();
        _fieldOrder.Clear();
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
        _backdrop.Measure(default);
        _lines.Measure(default);

        if (_isCard)
        {
            // The title: the template's presenter, or the item's string. Both derive from the
            // item, which the presenter assigned before measuring.
            _cardTitleText.Text = Item?.ToString();
            _cardTitleText.IsVisible = CardTitleTemplate is null;
            _cardTitlePresenter.IsVisible = CardTitleTemplate is not null;
            _cardTitlePresenter.Content = Item;
            _cardTitlePresenter.ContentTemplate = CardTitleTemplate;

            _cardTitleText.Measure(new Size(availableSize.Width, CardTitleHeight));
            _cardTitlePresenter.Measure(new Size(availableSize.Width, CardTitleHeight));
            foreach (var row in _fieldOrder)
            {
                row.Measure(new Size(availableSize.Width, CardFieldHeight));
            }

            _cardGrip.Measure(new Size(8, 8));
            return new Size(
                availableSize.Width,
                CardTitleHeight + _fieldOrder.Count * CardFieldHeight);
        }

        var selectorWidth = _selectorPane.Width;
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
        _backdrop.Arrange(new Rect(finalSize));
        _lines.Arrange(new Rect(finalSize));

        if (_isCard)
        {
            _cardTitleText.Arrange(new Rect(0, 0, finalSize.Width, CardTitleHeight));
            _cardTitlePresenter.Arrange(new Rect(0, 0, finalSize.Width, CardTitleHeight));
            var y = CardTitleHeight;
            foreach (var row in _fieldOrder)
            {
                row.Arrange(new Rect(0, y, finalSize.Width, CardFieldHeight));
                y += CardFieldHeight;
            }

            _cardGrip.Arrange(new Rect(finalSize));
            CurrentCardSize = finalSize;
            return finalSize;
        }

        var selectorWidth = _selectorPane.Width;
        var scrollWidth = Math.Max(0, finalSize.Width - selectorWidth - _fixedWidth);
        _selectorPane.Arrange(new Rect(0, 0, selectorWidth, finalSize.Height));
        _fixedCells.Arrange(new Rect(selectorWidth, 0, _fixedWidth, finalSize.Height));
        _scrollCells.Arrange(new Rect(selectorWidth + _fixedWidth, 0, scrollWidth, finalSize.Height));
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
        else if (change.Property == CurrentBorderBrushProperty || change.Property == GridLinesBrushProperty
            || change.Property == CardBorderBrushProperty)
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
