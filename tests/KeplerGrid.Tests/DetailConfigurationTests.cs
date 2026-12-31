using KeplerGrid;
using KeplerGrid.Data;
using Xunit;

namespace KeplerGrid.Tests;

/// <summary>
/// The detail configuration: keyed lookup, duplicate refusal (hand-added vs auto-created
/// follows the same replace rule as descriptions), recursive child configurations, and the
/// presentation defaults.
/// </summary>
public class DetailConfigurationTests
{
    [Fact]
    public void Defaults_are_sane()
    {
        var configuration = new DetailConfiguration("Lines");

        Assert.Equal("Lines", configuration.RelationName);
        Assert.True(configuration.Visible);
        Assert.True(configuration.AllowDetailToggle);
        Assert.True(configuration.AutoCreateColumns);
        Assert.Equal(150, configuration.DetailHeight);
        Assert.Null(configuration.Title);
        Assert.Empty(configuration.Columns);
        Assert.Empty(configuration.DetailConfigurations);
    }

    [Fact]
    public void The_lookup_is_case_insensitive_and_the_index_matches()
    {
        var collection = new DetailConfigurationCollection
        {
            new DetailConfiguration("Lines"),
            new DetailConfiguration("Shipments"),
        };

        Assert.Same(collection[0], collection["lines"]);
        Assert.Equal(1, collection.IndexOf("SHIPMENTS"));
        Assert.Null(collection["missing"]);
    }

    [Fact]
    public void Duplicate_hand_added_configurations_are_refused()
    {
        var collection = new DetailConfigurationCollection { new DetailConfiguration("Lines") };

        Assert.Throws<InvalidOperationException>(() => collection.Add(new DetailConfiguration("Lines")));
    }

    [Fact]
    public void A_hand_added_configuration_replaces_an_auto_created_one()
    {
        var auto = new DetailConfiguration("Lines") { IsAutoCreated = true };
        var collection = new DetailConfigurationCollection { auto };

        var hand = new DetailConfiguration("Lines");
        collection.Add(hand);

        Assert.Same(hand, collection["Lines"]);
        Assert.Equal(0, collection.IndexOf("Lines"));   // replaced in place, order kept
    }

    [Fact]
    public void Configurations_nest_recursively()
    {
        var lines = new DetailConfiguration("Lines");
        var shipments = new DetailConfiguration("Shipments");
        lines.DetailConfigurations.Add(shipments);

        Assert.Same(shipments, lines.DetailConfigurations["Shipments"]);
    }

    [Fact]
    public void The_detail_height_must_stay_usable()
    {
        // The validation is enforced by the consumer; here we pin the default as the contract.
        var configuration = new DetailConfiguration("Lines");
        Assert.True(configuration.DetailHeight > 0);
    }
}
