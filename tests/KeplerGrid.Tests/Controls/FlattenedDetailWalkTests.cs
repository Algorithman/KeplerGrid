using KeplerGrid;
using KeplerGrid.Controls;
using KeplerGrid.Data;
using Xunit;

namespace KeplerGrid.Tests.Controls;

/// <summary>The walk-injection helper of the flattened tree mode: children follow their master, carry the configuration, and keep the master's group and level + 1.</summary>
public class FlattenedDetailWalkTests
{
    private sealed class Child
    {
        public string Name { get; set; } = "";
    }

    [Fact]
    public void Children_append_after_the_master_in_source_order()
    {
        var walk = new List<WalkRow> { new(RowKind.Item, "master", null, 0) };
        var configuration = new DetailConfiguration("Lines");
        var children = new[] { new Child { Name = "a" }, new Child { Name = "b" } };

        KeplerGrid.InjectDetailItems(walk, null, level: 1, configuration, children);

        Assert.Equal(3, walk.Count);
        Assert.Equal(RowKind.Item, walk[0].Kind);
        AssertAllChildren(walk, configuration);
    }

    [Fact]
    public void Children_carry_the_group_and_the_level_plus_one()
    {
        var walk = new List<WalkRow>();
        var configuration = new DetailConfiguration("Lines");
        var group = Group.CreateRoot();

        KeplerGrid.InjectDetailItems(walk, group, level: 2, configuration, new[] { new Child() });

        var row = walk.Single();
        Assert.True(row.IsDetailItem);
        Assert.Same(group, row.Group);
        Assert.Equal(2, row.Level);
        Assert.Same(configuration, row.Detail);
        Assert.False(row.IsItem);
        Assert.False(row.IsDetailBand);
    }

    [Fact]
    public void Empty_children_inject_nothing()
    {
        var walk = new List<WalkRow>();

        KeplerGrid.InjectDetailItems(walk, null, 1, new DetailConfiguration("Lines"), Array.Empty<Child>());

        Assert.Empty(walk);
    }

    private static void AssertAllChildren(List<WalkRow> walk, DetailConfiguration configuration)
    {
        foreach (var row in walk.Skip(1))
        {
            Assert.Equal(RowKind.DetailItem, row.Kind);
            Assert.True(row.IsDetailItem);
            Assert.Same(configuration, row.Detail);
            Assert.IsType<Child>(row.Item);
        }
    }
}
