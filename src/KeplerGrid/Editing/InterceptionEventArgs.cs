using System;
using System.Collections.Generic;
using System.ComponentModel;

namespace KeplerGrid.Editing;

/// <summary>
/// Carries the freshly created pending new item to <see cref="KeplerGrid.InitializingInsertionRow"/>,
/// raised once per insertion, right after the item exists and its row edit begins: seed defaults
/// here by writing the item directly. Values written in the handler are defaults, not user input —
/// an insertion the user never touches is discarded when they leave it, so defaults alone never
/// add an item. Not cancelable.
/// </summary>
public sealed class InitializingInsertionRowEventArgs : EventArgs
{
    public InitializingInsertionRowEventArgs(object item, int row)
    {
        Item = item;
        Row = row;
    }

    /// <summary>The pending new item; write its defaults directly.</summary>
    public object Item { get; }

    /// <summary>The view index the pending item currently sits at.</summary>
    public int Row { get; }
}

/// <summary>What to do after removing one of the selected items failed.</summary>
public enum DeleteItemErrorAction
{
    /// <summary>Stop the whole deletion; the remaining items are untouched.</summary>
    Abort,

    /// <summary>Try removing the same item again (e.g. after fixing the transient cause).</summary>
    Retry,

    /// <summary>Give up on this item and continue with the next one. The default.</summary>
    Skip
}

/// <summary>
/// Raised before <see cref="KeplerGrid.DeleteSelectedItems"/> touches anything: a confirmation
/// seam. Set <see cref="CancelEventArgs.Cancel"/> to abort the whole deletion.
/// </summary>
public sealed class DeletingSelectedItemsEventArgs : CancelEventArgs
{
    public DeletingSelectedItemsEventArgs(IReadOnlyList<object> items) => Items = items;

    /// <summary>The items about to be removed, in view order.</summary>
    public IReadOnlyList<object> Items { get; }
}

/// <summary>
/// Raised per item whose removal failed (the source threw or refused). Set
/// <see cref="Action"/> to <see cref="DeleteItemErrorAction.Abort"/>,
/// <see cref="DeleteItemErrorAction.Retry"/> or <see cref="DeleteItemErrorAction.Skip"/>
/// (the default).
/// </summary>
public sealed class DeletingSelectedItemErrorEventArgs : EventArgs
{
    public DeletingSelectedItemErrorEventArgs(object item, Exception? exception)
    {
        Item = item;
        Exception = exception;
    }

    /// <summary>The item whose removal failed; it is still in the view.</summary>
    public object Item { get; }

    /// <summary>What the removal threw, or a plain failure when the source refused without one.</summary>
    public Exception? Exception { get; }

    /// <summary>What to do next; the default is <see cref="DeleteItemErrorAction.Skip"/>.</summary>
    public DeleteItemErrorAction Action { get; set; } = DeleteItemErrorAction.Skip;
}

/// <summary>Raised after <see cref="KeplerGrid.DeleteSelectedItems"/> removed at least one item. Not raised when the deletion was aborted.</summary>
public sealed class SelectedItemsDeletedEventArgs : EventArgs
{
    public SelectedItemsDeletedEventArgs(IReadOnlyList<object> items) => Items = items;

    /// <summary>The items that were removed, in the order they went.</summary>
    public IReadOnlyList<object> Items { get; }
}
