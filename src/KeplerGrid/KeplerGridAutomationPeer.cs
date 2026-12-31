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
/// content. Only realized rows and cells appear — the tree reflects the viewport. Detail bands
/// contribute their nested grid's peer (the nested grid's own peer shapes its rows and cells).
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
    /// Rows and detail bands only: the template intermediates (border, presenter) carry no peers
    /// of their own, so the tree is shaped explicitly instead of relying on the default visual
    /// walk.
    /// </summary>
    protected override IReadOnlyList<AutomationPeer>? GetChildrenCore()
    {
        var rows = Grid.Rows;
        if (rows is null)
        {
            return Array.Empty<AutomationPeer>();
        }

        List<(int Index, Control Control)> entries = new();
        foreach (var row in rows.RealizedRows)
        {
            entries.Add((row.Index, row));
        }

        foreach (var band in rows.RealizedDetailRows)
        {
            if (band.ChildGrid is { } nested)
            {
                entries.Add((band.Index, nested));
            }
        }

        List<AutomationPeer> peers = new();
        foreach (var (_, control) in entries.OrderBy(e => e.Index))
        {
            if (ControlAutomationPeer.CreatePeerForElement(control) is { } peer)
            {
                peers.Add(peer);
            }
        }

        return peers;
    }
}
