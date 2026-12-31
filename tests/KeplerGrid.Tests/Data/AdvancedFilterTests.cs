using System.Globalization;
using System.Linq;
using KeplerGrid.Controls;
using KeplerGrid.Data;
using Xunit;

namespace KeplerGrid.Tests.Data;

/// <summary>
/// The advanced filter's model: the operator palette follows the property's data shape, nodes
/// round-trip criteria through load and build (nested groups, NOT, typed operands, foreign-key
/// display values), and placeholders carry unrepresentable criteria through apply unchanged.
/// </summary>
public class AdvancedFilterTests
{
    private static ItemProperty TextProperty() => ItemProperty.Unbound("Name", typeof(string));

    private static ItemProperty AgeProperty() => ItemProperty.Unbound("Age", typeof(int));

    // ---- Palette -------------------------------------------------------------------------------

    [Fact]
    public void Text_properties_offer_the_string_operations()
    {
        var operators = AdvancedFilterOperators.For(TextProperty());

        Assert.Equal(new[]
        {
            FilterOperator.IsNull,
            FilterOperator.IsEmpty,
            FilterOperator.Contains,
            FilterOperator.StartsWith,
            FilterOperator.EndsWith,
            FilterOperator.EqualTo,
            FilterOperator.DifferentThan,
        }, operators);
    }

    [Fact]
    public void Comparable_properties_offer_the_comparisons()
    {
        var operators = AdvancedFilterOperators.For(AgeProperty());

        Assert.Equal(new[]
        {
            FilterOperator.IsNull,
            FilterOperator.IsEmpty,
            FilterOperator.EqualTo,
            FilterOperator.DifferentThan,
            FilterOperator.LessThan,
            FilterOperator.LessThanOrEqual,
            FilterOperator.GreaterThan,
            FilterOperator.GreaterThanOrEqual,
        }, operators);
    }

    [Fact]
    public void ForeignKey_properties_offer_equal_and_different_only()
    {
        var property = ItemProperty.Unbound("Department", typeof(int));
        property.ForeignKeyConfiguration = new ForeignKeyConfiguration
        {
            ItemsSource = new[] { new { Key = 7, Title = "Engineering" } },
            ValuePath = "Key",
            DisplayMemberPath = "Title",
        };

        var operators = AdvancedFilterOperators.For(property);

        Assert.Equal(new[]
        {
            FilterOperator.IsNull,
            FilterOperator.IsEmpty,
            FilterOperator.EqualTo,
            FilterOperator.DifferentThan,
        }, operators);
    }

    // ---- Round trips ---------------------------------------------------------------------------

    [Fact]
    public void A_comparison_loads_as_a_leaf_and_builds_back_equal()
    {
        var node = FilterNode.FromCriterion(Filter.GreaterThan(25));

        var leaf = Assert.IsType<FilterLeafNode>(node);
        Assert.Equal(FilterOperator.GreaterThan, leaf.Operator);
        Assert.Equal(25, leaf.Operand);

        Assert.Equal(Filter.GreaterThan(25), node.BuildCriterion(AgeProperty()));
    }

    [Fact]
    public void Nested_groups_round_trip()
    {
        var criterion = Filter.And(
            Filter.Or(Filter.Contains("a"), Filter.EndsWith("z")),
            Filter.Not(Filter.IsNull));

        var rebuilt = FilterNode.FromCriterion(criterion).BuildCriterion(TextProperty());

        Assert.Equal(criterion, rebuilt);
    }

    [Fact]
    public void A_text_operand_builds_the_string_criterion()
    {
        var node = new FilterLeafNode { Operator = FilterOperator.StartsWith, Operand = "Ada" };

        Assert.Equal(Filter.StartsWith("Ada"), node.BuildCriterion(TextProperty()));
    }

    [Fact]
    public void A_string_operand_on_a_typed_property_converts_on_build()
    {
        var node = new FilterLeafNode { Operator = FilterOperator.GreaterThan, Operand = "25" };

        Assert.Equal(Filter.GreaterThan(25), node.BuildCriterion(AgeProperty()));
    }

    [Fact]
    public void A_foreign_key_display_operand_resolves_to_its_key()
    {
        var property = ItemProperty.Unbound("Department", typeof(int));
        property.ForeignKeyConfiguration = new ForeignKeyConfiguration
        {
            ItemsSource = new[] { new { Key = 7, Title = "Engineering" } },
            ValuePath = "Key",
            DisplayMemberPath = "Title",
        };

        var node = new FilterLeafNode { Operator = FilterOperator.EqualTo, Operand = "Engineering" };

        Assert.Equal(Filter.EqualTo(7), node.BuildCriterion(property));
    }

    [Fact]
    public void Null_operators_build_their_criteria()
    {
        Assert.Equal(Filter.IsNull, new FilterLeafNode { Operator = FilterOperator.IsNull }.BuildCriterion(AgeProperty()));
        Assert.Equal(Filter.IsEmpty, new FilterLeafNode { Operator = FilterOperator.IsEmpty }.BuildCriterion(TextProperty()));
    }

    // ---- Placeholders --------------------------------------------------------------------------

    [Fact]
    public void An_unrepresentable_criterion_loads_as_a_placeholder_and_passes_through()
    {
        var original = new NotDisplayableCriterion("the app's own predicate");
        var node = FilterNode.FromCriterion(original);

        var placeholder = Assert.IsType<FilterPlaceholderNode>(node);
        Assert.Contains("the app's own predicate", placeholder.Description);
        Assert.Same(original, node.BuildCriterion(AgeProperty()));   // not lost
    }

    [Fact]
    public void A_group_with_a_placeholder_member_keeps_the_member_on_build()
    {
        var original = new NotDisplayableCriterion("custom");
        var criterion = Filter.And(Filter.GreaterThan(5), original);

        var rebuilt = FilterNode.FromCriterion(criterion).BuildCriterion(AgeProperty());

        var and = Assert.IsType<AndCriterion>(rebuilt);
        Assert.Equal(2, and.Operands.Count);
        Assert.Same(original, and.Operands[1]);
    }
}
