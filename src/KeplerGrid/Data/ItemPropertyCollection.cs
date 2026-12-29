using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;

namespace KeplerGrid.Data;

/// <summary>
/// The ordered set of <see cref="ItemProperty"/> describing an item type, with lookup by name.
/// </summary>
/// <remarks>
/// A property becomes sealed when added. The collection raises change notifications so the view
/// layer can react to properties being added or removed at runtime (e.g. when an empty source
/// receives its first item and the shape becomes known).
/// </remarks>
public sealed class ItemPropertyCollection : ObservableCollection<ItemProperty>
{
    private readonly Dictionary<string, ItemProperty> _byName = new(StringComparer.OrdinalIgnoreCase);
    private Type? _itemType;

    /// <summary>The item type every property in this collection is bound to, or <see langword="null"/> while empty.</summary>
    public Type? ItemType
    {
        get => _itemType;
        set
        {
            if (Count > 0)
            {
                throw new InvalidOperationException("The item type cannot be changed once properties have been added.");
            }

            _itemType = value;
        }
    }

    public ItemPropertyCollection()
    {
    }

    public ItemPropertyCollection(IEnumerable<ItemProperty> properties)
    {
        foreach (var property in properties)
        {
            Add(property);
        }
    }

    /// <summary>Looks a property up by name. Returns <see langword="null"/> when absent.</summary>
    public ItemProperty? this[string name] => _byName.GetValueOrDefault(name);

    /// <summary>Tries to look a property up by name.</summary>
    public bool TryGetValue(string name, [NotNullWhen(true)] out ItemProperty? property) =>
        _byName.TryGetValue(name, out property);

    /// <summary>Discovers and binds every public property of <paramref name="itemType"/>.</summary>
    public static ItemPropertyCollection FromType(Type itemType)
    {
        ArgumentNullException.ThrowIfNull(itemType);

        var collection = new ItemPropertyCollection { ItemType = itemType };
        foreach (var discovered in PropertyDiscovery.Discover(itemType))
        {
            collection.Add(ItemProperty.Bound(itemType, discovered.Name));
        }

        return collection;
    }

    protected override void InsertItem(int index, ItemProperty item)
    {
        ArgumentNullException.ThrowIfNull(item);
        ValidateNewcomer(item);

        item.Seal();
        _byName.Add(item.Name, item);
        _itemType ??= item.ItemType;

        base.InsertItem(index, item);
    }

    protected override void RemoveItem(int index)
    {
        var item = this[index];
        _byName.Remove(item.Name);
        base.RemoveItem(index);
    }

    protected override void SetItem(int index, ItemProperty item)
    {
        ArgumentNullException.ThrowIfNull(item);
        ValidateNewcomer(item);

        _byName.Remove(this[index].Name);
        item.Seal();
        _byName.Add(item.Name, item);
        base.SetItem(index, item);
    }

    protected override void ClearItems()
    {
        _byName.Clear();
        _itemType = null;
        base.ClearItems();
    }

    private void ValidateNewcomer(ItemProperty item)
    {
        if (_byName.ContainsKey(item.Name))
        {
            throw new InvalidOperationException($"A property named '{item.Name}' is already in the collection.");
        }

        // Unbound properties carry no item type and so never conflict.
        if (_itemType is not null && item.ItemType is not null && item.ItemType != _itemType)
        {
            throw new InvalidOperationException(
                $"Property '{item.Name}' is bound to '{item.ItemType.Name}' but the collection describes '{_itemType.Name}'.");
        }
    }
}
