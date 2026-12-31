using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using KeplerGrid;

namespace KeplerGrid.Controls;

/// <summary>
/// The column manager row: a bar (shown when the grid's <c>ShowColumnManager</c> is on) that
/// opens the list of all columns in display order, hidden ones included. Clicking a row
/// toggles the column's visibility; dragging a row vertically reorders it (half-row rule:
/// the first half of a row drops before it, the second half after it). Sort and filter
/// buttons join the rows with their features (M12, M14).
/// </summary>
public class ColumnManagerPanel : ColumnLayoutPanel
{
    /// <summary>The height of the manager bar.</summary>
    public const double BarHeight = 22;

    /// <summary>The height of each listed column row.</summary>
    public const double RowHeight = 22;

    private const double DragThreshold = 4;
    private const double HiddenOpacity = 0.4;

    public static readonly StyledProperty<bool> IsOpenProperty =
        AvaloniaProperty.Register<ColumnManagerPanel, bool>(nameof(IsOpen));

    private readonly Border _bar;
    private readonly Dictionary<Column, Border> _rows = new();
    private readonly Stack<Border> _rowPool = new();
    private Border? _dragRow;
    private Column? _dragColumn;
    private Point _dragOrigin;
    private bool _dragging;
    private int _dropIndex;

    public ColumnManagerPanel()
    {
        // The manager is not translated by the scrollport, so it clips its own closed-list
        // overflow (rows stay realized below the bar while the list is collapsed).
        ClipToBounds = true;
        _bar = new Border
        {
            Background = Brushes.Transparent,
            Height = BarHeight,
            Classes = { "kg-manager-bar" },
            Child = new TextBlock
            {
                Text = "Columns",
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                Margin = new Thickness(4, 0),
                Classes = { "kg-manager-bar-text" },
            },
        };
        _bar.PointerPressed += OnBarPressed;
        Children.Add(_bar);
    }

    /// <summary>Whether the column list is expanded.</summary>
    public bool IsOpen
    {
        get => GetValue(IsOpenProperty);
        set => SetValue(IsOpenProperty, value);
    }

    /// <summary>The columns currently listed, in display order (hidden ones included).</summary>
    public IReadOnlyList<Column> ListedColumns { get; private set; } = Array.Empty<Column>();

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == IsOpenProperty)
        {
            InvalidateMeasure();
        }
    }

    protected override void OnColumnPresentationChanged(AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Column.TitleProperty && e.Sender is Column column && _rows.TryGetValue(column, out var row))
        {
            RowText(row).Text = column.EffectiveTitle;
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsFinite(availableSize.Width) ? availableSize.Width : 0;

        _bar.Measure(new Size(width, BarHeight));
        ReconcileRows();

        foreach (var row in _rows.Values)
        {
            row.Measure(new Size(width, RowHeight));
        }

        var rowCount = IsOpen ? _rows.Count : 0;
        return new Size(width, BarHeight + rowCount * RowHeight);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        _bar.Arrange(new Rect(0, 0, finalSize.Width, BarHeight));

        var columns = Columns;
        if (columns is not null)
        {
            for (var i = 0; i < columns.Count; i++)
            {
                if (_rows.TryGetValue(columns[i], out var row))
                {
                    row.Arrange(new Rect(0, BarHeight + i * RowHeight, finalSize.Width, RowHeight));
                }
            }
        }

        return finalSize;
    }

    /// <summary>
    /// Reconciles the listed rows with the columns by identity (columns come and go, and the
    /// collection reorders), refreshing each row's visibility opacity and title.
    /// </summary>
    private void ReconcileRows()
    {
        var columns = Columns;
        if (columns is null)
        {
            ReleaseAllRows();
            ListedColumns = Array.Empty<Column>();
            return;
        }

        List<Column> released = new();
        foreach (var pair in _rows)
        {
            if (!columns.Contains(pair.Key))
            {
                released.Add(pair.Key);
            }
        }

        foreach (var column in released)
        {
            var row = _rows[column];
            _rows.Remove(column);
            Children.Remove(row);
            ResetRow(row);
            _rowPool.Push(row);
        }

        foreach (var column in columns)
        {
            if (_rows.ContainsKey(column))
            {
                continue;
            }

            var row = _rowPool.TryPop(out var pooled) ? pooled : CreateRow();
            row.PointerPressed += OnRowPressed;
            row.PointerMoved += OnRowMoved;
            row.PointerReleased += OnRowReleased;
            row.PointerCaptureLost += OnRowCaptureLost;
            _rows[column] = row;
            Children.Add(row);
        }

        foreach (var column in columns)
        {
            var row = _rows[column];
            row.Tag = column;
            row.Opacity = column.Visible ? 1.0 : HiddenOpacity;
            RowText(row).Text = column.EffectiveTitle;
        }

        ListedColumns = columns.ToArray();
    }

    private static TextBlock RowText(Border row) => (TextBlock)row.Child!;

    private static Border CreateRow() => new()
    {
        Background = Brushes.Transparent,   // hit-testable: rows take clicks and drags
        Height = RowHeight,
        Classes = { "kg-manager-row" },
        Child = new TextBlock
        {
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            Margin = new Thickness(4, 0),
            Classes = { "kg-manager-row-text" },
        },
    };

    private static void ResetRow(Border row)
    {
        RowText(row).Text = null;
        row.Opacity = 1.0;
    }

    private void ReleaseAllRows()
    {
        foreach (var row in _rows.Values)
        {
            Children.Remove(row);
            ResetRow(row);
            _rowPool.Push(row);
        }

        _rows.Clear();
    }

    // ---- Bar and row interactions -------------------------------------------------------------

    private void OnBarPressed(object? sender, PointerPressedEventArgs e)
    {
        IsOpen = !IsOpen;
        e.Handled = true;
    }

    private void OnRowPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_dragRow is not null || _dragColumn is not null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (sender is not Border row || (row.Tag as Column) is null)
        {
            return;
        }

        _dragRow = row;
        _dragColumn = (Column?)row.Tag;
        _dragOrigin = e.GetPosition(this);
        e.Pointer.Capture(row);
    }

    private void OnRowMoved(object? sender, PointerEventArgs e)
    {
        if (!ReferenceEquals(_dragRow, sender) || _dragColumn is null)
        {
            return;
        }

        var position = e.GetPosition(this);
        if (!_dragging)
        {
            if (Math.Abs(position.Y - _dragOrigin.Y) < DragThreshold)
            {
                return;
            }
            _dragging = true;
        }

        _dropIndex = RowIndexFromY(position.Y);
        e.Handled = true;
    }

    private void OnRowReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!ReferenceEquals(_dragRow, sender))
        {
            return;
        }

        var column = _dragColumn;
        var dropIndex = _dropIndex;
        var wasDragging = _dragging;
        EndDrag();

        if (column is null)
        {
            return;
        }

        if (wasDragging)
        {
            MoveColumn(column, dropIndex);
            e.Handled = true;
        }
        else
        {
            column.Visible = !column.Visible;   // a plain click toggles visibility
        }
    }

    private void OnRowCaptureLost(object? sender, PointerCaptureLostEventArgs e) => EndDrag();

    private void EndDrag()
    {
        _dragRow = null;
        _dragColumn = null;
        _dragging = false;
    }

    /// <summary>
    /// The list position a drop at panel-local <paramref name="y"/> targets: the first half of
    /// a row drops before it, the second half after it.
    /// </summary>
    private int RowIndexFromY(double y)
    {
        var relative = y - BarHeight;
        if (relative < 0)
        {
            return 0;
        }

        var row = (int)(relative / RowHeight);
        if (relative - row * RowHeight > RowHeight / 2)
        {
            row++;
        }

        return Math.Clamp(row, 0, Columns?.Count ?? 0);
    }

    /// <summary>Moves the column to position <paramref name="k"/> in the display order.</summary>
    private void MoveColumn(Column column, int k)
    {
        var columns = Columns;
        if (columns is null)
        {
            return;
        }

        var current = columns.IndexOf(column);
        k = Math.Clamp(k, 0, columns.Count - 1);
        if (k == current)
        {
            return;
        }

        columns.Move(current, k);
    }
}
