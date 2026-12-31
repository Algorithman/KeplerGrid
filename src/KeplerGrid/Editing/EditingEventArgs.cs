using System.ComponentModel;

namespace KeplerGrid.Editing;

/// <summary>
/// Data for the grid's cell edit events. <see cref="Cancel"/> applies to
/// <c>KeplerGrid.CellEditBeginning</c> (the cell does not start editing) and
/// <c>KeplerGrid.CellEditEnding</c> (the cell's edit does not end — the row edit stays open).
/// </summary>
public class CellEditEventArgs : CancelEventArgs
{
    public CellEditEventArgs(object? item, Column column, int row, int columnIndex)
    {
        Item = item;
        Column = column;
        Row = row;
        ColumnIndex = columnIndex;
    }

    /// <summary>The row's item.</summary>
    public object? Item { get; }

    /// <summary>The column of the cell.</summary>
    public Column Column { get; }

    /// <summary>The row's position in the view.</summary>
    public int Row { get; }

    /// <summary>The column's position in <c>KeplerGrid.Columns</c>.</summary>
    public int ColumnIndex { get; }
}

/// <summary>
/// Data for the grid's row edit events. <see cref="Cancel"/> applies to
/// <c>KeplerGrid.RowEditBeginning</c> and <c>KeplerGrid.RowEditEnding</c> (the commit is
/// refused and the editor stays open — where validation rules hook in).
/// </summary>
public class RowEditEventArgs : CancelEventArgs
{
    public RowEditEventArgs(object? item, int row)
    {
        Item = item;
        Row = row;
    }

    /// <summary>The item being edited.</summary>
    public object? Item { get; }

    /// <summary>The item's position in the view when the event was raised.</summary>
    public int Row { get; }
}
