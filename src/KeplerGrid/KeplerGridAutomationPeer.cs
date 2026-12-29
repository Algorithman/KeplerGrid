using Avalonia;
using Avalonia.Controls;
using Avalonia.Automation.Peers;

namespace KeplerGrid;

/// <summary>
/// The grid's automation peer. Built in from the first view-layer commit (the reference shipped
/// with UI Automation disabled for performance): the peer surface grows with each milestone so
/// screen readers work on recycled containers from the start.
/// </summary>
public class KeplerGridAutomationPeer : ControlAutomationPeer
{
    public KeplerGridAutomationPeer(Control owner) : base(owner)
    {
    }

    protected override string GetClassNameCore() => "KeplerGrid";

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.DataGrid;
}
