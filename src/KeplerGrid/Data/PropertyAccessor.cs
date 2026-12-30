using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;

namespace KeplerGrid.Data;

/// <summary>
/// A compiled getter/setter for a <see cref="PropertyPath"/> on a specific item type.
/// </summary>
/// <remarks>
/// <para>
/// Getting walks the path segment by segment. A <see langword="null"/> anywhere in the middle of
/// the path, a missing dictionary key or an out-of-range index yields <see langword="null"/>
/// rather than throwing — a grid must be able to display partially-populated objects.
/// </para>
/// <para>
/// Setting resolves every intermediate segment and requires each to be non-null; the leaf
/// value is converted to the leaf property's type when a compatible conversion exists.
/// </para>
/// <para>
/// Accessors are compiled once per (type, path) and are thread-safe.
/// </para>
/// </remarks>
public sealed class PropertyAccessor
{
    private static readonly ConcurrentDictionary<(Type, PropertyPath), PropertyAccessor> Cache = new();

    private readonly Func<object?, object?> _getter;
    private readonly Action<object?, object?>? _setter;

    private PropertyAccessor(
        Type itemType,
        PropertyPath path,
        Func<object?, object?> getter,
        Action<object?, object?>? setter,
        Type valueType,
        bool valueTypeIsNullable,
        bool isReadOnly)
    {
        ItemType = itemType;
        Path = path;
        _getter = getter;
        _setter = setter;
        ValueType = valueType;
        ValueTypeIsNullable = valueTypeIsNullable;
        IsReadOnly = isReadOnly;
    }

    /// <summary>The item type this accessor was created for.</summary>
    public Type ItemType { get; }

    /// <summary>The path this accessor resolves.</summary>
    public PropertyPath Path { get; }

    /// <summary>The type of the leaf value. Nullable value types are unwrapped.</summary>
    public Type ValueType { get; }

    /// <summary>Whether the leaf is a <see cref="Nullable{T}"/> of <see cref="ValueType"/> — so a <see langword="null"/> value is legitimate.</summary>
    public bool ValueTypeIsNullable { get; }

    /// <summary>
    /// <see langword="true"/> when the path cannot be written: a getter-only leaf, an indexer
    /// in the path, or the <see cref="PropertyPath.Self"/> path.
    /// </summary>
    public bool IsReadOnly { get; }

    /// <summary>Creates (or fetches from cache) the accessor for a path on an item type.</summary>
    /// <exception cref="MissingMemberException">A property in the path does not exist on its declaring type.</exception>
    public static PropertyAccessor Create(Type itemType, PropertyPath path)
    {
        ArgumentNullException.ThrowIfNull(itemType);
        ArgumentNullException.ThrowIfNull(path);

        return Cache.GetOrAdd((itemType, path), static key => Build(key.Item1, key.Item2));
    }

    /// <summary>Reads the value for <paramref name="item"/>.</summary>
    public object? GetValue(object? item) => _getter(item);

    /// <summary>Writes <paramref name="value"/> to the leaf of the path on <paramref name="item"/>.</summary>
    /// <exception cref="InvalidOperationException">The accessor is read-only, or an intermediate segment is null.</exception>
    public void SetValue(object? item, object? value)
    {
        if (_setter is null)
        {
            throw new InvalidOperationException(
                $"The path '{Path}' on '{ItemType.Name}' is read-only and cannot be assigned.");
        }

        _setter(item, value);
    }

    // ---- Compilation -----------------------------------------------------------------------

    private static PropertyAccessor Build(Type itemType, PropertyPath path)
    {
        var segments = path.Segments;

        // The item parameter is typed object so one compiled delegate serves every item.
        var item = Expression.Parameter(typeof(object), "item");
        Expression body = item;
        var currentType = itemType;
        var hasIndexer = false;

        for (var i = 0; i < segments.Length; i++)
        {
            var segment = segments[i];

            if (segment.IsIndexer)
            {
                (body, currentType) = CompileIndexer(body, currentType, segment, path);
                hasIndexer = true;
            }
            else
            {
                var property = ResolveProperty(currentType, segment.Name, path);
                (body, currentType) = CompileProperty(body, property);
            }
        }

        var getter = Expression.Lambda<Func<object?, object?>>(body, item).Compile();

        // Writing requires a settable leaf property and no indexers anywhere in the path.
        Action<object?, object?>? setter = null;
        if (!hasIndexer && !segments.IsEmpty)
        {
            var leaf = ResolveProperty(LeafDeclaringType(itemType, segments, path), segments[^1].Name, path);
            if (IsWritable(leaf))
            {
                setter = CompileSetter(itemType, segments, path);
            }
        }

        return new PropertyAccessor(itemType, path, getter, setter, UnwrapNullable(currentType), Nullable.GetUnderlyingType(currentType) is not null, setter is null);
    }

    /// <summary>A property access on <paramref name="current"/>, null-propagated.</summary>
    private static (Expression Body, Type Type) CompileProperty(Expression current, PropertyInfo property)
    {
        var declaringType = property.DeclaringType!;
        var typed = Expression.TypeAs(current, declaringType);
        var access = Expression.Property(typed, property);
        var propertyType = property.PropertyType;

        // Box/upcast so every branch of the chain is typed exactly as object.
        var boxed = (Expression)Expression.Convert(access, typeof(object));

        var body = Expression.Condition(
            Expression.Equal(typed, Expression.Constant(null, declaringType)),
            Expression.Constant(null, typeof(object)),
            boxed);

        return (body, propertyType);
    }

    /// <summary>An indexer access on <paramref name="current"/>, null- and bounds-safe.</summary>
    private static (Expression Body, Type Type) CompileIndexer(
        Expression current, Type currentType, PathSegment segment, PropertyPath path)
    {
        var arg = segment.Argument;

        // Integer index into a list-like type.
        if (arg is int index)
        {
            var elementType = GetListElementType(currentType);
            if (elementType is not null)
            {
                return CompileListIndexer(current, elementType, index);
            }

            if (typeof(IList).IsAssignableFrom(currentType))
            {
                return CompileNonGenericListIndexer(current, index);
            }
        }

        // Key into a dictionary-like type.
        var dictionaryTypes = GetDictionaryTypes(currentType);
        if (dictionaryTypes is not null)
        {
            return CompileDictionaryIndexer(current, dictionaryTypes.Value.Key, dictionaryTypes.Value.Value, arg);
        }

        if (typeof(IDictionary).IsAssignableFrom(currentType))
        {
            return CompileNonGenericDictionaryIndexer(current, arg);
        }

        // A real indexer property on the type (this[T key]).
        var indexer = FindIndexerProperty(currentType, arg);
        if (indexer is not null)
        {
            return CompileIndexerProperty(current, indexer, arg);
        }

        throw new MissingMemberException(
            $"'{currentType.Name}' cannot be indexed with '{arg}' (path '{path}').");
    }

    private static (Expression Body, Type Type) CompileListIndexer(Expression current, Type elementType, int index)
    {
        var listType = typeof(IReadOnlyList<>).MakeGenericType(elementType);
        var typed = Expression.TypeAs(current, listType);

        var element = Expression.Call(typed, listType.GetMethod("get_Item")!, Expression.Constant(index));
        var boxed = (Expression)Expression.Convert(element, typeof(object));

        // IReadOnlyList<T> implements Count explicitly; go through IReadOnlyCollection<T>.
        var countType = typeof(IReadOnlyCollection<>).MakeGenericType(elementType);
        var count = Expression.Property(
            Expression.TypeAs(typed, countType),
            countType.GetProperty("Count")!);

        var isNull = Expression.Equal(typed, Expression.Constant(null, listType));
        var outOfRange = Expression.GreaterThanOrEqual(Expression.Constant(index), count);

        var body = Expression.Condition(
            Expression.OrElse(isNull, outOfRange),
            Expression.Constant(null, typeof(object)),
            boxed);

        return (body, elementType);
    }

    private static (Expression Body, Type Type) CompileNonGenericListIndexer(Expression current, int index)
    {
        var typed = Expression.TypeAs(current, typeof(IList));

        var element = Expression.Call(typed, typeof(IList).GetMethod("get_Item")!, Expression.Constant(index));
        var isNull = Expression.Equal(typed, Expression.Constant(null, typeof(IList)));
        var outOfRange = Expression.GreaterThanOrEqual(
            Expression.Constant(index), Expression.Property(typed, "Count"));

        var body = Expression.Condition(
            Expression.OrElse(isNull, outOfRange),
            Expression.Constant(null, typeof(object)),
            element);

        return (body, typeof(object));
    }

    private static (Expression Body, Type Type) CompileDictionaryIndexer(
        Expression current, Type keyType, Type valueType, object? arg)
    {
        var dictType = typeof(IReadOnlyDictionary<,>).MakeGenericType(keyType, valueType);
        var typed = Expression.TypeAs(current, dictType);

        var key = Expression.Constant(ConvertKey(arg, keyType), keyType);

        var isNull = Expression.Equal(typed, Expression.Constant(null, dictType));
        var missing = Expression.Not(Expression.Call(typed, dictType.GetMethod("ContainsKey")!, key));

        var value = Expression.Call(typed, dictType.GetMethod("get_Item")!, key);
        var boxed = (Expression)Expression.Convert(value, typeof(object));

        var body = Expression.Condition(
            Expression.OrElse(isNull, missing),
            Expression.Constant(null, typeof(object)),
            boxed);

        return (body, valueType);
    }

    private static (Expression Body, Type Type) CompileNonGenericDictionaryIndexer(Expression current, object? arg)
    {
        var typed = Expression.TypeAs(current, typeof(IDictionary));
        var key = Expression.Constant(arg, typeof(object));

        var isNull = Expression.Equal(typed, Expression.Constant(null, typeof(IDictionary)));
        var missing = Expression.Not(Expression.Call(typed, typeof(IDictionary).GetMethod("Contains")!, key));
        var value = Expression.Call(typed, typeof(IDictionary).GetMethod("get_Item")!, key);

        var body = Expression.Condition(
            Expression.OrElse(isNull, missing),
            Expression.Constant(null, typeof(object)),
            value);

        return (body, typeof(object));
    }

    private static (Expression Body, Type Type) CompileIndexerProperty(
        Expression current, PropertyInfo indexer, object? arg)
    {
        var declaringType = indexer.DeclaringType!;
        var parameterType = indexer.GetIndexParameters()[0].ParameterType;
        var typed = Expression.TypeAs(current, declaringType);

        var key = Expression.Constant(ConvertKey(arg, parameterType), parameterType);
        var access = Expression.Call(typed, indexer.GetMethod!, key);
        var propertyType = indexer.PropertyType;

        var boxed = (Expression)Expression.Convert(access, typeof(object));

        var body = Expression.Condition(
            Expression.Equal(typed, Expression.Constant(null, declaringType)),
            Expression.Constant(null, typeof(object)),
            boxed);

        return (body, propertyType);
    }

    // ---- Setter ---------------------------------------------------------------------------

    private static Action<object?, object?> CompileSetter(Type itemType, ImmutableArray<PathSegment> segments, PropertyPath path)
    {
        var item = Expression.Parameter(typeof(object), "item");
        var value = Expression.Parameter(typeof(object), "value");

        Expression target = item;
        var currentType = itemType;

        // Navigate intermediates. Each intermediate *value* must be non-null — a null is a
        // programming error (the caller tried to write into an object graph that does not exist).
        var variables = new List<ParameterExpression>();
        var steps = new List<Expression>();
        for (var i = 0; i < segments.Length - 1; i++)
        {
            var property = ResolveProperty(currentType, segments[i].Name, path);
            var declaringType = property.DeclaringType!;
            var next = Expression.Variable(property.PropertyType, $"step{i}");
            variables.Add(next);

            steps.Add(Expression.Assign(
                next,
                Expression.Property(Expression.TypeAs(target, declaringType), property)));

            if (next.Type.IsValueType && Nullable.GetUnderlyingType(next.Type) is null)
            {
                continue;   // a non-nullable value type can never be null
            }

            steps.Add(Expression.IfThen(
                Expression.Equal(next, Expression.Constant(null, next.Type)),
                ThrowNullIntermediate(path, i)));

            target = next;
            currentType = property.PropertyType;
        }

        var leaf = ResolveProperty(currentType, segments[^1].Name, path);
        var leafDeclaring = leaf.DeclaringType!;
        var leafType = leaf.PropertyType;
        var underlying = Nullable.GetUnderlyingType(leafType) ?? leafType;

        // Convert the incoming object to the leaf's underlying type, then to the leaf type
        // (which re-wraps Nullable<T> automatically).
        var converted = Expression.Call(
            ConvertValueMethod,
            value,
            Expression.Constant(underlying));
        var typedLeaf = Expression.Convert(converted, leafType);

        steps.Add(
            Expression.Assign(
                Expression.Property(Expression.TypeAs(target, leafDeclaring), leaf),
                typedLeaf));

        var body = Expression.Block(variables, steps);

        return Expression.Lambda<Action<object?, object?>>(body, item, value).Compile();
    }

    private static readonly MethodInfo ConvertValueMethod = typeof(PropertyAccessor)
        .GetMethod(nameof(ConvertValue), BindingFlags.NonPublic | BindingFlags.Static)!;

    private static readonly MethodInfo NullIntermediateExceptionMethod = typeof(PropertyAccessor)
        .GetMethod(nameof(CreateNullIntermediateException), BindingFlags.NonPublic | BindingFlags.Static)!;

    private static Expression ThrowNullIntermediate(PropertyPath path, int segmentIndex) =>
        Expression.Throw(
            Expression.Call(
                NullIntermediateExceptionMethod,
                Expression.Constant(path.ToString()),
                Expression.Constant(segmentIndex)));

    private static Exception CreateNullIntermediateException(string path, int segmentIndex) => new InvalidOperationException(
        $"Cannot set '{path}': segment '{segmentIndex}' resolved to null.");

    private static object? ConvertValue(object? value, Type targetType)
    {
        if (value is null || targetType.IsInstanceOfType(value))
        {
            return value;
        }

        return value is IConvertible convertible
            ? Convert.ChangeType(convertible, targetType, CultureInfo.InvariantCulture)
            : value;
    }

    // ---- Type helpers ---------------------------------------------------------------------

    private static PropertyInfo ResolveProperty(Type type, string name, PropertyPath path)
    {
        if (type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase) is { GetMethod: not null } property)
        {
            return property;
        }

        throw new MissingMemberException(
            $"'{type.Name}' has no public property named '{name}' (path '{path}').");
    }

    /// <summary>The type that declares the leaf property, walked from the item type through the path.</summary>
    private static Type LeafDeclaringType(Type itemType, ImmutableArray<PathSegment> segments, PropertyPath path)
    {
        var current = itemType;
        for (var i = 0; i < segments.Length - 1; i++)
        {
            current = ResolveProperty(current, segments[i].Name, path).PropertyType;
        }

        return current;
    }

    private static bool IsWritable(PropertyInfo property)
    {
        var setter = property.GetSetMethod();
        return setter is { IsPrivate: false };
    }

    private static Type? GetListElementType(Type type)
    {
        if (type.IsArray)
        {
            return type.GetElementType();
        }

        foreach (var iface in type.GetInterfaces().Prepend(type))
        {
            if (iface.IsGenericType && iface.GetGenericTypeDefinition() == typeof(IReadOnlyList<>))
            {
                return iface.GetGenericArguments()[0];
            }
        }

        return null;
    }

    private static (Type Key, Type Value)? GetDictionaryTypes(Type type)
    {
        foreach (var iface in type.GetInterfaces().Prepend(type))
        {
            if (iface.IsGenericType && iface.GetGenericTypeDefinition() == typeof(IReadOnlyDictionary<,>))
            {
                var args = iface.GetGenericArguments();
                return (args[0], args[1]);
            }
        }

        return null;
    }

    private static PropertyInfo? FindIndexerProperty(Type type, object? arg)
    {
        var argType = arg?.GetType() ?? typeof(object);

        return type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .FirstOrDefault(p => p.GetIndexParameters() is { Length: 1 } ip
                                 && ip[0].ParameterType.IsAssignableFrom(argType))
            ?? type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .FirstOrDefault(p => p.GetIndexParameters() is { Length: 1 } ip
                                     && ip[0].ParameterType == typeof(string));
    }

    private static object? ConvertKey(object? arg, Type keyType)
    {
        if (arg is null || keyType.IsInstanceOfType(arg))
        {
            return arg;
        }

        return arg is IConvertible convertible
            ? Convert.ChangeType(convertible, keyType, CultureInfo.InvariantCulture)
            : arg;
    }

    private static Type UnwrapNullable(Type type) => Nullable.GetUnderlyingType(type) ?? type;
}
