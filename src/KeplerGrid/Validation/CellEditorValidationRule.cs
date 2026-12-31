using System.Globalization;
using Avalonia.Controls;

namespace KeplerGrid.Validation;

/// <summary>
/// A <see cref="CellValidationRule"/> that validates through the editor's UI: while the cell is
/// the active editor, the rule receives its focused control — a rule can check what the value
/// alone cannot say (an incomplete date, a combo left on a placeholder). For cells without an
/// active editor the control is <see langword="null"/> and the rule decides whether that passes.
/// </summary>
public abstract class CellEditorValidationRule : CellValidationRule
{
    public sealed override CellValidationResult Validate(object? value, CultureInfo culture, CellValidationContext context) =>
        Validate(value, culture, context, context.Editor);

    /// <summary>Validates the cell against its editor UI; <paramref name="cellEditor"/> is the focused editor control, or <see langword="null"/> when no editor is active.</summary>
    public abstract CellValidationResult Validate(object? value, CultureInfo culture, CellValidationContext context, Control? cellEditor);
}
