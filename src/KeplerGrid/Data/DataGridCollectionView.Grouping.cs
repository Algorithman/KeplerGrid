using System.Collections.ObjectModel;
using System.Collections.Specialized;

namespace KeplerGrid.Data;

/// <summary>An observable list of <see cref="GroupDescription"/>s, in level order.</summary>
public sealed class GroupDescriptionCollection : ObservableCollection<GroupDescription>
{
    /// <summary>Maximum number of levels; -1 for unlimited. Set by the view.</summary>
    public int MaxLevels { get; set; } = -1;

    /// <summary>Whether the given property is already a group level.</summary>
    public bool ContainsProperty(string propertyName) =>
        this.Any(d => string.Equals(d.PropertyName, propertyName, StringComparison.OrdinalIgnoreCase));

    protected override void InsertItem(int index, GroupDescription item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (MaxLevels >= 0 && Count >= MaxLevels)
        {
            return;   // silently refuse beyond the cap, like MaxSortLevels
        }

        base.InsertItem(index, item);
    }
}

public sealed partial class DataGridCollectionView
{
    private GroupDescriptionCollection? _groupDescriptions;
    private Group _rootGroup = Group.CreateRoot();
    private readonly HashSet<IReadOnlyList<object?>> _expandedKeys = new(KeyPathComparer.Instance);

    /// <summary>The grouping levels, outermost first. Adding a level regroups the view.</summary>
    public GroupDescriptionCollection GroupDescriptions => _groupDescriptions ??= CreateGroupDescriptions();

    /// <summary>Maximum number of group levels; -1 for unlimited. Only applies when adding a level.</summary>
    public int MaxGroupLevels
    {
        get => GroupDescriptions.MaxLevels;
        set => GroupDescriptions.MaxLevels = value;
    }

    /// <summary>The root of the group tree. Its children are the top-level groups. Never <see langword="null"/>.</summary>
    public Group RootGroup => _rootGroup;

    /// <summary><see langword="true"/> when at least one group level is active.</summary>
    public bool IsGrouped => GroupDescriptions.Count > 0;

    /// <summary>Raised after the group tree has been rebuilt (levels changed, filter changed, items added or moved).</summary>
    public event EventHandler? GroupsChanged;

    /// <summary>Raised before a group is expanded. Set <see cref="CancelEventArgs.Cancel"/> to prevent it.</summary>
    public event EventHandler<GroupExpansionEventArgs>? GroupExpanding;

    /// <summary>Raised before a group is collapsed. Set <see cref="CancelEventArgs.Cancel"/> to prevent it.</summary>
    public event EventHandler<GroupExpansionEventArgs>? GroupCollapsing;

    private GroupDescriptionCollection CreateGroupDescriptions()
    {
        var collection = new GroupDescriptionCollection();
        collection.CollectionChanged += OnGroupDescriptionsChanged;
        return collection;
    }

    private void OnGroupDescriptionsChanged(object? sender, NotifyCollectionChangedEventArgs e) => RebuildGroups();

    /// <summary>
    /// Adopts an externally owned collection as this view's grouping levels — the hierarchical
    /// group-by shares a detail configuration's collection with every nested view, so an edit
    /// from any side regroups all of them. Replaces a lazily created (or previously adopted)
    /// collection; the old one's listener is unhooked.
    /// </summary>
    internal void AdoptGroupDescriptions(GroupDescriptionCollection collection)
    {
        if (_groupDescriptions is { } existing)
        {
            existing.CollectionChanged -= OnGroupDescriptionsChanged;
        }

        _groupDescriptions = collection;
        GroupDescriptionsAdopted = true;
        collection.CollectionChanged += OnGroupDescriptionsChanged;
        if (collection.Count > 0)
        {
            RebuildGroups();   // the adopted levels take effect at once
        }
    }

    /// <summary>Whether <see cref="GroupDescriptions"/> is an externally owned (shared) collection; the grid's mirror yields to it.</summary>
    internal bool GroupDescriptionsAdopted { get; private set; }

    // ---- Construction -----------------------------------------------------------------------

    /// <summary>Rebuilds the whole tree from the filtered view, preserving expansion by key path.</summary>
    private void RebuildGroups()
    {
        _rootGroup = Group.CreateRoot();
        foreach (var item in _items)
        {
            InsertIntoTree(item);
        }

        // Groups that are new start per their description's InitiallyExpanded; groups seen
        // before keep the state the user chose.
        if (IsGrouped) ApplyInitialExpansion(_rootGroup);

        GroupsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void InsertIntoTree(object item)
    {
        var node = _rootGroup;
        foreach (var description in GroupDescriptions)
        {
            var key = GetGroupKey(description, item);
            ItemProperties.TryGetValue(description.PropertyName, out var property);
            node = node.GetOrCreateChild(key, description, property?.SortComparer);
        }

        node.AddLeaf(item);
    }

    private object? GetGroupKey(GroupDescription description, object item) =>
        ItemProperties.TryGetValue(description.PropertyName, out var property) ? property.GetValue(item) : null;

    private void ApplyInitialExpansion(Group parent)
    {
        foreach (var child in parent.Children)
        {
            if (_expandedKeys.Contains(child.KeyPath))
            {
                child.IsExpanded = true;
            }
            else if (child.Description?.InitiallyExpanded == true)
            {
                child.IsExpanded = true;
                _expandedKeys.Add(child.KeyPath);
            }

            ApplyInitialExpansion(child);
        }
    }

    // ---- Incremental maintenance -------------------------------------------------------------

    /// <summary>Adds an item to the tree (an item that just entered the view).</summary>
    private void GroupsAdd(object item)
    {
        if (!IsGrouped) return;
        InsertIntoTree(item);
        GroupsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Removes an item from the tree and prunes groups left empty.</summary>
    private void GroupsRemove(object item)
    {
        if (!IsGrouped) return;

        var node = FindLeafGroup(item);
        if (node is null) return;

        // LeafItems is built by AddLeaf in view order; remove by identity.
        var removed = node.RemoveLeaf(item);
        if (!removed) return;

        // Prune upwards.
        for (var g = node; g is not null && !g.IsRoot; g = g.Parent)
        {
            if (!g.RemoveIfEmpty()) break;
        }

        GroupsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Finds the leaf group holding <paramref name="item"/> by identity. Deliberately does not
    /// re-derive the key from the item: when a group key property has just changed, the item
    /// still sits under its old key, which is exactly the group it must leave.
    /// </summary>
    private Group? FindLeafGroup(object item)
    {
        foreach (var leaf in EnumerateAll(_rootGroup))
        {
            foreach (var candidate in leaf.LeafItems)
            {
                if (ReferenceEquals(candidate, item)) return leaf;
            }
        }

        return null;
    }

    private static bool KeyEquals(object? a, object? b, GroupDescription description)
    {
        if (a is null || b is null) return a is null && b is null;
        var comparer = description.Comparer;
        return comparer is not null ? comparer.Compare(a, b) == 0 : DefaultValueComparer.Instance.Compare(a, b) == 0;
    }

    /// <summary>Re-buckets an item whose group key may have changed.</summary>
    private void GroupsItemChanged(object item, string? propertyName)
    {
        if (!IsGrouped) return;
        if (propertyName is not null && !GroupDescriptions.ContainsProperty(propertyName)) return;

        GroupsRemove(item);
        InsertIntoTree(item);
        GroupsChanged?.Invoke(this, EventArgs.Empty);
    }

    // ---- Expansion -------------------------------------------------------------------------------

    public void ExpandGroup(Group group)
    {
        ArgumentNullException.ThrowIfNull(group);
        if (group.IsExpanded || group.IsRoot) return;

        var e = new GroupExpansionEventArgs(group);
        GroupExpanding?.Invoke(this, e);
        if (e.Cancel) return;

        SetExpanded(group, true);
        GroupsChanged?.Invoke(this, EventArgs.Empty);   // the visible walk changes with the expansion
    }

    public void CollapseGroup(Group group)
    {
        ArgumentNullException.ThrowIfNull(group);
        if (!group.IsExpanded || group.IsRoot) return;

        var e = new GroupExpansionEventArgs(group);
        GroupCollapsing?.Invoke(this, e);
        if (e.Cancel) return;

        SetExpanded(group, false);
        GroupsChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ToggleGroupExpansion(Group group)
    {
        if (group.IsExpanded) CollapseGroup(group);
        else ExpandGroup(group);
    }

    public void ExpandAllGroups()
    {
        foreach (var g in EnumerateAll(_rootGroup)) SetExpanded(g, true);
        GroupsChanged?.Invoke(this, EventArgs.Empty);
    }

    public void CollapseAllGroups()
    {
        foreach (var g in EnumerateAll(_rootGroup)) SetExpanded(g, false);
        GroupsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void SetExpanded(Group group, bool expanded)
    {
        group.IsExpanded = expanded;
        if (expanded) _expandedKeys.Add(group.KeyPath);
        else _expandedKeys.Remove(group.KeyPath);
    }

    private static IEnumerable<Group> EnumerateAll(Group root)
    {
        var stack = new Stack<Group>();
        foreach (var c in root.Children) stack.Push(c);
        while (stack.Count > 0)
        {
            var g = stack.Pop();
            yield return g;
            foreach (var c in g.Children) stack.Push(c);
        }
    }

    // ---- Flattened walk -----------------------------------------------------------------------------

    /// <summary>
    /// The rows to display, in order: for each group, its header, then (if expanded) its nested
    /// groups and items, then its footer. Collapsed groups contribute only their header and footer.
    /// </summary>
    public IEnumerable<GroupRow> GetVisibleRows()
    {
        if (!IsGrouped)
        {
            foreach (var item in _items) yield return new GroupRow(RowKind.Item, item, null, 0);
            yield break;
        }

        foreach (var row in Walk(_rootGroup)) yield return row;
    }

    private static IEnumerable<GroupRow> Walk(Group group)
    {
        foreach (var child in group.Children)
        {
            yield return new GroupRow(RowKind.GroupHeader, null, child, child.Level);

            if (child.IsExpanded)
            {
                foreach (var nested in Walk(child)) yield return nested;

                foreach (var item in child.LeafItems)
                {
                    yield return new GroupRow(RowKind.Item, item, child, child.Level);
                }
            }

            yield return new GroupRow(RowKind.GroupFooter, null, child, child.Level);
        }
    }

    /// <summary>Compares key paths (lists of keys) by element, null-safe.</summary>
    private sealed class KeyPathComparer : IEqualityComparer<IReadOnlyList<object?>>
    {
        public static readonly KeyPathComparer Instance = new();

        public bool Equals(IReadOnlyList<object?>? x, IReadOnlyList<object?>? y)
        {
            if (x is null || y is null || x.Count != y.Count) return false;
            for (var i = 0; i < x.Count; i++)
            {
                if (!ValuesEqual(x[i], y[i])) return false;
            }

            return true;
        }

        public int GetHashCode(IReadOnlyList<object?> obj)
        {
            var hash = new HashCode();
            foreach (var v in obj)
            {
                hash.Add(v?.GetType());
                hash.Add(v);
            }
            return hash.ToHashCode();
        }

        private static bool ValuesEqual(object? a, object? b)
        {
            if (a is null || b is null) return a is null && b is null;
            if (a.Equals(b)) return true;
            return DefaultValueComparer.Instance.Compare(a, b) == 0;
        }
    }
}
