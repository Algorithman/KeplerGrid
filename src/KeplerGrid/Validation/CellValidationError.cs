namespace KeplerGrid.Validation;

/// <summary>
/// A failed validation on one cell. <see cref="IsRestrictive"/> splits the two kinds: rule
/// errors (a rule in <see cref="RuleInError"/>) block the row's commit; data-object errors
/// (<c>IDataErrorInfo</c>, no rule) only style the cell and never block. Editor errors — input
/// the editor could not turn into a value — are restrictive and carry the built-in editor rule.
/// The row-level <c>IDataErrorInfo.Error</c> is a data-object error with no column: its
/// <see cref="Column"/> is <see langword="null"/>.
/// </summary>
public sealed class CellValidationError(CellValidationRule? ruleInError, Column? column, object? errorContent, Exception? exception = null, bool restrictive = true)
{
    /// <summary>The rule that failed; <see langword="null"/> for a data-object (<c>IDataErrorInfo</c>) error.</summary>
    public CellValidationRule? RuleInError { get; } = ruleInError;

    /// <summary>The column the error is on; <see langword="null"/> for the row-level data-object error.</summary>
    public Column? Column { get; } = column;

    /// <summary>What the surfaces show — a message string, usually.</summary>
    public object? ErrorContent { get; } = errorContent;

    /// <summary>The exception a throwing rule produced, when there is one.</summary>
    public Exception? Exception { get; } = exception;

    /// <summary>Whether the error blocks the row's commit: rule and editor errors do, data-object errors do not.</summary>
    public bool IsRestrictive { get; } = restrictive;
}
