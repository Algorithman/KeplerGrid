using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using KeplerGrid;

namespace KeplerGrid.Controls;

/// <summary>
/// The automation peer of a recycled row: a UIA data item whose name is its first visible
/// cell's text — the identity column — and whose children are its cell peers, in display
/// order. Names are read live, so a recycled row always reports the item it currently shows.
/// </summary>
public class RowContainerAutomationPeer : ControlAutomationPeer
{
    public RowContainerAutomationPeer(Control owner) : base(owner)
    {
    }

    private RowContainer Row => (RowContainer)Owner;

    protected override string GetClassNameCore() => "KeplerGridRow";

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.DataItem;

    protected override bool IsContentElementCore() => true;

    protected override string? GetNameCore()
    {
        if (Row.IsInsertionRow)
        {
            return "New item row";   // the insertion row: a screen reader names it, not its empty cells
        }

        if (Row.IsDetailItem)
        {
            // A flattened detail row carries the detail configuration's columns, which the
            // master's column enumeration does not know: name it from its own first contentful
            // cell, in display order.
            var contentful = Row.Cells.FirstOrDefault(c => c.Content is not null);
            return contentful?.Content?.ToString() ?? Row.Item?.ToString() ?? "";
        }

        var columns = (Row.Parent as RowsPresenter)?.Columns;
        if (columns is not null)
        {
            foreach (var column in columns)
            {
                if (column.Visible
                    && Row.Cells.FirstOrDefault(c => ReferenceEquals(c.Column, column)) is { } cell
                    && cell.Content is not null)
                {
                    return cell.Content.ToString();
                }
            }
        }

        return Row.Item?.ToString() ?? "";
    }

    protected override IReadOnlyList<AutomationPeer>? GetChildrenCore()
    {
        if (Row.IsDetailItem)
        {
            List<AutomationPeer> detailPeers = new();
            foreach (var cell in Row.Cells)
            {
                if (ControlAutomationPeer.CreatePeerForElement(cell) is { } peer)
                {
                    detailPeers.Add(peer);
                }
            }

            return detailPeers;
        }

        var columns = (Row.Parent as RowsPresenter)?.Columns;
        if (columns is null)
        {
            return Array.Empty<AutomationPeer>();
        }

        List<AutomationPeer> peers = new();
        foreach (var column in columns)
        {
            var cell = Row.Cells.FirstOrDefault(c => ReferenceEquals(c.Column, column));
            if (cell is not null && ControlAutomationPeer.CreatePeerForElement(cell) is { } peer)
            {
                peers.Add(peer);
            }
        }

        return peers;
    }
}
