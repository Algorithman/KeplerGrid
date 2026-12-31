using System.Collections.Concurrent;
using System.Reflection;

namespace KeplerGrid.Data;

/// <summary>Describes a discoverable property of an item type before it becomes an <see cref="ItemProperty"/>.</summary>
public sealed record DiscoveredProperty
{
    internal DiscoveredProperty(PropertyInfo property, Type declaringType)
    {
        Property = property;
        DeclaringType = declaringType;
    }

    /// <summary>The reflected property.</summary>
    public PropertyInfo Property { get; }

    /// <summary>The type that declares this property. For interface items this is the interface, not a concrete class.</summary>
    public Type DeclaringType { get; }

    /// <summary>The property name (its path when used as a root property).</summary>
    public string Name => Property.Name;

    /// <summary>The property's declared type. Nullable value types are left wrapped; the accessor unwraps.</summary>
    public Type PropertyType => Property.PropertyType;

    /// <summary><see langword="true"/> when there is no public setter.</summary>
    public bool IsReadOnly => Property.GetSetMethod() is null;
}

/// <summary>
/// Discovers the public data properties of an item type.
/// </summary>
/// <remarks>
/// <para>
/// For interfaces, the properties of every inherited interface are included as well, so an
/// <c>ObservableCollection&lt;IMyInterface&gt;</c> yields the full contract even when it is
/// empty. Properties inherited from <see cref="object"/> are never included.
/// </para>
/// <para>
/// Discovery is the only place that knows about reflection on the model. Consumers that need
/// to support exotic models (dynamic objects, custom type descriptions) plug in their own
/// source rather than the grid growing model-specific branches.
/// </para>
/// </remarks>
public static class PropertyDiscovery
{
    private static readonly ConcurrentDictionary<Type, IReadOnlyList<DiscoveredProperty>> Cache = new();

    /// <summary>Discovers the public properties of <paramref name="itemType"/> in declaration order.</summary>
    public static IReadOnlyList<DiscoveredProperty> Discover(Type itemType)
    {
        ArgumentNullException.ThrowIfNull(itemType);

        return Cache.GetOrAdd(itemType, static t => DiscoverCore(t));
    }

    private static IReadOnlyList<DiscoveredProperty> DiscoverCore(Type itemType)
    {
        if (itemType == typeof(object))
        {
            return Array.Empty<DiscoveredProperty>();
        }

        var flags = BindingFlags.Public | BindingFlags.Instance;

        if (itemType.IsInterface)
        {
            // An interface's own GetProperties already includes inherited-interface members,
            // but only for interfaces it's declared to extend; walk the closure explicitly so
            // ordering is deterministic (declared type first, then each inherited interface).
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var result = new List<DiscoveredProperty>();

            foreach (var type in InheritedInterfacesClosure(itemType))
            {
                foreach (var property in type.GetProperties(flags | BindingFlags.DeclaredOnly))
                {
                    if (property.GetIndexParameters().Length > 0) continue;   // indexers are not data columns
                    if (seen.Add(property.Name))
                    {
                        result.Add(new DiscoveredProperty(property, type));
                    }
                }
            }

            return result;
        }

        // Concrete types: most-derived declaration wins for a re-declared (new/override) property.
        var byName = new Dictionary<string, DiscoveredProperty>(StringComparer.Ordinal);
        var ordered = new List<DiscoveredProperty>();

        for (var type = itemType; type is not null && type != typeof(object); type = type.BaseType)
        {
            foreach (var property in type.GetProperties(flags | BindingFlags.DeclaredOnly))
            {
                if (property.GetIndexParameters().Length > 0) continue;
                if (byName.TryAdd(property.Name, new DiscoveredProperty(property, type)))
                {
                    ordered.Add(byName[property.Name]);
                }
            }
        }

        return ordered;
    }

    private static IEnumerable<Type> InheritedInterfacesClosure(Type root)
    {
        var seen = new HashSet<Type>();
        var queue = new Queue<Type>();
        queue.Enqueue(root);

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (!seen.Add(current)) continue;

            yield return current;

            foreach (var parent in current.GetInterfaces())
            {
                if (!seen.Contains(parent)) queue.Enqueue(parent);
            }
        }
    }
}
