using System.Globalization;

namespace KeplerGrid.Data;

/// <summary>The comparison a bare filter value defaults to when the user types no operator.</summary>
public enum FilterOperator
{
    /// <summary>Display text contains the value. The default for every column type.</summary>
    Contains,
    StartsWith,
    EndsWith,
    EqualTo,
    DifferentThan,
    LessThan,
    LessThanOrEqual,
    GreaterThan,
    GreaterThanOrEqual,

    /// <summary>The value is null.</summary>
    IsNull,

    /// <summary>The value is null or the empty string.</summary>
    IsEmpty,
}

/// <summary>
/// An immutable predicate over one item property's value. Compose with <see cref="AndCriterion"/>/
/// <see cref="OrCriterion"/>/<see cref="NotCriterion"/>; create with the <see cref="Filter"/> factory.
/// </summary>
/// <remarks>
/// <para>
/// String criteria (<see cref="ContainsCriterion"/> etc.) match against the value's display text;
/// a display-text projection is supplied by the caller through <see cref="Matches(object?, Func{object?, string?})"/>
/// so the grid can honour per-column formatting and converters.
/// </para>
/// <para>
/// <see cref="ToExpression"/> produces text that <see cref="FilterParser.Parse"/> reads back into an
/// equal criterion.
/// </para>
/// </remarks>
public abstract record FilterCriterion
{
    /// <summary>Tests a raw value using the default text projection (<see cref="object.ToString"/>).</summary>
    public bool Matches(object? value) => Matches(value, DefaultText);

    /// <summary>Tests a raw value, using <paramref name="text"/> to project values to display text.</summary>
    public abstract bool Matches(object? value, Func<object?, string?> text);

    /// <summary>Serializes to the filter-row expression language, round-trippable through <see cref="FilterParser.Parse"/>.</summary>
    public string ToExpression(CultureInfo? culture = null) => ToExpression(culture, null);

    /// <summary>
    /// Serializes with a display projection for comparison operands: where <paramref name="displayText"/>
    /// returns non-null for an operand, that text is written (quoted) instead of the raw value — a
    /// foreign key's display value, so the filter editor shows what the cells show. Round-trips
    /// through a parser given the matching <see cref="ItemProperty.ResolveFilterOperand"/> resolver.
    /// </summary>
    public abstract string ToExpression(CultureInfo? culture, Func<object?, string?>? displayText);

    /// <summary>Operator precedence for parenthesizing on output; higher binds tighter.</summary>
    internal virtual int Precedence => 4;

    internal static string DefaultText(object? value) => value?.ToString() ?? string.Empty;
}

// ---- Text criteria ---------------------------------------------------------------------------

public sealed record ContainsCriterion(string Pattern) : FilterCriterion
{
    public override bool Matches(object? value, Func<object?, string?> text)
    {
        // An empty pattern is "no filter": everything matches, including null.
        if (Pattern.Length == 0) return true;
        if (value is null) return false;

        return (text(value) ?? string.Empty).Contains(Pattern, StringComparison.OrdinalIgnoreCase);
    }

    public override string ToExpression(CultureInfo? culture, Func<object?, string?>? displayText) => $"Contains({Filter.Quote(Pattern)})";
}

public sealed record StartsWithCriterion(string Pattern) : FilterCriterion
{
    public override bool Matches(object? value, Func<object?, string?> text) =>
        value is not null && (text(value) ?? string.Empty).StartsWith(Pattern, StringComparison.OrdinalIgnoreCase);

    public override string ToExpression(CultureInfo? culture, Func<object?, string?>? displayText) => $"StartsWith({Filter.Quote(Pattern)})";
}

public sealed record EndsWithCriterion(string Pattern) : FilterCriterion
{
    public override bool Matches(object? value, Func<object?, string?> text) =>
        value is not null && (text(value) ?? string.Empty).EndsWith(Pattern, StringComparison.OrdinalIgnoreCase);

    public override string ToExpression(CultureInfo? culture, Func<object?, string?>? displayText) => $"EndsWith({Filter.Quote(Pattern)})";
}

// ---- Null / empty ------------------------------------------------------------------------

public sealed record IsNullCriterion : FilterCriterion
{
    public override bool Matches(object? value, Func<object?, string?> text) => value is null;

    public override string ToExpression(CultureInfo? culture, Func<object?, string?>? displayText) => "NULL";
}

public sealed record IsEmptyCriterion : FilterCriterion
{
    public override bool Matches(object? value, Func<object?, string?> text) =>
        value is not null && value is string { Length: 0 };

    public override string ToExpression(CultureInfo? culture, Func<object?, string?>? displayText) => "EMPTY";
}

// ---- Typed comparisons -------------------------------------------------------------------

public enum ComparisonKind
{
    EqualTo,
    DifferentThan,
    LessThan,
    LessThanOrEqual,
    GreaterThan,
    GreaterThanOrEqual
}

/// <summary>A typed comparison of the value against a constant. Null values never match ordered comparisons.</summary>
public sealed record ComparisonCriterion(ComparisonKind Kind, object? Value) : FilterCriterion
{
    public override bool Matches(object? value, Func<object?, string?> text)
    {
        if (Kind == ComparisonKind.EqualTo)
        {
            if (Value is null) return value is null;
            return CompareValues(value, Value) == 0;
        }

        if (Kind == ComparisonKind.DifferentThan)
        {
            if (Value is null) return value is not null;
            return CompareValues(value, Value) != 0;
        }

        // Ordered comparisons: null never matches; incomparable types never match.
        if (value is null || Value is null) return false;

        var c = CompareValues(value, Value);
        if (c is int.MinValue) return false;

        return Kind switch
        {
            ComparisonKind.LessThan => c < 0,
            ComparisonKind.LessThanOrEqual => c <= 0,
            ComparisonKind.GreaterThan => c > 0,
            ComparisonKind.GreaterThanOrEqual => c >= 0,
            _ => false,
        };
    }

    public override string ToExpression(CultureInfo? culture, Func<object?, string?>? displayText) =>
        Kind.Symbol() + (Value is not null && displayText?.Invoke(Value) is { } shown ? Filter.Quote(shown) : Filter.Operand(Value, culture));

    /// <summary>Compares two non-null values; returns int.MinValue when they are not comparable.</summary>
    internal static int CompareValues(object? a, object? b)
    {
        if (a is null || b is null) return (a is null, b is null) switch { (true, true) => 0, (true, false) => -1, _ => 1 };

        if (a is string sa && b is string sb) return string.CompareOrdinal(sa, sb);

        if (a is IComparable ca && b is IComparable cb)
        {
            // Same type (or directly comparable): let IComparable do it.
            if (b.GetType() == a.GetType() || ca.GetType().IsAssignableFrom(b.GetType()))
            {
                try { return ca.CompareTo(b); } catch (ArgumentException) { /* fall through */ }
            }

            // Numeric widening: coerce the constant to the value's type where lossless enough.
            if (IsNumeric(a) && IsNumeric(b))
            {
                try
                {
                    var ta = Convert.ToDecimal(a, CultureInfo.InvariantCulture);
                    var tb = Convert.ToDecimal(b, CultureInfo.InvariantCulture);
                    return ta.CompareTo(tb);
                }
                catch { /* fall through */ }
            }
        }

        return int.MinValue;
    }

    private static bool IsNumeric(object v) => v is byte or sbyte or short or ushort or int or uint or long or ulong or float or double or decimal;
}

internal static class ComparisonKindExtensions
{
    public static string Symbol(this ComparisonKind kind) => kind switch
    {
        ComparisonKind.EqualTo => "=",
        ComparisonKind.DifferentThan => "<>",
        ComparisonKind.LessThan => "<",
        ComparisonKind.LessThanOrEqual => "<=",
        ComparisonKind.GreaterThan => ">",
        ComparisonKind.GreaterThanOrEqual => ">=",
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };
}

// ---- Composites -----------------------------------------------------------------------------

/// <summary>Conjunction. N-ary; nested Ands are flattened; equality is order-insensitive.</summary>
public sealed record AndCriterion : FilterCriterion
{
    private readonly FilterCriterion[] _operands;

    internal AndCriterion(IEnumerable<FilterCriterion> operands) => _operands = operands.ToArray();

    public IReadOnlyList<FilterCriterion> Operands => _operands;

    internal override int Precedence => 2;

    public override bool Matches(object? value, Func<object?, string?> text)
    {
        foreach (var o in _operands)
        {
            if (!o.Matches(value, text)) return false;
        }

        return true;
    }

    public override string ToExpression(CultureInfo? culture, Func<object?, string?>? displayText) =>
        string.Join(" AND ", _operands.Select(o => Filter.Parenthesize(o, this, culture, displayText)));

    public bool Equals(AndCriterion? other) =>
        other is not null && Filter.SameSet(_operands, other._operands);

    public override int GetHashCode() => Filter.SetHashCode(_operands);
}

/// <summary>Disjunction. N-ary; nested Ors are flattened; equality is order-insensitive.</summary>
public sealed record OrCriterion : FilterCriterion
{
    private readonly FilterCriterion[] _operands;

    internal OrCriterion(IEnumerable<FilterCriterion> operands) => _operands = operands.ToArray();

    public IReadOnlyList<FilterCriterion> Operands => _operands;

    internal override int Precedence => 1;

    public override bool Matches(object? value, Func<object?, string?> text)
    {
        foreach (var o in _operands)
        {
            if (o.Matches(value, text)) return true;
        }

        return false;
    }

    public override string ToExpression(CultureInfo? culture, Func<object?, string?>? displayText) =>
        string.Join(" OR ", _operands.Select(o => Filter.Parenthesize(o, this, culture, displayText)));

    public bool Equals(OrCriterion? other) =>
        other is not null && Filter.SameSet(_operands, other._operands);

    public override int GetHashCode() => Filter.SetHashCode(_operands);
}

public sealed record NotCriterion(FilterCriterion Operand) : FilterCriterion
{
    // Binds tighter than AND/OR: "NOT a AND b" is "(NOT a) AND b".
    internal override int Precedence => 3;

    public override bool Matches(object? value, Func<object?, string?> text) => !Operand.Matches(value, text);

    public override string ToExpression(CultureInfo? culture, Func<object?, string?>? displayText) =>
        Operand.Precedence < Precedence ? $"NOT ({Operand.ToExpression(culture, displayText)})" : $"NOT {Operand.ToExpression(culture, displayText)}";
}

/// <summary>Matches nothing.</summary>
public sealed record MatchNoneCriterion : FilterCriterion
{
    public override bool Matches(object? value, Func<object?, string?> text) => false;

    public override string ToExpression(CultureInfo? culture, Func<object?, string?>? displayText) => "<none>";
}

/// <summary>Matches everything (no filter).</summary>
public sealed record MatchAllCriterion : FilterCriterion
{
    public override bool Matches(object? value, Func<object?, string?> text) => true;

    public override string ToExpression(CultureInfo? culture, Func<object?, string?>? displayText) => string.Empty;
}

/// <summary>
/// A criterion the expression language cannot represent (e.g. a programmatic object with no
/// textual form). Matches nothing; carries a description so the UI can show a placeholder instead
/// of silently dropping the filter.
/// </summary>
public sealed record NotDisplayableCriterion(string Description) : FilterCriterion
{
    public override bool Matches(object? value, Func<object?, string?> text) => false;

    public override string ToExpression(CultureInfo? culture, Func<object?, string?>? displayText) => $"<not displayable: {Description}>";
}

// ---- Factory --------------------------------------------------------------------------------

/// <summary>Factory and helpers for <see cref="FilterCriterion"/>.</summary>
public static class Filter
{
    public static FilterCriterion Contains(string pattern) => pattern.Length == 0 ? MatchAll : new ContainsCriterion(pattern);
    public static FilterCriterion StartsWith(string pattern) => new StartsWithCriterion(pattern);
    public static FilterCriterion EndsWith(string pattern) => new EndsWithCriterion(pattern);
    public static FilterCriterion EqualTo(object? value) => new ComparisonCriterion(ComparisonKind.EqualTo, value);
    public static FilterCriterion DifferentThan(object? value) => new ComparisonCriterion(ComparisonKind.DifferentThan, value);
    public static FilterCriterion LessThan(object? value) => new ComparisonCriterion(ComparisonKind.LessThan, value);
    public static FilterCriterion LessThanOrEqual(object? value) => new ComparisonCriterion(ComparisonKind.LessThanOrEqual, value);
    public static FilterCriterion GreaterThan(object? value) => new ComparisonCriterion(ComparisonKind.GreaterThan, value);
    public static FilterCriterion GreaterThanOrEqual(object? value) => new ComparisonCriterion(ComparisonKind.GreaterThanOrEqual, value);

    public static FilterCriterion IsNull { get; } = new IsNullCriterion();
    public static FilterCriterion IsEmpty { get; } = new IsEmptyCriterion();

    /// <summary>Not null — note this still matches the empty string, unlike <see cref="IsEmpty"/> negated.</summary>
    public static FilterCriterion NotNull => Not(IsNull);
    public static FilterCriterion MatchNone { get; } = new MatchNoneCriterion();
    public static FilterCriterion MatchAll { get; } = new MatchAllCriterion();

    public static FilterCriterion Not(FilterCriterion operand) =>
        operand is MatchAllCriterion ? MatchNone
        : operand is MatchNoneCriterion ? MatchAll
        : operand is NotCriterion n ? n.Operand
        : new NotCriterion(operand);

    /// <summary>And of zero operands is <see cref="MatchAll"/>; nested Ands are flattened; duplicates collapse.</summary>
    public static FilterCriterion And(params IEnumerable<FilterCriterion> operands) =>
        Combine<AndCriterion>(operands, MatchAll, static ops => new AndCriterion(ops));

    public static FilterCriterion Or(params IEnumerable<FilterCriterion> operands) =>
        Combine<OrCriterion>(operands, MatchNone, static ops => new OrCriterion(ops));

    private static FilterCriterion Combine<T>(IEnumerable<FilterCriterion> operands, FilterCriterion empty, Func<IEnumerable<FilterCriterion>, T> create) where T : FilterCriterion
    {
        var flat = new List<FilterCriterion>();
        foreach (var o in operands)
        {
            // Flatten a nested composite of the same kind so And(And(a,b),c) is a 3-ary And.
            if (o is T same) flat.AddRange(OperandsOf(same));
            else flat.Add(o);
        }

        var distinct = flat.Distinct().ToArray();
        if (distinct.Length == 0) return empty;
        if (distinct.Length == 1) return distinct[0];
        return create(distinct);
    }

    private static IReadOnlyList<FilterCriterion> OperandsOf(FilterCriterion c) =>
        c is AndCriterion a ? a.Operands : c is OrCriterion o ? o.Operands : new[] { c };

    internal static bool SameSet(FilterCriterion[] a, FilterCriterion[] b)
    {
        if (a.Length != b.Length) return false;
        var remaining = new List<FilterCriterion>(b);
        foreach (var x in a)
        {
            var idx = remaining.FindIndex(y => y.Equals(x));
            if (idx < 0) return false;
            remaining.RemoveAt(idx);
        }

        return true;
    }

    internal static int SetHashCode(FilterCriterion[] items)
    {
        var hash = 0;
        foreach (var i in items) hash ^= i.GetHashCode();
        return hash;
    }

    // ---- Expression output ----------------------------------------------------------------

    internal static string Quote(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";

    internal static string Operand(object? value, CultureInfo? culture)
    {
        if (value is null) return "NULL";
        if (value is string s) return Quote(s);
        if (value is bool b) return b ? "true" : "false";
        if (value is DateTime d) return d.ToString("yyyy-MM-ddTHH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture);
        if (value is Enum e) return e.ToString();
        if (value is IFormattable f) return f.ToString(null, CultureInfo.InvariantCulture);

        return Quote(value.ToString() ?? "");
    }

    /// <summary>Parenthesizes <paramref name="child"/> when it binds looser than <paramref name="parent"/>.</summary>
    internal static string Parenthesize(FilterCriterion child, FilterCriterion parent, CultureInfo? culture, Func<object?, string?>? displayText) =>
        child.Precedence < parent.Precedence ? $"({child.ToExpression(culture, displayText)})" : child.ToExpression(culture, displayText);

    public static FilterCriterion FromOperator(FilterOperator op, object? value) => op switch
    {
        FilterOperator.Contains => Contains(value as string ?? value?.ToString() ?? ""),
        FilterOperator.StartsWith => StartsWith(value as string ?? value?.ToString() ?? ""),
        FilterOperator.EndsWith => EndsWith(value as string ?? value?.ToString() ?? ""),
        FilterOperator.EqualTo => EqualTo(value),
        FilterOperator.DifferentThan => DifferentThan(value),
        FilterOperator.LessThan => LessThan(value),
        FilterOperator.LessThanOrEqual => LessThanOrEqual(value),
        FilterOperator.GreaterThan => GreaterThan(value),
        FilterOperator.GreaterThanOrEqual => GreaterThanOrEqual(value),
        FilterOperator.IsNull => IsNull,
        FilterOperator.IsEmpty => IsEmpty,
        _ => throw new ArgumentOutOfRangeException(nameof(op))
    };
}
