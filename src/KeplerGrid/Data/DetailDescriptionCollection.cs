using System.Collections.ObjectModel;

namespace KeplerGrid.Data;

/// <summary>
/// A master's detail relations, keyed by <see cref="DetailDescription.RelationName"/> (lookup is
/// case-insensitive, matching the item-property lookup). Adding two descriptions with the same
/// name throws — one relation, one description.
/// </summary>
public sealed class DetailDescriptionCollection : ObservableCollection<DetailDescription>
{
    /// <summary>The description with the given relation name, or <see langword="null"/>.</summary>
    public DetailDescription? this[string relationName] =>
        this.FirstOrDefault(d => string.Equals(d.RelationName, relationName, StringComparison.OrdinalIgnoreCase));

    /// <summary>The index of the description with the given relation name, or -1.</summary>
    public int IndexOf(string relationName)
    {
        for (var i = 0; i < Count; i++)
        {
            if (string.Equals(this[i].RelationName, relationName, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    protected override void InsertItem(int index, DetailDescription item)
    {
        ArgumentNullException.ThrowIfNull(item);

        var existingIndex = IndexOf(item.RelationName);
        if (existingIndex >= 0)
        {
            // A hand-added description replaces an auto-created one with the same relation
            // (the auto-scan ran first); two hand-added descriptions for one relation conflict.
            if (!this[existingIndex].IsAutoCreated)
            {
                throw new InvalidOperationException($"A detail description for '{item.RelationName}' is already in the collection.");
            }

            SetItem(existingIndex, item);
            return;
        }

        base.InsertItem(index, item);
    }

    protected override void SetItem(int index, DetailDescription item)
    {
        ArgumentNullException.ThrowIfNull(item);

        var existing = this[index];
        if (!string.Equals(existing.RelationName, item.RelationName, StringComparison.OrdinalIgnoreCase)
            && this[item.RelationName] is not null)
        {
            throw new InvalidOperationException($"A detail description for '{item.RelationName}' is already in the collection.");
        }

        base.SetItem(index, item);
    }
}
