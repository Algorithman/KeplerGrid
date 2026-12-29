using Avalonia.Automation.Peers;
using Avalonia.Controls;

namespace KeplerGrid.Controls;

/// <summary>
/// The automation peer of a recycled cell: its name is the cell's display content, read live
/// from whatever item the cell currently shows.
/// </summary>
public class CellContainerAutomationPeer : ControlAutomationPeer
{
    public CellContainerAutomationPeer(Control owner) : base(owner)
    {
    }

    private CellContainer Cell => (CellContainer)Owner;

    protected override string GetClassNameCore() => "KeplerGridCell";

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Custom;

    protected override bool IsContentElementCore() => true;

    protected override string? GetNameCore() => Cell.Content?.ToString() ?? "";
}
