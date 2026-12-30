using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using KeplerGrid;
using KeplerGrid.Data;

namespace KeplerGrid.Controls;

/// <summary>
/// The fixed-header filter row: one editor cell per visible column, laid out by the same
/// <see cref="ColumnLayout"/> as the cells and headers, and following the rows' horizontal
/// offset — the grid keeps <see cref="Offset"/> in sync. Typing parses through the M3
/// mini-expression parser (a bare value means the property's
/// <see cref="ItemProperty.DefaultFilterOperator"/>, text criteria match the display text, so a
/// foreign key filters through its display values) and applies to the view per
/// <see cref="ApplyFilterDelay"/>: a positive delay debounces the apply, zero applies on every
/// keystroke, a negative one applies when the editor loses focus (Enter always applies
/// immediately). An unparsable expression keeps the previous criterion active and flags the
/// cell. Text state is kept per column in the row, so cells can recycle without losing what
/// was typed; a programmatic criterion seeds the editor when its cell realizes. The trailing
/// ✕ clears every column's filter.
/// </summary>
public class FilterRowPresenter : ColumnLayoutPanel
{
    public static readonly StyledProperty<Vector> OffsetProperty =
        AvaloniaProperty.Register<FilterRowPresenter, Vector>(nameof(Offset));

    public static readonly StyledProperty<DataGridCollectionView?> ViewProperty =
        AvaloniaProperty.Register<FilterRowPresenter, DataGridCollectionView?>(nameof(View));

    public static readonly StyledProperty<int> ApplyFilterDelayProperty =
        AvaloniaProperty.Register<FilterRowPresenter, int>(nameof(ApplyFilterDelay), defaultValue: 700);

    public static readonly StyledProperty<double> FilterRowHeightProperty =
        AvaloniaProperty.Register<FilterRowPresenter, double>(nameof(FilterRowHeight), defaultValue: 26);

    /// <summary>The grid lines, inherited from the grid; the row paints a right line per cell.</summary>
    public static readonly StyledProperty<IBrush?> GridLinesBrushProperty = KeplerGrid.GridLinesBrushProperty.AddOwner<FilterRowPresenter>();

    /// <summary>The grid lines, inherited from the grid.</summary>
    public IBrush? GridLinesBrush
    {
        get => GetValue(GridLinesBrushProperty);
        set => SetValue(GridLinesBrushProperty, value);
    }

    /// <summary>Paints the row's cell lines over the cells.</summary>
    private readonly ChromeLayer _lines;

    private IReadOnlyList<ColumnSlot> _slots = EmptySlots;
    private int _fixedCount;
    private double _fixedWidth;
    private double _columnsWidth;
    private readonly Dictionary<Column, FilterCell> _cells = new();
    private readonly Stack<FilterCell> _pool = new();
    private readonly Dictionary<Column, string> _texts = new();
    private readonly Button _clearAll = CreateClearAll();
    private DispatcherTimer? _timer;
    private bool _applyPending;

    public FilterRowPresenter()
    {
        _fixedCells.ClipToBounds = true;
        _scrollCells.ClipToBounds = true;
        _lines = new ChromeLayer(PaintLines);

        Children.Add(_fixedCells);
        Children.Add(_scrollCells);
        Children.Add(_lines);
        Children.Add(_clearAll);

        _clearAll.Click += (_, _) => ClearAll();
    }

    /// <summary>Paints a right line per realized filter cell, like the rows below it.</summary>
    private void PaintLines(DrawingContext context)
    {
        if (GridLinesBrush is not { } lines || Bounds.Height <= 0)
        {
            return;
        }

        foreach (var cell in _fixedCells.Children.OfType<FilterCell>())
        {
            GridChrome.PaintVerticalLine(context, lines, cell.RegionX + cell.RegionWidth - 1, Bounds.Height);
        }

        foreach (var cell in _scrollCells.Children.OfType<FilterCell>())
        {
            var x = _fixedWidth + cell.RegionX + cell.RegionWidth - 1;
            if (x >= _fixedWidth - 1 && x < Bounds.Width)
            {
                GridChrome.PaintVerticalLine(context, lines, x, Bounds.Height);
            }
        }
    }

    /// <summary>A region of the row that arranges its cells at their region positions.</summary>
    private sealed class FilterRegionPanel : Panel
    {
        protected override Size MeasureOverride(Size availableSize)
        {
            var width = 0d;
            var height = 0d;
            foreach (FilterCell cell in Children)
            {
                cell.Measure(availableSize);
                width = Math.Max(width, cell.RegionX + cell.RegionWidth);
                height = Math.Max(height, cell.DesiredSize.Height);
            }

            return new Size(width, height);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            foreach (FilterCell cell in Children)
            {
                cell.Arrange(new Rect(cell.RegionX, 0, cell.RegionWidth, finalSize.Height));
            }

            return finalSize;
        }
    }

    private readonly FilterRegionPanel _fixedCells = new();
    private readonly FilterRegionPanel _scrollCells = new();

    /// <summary>The scroll offset; only the X component is used — the row never scrolls vertically.</summary>
    public Vector Offset
    {
        get => GetValue(OffsetProperty);
        set => SetValue(OffsetProperty, value);
    }

    /// <summary>
    /// The collection view the expressions apply to; set by the grid. The row reads each
    /// column's item property (data type, default operator, gates) and writes its criterion.
    /// </summary>
    public DataGridCollectionView? View
    {
        get => GetValue(ViewProperty);
        set => SetValue(ViewProperty, value);
    }

    /// <summary>
    /// The auto-apply delay in milliseconds: positive debounces, zero applies on every
    /// keystroke, negative applies when the editor loses focus.
    /// </summary>
    public int ApplyFilterDelay
    {
        get => GetValue(ApplyFilterDelayProperty);
        set => SetValue(ApplyFilterDelayProperty, value);
    }

    /// <summary>The height of the filter row.</summary>
    public double FilterRowHeight
    {
        get => GetValue(FilterRowHeightProperty);
        set => SetValue(FilterRowHeightProperty, value);
    }

    /// <summary>The currently realized filter cells.</summary>
    public IReadOnlyCollection<FilterCell> RealizedCells => _cells.Values;

    private static Button CreateClearAll() => new()
    {
        Content = "✕",
        Width = 20,
        // Same as the per-cell clear: collapse the Fluent chrome or it clips the glyph.
        MinWidth = 0,
        MinHeight = 0,
        Padding = new Thickness(0),
        HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center,
        VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Center,
        BorderThickness = new Thickness(0),
        Background = Brushes.Transparent,
        IsVisible = false,
        ZIndex = int.MaxValue,
        Classes = { "kg-clear", "kg-filter-clear-all" },
    };

    /// <summary><see langword="true"/> when any column's filter text is set.</summary>
    public bool HasFilterTexts => _texts.Values.Any(t => t.Length > 0);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == FilterRowHeightProperty || change.Property == OffsetProperty)
        {
            InvalidateMeasure();
        }
        else if (change.Property == GridLinesBrushProperty)
        {
            _lines.InvalidateVisual();
        }
        else if (change.Property == ApplyFilterDelayProperty)
        {
            StopTimer();
        }
        else if (change.Property == ViewProperty)
        {
            // A new view means new criteria to seed the editors from.
            InvalidateMeasure();
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var rowHeight = FilterRowHeight;
        if (!double.IsFinite(rowHeight) || rowHeight < 0)
        {
            rowHeight = 0;
        }

        var viewportWidth = double.IsFinite(availableSize.Width) ? availableSize.Width : 0;

        _slots = Columns is not null
            ? ColumnLayout.Measure(Columns, viewportWidth)
            : EmptySlots;
        _fixedCount = Math.Clamp(FixedColumnCount, 0, _slots.Count);
        _fixedWidth = ColumnLayout.FixedWidth(_slots, _fixedCount);
        _columnsWidth = ColumnLayout.TotalWidth(_slots);

        ReconcileCells(viewportWidth);

        foreach (var cell in _cells.Values)
        {
            cell.Measure(new Size(_columnsWidth, rowHeight));
        }

        _fixedCells.Measure(new Size(_fixedWidth, rowHeight));
        _scrollCells.Measure(new Size(_columnsWidth, rowHeight));
        _lines.Measure(default);
        _lines.InvalidateVisual();   // the cell lines follow the cells
        _clearAll.Measure(new Size(20, rowHeight));

        return new Size(_columnsWidth, rowHeight);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        _fixedCells.Arrange(new Rect(0, 0, _fixedWidth, finalSize.Height));
        _scrollCells.Arrange(new Rect(_fixedWidth, 0, Math.Max(0, finalSize.Width - _fixedWidth), finalSize.Height));
        _lines.Arrange(new Rect(finalSize));

        if (_clearAll.IsVisible)
        {
            _clearAll.Arrange(new Rect(finalSize.Width - 22, 0, 20, finalSize.Height));
        }

        return finalSize;
    }

    /// <summary>
    /// Reconciles the realized cells with the columns visible on screen (fixed region plus
    /// scroll window), identified by column — the same rule the headers and cells follow.
    /// Columns without a filterable item property (gated, unbound or unknown field name) get
    /// no cell.
    /// </summary>
    private void ReconcileCells(double viewportWidth)
    {
        var visibleIndexes = ColumnLayout.GetVisibleIndexes(_slots, _fixedCount, Offset.X, viewportWidth);

        var visibleColumns = new HashSet<Column>();
        foreach (var index in visibleIndexes)
        {
            var column = _slots[index].Column;
            if (IsFilterable(column))
            {
                visibleColumns.Add(column);
            }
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
            UnhookCell(cell);
            ((Panel)cell.Parent!).Children.Remove(cell);
            cell.Reset();
            _pool.Push(cell);
        }

        foreach (var index in visibleIndexes)
        {
            var slot = _slots[index];
            var column = slot.Column;
            if (!visibleColumns.Contains(column))
            {
                continue;   // filtered out by the gates
            }

            var isFixed = index < _fixedCount;
            var home = isFixed ? _fixedCells : _scrollCells;

            if (!_cells.TryGetValue(column, out var cell))
            {
                cell = _pool.TryPop(out var pooled) ? pooled : new FilterCell();
                // The seed text goes in before the column binds, keeping the change silent.
                cell.Text = SeedText(column);
                cell.Bind(column);
                HookCell(cell);
                _cells[column] = cell;
                home.Children.Add(cell);
            }
            else if (!ReferenceEquals(cell.Parent, home))
            {
                // The fixed boundary moved over the column: it changes regions.
                ((Panel)cell.Parent!).Children.Remove(cell);
                home.Children.Add(cell);
            }

            cell.RegionX = isFixed ? slot.X : slot.X - _fixedWidth - Offset.X;
            cell.RegionWidth = slot.Width;
        }

        _clearAll.IsVisible = HasFilterTexts;

        // Same rule as the other surfaces: refreshed region coordinates need an
        // arrange-invalid panel, or the identical arrange rect skips the re-placement.
        _fixedCells.InvalidateMeasure();
        _scrollCells.InvalidateMeasure();
    }

    /// <summary>Whether the column offers a filter editor: the shared auto-filterability gate.</summary>
    private bool IsFilterable(Column column) => column.IsAutoFilterable(View);

    /// <summary>
    /// The text a freshly realized cell starts with: the row's kept text, else the active
    /// criterion's expression — with a foreign key's operands shown as the display value the
    /// cells show, which the parser resolves back to the key.
    /// </summary>
    private string SeedText(Column column)
    {
        if (_texts.TryGetValue(column, out var text))
        {
            return text;
        }

        var property = View?.ItemProperties[column.FieldName ?? string.Empty];
        return property?.FilterCriterion is { } criterion && criterion is not NotDisplayableCriterion
            ? criterion.ToExpression(null, property.GetForeignKeyDisplayText)
            : string.Empty;
    }

    private void HookCell(FilterCell cell)
    {
        cell.TextChanged += OnCellTextChanged;
        cell.EditorFocusLost += OnCellFocusLost;
        cell.ApplyRequested += OnCellApplyRequested;
        cell.ClearRequested += OnCellClearRequested;
    }

    private void UnhookCell(FilterCell cell)
    {
        cell.TextChanged -= OnCellTextChanged;
        cell.EditorFocusLost -= OnCellFocusLost;
        cell.ApplyRequested -= OnCellApplyRequested;
        cell.ClearRequested -= OnCellClearRequested;
    }

    private void OnCellTextChanged(object? sender, EventArgs e)
    {
        var cell = (FilterCell)sender!;
        if (cell.Column is { } column)
        {
            _texts[column] = cell.Text;
        }

        ScheduleApply();
    }

    private void OnCellFocusLost(object? sender, EventArgs e)
    {
        if (ApplyFilterDelay < 0)
        {
            ApplyNow();
        }
    }

    private void OnCellApplyRequested(object? sender, EventArgs e) => ApplyNow();

    private void OnCellClearRequested(object? sender, EventArgs e) => ApplyNow();

    /// <summary>Starts or retunes the apply timer per <see cref="ApplyFilterDelay"/>.</summary>
    private void ScheduleApply()
    {
        _clearAll.IsVisible = HasFilterTexts;
        var delay = ApplyFilterDelay;
        if (delay < 0)
        {
            return;   // applied on editor focus loss
        }

        if (delay == 0)
        {
            ApplyNow();
            return;
        }

        _applyPending = true;
        if (_timer is null)
        {
            _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(delay), DispatcherPriority.Background, (_, _) => OnTimerElapsed());
        }
        else
        {
            var interval = TimeSpan.FromMilliseconds(delay);
            if (_timer.Interval != interval)
            {
                _timer.Interval = interval;
            }
        }

        _timer.Stop();
        _timer.Start();
    }

    private void StopTimer()
    {
        _timer?.Stop();
        _timer = null;
    }

    /// <summary>The debounce timer's body: applies once, unless another apply already did the work.</summary>
    private void OnTimerElapsed()
    {
        StopTimer();
        if (_applyPending)
        {
            _applyPending = false;
            ApplyNow();
        }
    }

    /// <summary>Runs the debounce timer's body directly — the headless test harness does not pump timers, so tests flush it.</summary>
    internal void FlushPendingApply() => OnTimerElapsed();

    /// <summary>Parses every realized cell's text and applies the criteria to the view.</summary>
    public void ApplyNow()
    {
        StopTimer();
        _applyPending = false;
        foreach (var cell in _cells.Values)
        {
            ApplyCell(cell);
        }
    }

    /// <summary>Parses one cell's text against its column's item property and applies the criterion.</summary>
    private void ApplyCell(FilterCell cell)
    {
        var column = cell.Column;
        if (column?.FieldName is not { } fieldName || View is null)
        {
            return;
        }

        var property = View.ItemProperties[fieldName];
        if (property is null)
        {
            return;
        }

        var text = _texts.TryGetValue(column, out var kept) ? kept : cell.Text;
        if (string.IsNullOrWhiteSpace(text))
        {
            View.SetFilterCriterion(fieldName, null);
            cell.HasParseError = false;
            return;
        }

        // The property resolves a foreign key's display value typed after an operator to its key.
        if (FilterParser.TryParse(text, property.DataType, out var criterion, out _, property.DefaultFilterOperator, property.ResolveFilterOperand))
        {
            View.SetFilterCriterion(fieldName, criterion);
            cell.HasParseError = false;
        }
        else
        {
            // An unparsable expression keeps the previous criterion active; the cell flags it.
            cell.HasParseError = true;
        }
    }

    /// <summary>Clears every column's filter text and criterion.</summary>
    public void ClearAll()
    {
        StopTimer();
        _texts.Clear();

        if (View is not null)
        {
            foreach (var pair in _cells)
            {
                if (pair.Key.FieldName is { } fieldName)
                {
                    View.SetFilterCriterion(fieldName, null);
                }
            }
        }

        foreach (var cell in _cells.Values)
        {
            cell.Text = string.Empty;
            cell.HasParseError = false;
        }

        _clearAll.IsVisible = false;
    }
}
