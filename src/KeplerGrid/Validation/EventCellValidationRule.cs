using System.Globalization;

namespace KeplerGrid.Validation;

/// <summary>The arguments of <see cref="EventCellValidationRule.Validating"/>: the value under validation and the result a handler writes.</summary>
public sealed class CellValidatingEventArgs(object? value, CultureInfo culture, CellValidationContext context)
{
    /// <summary>The value under validation.</summary>
    public object? Value { get; } = value;

    /// <summary>The culture the rule was asked with.</summary>
    public CultureInfo Culture { get; } = culture;

    /// <summary>The cell under validation.</summary>
    public CellValidationContext Context { get; } = context;

    /// <summary>The outcome; starts valid, a handler sets <see cref="CellValidationResult.Invalid"/> to fail the cell.</summary>
    public CellValidationResult Result { get; set; } = CellValidationResult.Valid;
}

/// <summary>A rule validated by an event handler — no subclassing: subscribe to <see cref="Validating"/> and set <see cref="CellValidatingEventArgs.Result"/>.</summary>
public sealed class EventCellValidationRule : CellValidationRule
{
    /// <summary>Raised for each validation run of this rule; the default result (nothing subscribed) passes.</summary>
    public event EventHandler<CellValidatingEventArgs>? Validating;

    public override CellValidationResult Validate(object? value, CultureInfo culture, CellValidationContext context)
    {
        if (Validating is null)
        {
            return CellValidationResult.Valid;
        }

        var args = new CellValidatingEventArgs(value, culture, context);
        Validating?.Invoke(this, args);
        return args.Result;
    }
}
