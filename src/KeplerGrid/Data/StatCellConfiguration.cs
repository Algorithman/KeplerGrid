using System.Globalization;

namespace KeplerGrid.Data;

/// <summary>Where a stat cell puts its label relative to the computed value.</summary>
public enum StatLabelPlacement
{
    /// <summary>The label sits above the value (stacked). Default.</summary>
    LabelAboveValue,

    /// <summary>Label and value share the line: "Sum: 1234".</summary>
    LabelBesideValue,

    /// <summary>The value only.</summary>
    ValueOnly,
}

/// <summary>
/// One stat cell: an M7 <see cref="StatFunction"/> computed over the view's filtered items and
/// shown for its column in the stat row. <see cref="Format"/> and <see cref="Culture"/> shape
/// the value, <see cref="Label"/> overrides the function's name, and
/// <see cref="LabelPlacement"/> says where the label sits.
/// </summary>
public sealed class StatCellConfiguration
{
    public StatCellConfiguration(ItemProperty property, StatFunction function)
    {
        Property = property ?? throw new ArgumentNullException(nameof(property));
        Function = function ?? throw new ArgumentNullException(nameof(function));
    }

    /// <summary>The property whose values feed the function.</summary>
    public ItemProperty Property { get; }

    /// <summary>The function computing over the view's filtered items.</summary>
    public StatFunction Function { get; }

    /// <summary>The value's numeric format, standard string.Format style ("N2", "P0", …); <see langword="null"/> uses plain ToString.</summary>
    public string? Format { get; set; }

    /// <summary>The value's culture; <see langword="null"/> uses the current culture.</summary>
    public CultureInfo? Culture { get; set; }

    /// <summary>The label shown for the cell; <see langword="null"/> uses the function's name.</summary>
    public string? Label { get; set; }

    /// <summary>Where the label sits relative to the value. Default <see cref="StatLabelPlacement.LabelAboveValue"/>.</summary>
    public StatLabelPlacement LabelPlacement { get; set; } = StatLabelPlacement.LabelAboveValue;

    /// <summary>The label as shown.</summary>
    public string EffectiveLabel => Label ?? Function.Name;

    /// <summary>Formats a computed result per the configuration.</summary>
    public string FormatValue(object? value)
    {
        if (value is null)
        {
            return string.Empty;
        }

        var culture = Culture ?? CultureInfo.CurrentCulture;
        return Format is { } format ? string.Format(culture, $"{{0:{format}}}", value) : (value as IFormattable)?.ToString(null, culture) ?? value.ToString() ?? string.Empty;
    }
}
