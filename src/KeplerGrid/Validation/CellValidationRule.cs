using System.Globalization;

namespace KeplerGrid.Validation;

/// <summary>
/// Validates one cell's value. Rules run on the row's commit — first the grid's
/// <c>CellValidationRules</c>, then the column's — and an error of any rule marks the cell and
/// blocks the row's commit: rule errors are restrictive. Data-object errors
/// (<c>IDataErrorInfo</c>) are surfaced separately and never block.
/// </summary>
public abstract class CellValidationRule
{
    /// <summary>Whether an error of this rule blocks the row's commit. <see langword="true"/>; data-object errors are the non-restrictive kind.</summary>
    public virtual bool IsRestrictive => true;

    /// <summary>Validates <paramref name="value"/> — the cell's committed value (the staged buffer while it waits, the item's value otherwise).</summary>
    /// <returns><see cref="CellValidationResult.Valid"/> to pass; anything invalid fails the cell.</returns>
    public abstract CellValidationResult Validate(object? value, CultureInfo culture, CellValidationContext context);
}
