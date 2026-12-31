using System.Collections;

using System.ComponentModel;

namespace KeplerGrid.Data;

/// <summary>
/// A detail relation backed by a property of the parent item: the property's value is the
/// child enumerable (an <c>Orders.OrderLines</c> collection property, say). The accessor is
/// built lazily per parent type — the same pattern <see cref="ForeignKeyConfiguration"/> uses
/// for its lookups — so the parent type does not need to be known at configuration time.
/// </summary>
public sealed class PropertyDetailDescription : DetailDescription
{
    private PropertyPath? _path;
    private PropertyAccessor? _accessor;
    private Type? _accessorType;

    public PropertyDetailDescription(string propertyName) : base(propertyName)
    {
        _path = PropertyPath.Parse(propertyName);
    }

    /// <summary>
    /// Resolves the child item type from the property's type on <paramref name="parentItemType"/>
    /// (a typed enumerable exposes its element type); <see langword="null"/> when it cannot be
    /// inferred.
    /// </summary>
    public Type? TryResolveDetailItemType(Type parentItemType)
    {
        if (_path is null || _path.IsSelf || _path.Count != 1)
        {
            return null;
        }

        var property = parentItemType.GetProperty(_path.Segments[0].Name);
        return property is null ? null : ItemTypeResolver.ResolveFromType(property.PropertyType);
    }

    public override IEnumerable? GetDetailsForParentItem(object parentItem)
    {
        if (_path is null)
        {
            return null;
        }

        // The accessor is rebuilt when the parent's concrete type differs from the one it was
        // built for — one description serves many view instances over differently-typed parents.
        if (_accessor is null || _accessorType != parentItem.GetType())
        {
            _accessorType = parentItem.GetType();
            _accessor = PropertyAccessor.Create(_accessorType, _path);
        }

        return _accessor.GetValue(parentItem) as IEnumerable;
    }
}

/// <summary>
/// A detail relation where the parent item itself is the child enumerable (a list of lists).
/// </summary>
public sealed class EnumerableDetailDescription : DetailDescription
{
    public EnumerableDetailDescription(string relationName = "Children") : base(relationName)
    {
    }

    public override IEnumerable? GetDetailsForParentItem(object parentItem) => parentItem as IEnumerable;
}

/// <summary>The arguments of <see cref="QueryDetailsDetailDescription.QueryDetails"/>.</summary>
public sealed class QueryDetailsEventArgs(object parentItem)
{
    /// <summary>The parent whose details are asked for.</summary>
    public object ParentItem { get; } = parentItem;

    /// <summary>The child items; a handler that does not set them leaves the detail without data.</summary>
    public IEnumerable? Details { get; set; }
}

/// <summary>
/// A detail relation fetched by an event handler when the parent's detail expands — the
/// lazy-load hook for details that are fetched on demand (a service call, a query). The handler
/// sets <see cref="QueryDetailsEventArgs.Details"/>.
/// </summary>
public sealed class QueryDetailsDetailDescription : DetailDescription
{
    /// <summary>Raised when a parent's detail is expanded and its children are needed.</summary>
    public event EventHandler<QueryDetailsEventArgs>? QueryDetails;

    public QueryDetailsDetailDescription(string relationName) : base(relationName)
    {
    }

    public override IEnumerable? GetDetailsForParentItem(object parentItem)
    {
        var e = new QueryDetailsEventArgs(parentItem);
        QueryDetails?.Invoke(this, e);
        return e.Details;
    }
}

/// <summary>
/// A detail relation backed by an <see cref="IListSource"/> parent (the bindable-list shape).
/// Uses only <see cref="System.ComponentModel"/> — no System.Data dependency.
/// </summary>
public sealed class ListSourceDetailDescription : DetailDescription
{
    public ListSourceDetailDescription(string relationName = "List") : base(relationName)
    {
    }

    public override IEnumerable? GetDetailsForParentItem(object parentItem) =>
        parentItem is IListSource source ? source.GetList() : null;
}
