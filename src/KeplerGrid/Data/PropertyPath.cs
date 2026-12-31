using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Globalization;

namespace KeplerGrid.Data;

public enum PathSegmentKind
{
    Property,
    Indexer
}

/// <summary>
/// One step of a <see cref="PropertyPath"/>: either a named property or an indexer argument.
/// </summary>
public readonly record struct PathSegment
{
    internal PathSegment(PathSegmentKind kind, string name, object? argument)
    {
        Kind = kind;
        Name = name;
        Argument = argument;
    }

    /// <summary>Whether this segment names a property or indexes into one.</summary>
    public PathSegmentKind Kind { get; }

    /// <summary>The property name, or the indexer's argument text (without brackets).</summary>
    public string Name { get; }

    /// <summary>For indexers, the parsed argument (<see cref="int"/>, <see cref="bool"/> or <see cref="string"/>); otherwise <see langword="null"/>.</summary>
    public object? Argument { get; }

    public bool IsIndexer => Kind == PathSegmentKind.Indexer;

    public override string ToString() => IsIndexer ? $"[{Name}]" : Name;
}

/// <summary>
/// A parsed dotted property path: <c>Customer.Address.City</c>, <c>Order.Lines[2].Quantity</c>,
/// <c>Dict[Key]</c>. The empty path (<c>.</c>) is the <see cref="IsSelf"/> path — the item itself.
/// </summary>
/// <remarks>
/// Instances are immutable and parsing is cached: repeated calls with the same text return the
/// same instance, so they can be compared by reference or used as dictionary keys.
/// </remarks>
public sealed class PropertyPath : IEquatable<PropertyPath>
{
    private static readonly ConcurrentDictionary<string, PropertyPath> Cache = new(StringComparer.Ordinal);

    private PropertyPath(ImmutableArray<PathSegment> segments, string canonical)
    {
        Segments = segments;
        _canonical = canonical;
    }

    /// <summary>The empty path — resolves to the item itself.</summary>
    public static PropertyPath Self { get; } = new(ImmutableArray<PathSegment>.Empty, ".");

    private readonly string _canonical;
    private readonly string? _error;

    /// <summary>The segments, outermost first. Empty for <see cref="Self"/>.</summary>
    public ImmutableArray<PathSegment> Segments { get; }

    /// <summary>Number of segments (0 for <see cref="Self"/>).</summary>
    public int Count => Segments.Length;

    /// <summary><see langword="true"/> when this is the empty (<c>.</c>) path.</summary>
    public bool IsSelf => Segments.Length == 0;

    /// <summary>Parses a path, throwing <see cref="FormatException"/> when it is malformed.</summary>
    public static PropertyPath Parse(string path)
    {
        var parsed = Resolve(path);
        if (parsed._error is not null)
        {
            throw new FormatException($"'{path}' is not a valid property path: {parsed._error}");
        }

        return parsed;
    }

    /// <summary>Tries to parse a path without throwing.</summary>
    public static bool TryParse(string? path, out PropertyPath result)
    {
        result = Resolve(path);
        return result._error is null;
    }

    private static PropertyPath Resolve(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return Self;
        }

        return Cache.GetOrAdd(path.Trim(), static t => ParseCore(t));
    }

    private static PropertyPath ParseCore(string path)
    {
        var segments = new List<PathSegment>();
        var i = 0;

        // A path is a sequence of segments separated by '.'. Leading, doubled and trailing
        // dots are tolerated (normalized away), mirroring what users of the classic grid expect.
        // An indexer may follow a property, another indexer, or stand alone (the item itself
        // being indexable).
        while (i < path.Length)
        {
            var c = path[i];

            if (c == '.')
            {
                i++;
                continue;
            }

            if (c == '[')
            {
                var close = path.IndexOf(']', i + 1);
                if (close < 0)
                {
                    return Invalid(path, "unbalanced '['.");
                }

                var inner = path[(i + 1)..close].Trim();
                if (inner.Length == 0)
                {
                    return Invalid(path, "empty indexer argument.");
                }

                if (inner.IndexOf('.') >= 0 || inner.IndexOf('[') >= 0)
                {
                    return Invalid(path, "indexer argument must be a single value.");
                }

                segments.Add(new PathSegment(PathSegmentKind.Indexer, inner, ParseIndexerArgument(inner)));
                i = close + 1;
                continue;
            }

            if (c == ']')
            {
                return Invalid(path, "unexpected ']'.");
            }

            // Property name: runs until '.' or '['. Parenthesized (attached-style) names are
            // kept as a single segment.
            var start = i;
            int depth = 0, end;
            for (end = i; end < path.Length; end++)
            {
                var pc = path[end];
                if (pc == '(') depth++;
                else if (pc == ')')
                {
                    depth--;
                    if (depth < 0) return Invalid(path, "unbalanced parentheses.");
                }
                else if (pc == '.' || pc == '[' || pc == ']')
                {
                    break;
                }
            }

            var name = path[start..end].Trim();
            if (name.Length == 0 || depth != 0)
            {
                return Invalid(path, name.Length == 0 ? "empty property name." : "unbalanced parentheses.");
            }

            segments.Add(new PathSegment(PathSegmentKind.Property, name, null));
            i = end;
        }

        var array = segments.ToImmutableArray();

        // Canonical form: properties are '.'-separated; indexers attach directly to what precedes them.
        var canonical = new System.Text.StringBuilder();
        for (var s = 0; s < array.Length; s++)
        {
            if (s > 0 && !array[s].IsIndexer) canonical.Append('.');
            canonical.Append(array[s]);
        }

        return new PropertyPath(array, canonical.ToString());
    }

    // Invalid instances are still cached (keyed by their original text) so that a malformed
    // path is only parsed once; they never compare equal to a valid path.
    private PropertyPath(string original, string error) : this(ImmutableArray<PathSegment>.Empty, "\u0000" + original)
    {
        _error = error;
    }

    private static PropertyPath Invalid(string original, string reason) => new(original, reason);

    private static object? ParseIndexerArgument(string text) =>
        bool.TryParse(text, out var b) ? b
        : long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? (n is >= int.MinValue and <= int.MaxValue ? (object)(int)n : n)
        : text;

    public static bool operator ==(PropertyPath? left, PropertyPath? right) => ReferenceEquals(left, right) || (left?._canonical == right?._canonical);

    public static bool operator !=(PropertyPath? left, PropertyPath? right) => !(left == right);

    public bool Equals(PropertyPath? other) => this == other;

    public override bool Equals(object? obj) => obj is PropertyPath p && this == p;

    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(_canonical);

    public override string ToString() => _canonical;
}
