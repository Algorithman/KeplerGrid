using System.Globalization;
using KeplerGrid.Data;
using Xunit;

namespace KeplerGrid.Tests.Data;

public class FilterCriterionTests
{
    // ---- Matching semantics ----------------------------------------------------------------

    [Fact]
    public void Contains_is_case_insensitive_on_display_text()
    {
        var c = Filter.Contains("lon");

        Assert.True(c.Matches("London"));
        Assert.True(c.Matches("LONDON"));
        Assert.False(c.Matches("Paris"));
        Assert.False(c.Matches(null));
    }

    [Fact]
    public void Contains_with_empty_pattern_matches_everything_including_null()
    {
        Assert.True(Filter.Contains("").Matches(null));
        Assert.True(Filter.Contains("").Matches("anything"));
    }

    [Fact]
    public void StartsWith_and_EndsWith()
    {
        Assert.True(Filter.StartsWith("Lon").Matches("London"));
        Assert.False(Filter.StartsWith("don").Matches("London"));
        Assert.True(Filter.EndsWith("don").Matches("London"));
        Assert.False(Filter.EndsWith("Lon").Matches("London"));
    }

    [Fact]
    public void EqualTo_is_ordinal_case_sensitive_for_strings()
    {
        Assert.True(Filter.EqualTo("London").Matches("London"));
        Assert.False(Filter.EqualTo("london").Matches("London"));
    }

    [Fact]
    public void EqualTo_null_matches_only_null()
    {
        Assert.True(Filter.EqualTo(null).Matches(null));
        Assert.False(Filter.EqualTo(null).Matches(""));
        Assert.False(Filter.EqualTo(null).Matches("x"));
    }

    [Fact]
    public void Null_and_empty_string_are_distinct()
    {
        Assert.False(Filter.IsNull.Matches(""));
        Assert.True(Filter.IsEmpty.Matches(""));
        Assert.False(Filter.IsEmpty.Matches(null));
    }

    [Fact]
    public void DifferentThan_null_excludes_null_only()
    {
        Assert.False(Filter.NotNull.Matches(null));
        Assert.True(Filter.NotNull.Matches(""));
        Assert.True(Filter.NotNull.Matches("x"));
    }

    [Theory]
    [InlineData(41, true)] [InlineData(40, false)] [InlineData(39, false)]
    public void GreaterThan_compares_typed(object value, bool expected)
    {
        Assert.Equal(expected, Filter.GreaterThan(40).Matches(value));
    }

    [Theory]
    [InlineData(39, true)] [InlineData(40, true)] [InlineData(41, false)]
    public void LessThanOrEqual_compares_typed(object value, bool expected)
    {
        Assert.Equal(expected, Filter.LessThanOrEqual(40).Matches(value));
    }

    [Fact]
    public void Comparisons_coerce_compatible_numeric_types()
    {
        Assert.True(Filter.GreaterThan(40).Matches(41L));
        Assert.True(Filter.LessThan(40).Matches(39.5));
        Assert.False(Filter.EqualTo(40).Matches(40.5));
    }

    [Fact]
    public void Comparisons_never_match_null()
    {
        Assert.False(Filter.GreaterThan(0).Matches(null));
        Assert.False(Filter.LessThan(100).Matches(null));
        Assert.False(Filter.GreaterThanOrEqual(0).Matches(null));
        Assert.False(Filter.LessThanOrEqual(100).Matches(null));
    }

    [Fact]
    public void Comparisons_between_incompatible_types_do_not_throw()
    {
        Assert.False(Filter.GreaterThan(40).Matches("abc"));
        Assert.False(Filter.LessThan("b").Matches(42));
    }

    [Fact]
    public void Dates_compare_chronologically()
    {
        var c = Filter.GreaterThan(new DateTime(2024, 1, 1));

        Assert.True(c.Matches(new DateTime(2024, 6, 1)));
        Assert.False(c.Matches(new DateTime(2023, 6, 1)));
    }

    [Fact]
    public void And_requires_all_Or_requires_any_Not_negates()
    {
        var a = Filter.StartsWith("A");
        var b = Filter.Contains("d");

        Assert.True(Filter.And(a, b).Matches("Ada"));
        Assert.False(Filter.And(a, b).Matches("Alan"));
        Assert.True(Filter.Or(a, b).Matches("Alan"));
        Assert.True(Filter.Not(a).Matches("Grace"));
        Assert.False(Filter.Not(a).Matches("Ada"));
    }

    [Fact]
    public void And_is_n_ary_and_flattens_nested_ands()
    {
        var combined = Filter.And(Filter.And(Filter.Contains("a"), Filter.Contains("b")), Filter.Contains("c"));

        var and = Assert.IsType<AndCriterion>(combined);
        Assert.Equal(3, and.Operands.Count);
    }

    [Fact]
    public void Match_none_matches_nothing_and_match_all_matches_everything()
    {
        Assert.False(Filter.MatchNone.Matches("x"));
        Assert.False(Filter.MatchNone.Matches(null));
        Assert.True(Filter.MatchAll.Matches("x"));
        Assert.True(Filter.MatchAll.Matches(null));
    }

    [Fact]
    public void Equality_is_structural_and_commutative_for_and_or()
    {
        Assert.Equal(Filter.And(Filter.Contains("a"), Filter.Contains("b")), Filter.And(Filter.Contains("b"), Filter.Contains("a")));
        Assert.Equal(Filter.Or(Filter.Contains("a"), Filter.Contains("b")), Filter.Or(Filter.Contains("b"), Filter.Contains("a")));
        Assert.NotEqual(Filter.Contains("a"), Filter.StartsWith("a"));
    }

    // ---- Round-tripping ----------------------------------------------------------------------

    [Theory]
    [InlineData("London", "Contains(\"London\")")]
    [InlineData("=\"London\"", "=\"London\"")]
    [InlineData(">40", ">\"40\"")]
    [InlineData("<=40", "<=\"40\"")]
    [InlineData("Lon*", "StartsWith(\"Lon\")")]
    [InlineData("*don", "EndsWith(\"don\")")]
    [InlineData("NULL", "NULL")]
    [InlineData("NOT NULL", "NOT NULL")]
    [InlineData("EMPTY", "EMPTY")]
    [InlineData("a AND b", "Contains(\"a\") AND Contains(\"b\")")]
    [InlineData("a OR b", "Contains(\"a\") OR Contains(\"b\")")]
    [InlineData("NOT a", "NOT Contains(\"a\")")]
    [InlineData("(a OR b) AND c", "(Contains(\"a\") OR Contains(\"b\")) AND Contains(\"c\")")]
    [InlineData("a AND b OR c", "Contains(\"a\") AND Contains(\"b\") OR Contains(\"c\")")]
    [InlineData("\"a AND b\"", "Contains(\"a AND b\")")]
    [InlineData("=\"say \"\"hi\"\"\"", "=\"say \"\"hi\"\"\"")]
    public void ToExpression_round_trips_through_the_parser(string text, string canonical)
    {
        var criterion = FilterParser.Parse(text, typeof(string));

        Assert.Equal(canonical, criterion.ToExpression());
        Assert.Equal(criterion, FilterParser.Parse(criterion.ToExpression(), typeof(string)));
    }

    [Fact]
    public void Round_trip_preserves_explicit_parentheses_that_defy_precedence()
    {
        var criterion = FilterParser.Parse("a AND (b OR c)", typeof(string));

        Assert.Equal("Contains(\"a\") AND (Contains(\"b\") OR Contains(\"c\"))", criterion.ToExpression());
        Assert.Equal(criterion, FilterParser.Parse(criterion.ToExpression(), typeof(string)));
    }

    [Fact]
    public void ToExpression_quotes_strings_containing_operator_characters()
    {
        var criterion = Filter.Contains("x > 5");

        Assert.Equal("Contains(\"x > 5\")", criterion.ToExpression());
        Assert.Equal(criterion, FilterParser.Parse(criterion.ToExpression(), typeof(string)));
    }
}

public class FilterParserTests
{
    private static string Canonical(string text, Type type) => FilterParser.Parse(text, type).ToExpression();

    [Theory]
    [InlineData("London", "Contains(\"London\")")]              // bare value: Contains for strings
    [InlineData("42", "Contains(\"42\")")]                      // bare value in an INT column: still Contains
    [InlineData("=42", "=42")]                                 // explicit: typed
    [InlineData(">40", ">40")]
    [InlineData(">=40", ">=40")]
    [InlineData("<40", "<40")]
    [InlineData("<=40", "<=40")]
    [InlineData("<>40", "<>40")]
    [InlineData("!=40", "<>40")]                               // alias normalizes
    [InlineData("==40", "=40")]                                // alias normalizes
    [InlineData("Lon*", "StartsWith(\"Lon\")")]
    [InlineData("*don", "EndsWith(\"don\")")]
    [InlineData("*", "")]                                       // lone star: matches everything
    public void Operators_and_bare_values(string text, string expected)
    {
        Assert.Equal(expected, Canonical(text, typeof(int)));
    }

    [Theory]
    [InlineData("a AND b", "Contains(\"a\") AND Contains(\"b\")")]
    [InlineData("a and b", "Contains(\"a\") AND Contains(\"b\")")]
    [InlineData("a && b", "Contains(\"a\") AND Contains(\"b\")")]
    [InlineData("a OR b", "Contains(\"a\") OR Contains(\"b\")")]
    [InlineData("a || b", "Contains(\"a\") OR Contains(\"b\")")]
    [InlineData("NOT a", "NOT Contains(\"a\")")]
    [InlineData("!a", "NOT Contains(\"a\")")]
    [InlineData("not a", "NOT Contains(\"a\")")]
    public void Keywords_are_case_insensitive_and_have_symbol_aliases(string text, string expected)
    {
        Assert.Equal(expected, Canonical(text, typeof(string)));
    }

    [Fact]
    public void Precedence_is_NOT_then_AND_then_OR()
    {
        Assert.Equal("Contains(\"a\") OR Contains(\"b\") AND Contains(\"c\")", Canonical("a OR b AND c", typeof(string)));
        // NOT binds tighter than AND, so no parentheses are needed and none are emitted.
        Assert.Equal("NOT Contains(\"a\") AND Contains(\"b\")", Canonical("NOT a AND b", typeof(string)));
        Assert.Equal(
            Filter.And(Filter.Not(Filter.Contains("a")), Filter.Contains("b")),
            FilterParser.Parse("NOT a AND b", typeof(string)));
    }

    [Fact]
    public void Parentheses_override_precedence()
    {
        Assert.Equal("(Contains(\"a\") OR Contains(\"b\")) AND Contains(\"c\")", Canonical("(a OR b) AND c", typeof(string)));
    }

    [Fact]
    public void Quoted_strings_are_atomic_and_support_escaped_quotes()
    {
        Assert.Equal("Contains(\"a AND b\")", Canonical("\"a AND b\"", typeof(string)));
        Assert.Equal("Contains(\"say \"\"hi\"\"\")", Canonical("\"say \"\"hi\"\"\"", typeof(string)));
        Assert.Equal("=\"x > 5\"", Canonical("=\"x > 5\"", typeof(string)));
    }

    [Fact]
    public void Quoted_text_is_not_trimmed()
    {
        Assert.Equal("Contains(\"  padded  \")", Canonical("\"  padded  \"", typeof(string)));
    }

    [Fact]
    public void Bare_values_are_trimmed()
    {
        Assert.Equal("Contains(\"x\")", Canonical("  x  ", typeof(string)));
    }

    [Theory]
    [InlineData("NULL")] [InlineData("null")] [InlineData("Null")]
    public void Null_keyword(string text)
    {
        Assert.Equal(Filter.IsNull, FilterParser.Parse(text, typeof(string)));
    }

    [Theory]
    [InlineData("NOT NULL")] [InlineData("not null")]
    public void Not_null_keyword(string text)
    {
        Assert.Equal(Filter.NotNull, FilterParser.Parse(text, typeof(string)));
    }

    [Theory]
    [InlineData("EMPTY")] [InlineData("empty")]
    public void Empty_keyword(string text)
    {
        Assert.Equal(Filter.IsEmpty, FilterParser.Parse(text, typeof(string)));
    }

    [Theory]
    [InlineData("NOT EMPTY")]
    public void Not_empty_keyword(string text)
    {
        Assert.Equal(Filter.Not(Filter.IsEmpty), FilterParser.Parse(text, typeof(string)));
    }

    [Fact]
    public void Quoted_NULL_is_a_string_not_the_null_literal()
    {
        Assert.Equal(Filter.EqualTo("NULL"), FilterParser.Parse("=\"NULL\"", typeof(string)));
    }

    [Fact]
    public void Typed_operands_parse_numbers_invariantly()
    {
        Assert.Equal(Filter.GreaterThan(3.5m), FilterParser.Parse(">3.5", typeof(decimal)));
        Assert.Equal(Filter.LessThan(-2), FilterParser.Parse("<-2", typeof(int)));
    }

    [Fact]
    public void Typed_operands_parse_booleans_and_enums()
    {
        Assert.Equal(Filter.EqualTo(true), FilterParser.Parse("=true", typeof(bool)));
        Assert.Equal(Filter.EqualTo(DateTimeKind.Utc), FilterParser.Parse("=UTC", typeof(DateTimeKind)));
    }

    [Fact]
    public void Nullable_types_unwrap_for_operand_parsing()
    {
        Assert.Equal(Filter.GreaterThan(5), FilterParser.Parse(">5", typeof(int?)));
    }

    [Fact]
    public void String_column_comparisons_stay_strings()
    {
        Assert.Equal(Filter.GreaterThan("40"), FilterParser.Parse(">40", typeof(string)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Empty_input_is_no_filter(string text)
    {
        Assert.Equal(Filter.MatchAll, FilterParser.Parse(text, typeof(string)));
    }

    [Theory]
    [InlineData("a AND")]                 // dangling operator
    [InlineData("AND a")]
    [InlineData("(a")]                    // unbalanced
    [InlineData("a)")]
    [InlineData("a b")]                   // two operands, no operator
    [InlineData(">")]                     // missing operand
    [InlineData("\"unterminated")]
    [InlineData(">abc")]                  // not a number in an int column
    public void Malformed_input_throws_FilterParseException(string text)
    {
        Assert.Throws<FilterParseException>(() => FilterParser.Parse(text, typeof(int)));
    }

    [Fact]
    public void Parse_exception_reports_position_and_reason()
    {
        var ex = Assert.Throws<FilterParseException>(() => FilterParser.Parse("a AND", typeof(string)));

        Assert.Equal(5, ex.Position);
        Assert.Contains("operand", ex.Message);
    }

    [Fact]
    public void TryParse_does_not_throw_and_reports_the_error()
    {
        var ok = FilterParser.TryParse(">abc", typeof(int), out var criterion, out var error);

        Assert.False(ok);
        Assert.Null(criterion);
        Assert.Contains("abc", error!.Message);
    }

    [Fact]
    public void A_custom_default_operator_overrides_contains_for_bare_values()
    {
        var criterion = FilterParser.Parse("40", typeof(int), FilterOperator.EqualTo);

        Assert.Equal(Filter.EqualTo(40), criterion);
    }

    [Fact]
    public void A_not_displayable_criterion_round_trips_as_a_placeholder()
    {
        var criterion = new NotDisplayableCriterion("some custom thing");

        Assert.False(criterion.Matches("x"));
        Assert.Contains("some custom thing", criterion.ToExpression()!);
    }
}
