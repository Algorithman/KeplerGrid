using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using KeplerGrid.Controls;

namespace KeplerGrid;

/// <summary>
/// The grid's automation peer. Built in from the first view-layer commit (the reference shipped
/// with UI Automation disabled for performance): the peer tree is grid → rows → cells, with
/// names read live from the recycled containers so screen readers always report the current
/// content. Only realized rows and cells appear — the tree reflects the viewport. Selection and
/// value patterns join with their milestones (M13, M14).
/// </summary>
public class KeplerGridAutomationPeer : ControlAutomationPeer
{
    public KeplerGridAutomationPeer(Control owner) : base(owner)
    {
    }

    private KeplerGrid Grid => (KeplerGrid)Owner;

    protected override string GetClassNameCore() => "KeplerGrid";

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.DataGrid;

    /// <summary>
    /// Rows only: the template intermediates (border, presenter) carry no peers of their own, so
    /// the tree is shaped explicitly instead of relying on the default visual walk.
    /// </summary>
    protected override IReadOnlyList<AutomationPeer>? GetChildrenCore()
    {
        var rows = Grid.Rows;
        if (rows is null)
        {
            return Array.Empty<AutomationPeer>();
        }

        List<AutomationPeer> peers = new();
        foreach (var row in rows.RealizedRows.OrderBy(r => r.Index))
        {
            if (ControlAutomationPeer.CreatePeerForElement(row) is { } peer)
            {
                peers.Add(peer);
            }
        }

        return peers;
    }
}
