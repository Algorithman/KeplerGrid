using Avalonia;
using Avalonia.Styling;
using KeplerGrid.Controls;

namespace KeplerGrid;

/// <summary>Chooses a row container's style for an item; a <see langword="null"/> answer falls back to the grid's <c>ItemContainerStyle</c>.</summary>
public delegate Style? ItemContainerStyleSelectorHandler(object item, StyledElement container);

/// <summary>
/// The row containers' style: <see cref="ItemContainerStyle"/> applies one style to every
/// realized row, <see cref="ItemContainerStyleSelector"/> decides per item (and returns null to
/// leave a row untouched). Restamped on every realization pass — recycled rows re-evaluate as
/// they rebind.
/// </summary>
public partial class KeplerGrid
{
    /// <summary>The style applied to row containers. <see langword="null"/> for none.</summary>
    public static readonly StyledProperty<Style?> ItemContainerStyleProperty =
        AvaloniaProperty.Register<KeplerGrid, Style?>(nameof(ItemContainerStyle));

    /// <summary>Chooses a row's style per item; a <see langword="null"/> answer falls back to <see cref="ItemContainerStyle"/>.</summary>
    public static readonly StyledProperty<ItemContainerStyleSelectorHandler?> ItemContainerStyleSelectorProperty =
        AvaloniaProperty.Register<KeplerGrid, ItemContainerStyleSelectorHandler?>(nameof(ItemContainerStyleSelector));

    public Style? ItemContainerStyle
    {
        get => GetValue(ItemContainerStyleProperty);
        set => SetValue(ItemContainerStyleProperty, value);
    }

    public ItemContainerStyleSelectorHandler? ItemContainerStyleSelector
    {
        get => GetValue(ItemContainerStyleSelectorProperty);
        set => SetValue(ItemContainerStyleSelectorProperty, value);
    }

    /// <summary>Stamps the item container style onto one realized row (called from the realization pass). The style is cloned per row: an Avalonia style lives in exactly one <c>Styles</c> collection, and every row needs its own instance of the same setters.</summary>
    private void ApplyItemContainerStyle(RowContainer row, object item)
    {
        var source = ItemContainerStyleSelector?.Invoke(item, row) ?? ItemContainerStyle;
        if (row.AppliedItemStyle is not null && ReferenceEquals(row.AppliedItemStyleSource, source))
        {
            return;
        }

        if (row.AppliedItemStyle is not null)
        {
            row.Styles.Remove(row.AppliedItemStyle);
        }

        if (source is null)
        {
            row.AppliedItemStyle = null;
            row.AppliedItemStyleSource = null;
            return;
        }

        var selector = source.Selector;
        var clone = selector is null ? new Style() : new Style(_ => selector);
        foreach (var setter in source.Setters)
        {
            clone.Setters.Add(setter);
        }

        row.AppliedItemStyle = clone;
        row.AppliedItemStyleSource = source;
        row.Styles.Add(clone);
    }
}
