using System.Linq;
using Avalonia;
using Avalonia.Controls;
using KeplerGrid.Data;

namespace KeplerGrid.Controls;

/// <summary>
/// The stat row: one <see cref="StatCell"/> per visible column that has a stat configuration
/// (or an auto-created count), laid out on the same slot plan as the headers and cells — fixed
/// columns stay put, the rest scrolls with the offset. The grid feeds the formatted values;
/// this surface places them.
/// </summary>
public class StatRowPresenter : ColumnLayoutPanel
{
    public static readonly StyledProperty<double> OffsetProperty =
        AvaloniaProperty.Register<StatRowPresenter, double>(nameof(OffsetX));

    public static readonly StyledProperty<double> RowHeightProperty =
        AvaloniaProperty.Register<StatRowPresenter, double>(nameof(RowHeight), defaultValue: 40);

    /// <summary>The stat configurations, keyed to columns through their item properties.</summary>
    public static readonly StyledProperty<System.Collections.Generic.IReadOnlyList<StatCellConfiguration>?> CellsProperty =
        AvaloniaProperty.Register<StatRowPresenter, System.Collections.Generic.IReadOnlyList<StatCellConfiguration>?>(nameof(Cells));

    /// <summary>Whether columns without a configuration get an auto-created count cell.</summary>
    public static readonly StyledProperty<bool> AutoCreateCellsProperty =
        AvaloniaProperty.Register<StatRowPresenter, bool>(nameof(AutoCreateCells));

    /// <summary>Provides the formatted value for a configuration; the grid computes and caches.</summary>
    public static readonly StyledProperty<System.Func<StatCellConfiguration, string>?> ValueTextProperty =
        AvaloniaProperty.Register<StatRowPresenter, System.Func<StatCellConfiguration, string>?>(nameof(ValueText));

    /// <summary>Provides the auto-created count cell's value per column; the grid computes and caches.</summary>
    public static readonly StyledProperty<System.Func<Column, string>?> AutoValueTextProperty =
        AvaloniaProperty.Register<StatRowPresenter, System.Func<Column, string>?>(nameof(AutoValueText));

    public double OffsetX
    {
        get => GetValue(OffsetProperty);
        set => SetValue(OffsetProperty, value);
    }

    public double RowHeight
    {
        get => GetValue(RowHeightProperty);
        set => SetValue(RowHeightProperty, value);
    }

    public System.Collections.Generic.IReadOnlyList<StatCellConfiguration>? Cells
    {
        get => GetValue(CellsProperty);
        set => SetValue(CellsProperty, value);
    }

    public bool AutoCreateCells
    {
        get => GetValue(AutoCreateCellsProperty);
        set => SetValue(AutoCreateCellsProperty, value);
    }

    public System.Func<StatCellConfiguration, string>? ValueText
    {
        get => GetValue(ValueTextProperty);
        set => SetValue(ValueTextProperty, value);
    }

    public System.Func<Column, string>? AutoValueText
    {
        get => GetValue(AutoValueTextProperty);
        set => SetValue(AutoValueTextProperty, value);
    }

    private IReadOnlyList<ColumnSlot> _slots = EmptySlots;
    private int _fixedCount;
    private double _columnsWidth;
    private readonly Dictionary<Column, StatCell> _cells = new();

    /// <summary>The realized stat cells, for tests and tooling.</summary>
    public IReadOnlyList<StatCell> RealizedCells => Children.OfType<StatCell>().ToList();

    protected override Size MeasureOverride(Size availableSize)
    {
        var height = RowHeight;
        var viewportWidth = double.IsFinite(availableSize.Width) ? availableSize.Width : 0;

        _slots = Columns is not null ? ColumnLayout.Measure(Columns, viewportWidth) : EmptySlots;
        _fixedCount = Math.Clamp(FixedColumnCount, 0, _slots.Count);
        _columnsWidth = ColumnLayout.TotalWidth(_slots);

        Reconcile(viewportWidth);
        foreach (var cell in _cells.Values)
        {
            cell.Measure(new Size(cell.RegionWidth, height));
        }

        return new Size(_columnsWidth, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        foreach (var cell in Children.OfType<StatCell>())
        {
            cell.Arrange(new Rect(cell.RegionX, 0, cell.RegionWidth, finalSize.Height));
        }

        return finalSize;
    }

    private void Reconcile(double viewportWidth)
    {
        var visibleIndexes = ColumnLayout.GetVisibleIndexes(_slots, _fixedCount, OffsetX, viewportWidth);
        var configurations = Cells ?? [];
        var fixedWidth = ColumnLayout.FixedWidth(_slots, _fixedCount);

        var wanted = new HashSet<Column>();
        foreach (var index in visibleIndexes)
        {
            var slot = _slots[index];
            var column = slot.Column;
            wanted.Add(column);

            if (!_cells.TryGetValue(column, out var cell))
            {
                cell = new StatCell();
                _cells[column] = cell;
                Children.Add(cell);
            }

            // The cell follows the configuration: explicit first, then the auto-created count.
            var configuration = configurations.FirstOrDefault(c => ReferenceEquals(c.Property, column.ItemProperty));
            var isAuto = false;
            if (configuration is null && AutoCreateCells && column.ItemProperty is { } property)
            {
                configuration = new StatCellConfiguration(property, Stats.Count());
                isAuto = true;
            }

            cell.IsVisible = configuration is not null;
            cell.Column = column;
            cell.Label = configuration?.EffectiveLabel;
            cell.LabelPlacement = configuration?.LabelPlacement ?? StatLabelPlacement.LabelAboveValue;
            cell.Value = configuration is null
                ? null
                : isAuto ? AutoValueText?.Invoke(column) : ValueText?.Invoke(configuration);

            cell.RegionX = index < _fixedCount ? slot.X : slot.X - fixedWidth - OffsetX;
            cell.RegionWidth = slot.Width;
            cell.IsHitTestVisible = false;
        }

        // Released: columns scrolled out or gone.
        foreach (var pair in _cells.Where(kv => !wanted.Contains(kv.Key)).ToList())
        {
            _cells.Remove(pair.Key);
            Children.Remove(pair.Value);
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == OffsetProperty || change.Property == CellsProperty
            || change.Property == AutoCreateCellsProperty || change.Property == ValueTextProperty
            || change.Property == AutoValueTextProperty)
        {
            InvalidateMeasure();
        }
    }

    protected override void OnColumnPresentationChanged(AvaloniaPropertyChangedEventArgs e)
    {
        // Layout-affecting column changes already invalidate measure; value-only refreshes
        // come through the grid's recompute.
    }
}
