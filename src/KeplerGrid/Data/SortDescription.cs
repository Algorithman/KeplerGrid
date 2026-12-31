using System.Collections;

namespace KeplerGrid.Data;

public enum SortDirection
{
    None,
    Ascending,
    Descending
}

/// <summary>
/// The directions a column cycles through on successive header clicks, in order.
/// </summary>
/// <remarks>
/// The default is <see cref="SortDirection.None"/> → <see cref="SortDirection.Ascending"/> →
/// <see cref="SortDirection.Descending"/> → back. A column that should never become unsorted by
/// clicking can use <c>(Descending, Ascending)</c>; an empty cycle means the column cannot be
/// sorted by clicking at all.
/// </remarks>
public sealed class SortDirectionCycle : IReadOnlyList<SortDirection>, IEquatable<SortDirectionCycle>
{
    /// <summary>The default cycle: None, Ascending, Descending.</summary>
    public static SortDirectionCycle Default { get; } = new(SortDirection.None, SortDirection.Ascending, SortDirection.Descending);

    private readonly SortDirection[] _directions;

    public SortDirectionCycle(params SortDirection[] directions)
    {
        ArgumentNullException.ThrowIfNull(directions);
        if (directions.Distinct().Count() != directions.Length)
        {
            throw new ArgumentException("Sort directions in a cycle must be unique.", nameof(directions));
        }

        _directions = (SortDirection[])directions.Clone();
    }

    public SortDirection this[int index] => _directions[index];

    public int Count => _directions.Length;

    /// <summary>The direction that follows <paramref name="current"/>. An empty cycle always yields <see cref="SortDirection.None"/>.</summary>
    public SortDirection Next(SortDirection current)
    {
        if (_directions.Length == 0) return SortDirection.None;

        var index = Array.IndexOf(_directions, current);
        return index < 0 || index == _directions.Length - 1
            ? _directions[0]
            : _directions[index + 1];
    }

    public IEnumerator<SortDirection> GetEnumerator() => ((IEnumerable<SortDirection>)_directions).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public bool Equals(SortDirectionCycle? other) =>
        other is not null && _directions.AsSpan().SequenceEqual(other._directions);

    public override bool Equals(object? obj) => obj is SortDirectionCycle c && Equals(c);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var d in _directions) hash.Add(d);
        return hash.ToHashCode();
    }

    public override string ToString() => $"[{string.Join(", ", _directions)}]";
}

/// <summary>
/// One level of a multi-level sort: a property, a direction, and optionally a dedicated comparer.
/// </summary>
/// <remarks>
/// Equality is by property name (case-insensitive) and direction; the comparer is configuration
/// and does not participate.
/// </remarks>
public sealed class SortDescription : IEquatable<SortDescription>
{
    public SortDescription(string propertyName, SortDirection direction, IComparer? comparer = null)
    {
        if (string.IsNullOrWhiteSpace(propertyName))
        {
            throw new ArgumentException("A sort description needs a property name.", nameof(propertyName));
        }

        if (direction == SortDirection.None)
        {
            throw new ArgumentException(
                "A sort description must be Ascending or Descending. Remove the description to unsort.",
                nameof(direction));
        }

        PropertyName = propertyName;
        Direction = direction;
        Comparer = comparer;
    }

    /// <summary>The name of the item property to sort by. Case-insensitive.</summary>
    public string PropertyName { get; }

    /// <summary>The direction.</summary>
    public SortDirection Direction { get; }

    /// <summary>
    /// A comparer applied to the property's values for this level only. When <see langword="null"/>,
    /// the property's own <see cref="ItemProperty.SortComparer"/> is used, then the default comparison.
    /// </summary>
    public IComparer? Comparer { get; init; }

    /// <summary>This description with the opposite direction.</summary>
    public SortDescription Reverse() => new(PropertyName, Direction == SortDirection.Ascending ? SortDirection.Descending : SortDirection.Ascending, Comparer);

    public bool Equals(SortDescription? other) =>
        other is not null
        && string.Equals(PropertyName, other.PropertyName, StringComparison.OrdinalIgnoreCase)
        && Direction == other.Direction;

    public override bool Equals(object? obj) => obj is SortDescription d && Equals(d);

    public override int GetHashCode() => HashCode.Combine(
        StringComparer.OrdinalIgnoreCase.GetHashCode(PropertyName),
        Direction);

    public override string ToString() => $"{PropertyName} {Direction}";
}
