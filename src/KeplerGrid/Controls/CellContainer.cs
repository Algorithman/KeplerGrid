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
            Content = fk.GetDisplayValue(value);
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
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new CellContainerAutomationPeer(this);
}
