using System.Collections;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Reflection;

namespace KeplerGrid.Data;

/// <summary>Marks a property as the entity key: read-only while editing existing items, editable on the insertion row.</summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field)]
public sealed class GridKeyAttribute : Attribute
{
}

/// <summary>Converts between a raw property value and the value the grid displays and commits.</summary>
public interface IValueConverter
{
    /// <summary>Converts a raw value (possibly <see langword="null"/>) to its display/edit form.</summary>
    object? Convert(object? value, CultureInfo culture);

    /// <summary>Converts a user-supplied value back to the property's raw form.</summary>
    object? ConvertBack(object? value, CultureInfo culture);
}

/// <summary>An <see cref="IValueConverter"/> built from two delegates.</summary>
public sealed class DelegateValueConverter : IValueConverter
{
    private readonly Func<object?, CultureInfo, object?> _convert;
    private readonly Func<object?, CultureInfo, object?> _convertBack;

    public DelegateValueConverter(
        Func<object?, CultureInfo, object?> convert,
        Func<object?, CultureInfo, object?> convertBack)
    {
        _convert = convert;
        _convertBack = convertBack;
    }

    public object? Convert(object? value, CultureInfo culture) => _convert(value, culture);

    public object? ConvertBack(object? value, CultureInfo culture) => _convertBack(value, culture);
}

/// <summary>Data for <see cref="ItemProperty.QueryValue"/>.</summary>
public sealed class QueryValueEventArgs(object? item) : EventArgs
{
    /// <summary>The item being displayed.</summary>
    public object? Item { get; } = item;

    /// <summary>The value to display. Set by the handler.</summary>
    public object? Value { get; set; }
}

/// <summary>Data for <see cref="ItemProperty.CommittingValue"/>.</summary>
public sealed class CommittingValueEventArgs(object? item, object? value) : EventArgs
{
    /// <summary>The item being edited.</summary>
    public object? Item { get; } = item;

    /// <summary>The value the user entered.</summary>
    public object? Value { get; } = value;

    /// <summary>Set to <see langword="true"/> by the handler to accept the value. <see langword="false"/> by default.</summary>
    public bool Accept { get; set; }
}

/// <summary>
/// A field of the grid's items: a name, a <see cref="KeplerGrid.Data.PropertyPath"/>, and compiled access to its value.
/// </summary>
/// <remarks>
/// <para>
/// This is the single representation of "a property" in the grid — columns reference one by
/// name, sorting/filtering/grouping read values through it, and the collection view enumerates
/// them. Properties are configured with a <c>with</c> expression while unattached and are
/// sealed when added to an <see cref="ItemPropertyCollection"/>. A <c>with</c> expression on a
/// sealed property yields a fresh, unsealed copy, so sealed instances are never mutated.
/// </para>
/// <para>
/// Read-only-ness is split by context. A <see cref="GridKeyAttribute"/> property is read-only
/// while editing existing items (the identity must not change) but editable on the insertion
/// row. A plain getter-only property is read-only in both contexts unless
/// <see cref="OverrideReadOnlyForInsertion"/> is set.
/// </para>
/// </remarks>
public sealed record ItemProperty
{
    private readonly PropertyAccessor? _accessor;

    private ItemProperty(
        string name,
        PropertyPath path,
        Type dataType,
        Type? itemType,
        PropertyAccessor? accessor,
        bool isKey,
        string title,
        bool? isReadOnlyOverride,
        bool overrideReadOnlyForInsertion,
        IValueConverter? converter,
        CultureInfo converterCulture,
        object? converterParameter)
    {
        Name = name;
        Path = path;
        DataType = dataType;
        ItemType = itemType;
        IsBound = accessor is not null;
        IsKey = isKey;
        _accessor = accessor;
        Title = title;
        IsReadOnlyOverride = isReadOnlyOverride;
        OverrideReadOnlyForInsertion = overrideReadOnlyForInsertion;
        Converter = converter;
        ConverterCulture = converterCulture;
        ConverterParameter = converterParameter;
    }

    /// <summary>Creates a property bound to <paramref name="path"/> on <paramref name="itemType"/>.</summary>
    /// <exception cref="MissingMemberException">The path does not resolve on the item type.</exception>
    public static ItemProperty Bound(Type itemType, string path) => Bound(itemType, PropertyPath.Parse(path));

    /// <summary>Creates a property bound to <paramref name="path"/> on <paramref name="itemType"/>.</summary>
    public static ItemProperty Bound(Type itemType, PropertyPath path)
    {
        ArgumentNullException.ThrowIfNull(itemType);
        ArgumentNullException.ThrowIfNull(path);

        var accessor = PropertyAccessor.Create(itemType, path);
        return new ItemProperty(
            path.ToString(), path, accessor.ValueType, itemType, accessor,
            IsKeyProperty(itemType, path), path.ToString(), null, false, null,
            CultureInfo.CurrentUICulture, null);
    }

    /// <summary>Creates an unbound (calculated) property whose values are supplied through events.</summary>
    public static ItemProperty Unbound(string name, Type dataType)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(dataType);

        return new ItemProperty(
            name, PropertyPath.Parse(name), dataType, null, null, false, name, null, false, null,
            CultureInfo.CurrentUICulture, null);
    }

    // ---- Identity (immutable) --------------------------------------------------------------

    /// <summary>The property's unique name within its collection. For bound properties this is the canonical path.</summary>
    public string Name { get; }

    /// <summary>The parsed path. For unbound properties this is <see cref="Name"/> parsed, carried only for identity.</summary>
    public PropertyPath Path { get; }

    /// <summary>The type of values this property yields. Nullable value types are unwrapped.</summary>
    public Type DataType { get; }

    /// <summary>Whether values may be <see langword="null"/>: the leaf is a <see cref="Nullable{T}"/> of <see cref="DataType"/> (or an unbound property declared as one).</summary>
    public bool IsNullable => IsBound ? _accessor!.ValueTypeIsNullable : Nullable.GetUnderlyingType(DataType) is not null;

    /// <summary>The item type this property was created for; <see langword="null"/> for unbound properties.</summary>
    public Type? ItemType { get; }

    /// <summary><see langword="true"/> when values come from the item via <see cref="Path"/>; <see langword="false"/> for calculated properties.</summary>
    public bool IsBound { get; }

    /// <summary><see langword="true"/> when this property identifies the item (see <see cref="GridKeyAttribute"/>).</summary>
    public bool IsKey { get; }

    // ---- Configuration (init-only; use `with` while unattached) -----------------------------

    /// <summary>The column header text. Defaults to <see cref="Name"/>.</summary>
    public string Title { get; init; }

    /// <summary>Overrides the CLR's read-only-ness when set; <see langword="null"/> follows reflection.</summary>
    public bool? IsReadOnlyOverride { get; init; }

    /// <summary>Lets a read-only property be set on new items during insertion.</summary>
    public bool OverrideReadOnlyForInsertion { get; init; }

    /// <summary>Optional conversion applied on <see cref="GetValue"/> (forward) and <see cref="SetValue"/> (backward).</summary>
    public IValueConverter? Converter { get; init; }

    /// <summary>The culture passed to <see cref="Converter"/>.</summary>
    public CultureInfo ConverterCulture { get; init; }

    /// <summary>An arbitrary parameter made available to the converter. Never interpreted by the grid.</summary>
    public object? ConverterParameter { get; init; }

    // ---- Sorting (behavioral; may be configured at any time) ------------------------------

    /// <summary>Whether the property can be sorted by clicking its header. Default <see langword="true"/>.</summary>
    public bool AllowSort { get; set; } = true;

    /// <summary>Raised when an ordering knob (<see cref="SortComparer"/>, <see cref="DistinctValuesSortComparer"/>, <see cref="MaxDistinctValues"/>) changes, so cached orderings re-sort.</summary>
    internal event EventHandler? OrderingChanged;

    private IComparer? _sortComparer;

    /// <summary>
    /// The comparer used to order this property's values. When <see langword="null"/>, the
    /// default comparison for the value type is used (ordinal for strings).
    /// </summary>
    public IComparer? SortComparer
    {
        get => _sortComparer;
        set
        {
            if (ReferenceEquals(_sortComparer, value)) return;
            _sortComparer = value;
            OrderingChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>The directions successive header clicks cycle through. <see langword="null"/> means <see cref="SortDirectionCycle.Default"/>.</summary>
    public SortDirectionCycle? SortDirectionCycle { get; set; }

    // ---- Distinct values (behavioral) -------------------------------------------------------

    private int _maxDistinctValues;

    /// <summary>Maximum number of distinct values offered for auto-filtering; 0 for unlimited. Default 0.</summary>
    public int MaxDistinctValues
    {
        get => _maxDistinctValues;
        set
        {
            if (_maxDistinctValues == value) return;
            _maxDistinctValues = value;
            OrderingChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Equality used to decide whether two values are the same distinct value. <see langword="null"/>
    /// uses the default equality. Accepts any <see cref="IEqualityComparer"/> (e.g. <see cref="StringComparer.OrdinalIgnoreCase"/>).
    /// Configure before items arrive: the distinct-value index is keyed by it.
    /// </summary>
    public IEqualityComparer? DistinctValuesEqualityComparer { get; set; }

    private IComparer? _distinctValuesSortComparer;

    /// <summary>Ordering of distinct values in the auto-filter list. <see langword="null"/> falls back to <see cref="SortComparer"/>, then the default comparison.</summary>
    public IComparer? DistinctValuesSortComparer
    {
        get => _distinctValuesSortComparer;
        set
        {
            if (ReferenceEquals(_distinctValuesSortComparer, value)) return;
            _distinctValuesSortComparer = value;
            OrderingChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Which items contribute to the distinct values of this property when filters are active.</summary>
    public DistinctValuesConstraint DistinctValuesConstraint { get; set; } = DistinctValuesConstraint.All;

    // ---- Filtering (behavioral) ---------------------------------------------------------------

    /// <summary>
    /// Projects a raw value to the text the user sees. Used by text criteria (Contains, StartsWith,
    /// EndsWith) and by search. Defaults to <see cref="Converter"/> then <see cref="object.ToString"/>.
    /// Override when a cell shows something other than the raw value (a month name, an FK display value).
    /// </summary>
    public Func<object?, string?>? DisplayTextConverter { get; set; }

    /// <summary>The operator a bare value typed in the filter row means for this property. Default <see cref="FilterOperator.Contains"/>.</summary>
    public FilterOperator DefaultFilterOperator { get; set; } = FilterOperator.Contains;

    /// <summary>Whether the auto-filter dropdown is offered for this property.</summary>
    public bool AllowAutoFilter { get; set; } = true;

    /// <summary>Whether the advanced filter editor is offered for this property.</summary>
    public bool AllowAdvancedFilter { get; set; } = true;

    FilterCriterion? _filterCriterion;

    /// <summary>The criterion items must satisfy for this property, or <see langword="null"/> for none.</summary>
    public FilterCriterion? FilterCriterion
    {
        get => _filterCriterion;
        set
        {
            if (ReferenceEquals(_filterCriterion, value)) return;
            _filterCriterion = value;
            FilterCriterionChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Raised when <see cref="FilterCriterion"/> changes.</summary>
    public event EventHandler? FilterCriterionChanged;

    ObservableCollection<object?>? _autoFilterValues;

    /// <summary>
    /// The checked values of the auto-filter dropdown. An item passes when its value for this
    /// property equals any of them; an empty list means no auto-filter. May contain <see langword="null"/>.
    /// </summary>
    public ObservableCollection<object?> AutoFilterValues => _autoFilterValues ??= CreateAutoFilterValues();

    /// <summary>Raised when <see cref="AutoFilterValues"/> changes.</summary>
    public event EventHandler? AutoFilterValuesChanged;

    private ObservableCollection<object?> CreateAutoFilterValues()
    {
        var values = new ObservableCollection<object?>();
        values.CollectionChanged += (_, _) => AutoFilterValuesChanged?.Invoke(this, EventArgs.Empty);
        return values;
    }

    /// <summary>
    /// Lookup for a key property: lets the column show a display value (a name) while storing,
    /// filtering and grouping on the key. <see langword="null"/> when the property is not a foreign key.
    /// </summary>
    public ForeignKeyConfiguration? ForeignKeyConfiguration { get; set; }

    /// <summary>
    /// Projects a value to the text the user sees: <see cref="DisplayTextConverter"/>, then the
    /// foreign-key display value, then <see cref="Converter"/>, then <see cref="object.ToString"/>.
    /// Every text-based feature (text criteria, search, distinct-value checklist, group headers)
    /// goes through here, so what is filtered is what is shown.
    /// </summary>
    public string? GetDisplayText(object? value)
    {
        if (value is null) return null;
        if (DisplayTextConverter is not null) return DisplayTextConverter(value);

        if (ForeignKeyConfiguration is { } fk)
        {
            // A known key shows its display value; an unknown key falls back to the raw value so
            // the user still sees something meaningful (the key itself).
            var display = fk.GetDisplayValue(value);
            if (display is not null) return display.ToString();
        }

        if (Converter is not null) return Converter.Convert(value, ConverterCulture)?.ToString();
        return value.ToString();
    }

    /// <summary>
    /// The foreign-key display text for <paramref name="value"/>, or <see langword="null"/> when the
    /// property has no foreign key or the key is unknown. Passed to
    /// <see cref="FilterCriterion.ToExpression(CultureInfo, Func{object?, string?})"/> so a filter
    /// editor seeds with the text the cells show (<c>="Engineering"</c>, not <c>=1</c>); the parser
    /// reads it back through <see cref="ResolveFilterOperand"/>.
    /// </summary>
    public string? GetForeignKeyDisplayText(object? value) =>
        value is not null && ForeignKeyConfiguration is { } fk ? fk.GetDisplayValue(value)?.ToString() : null;

    /// <summary>
    /// Resolves the operand of an explicit filter operator for this property's foreign key: a key
    /// the lookup knows wins (<c>=17</c> is the key 17); otherwise a display value resolves to its
    /// key (<c>=Engineering</c>); otherwise the typed value, so orphan keys still filter.
    /// <see langword="null"/> when the text is neither (or the property has no foreign key). The
    /// resolved key takes the property's own type, as a typed operand would.
    /// </summary>
    public object? ResolveFilterOperand(string text)
    {
        if (ForeignKeyConfiguration is not { } fk) return null;

        var typed = FilterParser.TryConvert(text, DataType, out var value) ? value : null;
        if (typed is not null && fk.GetItem(typed) is not null) return typed;

        if (!fk.TryGetKey(text, out var key)) return typed;

        // The lookup stores keys in its own type (a long for an int property): hand the criterion
        // the property's type, so comparisons and query translation see the usual shape.
        var dataType = Nullable.GetUnderlyingType(DataType) ?? DataType;
        if (key is not null && key.GetType() != dataType
            && FilterParser.TryConvert(key.ToString(), dataType, out var normalized))
        {
            return normalized;
        }

        return key;
    }

    /// <summary><see langword="true"/> once this property has been added to a collection and can no longer be configured.</summary>
    public bool IsSealed { get; private set; }

    // ---- Derived read-only state ------------------------------------------------------------

    /// <summary><see langword="true"/> when the underlying CLR property cannot be written (no public setter or an indexer in the path). Unbound properties are writable through <see cref="CommittingValue"/>.</summary>
    public bool IsReadOnly => IsReadOnlyOverride ?? (IsBound && _accessor!.IsReadOnly);

    /// <summary>
    /// <see langword="true"/> when cells for existing items cannot be edited: a read-only or key
    /// property, or an unbound property with no <see cref="CommittingValue"/> handler attached (a
    /// calculated column nobody commits to is display-only, not a cell that fails on commit).
    /// </summary>
    public bool IsReadOnlyDuringEdit => IsBound ? IsReadOnly || IsKey : !HasCommittingValueHandler;

    /// <summary>
    /// <see langword="true"/> when cells on the insertion row cannot be edited. Unbound properties
    /// edit only while a <see cref="CommittingValue"/> handler is attached.
    /// <see cref="OverrideReadOnlyForInsertion"/> re-opens a read-only property — but only one that
    /// actually has a setter to write through; a getter-only property stays read-only.
    /// </summary>
    public bool IsReadOnlyDuringInsertion => IsBound
        ? !HasWritableAccessor || (IsReadOnly && !IsKey && !OverrideReadOnlyForInsertion)
        : !HasCommittingValueHandler;

    /// <summary>Whether the bound accessor's path ends at a settable leaf.</summary>
    private bool HasWritableAccessor => _accessor is { IsReadOnly: false };

    // ---- Events -----------------------------------------------------------------------------

    /// <summary>Raised to obtain the value of an unbound property. Set <see cref="QueryValueEventArgs.Value"/>.</summary>
    public event EventHandler<QueryValueEventArgs>? QueryValue;

    private EventHandler<CommittingValueEventArgs>? _committingValue;

    /// <summary>Raised to commit a value to an unbound property. Set <see cref="CommittingValueEventArgs.Accept"/> to accept.</summary>
    public event EventHandler<CommittingValueEventArgs>? CommittingValue
    {
        add => _committingValue += value;
        remove => _committingValue -= value;
    }

    /// <summary>
    /// <see langword="true"/> while a handler is attached to <see cref="CommittingValue"/>. Decides
    /// whether an unbound property is editable (see <see cref="IsReadOnlyDuringEdit"/>) and whether
    /// the view snapshots and restores it on cancel.
    /// </summary>
    public bool HasCommittingValueHandler => _committingValue is not null;

    // ---- Value access -----------------------------------------------------------------------

    /// <summary>Reads this property's value for <paramref name="item"/>.</summary>
    public object? GetValue(object? item)
    {
        if (!IsBound)
        {
            var e = new QueryValueEventArgs(item);
            QueryValue?.Invoke(this, e);
            return e.Value;
        }

        var raw = _accessor!.GetValue(item);
        return Converter is null ? raw : Converter.Convert(raw, ConverterCulture);
    }

    /// <summary>
    /// Writes <paramref name="value"/> for <paramref name="item"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">The property is read-only, or (unbound) the handler did not accept the value.</exception>
    public void SetValue(object? item, object? value) => SetValue(item, value, forInsertion: false);

    /// <summary>
    /// Writes <paramref name="value"/> for <paramref name="item"/> in the insertion context:
    /// when <paramref name="forInsertion"/> is set, a property marked read-only but
    /// <see cref="OverrideReadOnlyForInsertion"/> writes through its setter. A getter-only
    /// property still cannot be written (there is no setter to go through).
    /// </summary>
    /// <exception cref="InvalidOperationException">The property is read-only, or (unbound) the handler did not accept the value.</exception>
    public void SetValue(object? item, object? value, bool forInsertion)
    {
        if (forInsertion && OverrideReadOnlyForInsertion && IsBound && _accessor is { IsReadOnly: false })
        {
            var raw = Converter is null ? value : Converter.ConvertBack(value, ConverterCulture);
            _accessor.SetValue(item, raw);
            return;
        }

        if (IsReadOnly)
        {
            throw new InvalidOperationException($"Property '{Name}' is read-only.");
        }

        if (!IsBound)
        {
            var e = new CommittingValueEventArgs(item, value);
            _committingValue?.Invoke(this, e);
            if (!e.Accept)
            {
                throw new InvalidOperationException($"Property '{Name}' rejected the value '{value}'.");
            }

            return;
        }

        var rawValue = Converter is null ? value : Converter.ConvertBack(value, ConverterCulture);
        _accessor!.SetValue(item, rawValue);
    }

    /// <summary><see langword="true"/> when this property can be written in the given context.</summary>
    public bool CanWrite(bool forInsertion) => forInsertion ? !IsReadOnlyDuringInsertion : !IsReadOnlyDuringEdit;

    /// <summary>
    /// Whether the view should snapshot this property when an edit begins and restore it on
    /// cancel: every writable bound property, plus unbound properties that have somewhere to
    /// restore to (a <see cref="CommittingValue"/> handler). A calculated column without a handler
    /// is never queried on snapshot — reading it may be expensive — and never restored.
    /// </summary>
    internal bool IsRestorableOnCancel => !IsReadOnly && (IsBound || HasCommittingValueHandler);

    // ---- Sealing ----------------------------------------------------------------------------

    // Seals in place: the instance in the collection is the one consumers hold references to.
    internal void Seal() => IsSealed = true;

    // The compiler-generated copy constructor would carry IsSealed (and any attached event
    // handlers) over to `with` copies. A copy is a fresh, unsealed property; the sealed
    // original keeps its handlers, the copy starts with none.
    private ItemProperty(ItemProperty source)
    {
        Name = source.Name;
        Path = source.Path;
        DataType = source.DataType;
        ItemType = source.ItemType;
        IsBound = source.IsBound;
        IsKey = source.IsKey;
        _accessor = source._accessor;
        Title = source.Title;
        IsReadOnlyOverride = source.IsReadOnlyOverride;
        OverrideReadOnlyForInsertion = source.OverrideReadOnlyForInsertion;
        Converter = source.Converter;
        ConverterCulture = source.ConverterCulture;
        ConverterParameter = source.ConverterParameter;
        // IsSealed intentionally left false; events intentionally left detached.
    }

    // ---- Equality (identity, not configuration) ---------------------------------------------

    // Identity is name + item type; configuration must not affect it.
    public bool Equals(ItemProperty? other) =>
        other is not null
        && string.Equals(Name, other.Name, StringComparison.Ordinal)
        && ItemType == other.ItemType;

    public override int GetHashCode() => HashCode.Combine(
        StringComparer.Ordinal.GetHashCode(Name),
        ItemType);

    private static bool IsKeyProperty(Type itemType, PropertyPath path)
    {
        if (path.Count == 0) return false;

        // Walk to the declaring type of the leaf.
        var current = itemType;
        for (var i = 0; i < path.Count - 1; i++)
        {
            var segment = path.Segments[i];
            if (segment.IsIndexer) return false;
            var property = current.GetProperty(
                segment.Name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
            if (property is null) return false;
            current = property.PropertyType;
        }

        var leaf = path.Segments[^1];
        if (leaf.IsIndexer) return false;

        return current.GetProperty(leaf.Name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase)
            ?.GetCustomAttribute<GridKeyAttribute>() is not null;
    }
}
