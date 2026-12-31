using System.Collections;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;

namespace KeplerGrid.Data;

/// <summary>
/// A collection view over an <see cref="IQueryable"/> source: the view's filter criteria and sort
/// descriptions are translated into the query (Where / OrderBy / ThenBy), and items arrive page by
/// page (Skip / Take) as indexes are accessed. The source stays authoritative — nothing is
/// materialized beyond the realized pages.
/// </summary>
/// <remarks>
/// <para>
/// Translation covers typed comparisons, null/empty tests, string Contains/StartsWith/EndsWith
/// (provider case sensitivity applies; on in-memory sources these are case-sensitive), and
/// And/Or/Not composites per <see cref="FilterCriteriaMode"/>. Criteria that cannot be translated
/// (indexer paths, text patterns on non-string properties) throw a descriptive
/// <see cref="InvalidOperationException"/> rather than being dropped.
/// </para>
/// <para>
/// Paging requires a deterministic order: when <see cref="SortDescriptions"/> does not order by a
/// unique key, add property names to <see cref="StableSortKeys"/> — they are appended as final
/// ascending order keys so pages cannot shift between fetches. Auto-filter values are not
/// translated (set them on the criteria instead).
/// </para>
/// </remarks>
public sealed class QueryableDataGridCollectionView :
    IReadOnlyList<object>,
    INotifyCollectionChanged,
    INotifyPropertyChanged,
    IDisposable
{
    private readonly IQueryable _source;
    private readonly PagedItemStore _store = new();
    private readonly HashSet<int> _loadingPages = new();
    private bool _countKnown;
    private bool _listening;

    /// <summary>Creates a queryable view over <paramref name="source"/>. The item type comes from the queryable's element type.</summary>
    public QueryableDataGridCollectionView(IQueryable source, int pageSize = 200)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));

        ItemType = source.ElementType;
        ItemProperties.ItemType = ItemType;
        PageSize = pageSize;

        if (ItemType != typeof(object))
        {
            foreach (var discovered in ItemPropertySourceRegistry.Resolve(ItemType, null))
            {
                ItemProperties.Add(discovered);
            }
        }

        ListenToProperties();
        SortDescriptions.CollectionChanged += (_, _) => Invalidate();
    }

    /// <summary>The type of items in the view (the queryable's element type).</summary>
    public Type ItemType { get; }

    /// <summary>The properties of the view's items, created from the item type.</summary>
    public ItemPropertyCollection ItemProperties { get; } = new();

    /// <summary>The multi-level sort, translated into the query.</summary>
    public SortDescriptionCollection SortDescriptions { get; } = new();

    /// <summary>How per-property criteria combine. Default <see cref="FilterCriteriaMode.And"/>.</summary>
    public FilterCriteriaMode FilterCriteriaMode { get; set; } = FilterCriteriaMode.And;

    /// <summary>
    /// Property names appended as final ascending order keys, so paging is deterministic even when
    /// the sort descriptions leave ties or no order at all. Add the primary key here.
    /// </summary>
    public IList<string> StableSortKeys { get; } = new List<string>();

    /// <summary>Items per page. Changing it flushes the cache.</summary>
    public int PageSize
    {
        get => _store.PageSize;
        set
        {
            var clamped = Math.Max(1, value);
            if (_store.PageSize == clamped) return;
            _store.PageSize = clamped;
            Invalidate();
        }
    }

    /// <summary>How many realized items may be cached before least-recently-used pages are evicted.</summary>
    public int MaxRealizedItemCount
    {
        get => _store.MaxRealizedItemCount;
        set => _store.MaxRealizedItemCount = Math.Max(1, value);
    }

    /// <summary>How many pages have been fetched so far (diagnostics and tests).</summary>
    public int PageLoads { get; private set; }

    /// <summary>The connection state (queries here run synchronously, so this stays Idle unless a query failed).</summary>
    public ConnectionState ConnectionState { get; private set; } = ConnectionState.Idle;

    /// <summary>The exception that last put the view into <see cref="ConnectionState.Error"/>.</summary>
    public Exception? ConnectionError { get; private set; }

    public event NotifyCollectionChangedEventHandler? CollectionChanged;

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Raised when <see cref="ConnectionState"/> changes.</summary>
    public event EventHandler? ConnectionStateChanged;

    // ---- Items ------------------------------------------------------------------------------

    public int Count
    {
        get
        {
            EnsureCount();
            return _store.Count;
        }
    }

    public object this[int index]
    {
        get
        {
            EnsureCount();
            if (index < 0 || index >= _store.Count)
            {
                throw new ArgumentOutOfRangeException(nameof(index), index, $"The view has {_store.Count} items.");
            }

            if (_store.TryGetRealized(index, out var item))
            {
                _store.Touch(index);
                return item!;
            }

            return LoadPage(index / _store.PageSize, index);
        }
    }

    public IEnumerator<object> GetEnumerator()
    {
        var count = Count;
        for (var i = 0; i < count; i++) yield return this[i];
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>Re-executes the query: recount and drop every cached page.</summary>
    public void Refresh()
    {
        Invalidate();
        EnsureCount();
        OnCountChanged();
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }

    public void Dispose()
    {
        _store.Clear();
    }

    // ---- Invalidation -------------------------------------------------------------------------

    private void ListenToProperties()
    {
        if (_listening) return;
        _listening = true;

        ItemProperties.CollectionChanged += (_, e) =>
        {
            if (e.NewItems is not null)
            {
                foreach (ItemProperty p in e.NewItems) p.FilterCriterionChanged += OnCriterionChanged;
            }
        };

        foreach (var p in ItemProperties) p.FilterCriterionChanged += OnCriterionChanged;
    }

    private void OnCriterionChanged(object? sender, EventArgs e) => Invalidate();

    /// <summary>Drops the known count and every cached page; the next access re-executes the query. Raises Reset.</summary>
    private void Invalidate()
    {
        _countKnown = false;
        _store.Clear();
        OnCountChanged();
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }

    private void EnsureCount()
    {
        if (_countKnown) return;

        try
        {
            _store.Count = CountOf(BuildQueryExpression());
            ConnectionState = ConnectionState.Idle;
            ConnectionError = null;
        }
        catch (Exception ex)
        {
            EnterError(ex);
            throw;
        }

        _countKnown = true;
    }

    private object LoadPage(int page, int requestedIndex)
    {
        if (!_loadingPages.Add(page)) return _store.Pending(requestedIndex);

        try
        {
            var expression = BuildQueryExpression();
            var skip = Call("Skip", expression, Expression.Constant(page * _store.PageSize));
            var take = Call("Take", skip, Expression.Constant(_store.PageSize));
            var paged = _source.Provider.CreateQuery(take);

            PageLoads++;
            var items = new List<object>();
            foreach (var item in paged) items.Add(item!);

            FillPage(page, items);
            ConnectionState = ConnectionState.Idle;
            ConnectionError = null;
            return _store.TryGetRealized(requestedIndex, out var result) ? result! : _store.Pending(requestedIndex);
        }
        catch (Exception ex)
        {
            EnterError(ex);
            throw;
        }
        finally
        {
            _loadingPages.Remove(page);
        }
    }

    private void FillPage(int page, IReadOnlyList<object> items)
    {
        _store.Fill(page, items);
        EvictAsNeeded(page);
    }

    private void EvictAsNeeded(int justFilledPage)
    {
        while (_store.RealizedItemCount > _store.MaxRealizedItemCount)
        {
            var victim = _store.LeastRecentlyUsedPage(justFilledPage);
            if (victim is null || victim == justFilledPage) break;
            _store.Evict(victim.Value);
        }
    }

    private void EnterError(Exception error)
    {
        ConnectionState = ConnectionState.Error;
        ConnectionError = error;
        ConnectionStateChanged?.Invoke(this, EventArgs.Empty);
    }

    // ---- Query translation ---------------------------------------------------------------------

    /// <summary>Composes filter (Where) and ordering (OrderBy/ThenBy) over the source expression.</summary>
    private Expression BuildQueryExpression()
    {
        var expression = _source.Expression;

        if (FilterCriteriaMode != FilterCriteriaMode.None)
        {
            var predicate = BuildFilterPredicate();
            if (predicate is not null)
            {
                expression = Call("Where", expression, Expression.Quote(predicate));
            }
        }

        var first = true;
        foreach (var description in SortDescriptions)
        {
            expression = OrderBy(expression, description, first);
            first = false;
        }

        foreach (var key in StableSortKeys)
        {
            expression = OrderBy(expression, new SortDescription(key, SortDirection.Ascending), first);
            first = false;
        }

        return expression;
    }

    private LambdaExpression? BuildFilterPredicate()
    {
        var criteria = ItemProperties.Where(p => p.FilterCriterion is not null).ToList();
        if (criteria.Count == 0) return null;

        var parameter = Expression.Parameter(ItemType, "item");
        Expression? body = null;

        foreach (var property in criteria)
        {
            var criterionBody = CriterionToExpression(property.FilterCriterion!, property, parameter);
            body = body is null
                ? criterionBody
                : _filterCriteriaModeBoth(property, body, criterionBody);
        }

        return Expression.Lambda(body!, parameter);

        Expression _filterCriteriaModeBoth(ItemProperty p, Expression left, Expression right) =>
            FilterCriteriaMode == FilterCriteriaMode.And
                ? Expression.AndAlso(left, right)
                : Expression.OrElse(left, right);
    }

    private Expression CriterionToExpression(FilterCriterion criterion, ItemProperty property, ParameterExpression parameter)
    {
        switch (criterion)
        {
            case MatchAllCriterion:
                return Expression.Constant(true);

            case MatchNoneCriterion:
                return Expression.Constant(false);

            case NotDisplayableCriterion:
                throw CannotTranslate(property, $"a {criterion.GetType().Name} has no textual translation");

            case IsNullCriterion:
                return Expression.Equal(Member(property, parameter), Expression.Constant(null));

            case IsEmptyCriterion:
                RequireString(property);
                return Expression.Equal(Member(property, parameter), Expression.Constant(string.Empty, typeof(string)));

            case ContainsCriterion c:
                return TextCall(property, parameter, c.Pattern, "Contains");

            case StartsWithCriterion c:
                return TextCall(property, parameter, c.Pattern, "StartsWith");

            case EndsWithCriterion c:
                return TextCall(property, parameter, c.Pattern, "EndsWith");

            case ComparisonCriterion c:
                return Comparison(property, parameter, c);

            case NotCriterion n:
                return Expression.Not(CriterionToExpression(n.Operand, property, parameter));

            case AndCriterion a:
                return Combine(a.Operands.Select(o => CriterionToExpression(o, property, parameter)), Expression.AndAlso);

            case OrCriterion o:
                return Combine(o.Operands.Select(op => CriterionToExpression(op, property, parameter)), Expression.OrElse);

            default:
                throw CannotTranslate(property, $"{criterion.GetType().Name} is not supported on queryable sources");
        }
    }

    private Expression Comparison(ItemProperty property, ParameterExpression parameter, ComparisonCriterion criterion)
    {
        var member = Member(property, parameter);
        var targetType = Nullable.GetUnderlyingType(member.Type) ?? member.Type;

        if (criterion.Value is null)
        {
            var nullConstant = Expression.Constant(null, member.Type);
            return criterion.Kind switch
            {
                ComparisonKind.EqualTo => Expression.Equal(member, nullConstant),
                ComparisonKind.DifferentThan => Expression.NotEqual(member, nullConstant),
                _ => throw CannotTranslate(property, $"'{criterion.Kind} NULL' is not translatable"),
            };
        }

        object converted;
        try
        {
            converted = ConvertOperand(criterion.Value, targetType);
        }
        catch (Exception ex)
        {
            throw CannotTranslate(property, $"'{criterion.Value}' is not a valid {targetType.Name}", ex);
        }

        var constant = Expression.Constant(converted, targetType);
        Expression typedConstant = constant.Type == member.Type
            ? constant
            : Expression.Convert(constant, member.Type);

        return criterion.Kind switch
        {
            ComparisonKind.EqualTo => Expression.Equal(member, typedConstant),
            ComparisonKind.DifferentThan => Expression.NotEqual(member, typedConstant),
            ComparisonKind.LessThan => Expression.LessThan(member, typedConstant),
            ComparisonKind.LessThanOrEqual => Expression.LessThanOrEqual(member, typedConstant),
            ComparisonKind.GreaterThan => Expression.GreaterThan(member, typedConstant),
            ComparisonKind.GreaterThanOrEqual => Expression.GreaterThanOrEqual(member, typedConstant),
            _ => throw CannotTranslate(property, "unknown comparison"),
        };
    }

    /// <summary>member != null AND member.op(pattern) — nulls never match, in memory or remote.</summary>
    private Expression TextCall(ItemProperty property, ParameterExpression parameter, string pattern, string method)
    {
        RequireString(property);
        var member = Member(property, parameter);
        var call = Expression.Call(member, method, Type.EmptyTypes, Expression.Constant(pattern));
        return Expression.AndAlso(
            Expression.NotEqual(member, Expression.Constant(null, member.Type)),
            call);
    }

    private static Expression Combine(IEnumerable<Expression> operands, Func<Expression, Expression, Expression> merge)
    {
        Expression? body = null;
        foreach (var operand in operands)
        {
            body = body is null ? operand : merge(body, operand);
        }

        return body!;
    }

    private Expression Member(ItemProperty property, ParameterExpression parameter)
    {
        Expression current = parameter;

        foreach (var segment in property.Path.Segments)
        {
            if (segment.IsIndexer)
            {
                throw CannotTranslate(property, "indexer paths are not supported on queryable sources");
            }

            var found = current.Type.GetProperty(segment.Name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
            if (found is null)
            {
                throw CannotTranslate(property, $"'{segment.Name}' does not exist on '{current.Type.Name}'");
            }

            current = Expression.Property(current, found);
        }

        return current;
    }

    private Expression OrderBy(Expression expression, SortDescription description, bool first)
    {
        var parameter = Expression.Parameter(ItemType, "item");
        var key = Member(ResolveSortableProperty(description.PropertyName), parameter);
        var selector = Expression.Lambda(key, parameter);
        var method = first
            ? (description.Direction == SortDirection.Descending ? "OrderByDescending" : "OrderBy")
            : (description.Direction == SortDirection.Descending ? "ThenByDescending" : "ThenBy");

        return Call(method, expression, Expression.Quote(selector), [ItemType, key.Type]);
    }

    private ItemProperty ResolveSortableProperty(string propertyName)
    {
        if (ItemProperties.TryGetValue(propertyName, out var property)) return property;

        // A stable sort key or sort on a property the grid does not describe: translate by reflection.
        var parsed = PropertyPath.Parse(propertyName);
        if (parsed.Segments.Any(s => s.IsIndexer))
        {
            throw new InvalidOperationException($"Cannot sort by '{propertyName}': indexer paths are not supported on queryable sources.");
        }

        var unbound = ItemProperty.Bound(ItemType, parsed);
        return unbound;
    }

    private static object ConvertOperand(object value, Type targetType)
    {
        var underlying = Nullable.GetUnderlyingType(targetType) ?? targetType;
        if (underlying.IsInstanceOfType(value)) return value;

        return Convert.ChangeType(value, underlying, CultureInfo.InvariantCulture);
    }

    private void RequireString(ItemProperty property)
    {
        var type = Nullable.GetUnderlyingType(property.DataType) ?? property.DataType;
        if (type != typeof(string))
        {
            throw CannotTranslate(property, $"text patterns need a string property, but '{property.Name}' is {type.Name}");
        }
    }

    private static InvalidOperationException CannotTranslate(ItemProperty property, string reason, Exception? inner = null) =>
        new($"Cannot translate the criterion on '{property.Name}': {reason}.", inner);

    private static Expression Call(string method, Expression source, Expression argument, Type[]? typeArgs = null)
    {
        // The Queryable methods are generic over the element type; order methods are also generic
        // over the key type.
        var arguments = new[] { source, argument };
        return Expression.Call(typeof(Queryable), method, typeArgs ?? [source.Type.GetGenericArguments()[0]], arguments);
    }

    private int CountOf(Expression expression)
    {
        var call = Expression.Call(typeof(Queryable), "Count", [ItemType], expression);
        return _source.Provider.Execute<int>(call);
    }

    private void OnCountChanged() =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Count)));

    private void OnCollectionChanged(NotifyCollectionChangedEventArgs args) =>
        CollectionChanged?.Invoke(this, args);
}
