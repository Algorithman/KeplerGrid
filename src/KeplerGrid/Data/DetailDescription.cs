using System.Collections;

namespace KeplerGrid.Data;

/// <summary>
/// Describes one detail relation of a master item: how to obtain the child items for a parent
/// (<see cref="GetDetailsForParentItem"/>), what their shape is, and which detail relations the
/// children themselves expose (<see cref="DetailDescriptions"/> — recursion). Descriptions are
/// data-layer objects, deliberately free of any UI type; a <c>DetailConfiguration</c> on the
/// grid describes how a relation is presented.
/// <para>
/// <see cref="GetDetailsForParentItem"/> is the lazy-load hook: the grid invokes it only when a
/// master row's detail is expanded. Ship a built-in description (property path, self-enumerable,
/// event-based) or derive from this class — an EF- or service-backed relation overrides
/// <see cref="GetDetailsForParentItem"/> and fetches on demand.
/// </para>
/// </summary>
public abstract class DetailDescription
{
    protected DetailDescription(string relationName)
    {
        if (string.IsNullOrWhiteSpace(relationName))
        {
            throw new ArgumentException("A detail description needs a relation name.", nameof(relationName));
        }

        RelationName = relationName;
    }

    /// <summary>The relation's identity inside its collection; detail configurations reference it by this name.</summary>
    public string RelationName { get; }

    /// <summary>Whether the detail's item properties are discovered automatically from the child items. Default <see langword="true"/>; an explicit <see cref="ItemProperties"/> takes precedence.</summary>
    public bool AutoCreateItemProperties { get; set; } = true;

    /// <summary>An explicit property schema for the detail level; <see langword="null"/> (the default) auto-creates from the child items.</summary>
    public ItemPropertyCollection? ItemProperties { get; set; }

    /// <summary>The detail relations the children themselves expose — recursive nesting.</summary>
    public DetailDescriptionCollection DetailDescriptions { get; } = new();

    /// <summary>Whether this description was created by the view's auto-scan rather than by hand (the grid's configuration sync treats them differently).</summary>
    internal bool IsAutoCreated { get; set; }

    /// <summary>
    /// The child items of <paramref name="parentItem"/>. Called only when a master row's detail
    /// expands; return <see langword="null"/> when this parent has no detail data (its band
    /// renders an empty nested grid).
    /// </summary>
    public abstract IEnumerable? GetDetailsForParentItem(object parentItem);
}
