using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using KeplerGrid;
using KeplerGrid.Data;

namespace KeplerGrid.Controls;

/// <summary>
/// The rows surface of the grid: realizes only the rows the viewport needs and recycles their
/// containers through a pool, following the plan of <see cref="ViewportPlanner"/>; every realized
/// row in turn realizes its cells for the visible column window against shared per-column pools
/// (<see cref="CellPools"/>). Rows have a uniform <see cref="RowHeight"/>; scrolling is logical
/// (<see cref="ILogicalScrollable"/>), so a <see cref="ScrollViewer"/> moves the window without
/// ever laying out uncounted rows.
/// <para>
/// The surface also owns the selection gestures over its rows: a plain click selects (replaces
/// in both modes), Ctrl+click toggles, Shift+click selects the anchored range, and dragging
/// rubber-bands the anchor forward with auto-scroll at the viewport edges. The grid relays the
/// selection mode in; the keyboard shortcuts (Ctrl+A) stay on the grid.
/// </para>
/// </summary>
public class RowsPresenter : ColumnLayoutPanel, ILogicalScrollable
{
    public static readonly StyledProperty<IRowProvider?> RowProviderProperty =
        AvaloniaProperty.Register<RowsPresenter, IRowProvider?>(nameof(RowProvider));

    public static readonly StyledProperty<double> RowHeightProperty =
        AvaloniaProperty.Register<RowsPresenter, double>(nameof(RowHeight), defaultValue: 24);

    public static readonly StyledProperty<CardViewMode> CardLayoutProperty =
        AvaloniaProperty.Register<RowsPresenter, CardViewMode>(nameof(CardLayout));

    public static readonly StyledProperty<double> CardWidthProperty =
        AvaloniaProperty.Register<RowsPresenter, double>(nameof(CardWidth), defaultValue: 220);

    public static readonly StyledProperty<double> CardFieldHeightProperty =
        AvaloniaProperty.Register<RowsPresenter, double>(nameof(CardFieldHeight), defaultValue: 22);

    public static readonly StyledProperty<double> CardTitleHeightProperty =
        AvaloniaProperty.Register<RowsPresenter, double>(nameof(CardTitleHeight), defaultValue: 26);

    public static readonly StyledProperty<double> CardLabelWidthProperty =
        AvaloniaProperty.Register<RowsPresenter, double>(nameof(CardLabelWidth), defaultValue: 80);

    public static readonly StyledProperty<bool> CardHideEmptyCellsProperty =
        AvaloniaProperty.Register<RowsPresenter, bool>(nameof(CardHideEmptyCells));

    public static readonly StyledProperty<IDataTemplate?> CardTitleTemplateProperty =
        AvaloniaProperty.Register<RowsPresenter, IDataTemplate?>(nameof(CardTitleTemplate));

    public static readonly StyledProperty<Vector> OffsetProperty =
        AvaloniaProperty.Register<RowsPresenter, Vector>(nameof(Offset), coerce: CoerceOffset);

    private readonly Dictionary<int, RowContainer> _containers = new();
    private readonly Stack<RowContainer> _pool = new();
    private readonly Dictionary<int, DetailBandContainer> _detailContainers = new();
    private readonly Stack<DetailBandContainer> _detailPool = new();
    private double[]? _rowTops;
    private readonly Dictionary<int, GroupRowContainer> _groupContainers = new();
    private readonly Stack<GroupRowContainer> _groupPool = new();
    private readonly CellPools _cellPools = new();
    private readonly List<int> _realizedIndexes = new();   // reused input to the plan: the keys of both container maps
    private IReadOnlyList<ColumnSlot> _slots = EmptySlots;
    private IReadOnlyList<int> _visibleIndexes = Array.Empty<int>();
    private int _fixedCount;
    private double _fixedWidth;
    private double _columnsWidth;
    private Size _viewport;
    private object? _pinnedItem;

    /// <summary>
    /// The item of the row being edited. Its container is never released while the edit lasts —
    /// scrolled out of the window it stays realized (hidden by the viewport clip) with its editor
    /// alive — so a scroll never ends an edit. <see langword="null"/> when nothing is pinned.
    /// </summary>
    internal object? PinnedItem => _pinnedItem;

    /// <summary>Raised at the end of a realization pass: the grid stamps cell states (read-only, editor display) onto the realized rows.</summary>
    internal event Action? RowsRealized;

    /// <summary>The pointer entered or left a row; the grid re-evaluates mouse-over editor display conditions.</summary>
    internal event Action<RowContainer, bool>? RowPointerChanged;

    /// <summary>The pointer entered or left a cell; the grid re-evaluates mouse-over editor display conditions.</summary>
    internal event Action<CellContainer, bool>? CellPointerChanged;

    public RowsPresenter()
    {
        EffectiveViewportChanged += OnEffectiveViewportChanged;

        PointerPressed += OnPointerPressed;
        PointerMoved += OnPointerMoved;
        PointerReleased += OnPointerReleased;
        PointerCaptureLost += OnPointerCaptureLost;
    }

    /// <summary>Supplies the rows: how many there are, what each shows, and how containers are populated.</summary>
    public IRowProvider? RowProvider
    {
        get => GetValue(RowProviderProperty);
        set => SetValue(RowProviderProperty, value);
    }

    /// <summary>The uniform height of every table row. Variable row heights are not supported yet.</summary>
    public double RowHeight
    {
        get => GetValue(RowHeightProperty);
        set => SetValue(RowHeightProperty, value);
    }

    // ---- Card layout -------------------------------------------------------------------------

    /// <summary>The rows presentation: the table, or record-per-card layouts.</summary>
    public CardViewMode CardLayout
    {
        get => GetValue(CardLayoutProperty);
        set => SetValue(CardLayoutProperty, value);
    }

    /// <summary>The width of a card. Per-item overrides (compact resize) take precedence.</summary>
    public double CardWidth
    {
        get => GetValue(CardWidthProperty);
        set => SetValue(CardWidthProperty, value);
    }

    /// <summary>The height of one card field row.</summary>
    public double CardFieldHeight
    {
        get => GetValue(CardFieldHeightProperty);
        set => SetValue(CardFieldHeightProperty, value);
    }

    /// <summary>The height of the card's title band.</summary>
    public double CardTitleHeight
    {
        get => GetValue(CardTitleHeightProperty);
        set => SetValue(CardTitleHeightProperty, value);
    }

    /// <summary>The width of a field's label column.</summary>
    public double CardLabelWidth
    {
        get => GetValue(CardLabelWidthProperty);
        set => SetValue(CardLabelWidthProperty, value);
    }

    /// <summary>Whether fields whose value is empty drop out of their card.</summary>
    public bool CardHideEmptyCells
    {
        get => GetValue(CardHideEmptyCellsProperty);
        set => SetValue(CardHideEmptyCellsProperty, value);
    }

    /// <summary>The card title's template (data context: the row's item); without it the title is the item's string.</summary>
    public IDataTemplate? CardTitleTemplate
    {
        get => GetValue(CardTitleTemplateProperty);
        set => SetValue(CardTitleTemplateProperty, value);
    }

    /// <summary><see langword="true"/> while a card layout serves the rows.</summary>
    private bool IsCardLayout => CardLayout != CardViewMode.Off;

    /// <summary>One card's per-item size override (compact-card resize); <see langword="null"/> falls back to the defaults.</summary>
    internal record struct CardSize(double Width, double Height);

    /// <summary>Looks an item's card size override up; set by the grid, which owns the map.</summary>
    internal Func<object, CardSize?>? CardSizeLookup { get; set; }

    /// <summary>Receives a grip drag's new card size; the grid stores it per item and bumps its version.</summary>
    internal Action<object, double, double>? CardSizeChanged { get; set; }

    private sealed class CardBand
    {
        public int FirstSlot;
        public int SlotCount;
        public double Top;
        public double Height;
        public double Width;
    }

    private readonly struct CardRect(double x, double y, double width, double height, bool isCard)
    {
        public readonly double X = x;
        public readonly double Y = y;
        public readonly double Width = width;
        public readonly double Height = height;
        public readonly bool IsCard = isCard;
    }

    private List<CardBand> _cardBands = new();
    private double[] _cardBandTops = Array.Empty<double>();
    private CardRect[] _cardRects = Array.Empty<CardRect>();
    private double _cardExtentWidth;
    private (int Count, double ViewportWidth, double CardWidth, double FieldHeight, double TitleHeight, double LabelWidth, int Slots, double RowHeight)? _cardGeometryKey;

    /// <summary>Re-runs the card flow layout without releasing the realized containers (a resize grip drags through here).</summary>
    internal void InvalidateCardGeometry()
    {
        _cardGeometryKey = null;
        Offset = Offset;   // re-coerce against the new extent
        InvalidateMeasure();
        RaiseScrollInvalidated(EventArgs.Empty);
    }

    /// <summary>The card bands the current geometry built; for tests and tooling.</summary>
    internal int CardBandCount => _cardBands.Count;

    /// <summary>The flow rectangle of the walk row at <paramref name="index"/>; for tests and tooling.</summary>
    internal Rect CardRectProbe(int index)
    {
        var rect = CardRectOf(index);
        return new Rect(rect.X, rect.Y, rect.Width, rect.Height);
    }

    /// <summary>The logical scroll offset, clamped to the extent.</summary>
    public Vector Offset
    {
        get => GetValue(OffsetProperty);
        set => SetValue(OffsetProperty, value);
    }

    /// <summary>The first realized row index.</summary>
    public int FirstIndex { get; private set; }

    /// <summary>How many rows are currently realized.</summary>
    public int RealizedCount => _containers.Count;

    /// <summary>The currently realized data-row containers (group headers are not included).</summary>
    public IReadOnlyCollection<RowContainer> RealizedRows => _containers.Values;

    /// <summary>The realized detail bands, for tests, automation and hosting surfaces.</summary>
    public IReadOnlyCollection<DetailBandContainer> RealizedDetailRows => _detailContainers.Values;

    /// <summary>Whether the current walk serves variable-height bands; for tests and tooling.</summary>
    internal bool HasDetailBandsPublic => _rowTops is not null;

    /// <summary>The cumulative tops; for tests only.</summary>
    internal double[]? RowTopsProbe => _rowTops;

    internal string RowTopsDump => _rowTops is null ? "null" : string.Join(",", _rowTops);

    /// <summary>The currently realized group header containers.</summary>
    public IReadOnlyCollection<GroupRowContainer> RealizedGroupRows => _groupContainers.Values;

    /// <summary>
    /// Re-realizes the rows against the current provider: call when the row set changed without
    /// the provider being replaced — items added, removed, reordered, or a reset (a sort or
    /// filter change remaps items onto indexes). A kept index can silently alias another item,
    /// so the plan starts clean and the next measure realizes the visible window fresh.
    /// </summary>
    // ---- Geometry (uniform vs variable) ---------------------------------------------------------

    /// <summary>
    /// Row geometry: in card mode the per-row rects carry each card's position and the band
    /// heights; without detail bands every table row is `RowHeight` tall and the uniform math
    /// runs as before; with bands, `_rowTops` carries each row's top and the lookups become
    /// reads or binary searches over it.
    /// </summary>
    private double RowTop(int index)
    {
        if (IsCardLayout)
        {
            return CardRectOf(index).Y;
        }

        if (_rowTops is null)
        {
            return index * RowHeight;
        }

        return _rowTops[Math.Clamp(index, 0, _rowTops.Length - 1)];
    }

    private double RowHeightAt(int index)
    {
        if (IsCardLayout)
        {
            return CardRectOf(index).Height;
        }

        if (_rowTops is null)
        {
            return RowHeight;
        }

        var i = Math.Clamp(index, 0, _rowTops.Length - 2);
        return _rowTops[i + 1] - _rowTops[i];
    }

    private double TotalHeight
    {
        get
        {
            if (IsCardLayout)
            {
                return _cardBandTops.Length > 0 ? _cardBandTops[^1] : 0;
            }

            return _rowTops is null ? RowCount * RowHeight : _rowTops.Length > 1 ? _rowTops[^1] : 0;
        }
    }

    private int RowAtY(double y)
    {
        if (IsCardLayout)
        {
            var band = CardBandAtY(y);
            return band >= 0 ? _cardBands[band].FirstSlot : RowCount;
        }

        if (_rowTops is null)
        {
            return (int)(y / RowHeight);
        }

        // The row containing y: the last row whose top is <= y (binary search over the tops).
        var lo = 0;
        var hi = Math.Max(0, _rowTops.Length - 2);
        while (lo < hi)
        {
            var mid = (lo + hi + 1) / 2;
            if (_rowTops[mid] <= y)
            {
                lo = mid;
            }
            else
            {
                hi = mid - 1;
            }
        }

        return lo;
    }

    internal static string? RebuildDump;

    /// <summary>Rebuilds the cumulative tops from the provider's per-row heights. Walk changes always route here.</summary>
    private void RebuildRowTops()
    {
        var provider = RowProvider;
        if (this is { } && provider is not null)
        {
            var kinds = string.Join(",", Enumerable.Range(0, provider.Count).Select(i => provider.GetRowKind(i)));
            var rh = RowHeight;
            RebuildDump = $"count={provider.Count} rowHeight={rh} kinds=[{kinds}]";
        }
        if (provider is null || !provider.HasDetailBands || provider.Count == 0)
        {
            _rowTops = null;
            return;
        }

        var tops = new double[provider.Count + 1];
        tops[0] = 0;
        for (var i = 0; i < provider.Count; i++)
        {
            var height = provider.GetRowKind(i) == RowKind.DetailBand ? provider.GetDetailHeight(i) : RowHeight;
            tops[i + 1] = tops[i] + height;
        }

        _rowTops = tops;
    }

    // ---- Card geometry -------------------------------------------------------------------------

    /// <summary>
    /// Rebuilds the card flow layout: per walk row a rectangle (cards flow left-to-right and
    /// wrap into bands targeting the viewport width; group rows, the insertion row and detail
    /// bands take a full-width band of their own), and per band its top and height. The band
    /// tops drive the variable-height window planner and the vertical scrolling; the band
    /// height is the tallest card in it. Guarded by a geometry key so a scroll's measure pass
    /// (which fires per tick) does not re-walk the whole provider.
    /// </summary>
    private void RebuildCardGeometry(double viewportWidth, IRowProvider provider)
    {
        var key = (provider.Count, viewportWidth, CardWidth, CardFieldHeight, CardTitleHeight, CardLabelWidth,
            _slots.Count, RowHeight);
        if (_cardGeometryKey == key && _cardRects.Length == provider.Count)
        {
            return;
        }

        _cardGeometryKey = key;

        // A non-card row (group header, insertion row, detail band) always occupies a band of
        // its own at full width, at its table height.
        var cardWidth = Math.Max(1, CardWidth);
        var uniformHeight = Math.Max(1, CardTitleHeight + _slots.Count * CardFieldHeight);
        var targetBandWidth = Math.Max(viewportWidth, cardWidth);

        var bands = new List<CardBand>();
        var rects = new CardRect[provider.Count];
        var tops = new List<double> { 0 };

        double x = 0;
        double bandHeight = 0;
        var bandFirst = 0;
        var bandHasCards = false;

        void CloseBand(int endSlotExclusive)
        {
            if (!bandHasCards)
            {
                return;
            }

            bands.Add(new CardBand { FirstSlot = bandFirst, SlotCount = endSlotExclusive - bandFirst, Top = tops[^1], Height = bandHeight, Width = x });
            tops.Add(tops[^1] + bandHeight);
            bandHasCards = false;
        }

        for (var i = 0; i < provider.Count; i++)
        {
            var kind = provider.GetRowKind(i);
            if (kind is RowKind.Item or RowKind.DetailItem)
            {
                var (width, height) = CardSizeOf(provider.GetItem(i), cardWidth, uniformHeight);
                if (bandHasCards && x + width > targetBandWidth)
                {
                    CloseBand(i);
                    x = 0;
                    bandHeight = 0;
                    bandFirst = i;
                }

                rects[i] = new CardRect(x, tops[^1], width, height, isCard: true);
                x += width;
                bandHeight = Math.Max(bandHeight, height);
                bandHasCards = true;
            }
            else
            {
                CloseBand(i);
                x = 0;
                bandHeight = 0;

                var height = kind == RowKind.DetailBand ? provider.GetDetailHeight(i) : RowHeight;
                rects[i] = new CardRect(0, tops[^1], targetBandWidth, height, isCard: false);
                bands.Add(new CardBand { FirstSlot = i, SlotCount = 1, Top = tops[^1], Height = height, Width = targetBandWidth });
                tops.Add(tops[^1] + height);
                bandFirst = i + 1;
            }
        }

        CloseBand(provider.Count);

        _cardBands = bands;
        _cardBandTops = tops.ToArray();
        _cardRects = rects;
        _cardExtentWidth = bands.Count == 0 ? 0 : bands.Max(b => b.Width);
    }

    private (double Width, double Height) CardSizeOf(object? item, double cardWidth, double uniformHeight)
    {
        if (item is not null && CardSizeLookup?.Invoke(item) is { } size)
        {
            return (Math.Max(1, size.Width), Math.Max(1, size.Height));
        }

        return (cardWidth, uniformHeight);
    }

    private CardRect CardRectOf(int index) =>
        index >= 0 && index < _cardRects.Length ? _cardRects[index] : default;

    /// <summary>The band containing <paramref name="y"/> (binary search over the band tops), or -1.</summary>
    private int CardBandAtY(double y)
    {
        var lo = 0;
        var hi = _cardBands.Count - 1;
        while (lo < hi)
        {
            var mid = (lo + hi + 1) / 2;
            if (_cardBandTops[mid] <= y)
            {
                lo = mid;
            }
            else
            {
                hi = mid - 1;
            }
        }

        return lo >= 0 && lo < _cardBands.Count ? lo : -1;
    }

    /// <summary>
    /// The walk row and columns-collection index under a presenter-local point in card mode:
    /// the band gives the candidate cards, x picks the card, y inside it picks the field.
    /// </summary>
    private (int Row, int Column)? CardHitTest(Point position)
    {
        if (_cardBands.Count == 0 || position.Y < 0)
        {
            return null;
        }

        var band = CardBandAtY(position.Y);
        if (band < 0)
        {
            return null;
        }

        var first = _cardBands[band].FirstSlot;
        var count = _cardBands[band].SlotCount;
        var row = -1;
        var cardY = 0d;
        var cardHeight = 0d;
        for (var i = first; i < first + count; i++)
        {
            var rect = CardRectOf(i);
            if (position.X >= rect.X && position.X < rect.X + rect.Width)
            {
                row = i;
                cardY = rect.Y;
                cardHeight = rect.Height;
                break;
            }
        }

        if (row < 0)
        {
            // Between cards (or over a gap): the band's first card row carries the press as a
            // row-level hit, matching the table's out-of-slot behavior.
            return (first, -1);
        }

        if (position.Y < cardY + CardTitleHeight || position.Y >= cardY + cardHeight)
        {
            return (row, -1);   // over the title band or past the fields: row-level hit
        }

        var fieldIndex = (int)((position.Y - cardY - CardTitleHeight) / Math.Max(1, CardFieldHeight));
        if (fieldIndex < 0 || fieldIndex >= _slots.Count)
        {
            return (row, -1);
        }

        // Every card carries every visible column as a field, in slot (display) order.
        var column = _slots[fieldIndex].Column;
        var columnIndex = Columns?.IndexOf(column) ?? -1;
        return (row, columnIndex);
    }

    /// <summary>The visual row at a pixel offset (the scroll tip's lookup).</summary>
    internal int VisualRowAtOffset(double y)
    {
        if (RowCount == 0)
        {
            return -1;
        }

        if (IsCardLayout)
        {
            var band = CardBandAtY(Math.Clamp(y, 0, Math.Max(0, TotalHeight - 1)));
            return band >= 0 ? _cardBands[band].FirstSlot : 0;
        }

        return Math.Clamp(RowAtY(y), 0, RowCount - 1);
    }

    public void InvalidateRows()
    {
        RebuildRowTops();
        _cardGeometryKey = null;   // the walk changed: per-item card sizes may sit at other positions now
        ReleaseAll();
        Offset = Offset;   // re-coerce against the new extent (a shrunken row set)
        InvalidateMeasure();
        RaiseScrollInvalidated(EventArgs.Empty);
    }

    /// <summary>The selection the rows render against; pushed by the grid.</summary>
    internal SelectionModel? Selection { get; set; }

    internal SelectionUnit SelectionUnit { get; set; } = SelectionUnit.Row;

    internal SelectionMode SelectionMode { get; set; } = SelectionMode.Extended;

    /// <summary>
    /// The hit-test column sentinel for presses on the row-selector pane — a selector press
    /// targets the row dimension regardless of the selection unit.
    /// </summary>
    internal const int SelectorColumn = -2;

    /// <summary>The row-selector pane's width; 0 hides it. Pushed by the grid.</summary>
    internal double RowSelectorWidth
    {
        get;
        set
        {
            if (field == value)
            {
                return;
            }

            field = value;
            foreach (var row in _containers.Values)
            {
                row.SelectorWidth = value;
            }

            InvalidateRows();
        }
    }

    /// <summary>
    /// When set, the selection and currency visuals are not painted (the grid drives this from
    /// <c>HideSelection</c> while it does not own keyboard focus); the state behind them is
    /// untouched and re-stamps when the flag clears.
    /// </summary>
    internal bool SelectionSuppressed { get; set; }

    /// <summary>The grid's current row/column (columns collection index; -1 when the currency carries no column); pushed by the grid.</summary>
    internal (int Row, int Column)? Current
    {
        get;
        set
        {
            field = value;
            RefreshCurrentVisuals();
        }
    }

    /// <summary>Raised with the row/column a pointer gesture landed on, so the grid can move its currency.</summary>
    internal event Action<int, int>? Navigated;

    // ---- The pinned (editing) row -------------------------------------------------------------

    /// <summary>
    /// Pins the row of <paramref name="item"/> so it survives scrolling and view resets for the
    /// duration of an edit. Called again with the item's new <paramref name="visualRow"/> after a
    /// reset moved it: the container is re-keyed and re-stamped so the next plan keeps it.
    /// </summary>
    internal void Pin(object item, int? visualRow)
    {
        _pinnedItem = item;
        if (visualRow is { } row && FindPinned() is { } container)
        {
            container.ItemIndex = RowProvider?.GetItemIndex(row) ?? -1;
            if (container.Index != row)
            {
                _containers.Remove(container.Index);
                container.Index = row;
                _containers[row] = container;
                InvalidateArrange();   // arrange places rows by Index
            }
        }

        RefreshCurrentVisuals();
    }

    /// <summary>Lets the pinned row go: it is released by the next measure when out of window.</summary>
    internal void Unpin()
    {
        if (_pinnedItem is null)
        {
            return;
        }

        _pinnedItem = null;
        InvalidateMeasure();
    }

    private RowContainer? FindPinned() =>
        _pinnedItem is { } pinned ? _containers.Values.FirstOrDefault(c => ReferenceEquals(c.Item, pinned)) : null;

    private bool IsPinned(RowContainer container) => _pinnedItem is { } pinned && ReferenceEquals(container.Item, pinned);

    /// <summary>The realized cell of the row at <paramref name="visualRow"/> for the column at <paramref name="columnIndex"/> (columns-collection index), or <see langword="null"/>.</summary>
    internal CellContainer? CellAt(int visualRow, int columnIndex)
    {
        if (columnIndex < 0 || Columns is null || columnIndex >= Columns.Count || !_containers.TryGetValue(visualRow, out var row))
        {
            return null;
        }

        var column = Columns[columnIndex];
        return row.Cells.FirstOrDefault(c => ReferenceEquals(c.Column, column));
    }

    /// <summary>The rows the rubber-band auto-scrolls by per tick at the viewport edges.</summary>
    private const double AutoScrollRowsPerTick = 2;

    /// <summary>Distance from the viewport edge (in pixels) inside which dragging auto-scrolls.</summary>
    private const double AutoScrollMargin = 24;

    private (int Row, int Column)? _pressAnchor;
    private (int Row, int Column)? _selectionAnchor;   // where Shift extends from; moves with every non-shift selection
    private (int Row, int Column)? _lastHit;
    private bool _rubberBanding;
    private Point _lastPointer;
    private DispatcherTimer? _autoScrollTimer;   // null = off; -1 rows/tick = up, +1 = down
    private (int Row, int Column)? _insertionPress;   // a press on the insertion row: currency on release, never selection
    private (int Row, int Column)? _detailPress;   // a press on a flattened detail row: currency on release, never selection

    // ---- Selection gestures ------------------------------------------------------------------

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        var point = e.GetCurrentPoint(this);
        if (!point.Properties.IsLeftButtonPressed || Selection is null || RowProvider is null || RowCount == 0)
        {
            return;
        }

        var hit = HitTest(e.GetPosition(this));
        if (hit is not { } visual)
        {
            return;
        }

        // Group rows own their gestures (toggle, body-click selection); the item gestures
        // operate in item-index space, so a group row press is not a selection press. The
        // insertion row takes a cell press for currency (routed on release), never selection —
        // and so does a flattened detail row (its currency moves; it never selects).
        var itemIndex = RowProvider.GetItemIndex(visual.Row);
        if (RowProvider.GetRowKind(visual.Row) == RowKind.InsertionRow)
        {
            if (visual.Column >= 0)
            {
                _insertionPress = visual;
                e.Pointer.Capture(this);
                e.Handled = true;
            }

            return;
        }

        if (RowProvider.GetRowKind(visual.Row) == RowKind.DetailItem)
        {
            if (visual.Column >= 0)
            {
                _detailPress = visual;
                e.Pointer.Capture(this);
                e.Handled = true;
            }

            return;
        }

        if (RowProvider.GetRowKind(visual.Row) != RowKind.Item || itemIndex is not { } itemRow)
        {
            return;
        }

        // The cell being edited owns its presses (caret, selection, a popup button): no capture
        // and no selection gesture — even for an editor that does not handle the press itself.
        if (visual.Column >= 0 && CellAt(visual.Row, visual.Column) is { IsEditing: true })
        {
            return;
        }

        var anchor = (itemRow, visual.Column);
        _pressAnchor = anchor;
        _lastHit = anchor;
        _lastPointer = e.GetPosition(this);
        _rubberBanding = false;
        _autoScrollTimer = null;

        // Shift extends from the previous selection anchor; any other press moves it.
        if ((e.KeyModifiers & KeyModifiers.Shift) == 0)
        {
            _selectionAnchor = anchor;
        }

        e.Pointer.Capture(this);
        e.Handled = true;
    }

    private void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_pressAnchor is not { } anchor || Selection is null)
        {
            return;
        }

        _lastPointer = e.GetPosition(this);
        var hit = HitTest(_lastPointer);
        if (hit is { } visual && RowProvider?.GetItemIndex(visual.Row) is { } itemRow && RowProvider!.GetRowKind(visual.Row) == RowKind.Item)
        {
            _lastHit = (itemRow, visual.Column);   // group rows keep the last item target
        }

        // Shift and Ctrl modify on release; a plain press drag rubber-bands from the anchor.
        var modifiers = e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Shift);
        if (modifiers != 0)
        {
            return;
        }

        if (!_rubberBanding)
        {
            if (_lastHit is not { } last || (last.Row == anchor.Row && last.Column == anchor.Column))
            {
                return;
            }

            _rubberBanding = true;
        }

        ExtendRubberBand(anchor, _lastHit!.Value);
        UpdateAutoScroll(_lastPointer.Y);
        e.Handled = true;
    }

    private void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_detailPress is { } detailPressed)
        {
            _detailPress = null;
            e.Pointer.Capture(null);
            // A click on a flattened detail row moves the grid's currency onto it (visual row,
            // release column), touching no selection — the detail-row selection model is a
            // later milestone.
            if (HitTest(e.GetPosition(this)) is { } released && released.Row == detailPressed.Row)
            {
                Navigated?.Invoke(detailPressed.Row, released.Column >= 0 ? released.Column : detailPressed.Column);
            }

            return;
        }

        if (_insertionPress is { } pressed)
        {
            _insertionPress = null;
            e.Pointer.Capture(null);
            // A click on the insertion row moves the grid's currency to it (the release column,
            // so a slight horizontal adjustment stays), but touches no selection.
            if (HitTest(e.GetPosition(this)) is { } released && released.Row == pressed.Row)
            {
                Navigated?.Invoke(pressed.Row, released.Column >= 0 ? released.Column : pressed.Column);
            }

            return;
        }

        if (_pressAnchor is not { } anchor)
        {
            return;
        }

        var hit = HitTest(e.GetPosition(this));
        (int Row, int Column)? target = hit is { } visual
            && RowProvider?.GetItemIndex(visual.Row) is { } itemRow
            && RowProvider!.GetRowKind(visual.Row) == RowKind.Item
                ? (itemRow, visual.Column)
                : _lastHit;
        var modifiers = e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Shift);
        var wasRubberBanding = _rubberBanding;
        StopAutoScroll();
        _rubberBanding = false;
        _pressAnchor = null;
        e.Pointer.Capture(null);

        if (Selection is null)
        {
            return;
        }

        if (modifiers != 0 && target is { } modifiedTarget)
        {
            ApplyModifiedClick(anchor, modifiedTarget, modifiers);
        }
        else if (!wasRubberBanding)
        {
            // A plain click replaces the selection in both modes.
            ApplyClick(target ?? anchor);
        }

        // The grid moves its currency to where the gesture landed (in visual space).
        if (hit is { } navigated)
        {
            Navigated?.Invoke(navigated.Row, navigated.Column);
        }
    }

    /// <summary>
    /// Applies a press that landed on a displayed but inactive editor: that editor handles the
    /// press itself, so the normal press/release gesture never runs — the click's selection and
    /// currency change are applied here instead, as a plain click would have done them.
    /// </summary>
    internal void ApplyEditorPress(int visualRow, int columnIndex)
    {
        if (Selection is null || RowProvider is null || RowProvider.GetRowKind(visualRow) != RowKind.Item)
        {
            return;
        }

        var itemRow = RowProvider.GetItemIndex(visualRow);
        if (itemRow is not { } row)
        {
            return;
        }

        var anchor = (row, columnIndex);
        _selectionAnchor = anchor;
        ApplyClick(anchor);
        Navigated?.Invoke(visualRow, columnIndex);
    }

    /// <summary>Shift extends from the selection anchor, Ctrl toggles (and moves the anchor); anything else replaces.</summary>
    private void ApplyModifiedClick((int Row, int Column) anchor, (int Row, int Column) target, KeyModifiers modifiers)
    {
        var extended = SelectionMode == SelectionMode.Extended;
        var reason = SelectionReason.PointerClick;

        // A selector press operates on the row dimension in both units.
        if (anchor.Column == SelectorColumn || target.Column == SelectorColumn)
        {
            if (extended && (modifiers & KeyModifiers.Shift) != 0)
            {
                var from = _selectionAnchor?.Row ?? anchor.Row;
                Selection!.ReplaceRows(new IndexRange(Math.Min(from, target.Row), Math.Max(from, target.Row)), reason);
            }
            else if (extended && (modifiers & KeyModifiers.Control) != 0)
            {
                Selection!.ToggleRow(target.Row, reason);
                _selectionAnchor = target;
            }
            else
            {
                Selection!.ReplaceRows(target.Row, reason);
            }

            return;
        }

        if (SelectionUnit == SelectionUnit.Row)
        {
            if (extended && (modifiers & KeyModifiers.Shift) != 0)
            {
                var from = _selectionAnchor?.Row ?? anchor.Row;
                Selection!.ReplaceRows(new IndexRange(Math.Min(from, target.Row), Math.Max(from, target.Row)), reason);
            }
            else if (extended && (modifiers & KeyModifiers.Control) != 0)
            {
                Selection!.ToggleRow(target.Row, reason);
                _selectionAnchor = target;
            }
            else
            {
                Selection!.ReplaceRows(target.Row, reason);
            }
        }
        else
        {
            if (anchor.Column < 0 || target.Column < 0)
            {
                return;
            }

            if (extended && (modifiers & KeyModifiers.Shift) != 0)
            {
                var anchorCell = _selectionAnchor ?? anchor;
                Selection!.ReplaceCells(
                    new CellRange(
                        new IndexRange(Math.Min(anchorCell.Row, target.Row), Math.Max(anchorCell.Row, target.Row)),
                        new IndexRange(Math.Min(anchorCell.Column, target.Column), Math.Max(anchorCell.Column, target.Column))),
                    reason);
            }
            else if (extended && (modifiers & KeyModifiers.Control) != 0)
            {
                Selection!.ToggleCell(target.Row, target.Column, reason);
                _selectionAnchor = target;
            }
            else
            {
                Selection!.ReplaceCells(new CellRange(target.Row, target.Column), reason);
            }
        }
    }

    private void OnPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        _pressAnchor = null;
        _insertionPress = null;
        _rubberBanding = false;
        StopAutoScroll();
    }

    /// <summary>The row/column under a presenter-local point; the row must exist, the column only when over a slot. Presses on the row-selector pane report the <see cref="SelectorColumn"/> sentinel.</summary>
    internal (int Row, int Column)? HitTest(Point position)
    {
        if (IsCardLayout)
        {
            return CardHitTest(position);
        }

        if (TotalHeight <= 0 || position.Y < 0)
        {
            return null;
        }

        var row = RowAtY(position.Y);
        if (row >= RowCount)
        {
            return null;
        }

        var column = position.X < RowSelectorWidth ? SelectorColumn : ColumnAt(position.X) ?? -1;
        return (row, column);
    }

    /// <summary>The column collection index of the slot under logical <paramref name="x"/>, or <see langword="null"/>.</summary>
    private int? ColumnAt(double x)
    {
        var logical = x < _fixedWidth ? x : x + Offset.X;
        foreach (var slot in _slots)
        {
            if (logical >= slot.X && logical < slot.X + slot.Width)
            {
                return Columns?.IndexOf(slot.Column) ?? -1;
            }
        }

        return null;
    }

    private void ApplyClick((int Row, int Column) hit)
    {
        if (SelectionUnit == SelectionUnit.Row || hit.Column == SelectorColumn)
        {
            Selection!.ReplaceRows(hit.Row, SelectionReason.PointerClick);
        }
        else if (hit.Column >= 0)
        {
            Selection!.ReplaceCells(new CellRange(hit.Row, hit.Column), SelectionReason.PointerClick);
        }
    }

    private void ExtendRubberBand((int Row, int Column) anchor, (int Row, int Column) target)
    {
        if (SelectionUnit == SelectionUnit.Row
            || anchor.Column == SelectorColumn
            || target.Column == SelectorColumn)
        {
            Selection!.ReplaceRows(
                new IndexRange(Math.Min(anchor.Row, target.Row), Math.Max(anchor.Row, target.Row)),
                SelectionReason.RubberBand);
        }
        else if (anchor.Column >= 0 && target.Column >= 0)
        {
            Selection!.ReplaceCells(
                new CellRange(
                    new IndexRange(Math.Min(anchor.Row, target.Row), Math.Max(anchor.Row, target.Row)),
                    new IndexRange(Math.Min(anchor.Column, target.Column), Math.Max(anchor.Column, target.Column))),
                SelectionReason.RubberBand);
        }
    }

    /// <summary>Starts or retunes the edge auto-scroll while rubber-banding; a pointer inside the viewport stops it.</summary>
    private void UpdateAutoScroll(double pointerY)
    {
        var viewportHeight = _viewport.Height;
        if (viewportHeight <= 0)
        {
            StopAutoScroll();
            return;
        }

        var direction = 0;
        if (pointerY < AutoScrollMargin)
        {
            direction = -1;
        }
        else if (pointerY > viewportHeight - AutoScrollMargin)
        {
            direction = 1;
        }

        if (direction == 0)
        {
            StopAutoScroll();
            return;
        }

        if (_autoScrollTimer is null)
        {
            _autoScrollTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(50), DispatcherPriority.Background, (_, _) => AutoScrollTick());
            _autoScrollTimer.Start();
        }

        _autoScrollTimer.Tag = direction;
    }

    private void AutoScrollTick()
    {
        var direction = (int)(_autoScrollTimer?.Tag ?? 0);
        if (direction == 0 || _pressAnchor is not { } anchor || _lastHit is null)
        {
            StopAutoScroll();
            return;
        }

        Offset = new Vector(Offset.X, Offset.Y + direction * AutoScrollRowsPerTick * RowHeight);

        // The pointer is stationary but the surface moved: the row under it changed (item space).
        var hit = HitTest(_lastPointer);
        (int Row, int Column)? target = hit is { } visual
            && RowProvider?.GetRowKind(visual.Row) == RowKind.Item
            && RowProvider.GetItemIndex(visual.Row) is { } itemRow
                ? (itemRow, visual.Column)
                : _lastHit;
        _lastHit = target!.Value;
        ExtendRubberBand(anchor, target.Value);
    }

    private void StopAutoScroll()
    {
        _autoScrollTimer?.Stop();
        _autoScrollTimer = null;
    }

    /// <summary>Re-stamps every realized row's (and, in cell unit, cell's) selection flag, plus the group markers.</summary>
    internal void RefreshSelectionVisuals()
    {
        var selection = Selection;
        if (selection is null)
        {
            return;
        }

        foreach (var row in _containers.Values)
        {
            ApplySelectionVisuals(row, selection);
        }

        // Group headers re-bind: it recomputes their three-state markers against the selection.
        if (RowProvider is not null)
        {
            foreach (var groupRow in _groupContainers.Values)
            {
                RowProvider.BindGroupRow(groupRow, groupRow.Index);
            }
        }
    }

    private void ApplySelectionVisuals(RowContainer row, SelectionModel selection)
    {
        if (SelectionUnit == SelectionUnit.Row)
        {
            row.IsSelected = !SelectionSuppressed && row.ItemIndex >= 0 && selection.IsRowSelected(row.ItemIndex);
            return;
        }

        row.IsSelected = false;
        var columns = Columns;
        if (columns is null)
        {
            return;
        }

        foreach (var cell in row.Cells)
        {
            cell.IsSelected = !SelectionSuppressed
                && row.ItemIndex >= 0
                && cell.Column is { } column
                && selection.IsCellSelected(row.ItemIndex, columns.IndexOf(column));
        }
    }

    /// <summary>Re-stamps the realized rows'/cells' current flag; suppressed together with the selection visuals.</summary>
    internal void RefreshCurrentVisuals()
    {
        var current = SelectionSuppressed ? null : Current;
        var columns = Columns;
        foreach (var row in _containers.Values)
        {
            var isCurrentRow = current is { } c && c.Row == row.Index;
            row.IsCurrent = isCurrentRow;
            var currentColumn = current is { Column: var col } && col >= 0 ? col : -1;
            foreach (var cell in row.Cells)
            {
                // A flattened detail row's cells are the configuration's own columns: the
                // current column (a columns-collection index) matches by field name, which is
                // exactly how the derived layout substituted the cells into the master slots.
                cell.IsCurrent = isCurrentRow
                    && currentColumn >= 0
                    && cell.Column is { } column
                    && (row.IsDetailItem
                        ? columns is not null
                          && currentColumn < columns.Count
                          && string.Equals(column.FieldName, columns[currentColumn].FieldName, StringComparison.OrdinalIgnoreCase)
                        : columns is not null
                          && columns.IndexOf(column) == currentColumn);
            }
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == RowProviderProperty)
        {
            _pinnedItem = null;   // a new view: nothing can be editing against it
            ReleaseAll(force: true);
            RebuildRowTops();
            InvalidateRows();
        }
        else if (change.Property == RowHeightProperty)
        {
            InvalidateRows();
        }
        else if (change.Property == CardLayoutProperty
            || change.Property == CardWidthProperty
            || change.Property == CardFieldHeightProperty
            || change.Property == CardTitleHeightProperty
            || change.Property == CardLabelWidthProperty
            || change.Property == CardHideEmptyCellsProperty
            || change.Property == CardTitleTemplateProperty)
        {
            // A geometry-affecting card change releases everything: containers flip between
            // card and table rendering, and the flow re-plans from scratch.
            InvalidateRows();
        }
        else if (change.Property == OffsetProperty)
        {
            InvalidateMeasure();
            RaiseScrollInvalidated(EventArgs.Empty);   // the ScrollViewer follows externally driven offsets
        }
    }

    private static Vector CoerceOffset(AvaloniaObject sender, Vector value)
    {
        var presenter = (RowsPresenter)sender;
        var extent = presenter.Extent;
        return new Vector(
            Math.Clamp(value.X, 0, Math.Max(0, extent.Width - presenter._viewport.Width)),
            Math.Clamp(value.Y, 0, Math.Max(0, extent.Height - presenter._viewport.Height)));
    }

    protected override void OnScrollMetricsChanged() => RaiseScrollInvalidated(EventArgs.Empty);

    protected override void OnColumnPresentationChanged(AvaloniaPropertyChangedEventArgs e)
    {
        // The template and the text presentation properties all flow through the column's
        // effective template, which is rebuilt on presentation changes; refreshing re-applies
        // the new instance to the realized cells.
        if (e.Property == Column.CellTemplateProperty
            || e.Property == Column.TextAlignmentProperty
            || e.Property == Column.TextTrimmingProperty
            || e.Property == Column.TextWrappingProperty)
        {
            RefreshCellTemplates();
        }
        else if (e.Property == Column.CellEditorProperty
            || e.Property == Column.CellEditorSelectorProperty
            || e.Property == Column.CellEditorDisplayConditionsProperty
            || e.Property == Column.ReadOnlyProperty)
        {
            EditSurfaceChanged?.Invoke();
        }
    }

    /// <summary>A column's editing surface (editor, selector, display conditions, read-only gate) changed: the grid re-stamps cell states.</summary>
    internal event Action? EditSurfaceChanged;

    /// <summary>Applies a changed <see cref="Column.CellTemplate"/> to the already realized cells; a cell showing its editor keeps it.</summary>
    private void RefreshCellTemplates()
    {
        foreach (var row in _containers.Values)
        {
            foreach (var cell in row.Cells)
            {
                if (cell.IsEditing || cell.IsEditorDisplayed)
                {
                    continue;
                }

                if (cell.Column is { } column && !ReferenceEquals(cell.ContentTemplate, column.EffectiveCellTemplate))
                {
                    cell.ApplyPresentation();
                }
            }
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var provider = RowProvider;
        var rowHeight = RowHeight;

        if (provider is null || provider.Count == 0 || !double.IsFinite(rowHeight) || rowHeight <= 0)
        {
            ReleaseAll(force: true);
            _slots = EmptySlots;
            _visibleIndexes = Array.Empty<int>();
            _fixedCount = 0;
            _fixedWidth = 0;
            _columnsWidth = 0;
            return default;
        }

        // The effective viewport is authoritative once known; before the first layout pass (or in
        // a manual measure) the available size stands in for it. An infinite height means a
        // ScrollViewer is measuring us for scrolling — the effective viewport arrives with the
        // first layout pass and realizes the rows then.
        var viewportHeight = _viewport.Height > 0 ? _viewport.Height : availableSize.Height;
        if (!double.IsFinite(viewportHeight))
        {
            viewportHeight = 0;
        }

        var viewportWidth = _viewport.Width > 0 ? _viewport.Width : availableSize.Width;
        if (!double.IsFinite(viewportWidth))
        {
            viewportWidth = 0;
        }

        var slots = Columns is not null
            ? ColumnLayout.Measure(Columns, viewportWidth)
            : EmptySlots;
        var slotsChanged = !ReferenceEquals(slots, _slots);
        _slots = slots;
        _fixedCount = Math.Clamp(FixedColumnCount, 0, _slots.Count);
        _fixedWidth = ColumnLayout.FixedWidth(_slots, _fixedCount);
        _visibleIndexes = ColumnLayout.GetVisibleIndexes(_slots, _fixedCount, Offset.X, viewportWidth);
        _columnsWidth = ColumnLayout.TotalWidth(_slots);

        // Flattened detail rows derive their per-configuration layouts from this pass's master
        // layout; the provider re-derives per pass (the slot list is re-allocated every pass).
        provider.UpdateColumnLayout(_slots, _visibleIndexes, _fixedCount, _fixedWidth, _columnsWidth);

        if (IsCardLayout)
        {
            // Card mode: the slot layout still exists (it orders the fields), but the geometry
            // is the card flow — bands of wrapped cards, planned as a variable-height window.
            RebuildCardGeometry(viewportWidth, provider);
            var (firstBand, bandCount) = ViewportPlanner.ComputeVariableWindow(Offset.Y, viewportHeight, _cardBandTops);
            var firstSlot = _cardBands.Count > 0 ? _cardBands[firstBand].FirstSlot : 0;
            var slotCount = 0;
            for (var b = firstBand; b < firstBand + bandCount && b < _cardBands.Count; b++)
            {
                slotCount += _cardBands[b].SlotCount;
            }

            ExecutePlan(provider, firstSlot, slotCount, rowHeight, slotsChanged);
            return new Size(
                _cardExtentWidth,
                _cardBands.Count > 0 ? _cardBandTops[Math.Min(firstBand + bandCount, _cardBands.Count)] - _cardBandTops[firstBand] : 0);
        }

        var (first, count) = _rowTops is null
            ? ViewportPlanner.ComputeWindow(Offset.Y, viewportHeight, rowHeight, provider.Count)
            : ViewportPlanner.ComputeVariableWindow(Offset.Y, viewportHeight, _rowTops);
        ExecutePlan(provider, first, count, rowHeight, slotsChanged);

        return new Size(_columnsWidth, RowTop(first + count) - RowTop(first));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        foreach (var child in Children)
        {
            var index = child switch
            {
                RowContainer row => row.Index,
                GroupRowContainer groupRow => groupRow.Index,
                DetailBandContainer band => band.Index,
                _ => -1,
            };

            if (index >= 0)
            {
                if (IsCardLayout)
                {
                    // Cards arrange at their flow position; full-width rows (groups, insertion,
                    // detail bands) span their band.
                    var rect = CardRectOf(index);
                    child.Arrange(new Rect(rect.X, rect.Y, rect.IsCard ? rect.Width : _cardExtentWidth, rect.Height));
                    continue;
                }

                child.Arrange(new Rect(0, RowTop(index), _columnsWidth, RowHeightAt(index)));
            }
        }

        return finalSize;
    }

    private void ExecutePlan(IRowProvider provider, int first, int count, double rowHeight, bool slotsChanged)
    {
        var slots = _slots;

        // The plan is keyed by the slots actually realized — the window plus the pinned (editing)
        // row wherever it is — so a pinned row is kept or released, never realized twice.
        _realizedIndexes.Clear();
        foreach (var index in _containers.Keys)
        {
            _realizedIndexes.Add(index);
        }

        foreach (var index in _groupContainers.Keys)
        {
            _realizedIndexes.Add(index);
        }

        foreach (var index in _detailContainers.Keys)
        {
            _realizedIndexes.Add(index);
        }

        var plan = ViewportPlanner.Plan(_realizedIndexes, first, count, provider.Count);

        foreach (var index in plan.Release)
        {
            if (_containers.TryGetValue(index, out var container))
            {
                if (IsPinned(container))
                {
                    continue;   // stays realized with its editor until the edit ends
                }

                _containers.Remove(index);
                container.ReleaseCells(_cellPools);
                Children.Remove(container);
                ResetRow(container);
                _pool.Push(container);
            }
            else if (_groupContainers.Remove(index, out var groupContainer))
            {
                Children.Remove(groupContainer);
                groupContainer.Reset();
                _groupPool.Push(groupContainer);
            }
            else if (_detailContainers.Remove(index, out var band))
            {
                // Only the shell detaches: the nested grid lives in the grid's cache and is
                // re-hosted when the band realizes again.
                Children.Remove(band);
                band.Reset();
                _detailPool.Push(band);
            }
        }

        foreach (var index in plan.Realize)
        {
            if (provider.GetRowKind(index) == RowKind.InsertionRow)
            {
                // The insertion row: a blank, item-less RowContainer. Its cells come out of the
                // pool Reset (or fresh), so there is nothing to bind — the chrome (:insertion,
                // the selector star) is the container's own.
                if (!_pool.TryPop(out var container))
                {
                    container = new RowContainer();
                    HookRowPointer(container);
                }

                container.Index = index;
                container.ItemIndex = -1;
                container.SelectorWidth = RowSelectorWidth;
                container.Item = null;
                container.IsInsertionRow = true;
                container.Kind = RowKind.InsertionRow;
                container.UpdateCells(slots, _visibleIndexes, _fixedCount, _fixedWidth, Offset.X, _cellPools);

                _containers[index] = container;
                Children.Add(container);
                container.InvalidateMeasure();
                container.Measure(new Size(IsCardLayout ? _cardExtentWidth : _columnsWidth, rowHeight));
            }
            else if (provider.GetRowKind(index) is RowKind.Item or RowKind.DetailItem)
            {
                if (!_pool.TryPop(out var container))
                {
                    container = new RowContainer();
                    HookRowPointer(container);
                }

                var layout = provider.GetRowLayout(index);   // flattened detail rows carry their configuration's derived layout
                container.Index = index;
                container.ItemIndex = provider.GetItemIndex(index) ?? -1;
                container.SelectorWidth = RowSelectorWidth;
                container.Item = provider.GetItem(index);
                container.Kind = provider.GetRowKind(index);
                container.IsDetailItem = container.Kind == RowKind.DetailItem;

                double measureWidth;
                double measureHeight;
                if (IsCardLayout)
                {
                    // A card shows every field: no windowing, no fixed region, no selector pane.
                    // Its size comes from the flow layout (per-item overrides included).
                    container.IsCard = true;
                    container.SelectorWidth = 0;
                    container.CardTitleTemplate = CardTitleTemplate;
                    container.CardLabelWidth = CardLabelWidth;
                    container.CardTitleHeight = CardTitleHeight;
                    container.CardFieldHeight = CardFieldHeight;
                    container.CardResizable = CardLayout == CardViewMode.CompactCard;
                    container.UpdateCardCells(slots, _cellPools);
                    provider.BindItemRow(container, index);
                    container.ApplyCardFields(CardHideEmptyCells);
                    var rect = CardRectOf(index);
                    measureWidth = rect.Width;
                    measureHeight = rect.Height;
                }
                else
                {
                    container.UpdateCells(
                        layout?.Slots ?? slots,
                        layout?.VisibleIndexes ?? _visibleIndexes,
                        layout?.FixedCount ?? _fixedCount,
                        layout?.FixedWidth ?? _fixedWidth,
                        Offset.X, _cellPools);
                    provider.BindItemRow(container, index);
                    measureWidth = layout?.ColumnsWidth ?? _columnsWidth;
                    measureHeight = rowHeight;
                }

                // Attach before measuring: measuring a detached control applies styling with no
                // style parent and marks it done, so the theme would never reach the row.
                _containers[index] = container;
                Children.Add(container);
                container.InvalidateMeasure();
                container.Measure(new Size(measureWidth, measureHeight));
            }
            else if (provider.GetRowKind(index) == RowKind.DetailBand)
            {
                var band = _detailPool.TryPop(out var pooled) ? pooled : new DetailBandContainer();
                band.Index = index;
                provider.BindDetailRow(band, index);

                _detailContainers[index] = band;
                Children.Add(band);
                band.InvalidateMeasure();
                band.Measure(new Size(IsCardLayout ? _cardExtentWidth : _columnsWidth, RowHeightAt(index)));
            }
            else
            {
                var container = _groupPool.TryPop(out var pooled) ? pooled : new GroupRowContainer();
                container.Index = index;
                provider.BindGroupRow(container, index);

                _groupContainers[index] = container;
                Children.Add(container);
                container.InvalidateMeasure();
                container.Measure(new Size(IsCardLayout ? _cardExtentWidth : _columnsWidth, rowHeight));
            }
        }

        // Kept rows re-plan their cells: a horizontal scroll changes the visible column set of
        // every row (and the scroll region positions), and the provider rebinds only rows whose
        // cells actually changed. When the slot layout itself moved (a reorder, width edit or
        // fixed-count change), kept rows re-measure so their cells re-arrange even though no
        // cell was added or released.
        foreach (var index in plan.Keep)
        {
            var keptKind = provider.GetRowKind(index);
            if (keptKind == RowKind.DetailBand)
            {
                if (_detailContainers.TryGetValue(index, out var keptBand))
                {
                    provider.BindDetailRow(keptBand, index);
                    keptBand.InvalidateMeasure();
                    keptBand.Measure(new Size(_columnsWidth, RowHeightAt(index)));
                }
                else if (_containers.Remove(index, out var flippedToBand))
                {
                    // The index now belongs to a band but a data row was kept under it:
                    // release the row and realize the band fresh.
                    flippedToBand.ReleaseCells(_cellPools);
                    Children.Remove(flippedToBand);
                    ResetRow(flippedToBand);
                    _pool.Push(flippedToBand);
                    if (_detailPool.TryPop(out var freshBand))
                    {
                        freshBand.Index = index;
                        provider.BindDetailRow(freshBand, index);
                        _detailContainers[index] = freshBand;
                        Children.Add(freshBand);
                        freshBand.InvalidateMeasure();
                        freshBand.Measure(new Size(_columnsWidth, RowHeightAt(index)));
                    }
                }

                continue;
            }

            if (_detailContainers.Remove(index, out var bandReleased))
            {
                // The index flipped from a band back to a data row: the shell releases.
                Children.Remove(bandReleased);
                bandReleased.Reset();
                _detailPool.Push(bandReleased);
            }

            if (_containers.TryGetValue(index, out var container))
            {
                // A row's kind can change under its index: the ghost becomes the pending item's
                // row when the insertion edit begins (AddNew lands the item in the same visual
                // slot) and flips back when it ends — and a test that silently mutates a
                // provider can flip Item ↔ DetailItem. Rebuild the cells from scratch — fresh
                // cells are blank, and an item row is (re)bound below.
                var kindChanged = container.Kind != keptKind;
                if (kindChanged)
                {
                    container.Kind = keptKind;
                    container.IsInsertionRow = keptKind == RowKind.InsertionRow;
                    container.IsDetailItem = keptKind == RowKind.DetailItem;
                    container.Item = provider.GetItem(index);
                    container.ItemIndex = provider.GetItemIndex(index) ?? -1;
                    container.ReleaseCells(_cellPools);
                }

                var layout = keptKind == RowKind.Item || keptKind == RowKind.DetailItem ? provider.GetRowLayout(index) : null;
                bool changed;
                double measureWidth;
                double measureHeight;
                if (IsCardLayout && (keptKind == RowKind.Item || keptKind == RowKind.DetailItem))
                {
                    container.CardTitleTemplate = CardTitleTemplate;
                    container.CardLabelWidth = CardLabelWidth;
                    container.CardTitleHeight = CardTitleHeight;
                    container.CardFieldHeight = CardFieldHeight;
                    container.CardResizable = CardLayout == CardViewMode.CompactCard;
                    changed = container.UpdateCardCells(slots, _cellPools) || kindChanged;
                    if (changed)
                    {
                        container.ItemIndex = provider.GetItemIndex(index) ?? -1;
                        provider.BindItemRow(container, index);
                        container.ApplyCardFields(CardHideEmptyCells);
                    }

                    // The card's size (per-item overrides included) can change under it on every
                    // geometry rebuild: kept cards re-measure unconditionally.
                    var rect = CardRectOf(index);
                    measureWidth = rect.Width;
                    measureHeight = rect.Height;
                    container.InvalidateMeasure();
                }
                else
                {
                    changed = container.UpdateCells(
                        layout?.Slots ?? slots,
                        layout?.VisibleIndexes ?? _visibleIndexes,
                        layout?.FixedCount ?? _fixedCount,
                        layout?.FixedWidth ?? _fixedWidth,
                        Offset.X, _cellPools) || kindChanged;
                    if (changed)
                    {
                        if (keptKind != RowKind.InsertionRow)
                        {
                            container.ItemIndex = provider.GetItemIndex(index) ?? -1;
                            provider.BindItemRow(container, index);
                        }
                    }

                    measureWidth = layout?.ColumnsWidth ?? _columnsWidth;
                    measureHeight = rowHeight;
                }

                if (changed || slotsChanged || layout is not null || IsCardLayout)
                {
                    // Invalidate first: a row whose layout inputs moved must re-measure and mark
                    // its arrange dirty, or the next arrange pass skips the identical rect and
                    // the cells keep their old positions.
                    container.InvalidateMeasure();
                    container.Measure(new Size(measureWidth, measureHeight));
                }
            }
            else if (_groupContainers.TryGetValue(index, out var groupContainer))
            {
                // The expansion state or the selection marker may have changed under the row.
                provider.BindGroupRow(groupContainer, index);
            }
        }

        FirstIndex = first;

        // Fresh containers start without state; stamp the selection and currency on whatever is realized.
        RefreshSelectionVisuals();
        RefreshCurrentVisuals();
        RowsRealized?.Invoke();
    }

    private void HookRowPointer(RowContainer container)
    {
        container.PointerEntered += (_, _) => RowPointerChanged?.Invoke(container, true);
        container.PointerExited += (_, _) => RowPointerChanged?.Invoke(container, false);
        container.CellPointerChanged += (cell, entered) => CellPointerChanged?.Invoke(cell, entered);
        container.CardResized += OnCardResized;
    }

    private void OnCardResized(object item, double width, double height) =>
        CardSizeChanged?.Invoke(item, width, height);

    /// <summary>
    /// Releases every container — except, unless <paramref name="force"/>, the pinned (editing)
    /// row, which stays realized with its editor. The provider change and the empty-view paths
    /// force: nothing can be editing against a view that is gone.
    /// </summary>
    private void ReleaseAll(bool force = false)
    {
        var pinned = force ? null : FindPinned();
        foreach (var container in _containers.Values)
        {
            if (ReferenceEquals(container, pinned))
            {
                continue;
            }

            container.ReleaseCells(_cellPools);
            ResetRow(container);
            _pool.Push(container);
        }

        foreach (var groupContainer in _groupContainers.Values)
        {
            groupContainer.Reset();
            _groupPool.Push(groupContainer);
        }

        _containers.Clear();
        _groupContainers.Clear();
        foreach (var band in _detailContainers.Values)
        {
            band.Reset();
            _detailPool.Push(band);
        }

        _detailContainers.Clear();
        Children.Clear();
        FirstIndex = 0;

        if (pinned is { } keep)
        {
            _containers[keep.Index] = keep;
            Children.Add(keep);
        }
    }

    private static void ResetRow(RowContainer container)
    {
        container.Item = null;
        container.Index = -1;
        container.ItemIndex = -1;
        container.IsSelected = false;
        container.IsCurrent = false;
        container.IsEditing = false;   // RefreshCellStates re-stamps item rows; a null-item row would keep a stale :editing
        container.IsInsertionRow = false;
        container.Kind = RowKind.Item;   // the realize branch re-stamps; never carried into the pool
        container.IsDetailItem = false;
        container.DetailIndent = 0d;
        container.HasValidationError = false;   // same story: re-stamped on realize, never carried into the pool
        container.IsValidationErrorRestrictive = false;
        container.ValidationError = null;
        container.IsCard = false;   // card state re-stamps at realize; never carried into the pool
        container.CardTitleTemplate = null;
        container.CardResizable = false;
        container.CardResized = null;
        container.CurrentCardSize = default;
    }

    private void OnEffectiveViewportChanged(object? sender, EffectiveViewportChangedEventArgs e)
    {
        if (e.EffectiveViewport.Size != _viewport)
        {
            _viewport = e.EffectiveViewport.Size;
            InvalidateMeasure();
            RaiseScrollInvalidated(EventArgs.Empty);   // the bars re-evaluate: the scrollable viewport moved
        }
    }

    private int RowCount => RowProvider?.Count ?? 0;

    // ---- Logical scrolling -------------------------------------------------------------------

    public Size Extent => new(IsCardLayout ? _cardExtentWidth : _columnsWidth, TotalHeight);

    public Size Viewport => _viewport;

    public bool CanHorizontallyScroll { get; set; }

    public bool CanVerticallyScroll { get; set; } = true;

    public bool IsLogicalScrollEnabled => true;

    /// <summary>
    /// One row horizontally, three rows per wheel notch vertically — the ScrollViewer drives
    /// the wheel over the rows surface from this size (the grid's own wheel handler only serves
    /// the fixed surfaces outside the viewer).
    /// </summary>
    public Size ScrollSize => new(1, RowHeight * 3);

    public Size PageScrollSize => new(_viewport.Width, _viewport.Height);

    public event EventHandler? ScrollInvalidated;

    public void RaiseScrollInvalidated(EventArgs e) => ScrollInvalidated?.Invoke(this, e);

    /// <summary>
    /// Scrolls a row (and optionally a column, a columns-collection index) into the viewport;
    /// the fixed region is always visible, so only scroll-region columns move the offset.
    /// A no-op when the surface has no viewport yet.
    /// </summary>
    internal void BringIntoView(int rowIndex, int? columnIndex)
    {
        if (_viewport.Height <= 0 || TotalHeight <= 0 || RowCount == 0)
        {
            return;
        }

        rowIndex = Math.Clamp(rowIndex, 0, RowCount - 1);
        var x = Offset.X;
        var y = Offset.Y;
        var top = RowTop(rowIndex);
        var bottom = top + RowHeightAt(rowIndex);
        if (top < y)
        {
            y = top;
        }
        else if (bottom > y + _viewport.Height)
        {
            y = bottom - _viewport.Height;
        }

        if (columnIndex is { } column && _viewport.Width > 0 && !IsCardLayout)
        {
            var slotIndex = SlotIndexOfColumn(column);
            if (slotIndex >= _fixedCount)
            {
                var slot = _slots[slotIndex];
                var windowStart = x;
                var windowEnd = x + Math.Max(0, _viewport.Width - _fixedWidth);
                if (slot.X < windowStart)
                {
                    x = slot.X;
                }
                else if (slot.X + slot.Width > windowEnd)
                {
                    x = slot.X + slot.Width - (windowEnd - windowStart);
                }
            }
        }

        if (x != Offset.X || y != Offset.Y)
        {
            Offset = new Vector(x, y);   // the coercion clamps both axes
        }
    }

    /// <summary>The slot index of the column at <paramref name="columnIndex"/> (columns-collection position), or -1.</summary>
    private int SlotIndexOfColumn(int columnIndex)
    {
        if (Columns is null || columnIndex < 0 || columnIndex >= Columns.Count)
        {
            return -1;
        }

        var column = Columns[columnIndex];
        for (var i = 0; i < _slots.Count; i++)
        {
            if (ReferenceEquals(_slots[i].Column, column))
            {
                return i;
            }
        }

        return -1;
    }

    public bool BringIntoView(Control target, Rect targetRect)
    {
        if (_viewport.Height <= 0 || TotalHeight <= 0)
        {
            return false;
        }

        var origin = target.TranslatePoint(targetRect.TopLeft, this);
        if (origin is not { } topLeft)
        {
            return false;
        }

        var rect = new Rect(topLeft, targetRect.Size);
        var visibleTop = Offset.Y;
        var visibleBottom = Offset.Y + _viewport.Height;

        if (rect.Y >= visibleTop && rect.Bottom <= visibleBottom)
        {
            return false;
        }

        Offset = new Vector(Offset.X, rect.Y < visibleTop ? rect.Y : rect.Bottom - _viewport.Height);
        return true;
    }

    public Control? GetControlInDirection(NavigationDirection direction, Control? from)
    {
        if (from is not RowContainer row || row.Index < 0 || RowHeight <= 0)
        {
            return null;
        }

        var index = direction switch
        {
            NavigationDirection.Up => row.Index - 1,
            NavigationDirection.Down => row.Index + 1,
            NavigationDirection.PageUp => row.Index - (int)(_viewport.Height / RowHeight),
            NavigationDirection.PageDown => row.Index + (int)(_viewport.Height / RowHeight),
            _ => -1,   // horizontal movement belongs to the cells
        };

        return index >= 0 && index < RowCount && _containers.TryGetValue(index, out var container)
            ? container
            : null;
    }
}
