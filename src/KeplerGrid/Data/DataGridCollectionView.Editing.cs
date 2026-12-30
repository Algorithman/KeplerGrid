using System.Collections;
using System.ComponentModel;

namespace KeplerGrid.Data;

/// <summary>Raised before a new item is created. A handler may supply <see cref="Item"/> or cancel.</summary>
public sealed class CreatingNewItemEventArgs(Type itemType) : CancelEventArgs
{
    /// <summary>The type to create.</summary>
    public Type ItemType { get; } = itemType;

    /// <summary>The item to use. Set by a handler to supply a custom instance; otherwise the view creates one.</summary>
    public object? Item { get; set; }
}

/// <summary>Raised after a new item was created, before it is shown: seed defaults here.</summary>
public sealed class InitializingNewItemEventArgs(object item) : EventArgs
{
    public object Item { get; } = item;
}

/// <summary>Raised before a pending new item is added to the source.</summary>
public sealed class CommittingNewItemEventArgs(object item, int index, int newItemCount) : CancelEventArgs
{
    /// <summary>The item about to be committed.</summary>
    public object Item { get; } = item;

    /// <summary>The position the item will take in the view once committed.</summary>
    public int Index { get; } = index;

    /// <summary>How many pending new items are being committed in this operation.</summary>
    public int NewItemCount { get; } = newItemCount;

    /// <summary>
    /// Set to <see langword="true"/> by a handler that has added the item to the (remote/disconnected)
    /// source itself; the view then skips mutating the source.
    /// </summary>
    public bool Handled { get; set; }
}

/// <summary>Raised after a new item was added to the source.</summary>
public sealed class NewItemCommittedEventArgs(object item, int index) : EventArgs
{
    public object Item { get; } = item;
    public int Index { get; } = index;
}

/// <summary>Raised before an item enters edit mode.</summary>
public sealed class BeginningEditEventArgs(object item) : CancelEventArgs
{
    public object Item { get; } = item;
}

/// <summary>Raised before an item's edit is committed.</summary>
public sealed class CommittingEditEventArgs(object item) : CancelEventArgs
{
    public object Item { get; } = item;
}

/// <summary>Raised after an item's edit was committed.</summary>
public sealed class EditCommittedEventArgs(object item) : EventArgs
{
    public object Item { get; } = item;
}

/// <summary>Raised before an item is removed from the source.</summary>
public sealed class RemovingItemEventArgs(object item, int index) : CancelEventArgs
{
    public object Item { get; } = item;

    /// <summary>The item's position in the view.</summary>
    public int Index { get; } = index;

    /// <summary>
    /// Set to <see langword="true"/> by a handler that has removed the item from the (remote/disconnected)
    /// source itself; the view then skips mutating the source.
    /// </summary>
    public bool Handled { get; set; }
}

/// <summary>Raised after an item was removed from the source.</summary>
public sealed class ItemRemovedEventArgs(object item, int index) : EventArgs
{
    public object Item { get; } = item;
    public int Index { get; } = index;
}

public sealed partial class DataGridCollectionView
{
    private object? _pendingNew;
    private object? _editItem;
    private List<(ItemProperty Property, object? Value)>? _editSnapshot;

    /// <summary>Whether items may be edited through the view. Default <see langword="true"/>.</summary>
    public bool AllowEdit { get; set; } = true;

    /// <summary>Whether items may be removed through the view. Default <see langword="true"/>.</summary>
    public bool AllowRemove { get; set; } = true;

    /// <summary>Creates new items. When <see langword="null"/>, <see cref="Activator.CreateInstance"/> is used.</summary>
    public Func<object>? NewItemFactory { get; set; }

    /// <summary><see langword="true"/> when the source can accept new items and the item type is creatable.</summary>
    public bool CanAddNewItems => Source is IList { IsReadOnly: false, IsFixedSize: false } && !ItemType.IsAbstract && ItemType != typeof(object);

    /// <summary>
    /// <see langword="true"/> when items can be edited. Editing writes through the item object itself,
    /// so a read-only source still allows it as long as there is a source and no property is read-only.
    /// </summary>
    public bool CanEditItems => AllowEdit && Source is not null;

    /// <summary><see langword="true"/> when the source can remove items.</summary>
    public bool CanRemoveItems => AllowRemove && Source is IList { IsReadOnly: false, IsFixedSize: false };

    public bool IsAddingNew => _pendingNew is not null;

    public bool IsEditingItem => _editItem is not null;

    public object? CurrentAddItem => _pendingNew;

    public object? CurrentEditItem => _editItem;

    public event EventHandler<CreatingNewItemEventArgs>? CreatingNewItem;
    public event EventHandler<InitializingNewItemEventArgs>? InitializingNewItem;
    public event EventHandler<CommittingNewItemEventArgs>? CommittingNewItem;
    public event EventHandler<NewItemCommittedEventArgs>? NewItemCommitted;
    public event EventHandler<BeginningEditEventArgs>? BeginningEdit;
    public event EventHandler<CommittingEditEventArgs>? CommittingEdit;
    public event EventHandler<EditCommittedEventArgs>? EditCommitted;

    /// <summary>Raised after an edit was cancelled (values restored), including when a refresh, a removal or editing another item ends it.</summary>
    public event EventHandler<EditCommittedEventArgs>? EditCanceled;

    /// <summary>Raised after a pending new item was discarded, including when a refresh or a removal ends it.</summary>
    public event EventHandler<EditCommittedEventArgs>? NewItemCanceled;
    public event EventHandler<RemovingItemEventArgs>? RemovingItem;
    public event EventHandler<ItemRemovedEventArgs>? ItemRemoved;

    // ---- New item --------------------------------------------------------------------------------

    /// <summary>
    /// Starts a new item: raises <see cref="CreatingNewItem"/> (cancelable, may supply the item),
    /// creates it, raises <see cref="InitializingNewItem"/>, and shows it at the end of the view
    /// pending <see cref="CommitNew"/>. The source is not touched until then. A pending item is
    /// committed first.
    /// </summary>
    /// <returns>The new item, or <see langword="null"/> when cancelled.</returns>
    public object? AddNew()
    {
        if (!CanAddNewItems)
        {
            throw new InvalidOperationException("The source cannot accept new items.");
        }

        // Starting a transaction ends any other in flight, explicitly and with notifications.
        if (_pendingNew is not null) CommitNew();
        if (_editItem is not null) CancelEdit();

        var creating = new CreatingNewItemEventArgs(ItemType);
        CreatingNewItem?.Invoke(this, creating);
        if (creating.Cancel) return null;

        var item = creating.Item ?? NewItemFactory?.Invoke() ?? Activator.CreateInstance(ItemType)
            ?? throw new InvalidOperationException($"Cannot create an instance of '{ItemType.Name}'.");

        InitializingNewItem?.Invoke(this, new InitializingNewItemEventArgs(item));

        _pendingNew = item;
        // Pending new items bypass admission: the insertion row must stay visible under a filter.
        _allItems.Add(item);
        _items.Add(item);
        Track(item);
        GroupsAdd(item);

        OnCountChanged();
        OnCollectionChanged(new System.Collections.Specialized.NotifyCollectionChangedEventArgs(
            System.Collections.Specialized.NotifyCollectionChangedAction.Add, item, _items.Count - 1));

        return item;
    }

    /// <summary>Commits the pending new item to the source.</summary>
    /// <exception cref="InvalidOperationException"><see cref="CommittingNewItem"/> was cancelled.</exception>
    public void CommitNew()
    {
        if (_pendingNew is not { } item) return;

        var index = _items.IndexOf(item);
        var committing = new CommittingNewItemEventArgs(item, index, 1);
        CommittingNewItem?.Invoke(this, committing);

        if (committing.Cancel)
        {
            throw new InvalidOperationException("The new item was rejected by a CommittingNewItem handler.");
        }

        if (!committing.Handled && Source is IList list)
        {
            list.Add(item);
            // The source's own change notification (if any) mirrors the item through
            // OnSourceCollectionChanged, which skips the pending item — its add is ours.
        }

        _pendingNew = null;

        // AddNew placed the item at the end, bypassing admission so the insertion row stays
        // visible. The source echo that would re-place it on a sorted view is skipped above,
        // and a non-notifying source raises none, so put it in its sorted position here. A
        // deferral scope reconciles everything on its dispose instead.
        if (_deferRefreshCount == 0 && !committing.Handled && SortDescriptions.Count > 0 && EnsureSortedPosition(item))
        {
            OnCollectionChanged(new System.Collections.Specialized.NotifyCollectionChangedEventArgs(
                System.Collections.Specialized.NotifyCollectionChangedAction.Reset));
        }

        NewItemCommitted?.Invoke(this, new NewItemCommittedEventArgs(item, index));
    }

    /// <summary>Discards the pending new item without touching the source.</summary>
    public void CancelNew()
    {
        if (_pendingNew is not { } item) return;

        _pendingNew = null;
        RemoveFromMirrors(item);
        NewItemCanceled?.Invoke(this, new EditCommittedEventArgs(item));
    }

    // ---- Edit --------------------------------------------------------------------------------------

    /// <summary>Begins editing <paramref name="item"/>: raises <see cref="BeginningEdit"/> (cancelable),
    /// snapshots every bound property, and calls <see cref="IEditableObject.BeginEdit"/> when implemented.</summary>
    /// <returns><see langword="true"/> when the item is now in edit mode.</returns>
    public bool EditItem(object item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (!CanEditItems) throw new InvalidOperationException("Editing is not allowed on this view.");
        if (!_allItems.Contains(item)) throw new InvalidOperationException("The item is not in the view.");

        if (ReferenceEquals(_editItem, item)) return true;

        if (_pendingNew is not null) CommitNew();

        // Only one item at a time: an in-flight edit is cancelled.
        if (_editItem is not null) CancelEdit();

        var beginning = new BeginningEditEventArgs(item);
        BeginningEdit?.Invoke(this, beginning);
        if (beginning.Cancel) return false;

        _editItem = item;
        // Always snapshot (cheap, works for any POCO). IEditableObject is a hook in addition to
        // the snapshot, never a replacement for it — unlike the reference, which picked one or the
        // other by type test. Only restorable properties are read: a calculated column nobody
        // commits to is neither queried here nor written back on cancel.
        _editSnapshot = ItemProperties
            .Where(p => p.IsRestorableOnCancel)
            .Select(p => (p, p.GetValue(item)))
            .ToList();

        (item as IEditableObject)?.BeginEdit();
        return true;
    }

    /// <summary>Commits the edit: raises <see cref="CommittingEdit"/> (cancelable), then <see cref="EditCommitted"/>.</summary>
    /// <exception cref="InvalidOperationException"><see cref="CommittingEdit"/> was cancelled; the item stays in edit mode.</exception>
    public void CommitEdit()
    {
        if (_editItem is not { } item) return;

        var committing = new CommittingEditEventArgs(item);
        CommittingEdit?.Invoke(this, committing);

        if (committing.Cancel)
        {
            throw new InvalidOperationException("The edit was rejected by a CommittingEdit handler.");
        }

        _editItem = null;
        _editSnapshot = null;

        (item as IEditableObject)?.EndEdit();
        EditCommitted?.Invoke(this, new EditCommittedEventArgs(item));
    }

    /// <summary>
    /// Cancels the edit: restores the snapshot and calls <see cref="IEditableObject.CancelEdit"/>
    /// when implemented. <see cref="EditCanceled"/> is raised even when a restore throws, so the
    /// grid never keeps an editor open on an edit the view has already ended.
    /// </summary>
    public void CancelEdit()
    {
        if (_editItem is not { } item) return;

        // Ended first: a handler re-entering the view sees no edit in flight.
        _editItem = null;
        var snapshot = _editSnapshot;
        _editSnapshot = null;

        try
        {
            if (snapshot is not null)
            {
                foreach (var (property, value) in snapshot)
                {
                    if (!property.IsReadOnly) property.SetValue(item, value);
                }
            }
        }
        finally
        {
            try
            {
                (item as IEditableObject)?.CancelEdit();
            }
            finally
            {
                EditCanceled?.Invoke(this, new EditCommittedEventArgs(item));
            }
        }
    }

    // ---- Remove ------------------------------------------------------------------------------------

    /// <summary>Removes <paramref name="item"/> from the source after a cancelable <see cref="RemovingItem"/>.</summary>
    /// <returns><see langword="true"/> when the item was removed (or handled).</returns>
    public bool Remove(object item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (!CanRemoveItems) throw new InvalidOperationException("The source cannot remove items.");

        if (!_allItems.Contains(item)) return false;

        // A pending new item is simply discarded; an item in edit has its edit cancelled.
        if (ReferenceEquals(_pendingNew, item))
        {
            CancelNew();
            return true;
        }

        if (ReferenceEquals(_editItem, item)) CancelEdit();

        var index = _items.IndexOf(item);
        var removing = new RemovingItemEventArgs(item, index);
        RemovingItem?.Invoke(this, removing);
        if (removing.Cancel) return false;

        if (!removing.Handled && Source is IList list)
        {
            list.Remove(item);
            // The source's own notification mirrors the removal; for a silent source we do it.
            if (!ReferenceEquals(_notifyingSource, Source)) RemoveFromMirrors(item);
        }
        else
        {
            RemoveFromMirrors(item);
        }

        ItemRemoved?.Invoke(this, new ItemRemovedEventArgs(item, index));
        return true;
    }

    /// <summary>Removes an item from the view's bookkeeping (mirror, view, tracking, groups) and raises Remove.</summary>
    private void RemoveFromMirrors(object item)
    {
        var index = _items.IndexOf(item);
        if (index >= 0)
        {
            _items.RemoveAt(index);
            OnCountChanged();
            OnCollectionChanged(new System.Collections.Specialized.NotifyCollectionChangedEventArgs(
                System.Collections.Specialized.NotifyCollectionChangedAction.Remove, item, index));
        }

        _allItems.Remove(item);
        Untrack(item);
        GroupsRemove(item);
    }

    /// <summary>Cancels any in-flight edit and pending new item (on refresh / source change), raising their canceled events.</summary>
    private void EndTransactions()
    {
        if (_editItem is not null) CancelEdit();
        if (_pendingNew is not null) CancelNew();
    }

    /// <summary>
    /// Ends the edit when <paramref name="oldItem"/> is the item being edited and is leaving the
    /// source (removed, or replaced by a different item). Called after the item was untracked, so
    /// the snapshot restore raises no relays for an item the view no longer holds.
    /// </summary>
    private void CancelEditIfLeaving(object? oldItem, object? newItem)
    {
        if (oldItem is not null && !ReferenceEquals(oldItem, newItem) && ReferenceEquals(_editItem, oldItem))
        {
            CancelEdit();
        }
    }
}
