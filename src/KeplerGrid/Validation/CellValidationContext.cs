using Avalonia.Controls;

namespace KeplerGrid.Validation;

/// <summary>
/// The cell a validation rule evaluates: the item, the column, and the editor control while the
/// cell edits. <see cref="Editor"/> lets an editor-based rule reach the editor's controls; it is
/// <see langword="null"/> whenever the cell is validated outside its editor (commit gates on the
/// row's other cells, data-object error refreshes).
/// </summary>
public sealed class CellValidationContext(object? item, Column column, Control? editor = null)
{
    /// <summary>The item the validated cell shows.</summary>
    public object? Item { get; } = item;

    /// <summary>The column the validated cell shows.</summary>
    public Column Column { get; } = column;

    /// <summary>The focused editor control while the cell edits; <see langword="null"/> otherwise.</summary>
    public Control? Editor { get; } = editor;
}
