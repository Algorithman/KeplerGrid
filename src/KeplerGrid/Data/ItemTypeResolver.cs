using System.Collections;
using System.Reflection;

namespace KeplerGrid.Data;

/// <summary>
/// Determines the item type of an items source.
/// </summary>
/// <remarks>
/// Resolution never fails and never depends on the source having items — an empty collection
/// of a known element type resolves exactly like a full one. The rules, in priority order:
/// <list type="number">
/// <item>An explicitly supplied <c>itemType</c>.</item>
/// <item>Array element type.</item>
/// <item>A public indexer returning <see cref="IList"/>-style items (<c>this[int]</c>).</item>
/// <item><see cref="IEnumerable{T}"/>'s type argument, walking all implemented interfaces.</item>
/// <item>The runtime type of the first item.</item>
/// <item><see cref="object"/> as a last resort.</item>
/// </list>
/// </remarks>
public static class ItemTypeResolver
{
    /// <summary>Resolves the item type of <paramref name="source"/>.</summary>
    public static Type Resolve(IEnumerable? source, Type? itemType = null)
    {
        if (itemType is not null)
        {
            return itemType;
        }

        if (source is null)
        {
            return typeof(object);
        }

        return ResolveFromType(source.GetType()) ?? ResolveFromFirstItem(source) ?? typeof(object);
    }

    /// <summary>Resolves the item type from an enumeration type alone (no instance needed).</summary>
    public static Type? ResolveFromType(Type? enumerationType)
    {
        if (enumerationType is null)
        {
            return null;
        }

        if (enumerationType.IsArray)
        {
            return enumerationType.GetElementType();
        }

        // A typed list exposes its element type through a public int indexer.
        var indexer = enumerationType.GetProperty("Item", BindingFlags.Public | BindingFlags.Instance, null, null, new[] { typeof(int) }, null);
        if (indexer?.PropertyType is { } indexed && indexed != typeof(object))
        {
            return indexed;
        }

        // IEnumerable<T> — directly or on any implemented interface. Most specific first, so
        // a class implementing both IEnumerable<Derived> and IEnumerable<Base> picks Derived.
        var candidates = new List<Type>();
        foreach (var iface in enumerationType.GetInterfaces().Prepend(enumerationType))
        {
            if (iface.IsGenericType && iface.GetGenericTypeDefinition() == typeof(IEnumerable<>))
            {
                candidates.Add(iface.GetGenericArguments()[0]);
            }
        }

        if (candidates.Count == 0)
        {
            return null;
        }

        return candidates.OrderByDescending(c => c, TypeSpecificityComparer.Instance).First();
    }

    private static Type? ResolveFromFirstItem(IEnumerable source)
    {
        foreach (var item in source)
        {
            if (item is not null)
            {
                return item.GetType();
            }
        }

        return null;
    }

    /// <summary>Orders types so the most specific wins: a derived type precedes its bases, a class precedes an interface.</summary>
    private sealed class TypeSpecificityComparer : IComparer<Type>
    {
        public static readonly TypeSpecificityComparer Instance = new();

        public int Compare(Type? x, Type? y)
        {
            if (ReferenceEquals(x, y)) return 0;
            if (x is null) return -1;
            if (y is null) return 1;

            // x is more specific than y when x is assignable to y (x derives from / implements y)
            // but not vice versa. A class also beats an interface it is unrelated to.
            var xMoreSpecific = (y.IsAssignableFrom(x) && !x.IsAssignableFrom(y))
                                || (x.IsClass && y.IsInterface && !x.IsAssignableFrom(y));
            var yMoreSpecific = (x.IsAssignableFrom(y) && !y.IsAssignableFrom(x))
                                || (y.IsClass && x.IsInterface && !y.IsAssignableFrom(x));

            if (xMoreSpecific) return -1;
            if (yMoreSpecific) return 1;

            return string.CompareOrdinal(x.FullName, y.FullName);
        }
    }
}
