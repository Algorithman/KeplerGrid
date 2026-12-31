namespace KeplerGrid.Validation;

/// <summary>
/// The arguments of the grid's <c>ValidationErrorChanging</c> intercept: the error about to
/// appear on (or clear from) a cell. A handler may replace it (a localized message, a
/// different detail) or cancel, which keeps the previous error state as it is.
/// </summary>
public sealed class CellValidationErrorChangingEventArgs(object? item, Column? column, CellValidationError? newError)
{
    /// <summary>The item the error changes on.</summary>
    public object? Item { get; } = item;

    /// <summary>The column the error changes on; <see langword="null"/> for the row-level data-object error.</summary>
    public Column? Column { get; } = column;

    /// <summary>The error about to be set; <see langword="null"/> when the previous error clears. A handler may replace it.</summary>
    public CellValidationError? NewValidationError { get; set; } = newError;

    /// <summary>Cancel to keep the previous error state instead of the new one.</summary>
    public bool Cancel { get; set; }
}
