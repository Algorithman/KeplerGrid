namespace KeplerGrid.Validation;

/// <summary>
/// The outcome of one validation run: valid, or invalid with an error content the surfaces
/// show (a message string, usually). <see cref="Valid"/> is a shared instance — results carry
/// no state worth copying.
/// </summary>
public sealed class CellValidationResult
{
    /// <summary>The valid result.</summary>
    public static CellValidationResult Valid { get; } = new();

    /// <summary>An invalid result carrying <paramref name="errorContent"/>.</summary>
    public static CellValidationResult Invalid(object? errorContent) => new(errorContent);

    private CellValidationResult()
    {
        IsValid = true;
    }

    private CellValidationResult(object? errorContent)
    {
        IsValid = false;
        ErrorContent = errorContent;
    }

    /// <summary>Whether the validated value passes.</summary>
    public bool IsValid { get; }

    /// <summary>What the surfaces show about the failure; meaningless while <see cref="IsValid"/>.</summary>
    public object? ErrorContent { get; }
}
