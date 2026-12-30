namespace KeplerGrid.Editing;

/// <summary>
/// Chooses a <see cref="CellEditor"/> per cell: the column's selector is asked first, then the
/// grid's; a <see langword="null"/> answer falls through to the column's <see cref="Column.CellEditor"/>
/// and then the default editor for the property's data type.
/// </summary>
public interface ICellEditorSelector
{
    /// <summary>Returns the editor for a cell, or <see langword="null"/> to fall through.</summary>
    /// <param name="column">The column of the cell.</param>
    /// <param name="item">The row's item; <see langword="null"/> while the row is unbound.</param>
    CellEditor? SelectCellEditor(Column column, object? item);
}
