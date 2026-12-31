using Avalonia;
using Avalonia.Controls;

namespace KeplerGrid.Controls;

/// <summary>
/// The default cell text. Its margin follows the grid's inherited <see cref="KeplerGrid.CellPadding"/>,
/// so a theme changes the cell padding without fighting a local value in the cell template.
/// </summary>
internal sealed class CellTextBlock : TextBlock
{
    public static readonly StyledProperty<Thickness> CellPaddingProperty = KeplerGrid.CellPaddingProperty.AddOwner<CellTextBlock>();

    public CellTextBlock()
    {
        Classes.Add("kg-cell-text");
        UpdatePadding();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == CellPaddingProperty)
        {
            UpdatePadding();
        }
    }

    private void UpdatePadding() => Margin = GetValue(CellPaddingProperty);
}
