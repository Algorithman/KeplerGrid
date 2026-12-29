using System.ComponentModel;

namespace KeplerGrid;

/// <summary>What the keyboard can move: nothing, whole rows, single cells, or both.</summary>
public enum NavigationBehavior
{
    /// <summary>The keyboard does not move currency at all.</summary>
    None,

    /// <summary>The vertical keys move the current row; the currency carries no column.</summary>
    RowOnly,

    /// <summary>Every arrow key moves the current cell.</summary>
    CellOnly,

    /// <summary>The vertical keys move the current row, the horizontal keys the current column.</summary>
    RowOrCell,
}

/// <summary>What makes the grid scroll the current item into view.</summary>
[Flags]
public enum AutoScrollCurrentItemTriggers
{
    None = 0,

    /// <summary>When the grid gains keyboard focus.</summary>
    FocusChanged = 1 << 0,

    /// <summary>When the current item or column moves.</summary>
    CurrentChanged = 1 << 1,

    /// <summary>When the view's sort changes (a sort remaps indexes).</summary>
    SortChanged = 1 << 2,

    /// <summary>When a group expands or collapses. Wired with the grouping UI (M16).</summary>
    GroupChanged = 1 << 3,

    /// <summary>When the view's items change.</summary>
    ItemsSourceChanged = 1 << 4,

    /// <summary>When the grid is rebound to another view.</summary>
    ViewChanged = 1 << 5,

    /// <summary>When the applied theme changes. Wired with the theming milestone.</summary>
    ThemeChanged = 1 << 6,

    All = -1,
}

/// <summary>Data for the cancelable <c>CurrentChanging</c> event: the move's endpoints and its origin.</summary>
public class CurrentChangingEventArgs : CancelEventArgs
{
    public CurrentChangingEventArgs(object? oldItem, object? newItem, SelectionReason reason)
    {
        OldItem = oldItem;
        NewItem = newItem;
        Reason = reason;
    }

    /// <summary>The item the currency leaves; <see langword="null"/> when it was unset or the view is empty.</summary>
    public object? OldItem { get; }

    /// <summary>The item the currency moves to; <see langword="null"/> when moving off the rows.</summary>
    public object? NewItem { get; }

    /// <summary>The gesture or API call the move came from.</summary>
    public SelectionReason Reason { get; }
}

/// <summary>Raised after the current item moved (the current column moves with it, without its own event).</summary>
public class CurrentChangedEventArgs : EventArgs
{
    public CurrentChangedEventArgs(object? item, SelectionReason reason)
    {
        Item = item;
        Reason = reason;
    }

    /// <summary>The item the currency is on now; <see langword="null"/> when it moved off the rows.</summary>
    public object? Item { get; }

    /// <summary>The gesture or API call the move came from.</summary>
    public SelectionReason Reason { get; }
}

/// <summary>
/// How completely a span of rows is covered by the selection — the three states a group header
/// renders for its member rows (the M16 selection UI consumes this; the model ships here).
/// </summary>
public enum SelectionCoverage
{
    /// <summary>No row of the span is selected.</summary>
    None,

    /// <summary>Some, but not all, rows of the span are selected.</summary>
    Partial,

    /// <summary>Every row of the span is selected.</summary>
    All,
}
