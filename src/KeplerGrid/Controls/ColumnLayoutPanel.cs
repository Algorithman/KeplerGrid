using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using KeplerGrid;

namespace KeplerGrid.Controls;

/// <summary>
/// Base class for the panels laid out by the column layout: the rows surface and the header
/// strip. Owns the <see cref="Columns"/> property and the change watching that relays layout
/// out when columns are added, removed, reordered, resized or hidden; column property changes
/// that are not layout-affecting go to <see cref="OnColumnPresentationChanged"/> for the
/// subclasses to decide.
/// </summary>
public abstract class ColumnLayoutPanel : Panel
{
    public static readonly StyledProperty<ColumnCollection?> ColumnsProperty =
        AvaloniaProperty.Register<ColumnLayoutPanel, ColumnCollection?>(nameof(Columns));

    public static readonly StyledProperty<int> FixedColumnCountProperty =
        AvaloniaProperty.Register<ColumnLayoutPanel, int>(nameof(FixedColumnCount));

    /// <summary>The shared empty layout, so no panel allocates when there are no columns.</summary>
    protected static readonly IReadOnlyList<ColumnSlot> EmptySlots = Array.Empty<ColumnSlot>();

    private readonly HashSet<Column> _watchedColumns = new();

    protected ColumnLayoutPanel()
    {
        // No ClipToBounds here: the surfaces are translated by the scrollport (M11), and a
        // translated control would drag its own clip away. The template's viewport borders clip.
    }

    /// <summary>The columns defining this surface's layout, in display order.</summary>
    public ColumnCollection? Columns
    {
        get => GetValue(ColumnsProperty);
        set => SetValue(ColumnsProperty, value);
    }

    /// <summary>
    /// How many of the first visible columns are frozen on the left while the rest scroll
    /// horizontally. Clamped to the realized column count at layout time.
    /// </summary>
    public int FixedColumnCount
    {
        get => GetValue(FixedColumnCountProperty);
        set => SetValue(FixedColumnCountProperty, value);
    }

    private void OnColumnPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Column.WidthProperty
            || e.Property == Column.MinWidthProperty
            || e.Property == Column.MaxWidthProperty
            || e.Property == Column.VisibleProperty)
        {
            InvalidateMeasure();
            OnScrollMetricsChanged();
        }
        else
        {
            OnColumnPresentationChanged(e);
        }
    }

    private void OnColumnsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        switch (e.Action)
        {
            case NotifyCollectionChangedAction.Add:
                WatchColumns(e.NewItems);
                break;
            case NotifyCollectionChangedAction.Remove:
                UnwatchColumns(e.OldItems);
                break;
            case NotifyCollectionChangedAction.Replace:
                UnwatchColumns(e.OldItems);
                WatchColumns(e.NewItems);
                break;
            case NotifyCollectionChangedAction.Reset:
                UnwatchColumns();
                WatchColumns(Columns);
                break;
        }

        InvalidateMeasure();
        OnScrollMetricsChanged();
    }

    /// <summary>Raised when scroll metrics derived from the columns (the extent) may have changed.</summary>
    protected virtual void OnScrollMetricsChanged()
    {
    }

    /// <summary>Column property changes that do not affect layout; subclasses decide what they mean.</summary>
    protected virtual void OnColumnPresentationChanged(AvaloniaPropertyChangedEventArgs e)
    {
    }

    private void WatchColumns(IEnumerable? columns)
    {
        if (columns is null) return;
        foreach (var column in columns.OfType<Column>())
        {
            if (_watchedColumns.Add(column))
            {
                column.PropertyChanged += OnColumnPropertyChanged;
            }
        }
    }

    private void UnwatchColumns(IEnumerable? columns)
    {
        if (columns is null) return;
        foreach (var column in columns.OfType<Column>())
        {
            if (_watchedColumns.Remove(column))
            {
                column.PropertyChanged -= OnColumnPropertyChanged;
            }
        }
    }

    private void UnwatchColumns()
    {
        foreach (var column in _watchedColumns)
        {
            column.PropertyChanged -= OnColumnPropertyChanged;
        }

        _watchedColumns.Clear();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == ColumnsProperty)
        {
            if (change.OldValue is ColumnCollection oldColumns)
            {
                oldColumns.CollectionChanged -= OnColumnsChanged;
            }

            UnwatchColumns();

            if (change.NewValue is ColumnCollection newColumns)
            {
                newColumns.CollectionChanged += OnColumnsChanged;
                WatchColumns(newColumns);
            }

            InvalidateMeasure();
            OnScrollMetricsChanged();
        }
        else if (change.Property == FixedColumnCountProperty)
        {
            InvalidateMeasure();
        }
    }
}
