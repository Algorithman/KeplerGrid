using System.Globalization;

namespace KeplerGrid.Validation;

/// <summary>
/// Runs an external validation function shaped like a WPF <c>ValidationRule</c> — value and
/// culture in, result out — so rule code written against that shape plugs in unchanged. A
/// <see langword="null"/> return passes, the Avalonia-side convention for "no opinion".
/// </summary>
public sealed class PassthroughCellValidationRule : CellValidationRule
{
    /// <summary>The external check. Receives the cell's value and the rule's culture; returning <see langword="null"/> passes the cell.</summary>
    public Func<object?, CultureInfo, CellValidationResult?>? Rule { get; set; }

    public PassthroughCellValidationRule()
    {
    }

    public PassthroughCellValidationRule(Func<object?, CultureInfo, CellValidationResult?>? rule)
    {
        Rule = rule;
    }

    public override CellValidationResult Validate(object? value, CultureInfo culture, CellValidationContext context) =>
        Rule?.Invoke(value, culture) ?? CellValidationResult.Valid;
}
