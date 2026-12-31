using System.Globalization;
using Avalonia.Controls;
using Avalonia.Data;

namespace KeplerGrid.Validation;

/// <summary>
/// The built-in editor-error check: the active cell's editor control reporting a
/// <c>DataValidationErrors</c> error (unparseable text, a refused write) fails the cell
/// restrictively, so the commit keeps the editor open with its error visible.
/// </summary>
internal sealed class CellEditorErrorValidationRule : CellEditorValidationRule
{
    internal static readonly CellEditorErrorValidationRule Instance = new();

    private CellEditorErrorValidationRule()
    {
    }

    public override CellValidationResult Validate(object? value, CultureInfo culture, CellValidationContext context, Control? cellEditor)
    {
        if (cellEditor is null || DataValidationErrors.GetErrors(cellEditor)?.Any() != true)
        {
            return CellValidationResult.Valid;
        }

        return CellValidationResult.Invalid("An invalid or incomplete value was provided.");
    }
}
