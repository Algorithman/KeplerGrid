using System.Collections.ObjectModel;
using KeplerGrid.Data;

namespace KeplerGrid;

/// <summary>Where a detail band shows nothing but its content.</summary>
public delegate DetailConfiguration? DetailConfigurationSelector(object item, string relationName);

/// <summary>
/// How one detail relation is presented: its own column set (resolved against the detail's
/// item properties), band height, toggle permission — and, recursively, the detail
/// configurations of the children themselves. Configurations reference their relation by
/// <see cref="RelationName"/>; the data half lives in the view's
/// <c>DetailDescriptions</c>.
/// </summary>
public sealed class DetailConfiguration
{
    /// <summary>The band's height in pixels (≈ a header plus a few child rows). Must be positive.</summary>
    public double DetailHeight { get; set; } = 150;

    /// <summary>The relation this configures; matches a <c>DetailDescription.RelationName</c> on the view.</summary>
    public string RelationName { get; }

    /// <summary>The title the band shows above the nested grid; <see langword="null"/> shows none.</summary>
    public string? Title { get; set; }

    /// <summary>Whether this relation renders at all. Default <see langword="true"/>.</summary>
    public bool Visible { get; set; } = true;

    /// <summary>Whether the master rows offer a toggle for this relation. Default <see langword="true"/>.</summary>
    public bool AllowDetailToggle { get; set; } = true;

    /// <summary>Whether unconfigured columns are generated from the detail's item properties. Default <see langword="true"/>.</summary>
    public bool AutoCreateColumns { get; set; } = true;

    /// <summary>The detail's own column set.</summary>
    public ColumnCollection Columns { get; } = new();

    /// <summary>
    /// The relation's grouping levels, outermost first. Every nested grid of this relation
    /// adopts this very collection, so a level added here (or from any band's own group-by
    /// bar) groups all of them — and the master grid's hierarchical group-by shows the same
    /// levels live.
    /// </summary>
    public GroupDescriptionCollection GroupDescriptions { get; } = new();

    /// <summary>The relation's sort, shared by every nested grid of this relation; a detail chip's click toggles here.</summary>
    public SortDescriptionCollection SortDescriptions { get; } = new();

    /// <summary>The detail relations of the children — recursive nesting.</summary>
    public DetailConfigurationCollection DetailConfigurations { get; } = new();

    internal bool IsAutoCreated { get; set; }

    public DetailConfiguration(string relationName)
    {
        if (string.IsNullOrWhiteSpace(relationName))
        {
            throw new ArgumentException("A detail configuration needs a relation name.", nameof(relationName));
        }

        RelationName = relationName;
    }
}

/// <summary>A master's detail configurations, keyed by <see cref="DetailConfiguration.RelationName"/>.</summary>
public sealed class DetailConfigurationCollection : ObservableCollection<DetailConfiguration>
{
    /// <summary>The configuration with the given relation name, or <see langword="null"/>.</summary>
    public DetailConfiguration? this[string relationName] =>
        this.FirstOrDefault(c => string.Equals(c.RelationName, relationName, StringComparison.OrdinalIgnoreCase));

    /// <summary>The index of the configuration with the given relation name, or -1.</summary>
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

    protected override void InsertItem(int index, DetailConfiguration item)
    {
        ArgumentNullException.ThrowIfNull(item);

        var existingIndex = IndexOf(item.RelationName);
        if (existingIndex >= 0)
        {
            if (!this[existingIndex].IsAutoCreated)
            {
                throw new InvalidOperationException($"A detail configuration for '{item.RelationName}' is already in the collection.");
            }

            SetItem(existingIndex, item);
            return;
        }

        base.InsertItem(index, item);
    }

    protected override void SetItem(int index, DetailConfiguration item)
    {
        ArgumentNullException.ThrowIfNull(item);

        var existing = this[index];
        if (!string.Equals(existing.RelationName, item.RelationName, StringComparison.OrdinalIgnoreCase)
            && this[item.RelationName] is not null)
        {
            throw new InvalidOperationException($"A detail configuration for '{item.RelationName}' is already in the collection.");
        }

        base.SetItem(index, item);
    }
}

/// <summary>The arguments of the grid's cancelable <c>DetailsExpanding</c>/<c>DetailsCollapsing</c> events.</summary>
public sealed class DetailsExpansionCancelEventArgs(object item) : System.ComponentModel.CancelEventArgs
{
    /// <summary>The master item whose details are toggling.</summary>
    public object Item { get; } = item;
}

/// <summary>The arguments of the grid's <c>DetailsExpanded</c>/<c>DetailsCollapsed</c> events.</summary>
public sealed class DetailsExpansionEventArgs(object item)
{
    /// <summary>The master item whose details toggled.</summary>
    public object Item { get; } = item;
}
