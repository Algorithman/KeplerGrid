using System.Globalization;
using KeplerGrid.Data;

namespace KeplerGrid.Controls;

/// <summary>
/// The advanced filter editor's tree model. Nodes load from a <see cref="FilterCriterion"/>
/// (<see cref="FromCriterion"/>) and build back into one (<see cref="BuildCriterion"/>) — the
/// round trip is what makes the window honest: criteria the editor cannot represent (a
/// <see cref="NotDisplayableCriterion"/>, an app-defined shape) load as placeholders and pass
/// through unchanged, instead of being lost.
/// </summary>
public abstract class FilterNode
{
    /// <summary>Turns the node (and its children) into the property's criterion.</summary>
    public abstract FilterCriterion BuildCriterion(ItemProperty property);

    /// <summary>Loads a criterion into an editable tree; shapes the editor cannot represent come back as placeholders.</summary>
    public static FilterNode FromCriterion(FilterCriterion criterion)
    {
        switch (criterion)
        {
            case AndCriterion and:
                var group = new FilterGroupNode(isAnd: true);
                foreach (var operand in and.Operands)
                {
                    group.Children.Add(FromCriterion(operand));
                }

                return group;
            case OrCriterion or:
                var orGroup = new FilterGroupNode(isAnd: false);
                foreach (var operand in or.Operands)
                {
                    orGroup.Children.Add(FromCriterion(operand));
                }

                return orGroup;
            case NotCriterion not:
                return new FilterNotNode { Child = FromCriterion(not.Operand) };
            case ComparisonCriterion comparison:
                return new FilterLeafNode { Operator = ToOperator(comparison.Kind), Operand = comparison.Value };
            case ContainsCriterion contains:
                return new FilterLeafNode { Operator = FilterOperator.Contains, Operand = contains.Pattern };
            case StartsWithCriterion startsWith:
                return new FilterLeafNode { Operator = FilterOperator.StartsWith, Operand = startsWith.Pattern };
            case EndsWithCriterion endsWith:
                return new FilterLeafNode { Operator = FilterOperator.EndsWith, Operand = endsWith.Pattern };
            case IsNullCriterion:
                return new FilterLeafNode { Operator = FilterOperator.IsNull };
            case IsEmptyCriterion:
                return new FilterLeafNode { Operator = FilterOperator.IsEmpty };
            default:
                // NotDisplayableCriterion, MatchNone/MatchAll, app-defined shapes: kept as they
                // are, shown as a placeholder.
                return new FilterPlaceholderNode(criterion);
        }
    }

    private static FilterOperator ToOperator(ComparisonKind kind) => kind switch
    {
        ComparisonKind.EqualTo => FilterOperator.EqualTo,
        ComparisonKind.DifferentThan => FilterOperator.DifferentThan,
        ComparisonKind.LessThan => FilterOperator.LessThan,
        ComparisonKind.LessThanOrEqual => FilterOperator.LessThanOrEqual,
        ComparisonKind.GreaterThan => FilterOperator.GreaterThan,
        _ => FilterOperator.GreaterThanOrEqual,
    };
}

/// <summary>An AND/OR group over its children.</summary>
public sealed class FilterGroupNode : FilterNode
{
    public bool IsAnd { get; set; }

    public IList<FilterNode> Children { get; } = new List<FilterNode>();

    public FilterGroupNode(bool isAnd)
    {
        IsAnd = isAnd;
    }

    public override FilterCriterion BuildCriterion(ItemProperty property)
    {
        var operands = Children.Select(c => c.BuildCriterion(property)).ToList();
        if (operands.Count == 0)
        {
            return Filter.MatchAll;
        }

        return IsAnd ? Filter.And(operands) : Filter.Or(operands);
    }
}

/// <summary>A negation of one child node.</summary>
public sealed class FilterNotNode : FilterNode
{
    public FilterNode? Child { get; set; }

    public override FilterCriterion BuildCriterion(ItemProperty property) =>
        Child is null ? Filter.MatchAll : Filter.Not(Child.BuildCriterion(property));
}

/// <summary>One operator with its operand; the operand converts to the property's type on build.</summary>
public sealed class FilterLeafNode : FilterNode
{
    public FilterOperator Operator { get; set; } = FilterOperator.EqualTo;

    /// <summary>What the operand editor produced — a typed value, or text converted on build.</summary>
    public object? Operand { get; set; }

    public override FilterCriterion BuildCriterion(ItemProperty property)
    {
        if (Operator is FilterOperator.IsNull)
        {
            return Filter.IsNull;
        }

        if (Operator is FilterOperator.IsEmpty)
        {
            return Filter.IsEmpty;
        }

        if (Operator is FilterOperator.Contains or FilterOperator.StartsWith or FilterOperator.EndsWith)
        {
            var pattern = Operand?.ToString() ?? string.Empty;
            return Operator switch
            {
                FilterOperator.StartsWith => Filter.StartsWith(pattern),
                FilterOperator.EndsWith => Filter.EndsWith(pattern),
                _ => Filter.Contains(pattern),
            };
        }

        return Filter.FromOperator(Operator, ConvertOperand(property, Operand));
    }

    /// <summary>Text operands convert to the property's type; foreign keys resolve through the lookup (a display value becomes its key).</summary>
    private static object? ConvertOperand(ItemProperty property, object? operand)
    {
        if (operand is null)
        {
            return null;
        }

        if (operand is string text)
        {
            if (property.ForeignKeyConfiguration is not null && property.ResolveFilterOperand(text) is { } resolved)
            {
                return resolved;
            }

            return FilterParser.TryConvert(text, property.DataType, out var typed) ? typed : operand;
        }

        return operand;
    }
}

/// <summary>A criterion the editor cannot represent, carried through apply unchanged.</summary>
public sealed class FilterPlaceholderNode : FilterNode
{
    public FilterCriterion Criterion { get; }

    public FilterPlaceholderNode(FilterCriterion criterion)
    {
        Criterion = criterion;
    }

    /// <summary>What the surfaces show about the placeholder.</summary>
    public string Description =>
        Criterion is NotDisplayableCriterion displayable ? displayable.Description : Criterion.ToString() ?? "unknown criterion";

    public override FilterCriterion BuildCriterion(ItemProperty property) => Criterion;
}
