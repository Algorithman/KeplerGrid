using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace KeplerGrid.Controls;

/// <summary>
/// The automation peer of a recycled cell: its name and value are the cell's display content,
/// read live from whatever item the cell currently shows; the value pattern tells assistive
/// technology whether the cell can be edited, and writes through the grid's edit path.
/// </summary>
public class CellContainerAutomationPeer : ControlAutomationPeer, IValueProvider
{
    public CellContainerAutomationPeer(Control owner) : base(owner)
    {
    }

    private CellContainer Cell => (CellContainer)Owner;

    protected override string GetClassNameCore() => "KeplerGridCell";

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Custom;

    protected override bool IsContentElementCore() => true;

    protected override string? GetNameCore() => Value;

    /// <summary>The cell's text as the user sees it: the display value, or the buffer while the cell shows its editor.</summary>
    public string? Value
    {
        get
        {
            if (Cell.IsEditing || Cell.IsEditorDisplayed)
            {
                return Cell.Column?.ItemProperty?.GetDisplayText(Cell.EditValue);
            }

            return Cell.Content?.ToString();
        }
    }

    /// <summary>Whether the cell cannot be edited — the same decision the grid makes for the keyboard.</summary>
    public bool IsReadOnly => Cell.IsReadOnly;

    /// <summary>Writes the cell's value as an edit through the grid (its transaction, its conversion). Throws when the cell is read-only or the value was refused.</summary>
    public void SetValue(string? value)
    {
        if (Cell.IsReadOnly || Cell.Column is not { } column || Cell.Item is not { } item)
        {
            throw new System.InvalidOperationException("The cell is read-only.");
        }

        var grid = Cell.GetVisualAncestors().OfType<KeplerGrid>().FirstOrDefault()
            ?? throw new System.InvalidOperationException("The cell is not in a grid.");
        var row = grid.View.IndexOf(item);
        var columnIndex = grid.Columns.IndexOf(column);
        if (row < 0 || columnIndex < 0 || !grid.TrySetCellValue(row, columnIndex, value))
        {
            throw new System.InvalidOperationException($"The value '{value}' was refused for '{column.FieldName}'.");
        }
    }
}
