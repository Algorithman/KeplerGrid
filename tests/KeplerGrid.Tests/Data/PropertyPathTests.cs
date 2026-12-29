using KeplerGrid.Data;
using Xunit;

namespace KeplerGrid.Tests.Data;

public class PropertyPathTests
{
    [Theory]
    [InlineData("Name", new[] { "Name" })]
    [InlineData("Customer.Address.City", new[] { "Customer", "Address", "City" })]
    [InlineData(" Items[0] ", new[] { "Items", "[0]" })]
    [InlineData("Order.Lines[2].Quantity", new[] { "Order", "Lines", "[2]", "Quantity" })]
    [InlineData("Dict[Key]", new[] { "Dict", "[Key]" })]
    [InlineData("A.B[0].C[1].D", new[] { "A", "B", "[0]", "C", "[1]", "D" })]
    [InlineData("A..B", new[] { "A", "B" })]
    [InlineData(".A", new[] { "A" })]
    [InlineData("A.", new[] { "A" })]
    public void Parse_splits_dotted_and_indexer_segments(string path, string[] expected)
    {
        var parsed = PropertyPath.Parse(path);

        Assert.Equal(expected, parsed.Segments.Select(s => s.ToString()));
    }

    [Fact]
    public void Empty_path_is_the_Self_path()
    {
        var parsed = PropertyPath.Parse("");

        Assert.True(parsed.IsSelf);
        Assert.Equal(".", parsed.ToString());
    }

    [Fact]
    public void Parse_is_cached_for_repeated_paths()
    {
        var first = PropertyPath.Parse("Customer.Name");
        var second = PropertyPath.Parse("Customer.Name");

        Assert.Same(first, second);
    }

    [Theory]
    [InlineData("Items[")]
    [InlineData("Items[]")]
    [InlineData("Items[0")]
    [InlineData("A]")]
    [InlineData("Items[a.b]")]
    public void Malformed_paths_throw_FormatException(string path)
    {
        Assert.Throws<FormatException>(() => PropertyPath.Parse(path));
    }

    [Fact]
    public void Segment_kind_distinguishes_property_from_indexer()
    {
        var parsed = PropertyPath.Parse("Lines[3].Qty");

        Assert.Equal(PathSegmentKind.Property, parsed.Segments[0].Kind);
        Assert.Equal(PathSegmentKind.Indexer, parsed.Segments[1].Kind);
        Assert.Equal(PathSegmentKind.Property, parsed.Segments[2].Kind);
        Assert.Equal("3", parsed.Segments[1].Name);
    }

    [Fact]
    public void Indexer_arguments_are_typed()
    {
        var intIndexer = PropertyPath.Parse("Rows[7]").Segments[1];
        var stringIndexer = PropertyPath.Parse("Map[ABC]").Segments[1];
        var boolIndexer = PropertyPath.Parse("Flags[true]").Segments[1];

        Assert.Equal(7, intIndexer.Argument);
        Assert.Equal("ABC", stringIndexer.Argument);
        Assert.Equal(true, boolIndexer.Argument);
    }

    [Fact]
    public void ToString_round_trips_the_canonical_form()
    {
        const string messy = " .. Order..Lines[ 2 ].Quantity  ";
        var parsed = PropertyPath.Parse(messy);

        Assert.Equal("Order.Lines[2].Quantity", parsed.ToString());
    }

    [Fact]
    public void TryParse_does_not_throw_on_malformed_input()
    {
        Assert.False(PropertyPath.TryParse("Items[", out _));
        Assert.True(PropertyPath.TryParse("Items[0]", out var parsed));
        Assert.Equal("Items[0]", parsed.ToString());
    }
}
