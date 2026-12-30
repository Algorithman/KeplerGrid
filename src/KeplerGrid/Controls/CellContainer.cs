using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls.Presenters;
using Avalonia.Media;
using KeplerGrid;

namespace KeplerGrid.Controls;

/// <summary>
/// One recycled cell: shows the row item's value for its column. The content is the value the
/// user sees — the display-text projection or the foreign-key display value when configured,
/// the raw field value otherwise — and <see cref="Column.CellTemplate"/> renders it. Without a
/// template the value's text is shown. Cells are pooled per column
/// (<see cref="CellPools"/>) and rebound by <see cref="CellContainer.UpdateContent"/>; never
/// assume an instance keeps the item it was created for.
/// </summary>
public class CellContainer : ContentPresenter
{
    /// <summary>The selected-cell backdrop until the theme styles it (M17) — stronger than the row's, over it.</summary>
    private static readonly IBrush SelectionBrush = new SolidColorBrush(Color.FromArgb(0x3D, 0x00, 0x6C, 0xE0));

    /// <summary>The current-cell frame until the theme styles it (M17).</summary>
    private static readonly IBrush CurrentBrush = new SolidColorBrush(Color.FromArgb(0xFF, 0x00, 0x6C, 0xE0));

    /// <summary>The column this cell currently displays; <see langword="null"/> while pooled.</summary>
    public Column? Column { get; internal set; }

    /// <summary>The cell's position and width in its region's coordinates. Managed by the row.</summary>
    internal double RegionX { get; set; }

    internal double RegionWidth { get; set; }

    /// <summary>Whether the cell is part of the grid's selection (cell unit); the presenter drives it.</summary>
    public bool IsSelected
    {
        get;
        internal set
        {
            if (field == value)
            {
                return;
            }

            field = value;
            Background = value ? SelectionBrush : Brushes.Transparent;
        }
    }

    /// <summary>Whether the cell is the grid's current cell; drawn as a one-pixel frame until the theme styles it (M17).</summary>
    public bool IsCurrent
    {
        get;
        internal set
        {
            if (field == value)
            {
                return;
            }

            field = value;
            BorderThickness = value ? new Thickness(1, 1, 1, 1) : default;
            BorderBrush = value ? CurrentBrush : null;
        }
    }

    public CellContainer()
    {
        // Hit-testable but invisible: cell presses (selection) must land on the cell.
        Background = Brushes.Transparent;
    }

    /// <summary>Refreshes the cell content from <paramref name="item"/> through the column's item property.</summary>
    public void UpdateContent(object? item)
    {
        var property = Column?.ItemProperty;
        if (property is null)
        {
            Content = null;
            return;
        }

        var value = property.GetValue(item);
        if (property.DisplayTextConverter is not null)
        {
            Content = property.DisplayTextConverter(value);
        }
        else if (property.ForeignKeyConfiguration is { } fk)
        {
            // A known key shows its display value; an unknown one falls back to the raw key —
            // the same text the group headers and the distinct-values list show for it.
            Content = fk.GetDisplayValue(value) ?? value;
        }
        else
        {
            Content = value;
        }
    }

    internal void Reset()
    {
        Column = null;
        Content = null;
        ContentTemplate = null;
        IsSelected = false;
        IsCurrent = false;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new CellContainerAutomationPeer(this);
}
