using System.Collections;
using System.ComponentModel;

namespace KeplerGrid.Data;

/// <summary>Describes one grouping level: items are bucketed by the value of a property.</summary>
public sealed record GroupDescription
{
    public GroupDescription(string propertyName, SortDirection sortDirection = SortDirection.Ascending, IComparer? comparer = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(propertyName);
        PropertyName = propertyName;
        SortDirection = sortDirection;
        Comparer = comparer;
    }

    /// <summary>The property whose value is the group key. Case-insensitive.</summary>
    public string PropertyName { get; }

    /// <summary>Order of the groups at this level by key. Default <see cref="SortDirection.Ascending"/>.</summary>
    public SortDirection SortDirection { get; init; } = SortDirection.Ascending;

    /// <summary>Comparer for group keys. <see langword="null"/> uses the property's <see cref="ItemProperty.SortComparer"/>, then the default comparison.</summary>
    public IComparer? Comparer { get; init; }

    /// <summary>Whether groups at this level start expanded. Default <see langword="false"/>.</summary>
    public bool InitiallyExpanded { get; init; }

    public override string ToString() => $"{PropertyName} {SortDirection}";
}

/// <summary>The kind of row a flattened walk yields.</summary>
public enum RowKind
{
    /// <summary>A data row.</summary>
    Item,
    /// <summary>A group's header row.</summary>
    GroupHeader,
    /// <summary>A group's footer row.</summary>
    GroupFooter,
    /// <summary>The grid's insertion row: a blank placeholder for creating a new item, not backed by a view item.</summary>
    InsertionRow,
    /// <summary>A detail band: hosts a nested grid under an expanded master row. Injected by the grid into the walk — the view never produces it.</summary>
    DetailBand,
    /// <summary>A flattened detail item: a child row rendered inline under its expanded master (flattened-tree mode). Its item belongs to the relation, not the view. Injected by the grid into the walk.</summary>
    DetailItem
}

/// <summary>One row of the flattened display walk: an item, or a group header/footer.</summary>
public sealed record GroupRow(RowKind Kind, object? Item, Group? Group, int Level)
{
    public bool IsItem => Kind == RowKind.Item;
    public bool IsGroupHeader => Kind == RowKind.GroupHeader;
    public bool IsGroupFooter => Kind == RowKind.GroupFooter;
}

/// <summary>A node of the group tree. The root has no key and level -1.</summary>
public sealed partial class Group
{
    private readonly List<Group> _children = new();
    private readonly List<object> _leafItems = new();
    private List<object>? _items;

    internal Group(object? key, int level, Group? parent, GroupDescription? description)
    {
        Key = key;
        Level = level;
        Parent = parent;
        Description = description;
    }

    internal static Group CreateRoot() => new(null, -1, null, null);

    /// <summary>The group key: the property value shared by the group's items. <see langword="null"/> for the root.</summary>
    public object? Key { get; }

    /// <summary>Zero-based depth. <c>-1</c> for the root.</summary>
    public int Level { get; }

    public Group? Parent { get; }

    /// <summary>The description this level was built from; <see langword="null"/> for the root.</summary>
    public GroupDescription? Description { get; }

    public IReadOnlyList<Group> Children => _children;

    /// <summary>Items directly in this group (its own leaves, not those of nested groups).</summary>
    public IReadOnlyList<object> LeafItems => _leafItems;

    /// <summary>All items under this group, including those in nested groups, in view order.</summary>
    public IReadOnlyList<object> Items => _items ??= ComputeItems();

    /// <summary>Number of items under this group, including nested ones.</summary>
    public int ItemCount => _leafItems.Count + _children.Sum(c => c.ItemCount);

    public bool IsExpanded { get; internal set; }

    public bool IsRoot => Level < 0;

    /// <summary>The keys from the root to this group, identifying it across rebuilds.</summary>
    internal IReadOnlyList<object?> KeyPath
    {
        get
        {
            var path = new List<object?>();
            for (var g = this; g is not null && !g.IsRoot; g = g.Parent) path.Insert(0, g.Key);
            return path;
        }
    }

    internal void AddLeaf(object item)
    {
        _leafItems.Add(item);
        InvalidateItems();
    }

    internal bool RemoveLeaf(object item)
    {
        // Identity-based: records and key-equal entities must not remove each other.
        for (var i = 0; i < _leafItems.Count; i++)
        {
            if (ReferenceEquals(_leafItems[i], item))
            {
                _leafItems.RemoveAt(i);
                InvalidateItems();
                return true;
            }
        }

        return false;
    }

    internal void InvalidateItems()
    {
        _items = null;
        for (var p = Parent; p is not null; p = p.Parent) p._items = null;
    }

    internal Group GetOrCreateChild(object? key, GroupDescription description, IComparer? propertyComparer = null)
    {
        // Children are kept sorted by key; find or insert at the sorted position.
        var comparer = new KeyComparer(description, propertyComparer);
        var lo = 0;
        var hi = _children.Count;
        while (lo < hi)
        {
            var mid = lo + ((hi - lo) >> 1);
            if (comparer.Compare(_children[mid].Key, key) < 0) lo = mid + 1;
            else hi = mid;
        }

        if (lo < _children.Count && comparer.Compare(_children[lo].Key, key) == 0) return _children[lo];

        var child = new Group(key, Level + 1, this, description);
        _children.Insert(lo, child);
        return child;
    }

    internal bool RemoveIfEmpty()
    {
        if (_leafItems.Count > 0 || _children.Count > 0) return false;
        Parent?._children.Remove(this);
        return true;
    }

    private List<object> ComputeItems()
    {
        var result = new List<object>();
        // Nested groups come first in key order, then this group's own leaves (items whose
        // deeper key is null sit at this level when grouping stops early).
        foreach (var child in _children) result.AddRange(child.Items);
        result.AddRange(_leafItems);
        return result;
    }

    public override string ToString() => IsRoot ? "(root)" : $"[{Level}] {Key} ({ItemCount})";

    /// <summary>Orders group keys: nulls first ascending / last descending, else by the level's comparer, then the property's, then the default comparison.</summary>
    private sealed class KeyComparer(GroupDescription description, IComparer? propertyComparer) : IComparer<object?>
    {
        public int Compare(object? x, object? y)
        {
            if (ReferenceEquals(x, y)) return 0;
            var descending = description.SortDirection == SortDirection.Descending;

            if (x is null || y is null)
            {
                var c = x is null ? -1 : 1;
                return descending ? -c : c;
            }

            var comparer = description.Comparer ?? propertyComparer ?? DefaultValueComparer.Instance;
            var result = comparer.Compare(x, y);
            return descending ? -result : result;
        }
    }
}

/// <summary>Data for <see cref="DataGridCollectionView.GroupExpanding"/> and <see cref="DataGridCollectionView.GroupCollapsing"/>.</summary>
public sealed partial class GroupExpansionEventArgs(Group group) : CancelEventArgs
{
    /// <summary>The group being expanded or collapsed.</summary>
    public Group Group { get; } = group;
}
