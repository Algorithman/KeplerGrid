using System.Globalization;
using KeplerGrid.Data;
using Xunit;

namespace KeplerGrid.Tests.StatCells;

/// <summary>
/// The stat cell configuration: the label falls back to the function's name, and the value
/// formats per the configuration's format and culture.
/// </summary>
public class StatCellConfigurationTests
{
    private static readonly ItemProperty Age = ItemProperty.Unbound("Age", typeof(int));

    [Fact]
    public void The_label_falls_back_to_the_function_name()
    {
        var configuration = new StatCellConfiguration(Age, Stats.Sum(Age));

        Assert.Equal("Sum", configuration.EffectiveLabel);

        configuration.Label = "Total age";
        Assert.Equal("Total age", configuration.EffectiveLabel);
    }

    [Fact]
    public void The_value_formats_per_the_configuration()
    {
        var configuration = new StatCellConfiguration(Age, Stats.Sum(Age)) { Format = "N2", Culture = CultureInfo.InvariantCulture };

        Assert.Equal("1,234.50", configuration.FormatValue(1234.5));
    }

    [Fact]
    public void Without_a_format_the_value_prints_in_the_culture()
    {
        var configuration = new StatCellConfiguration(Age, Stats.Sum(Age)) { Culture = CultureInfo.InvariantCulture };

        Assert.Equal("42", configuration.FormatValue(42));
        Assert.Equal(string.Empty, configuration.FormatValue(null));
    }

    [Fact]
    public void The_placement_defaults_to_the_label_above_the_value()
    {
        var configuration = new StatCellConfiguration(Age, Stats.Sum(Age));

        Assert.Equal(StatLabelPlacement.LabelAboveValue, configuration.LabelPlacement);
    }

    [Fact]
    public void The_property_and_function_are_required()
    {
        Assert.Throws<ArgumentNullException>(() => new StatCellConfiguration(null!, Stats.Sum(Age)));
        Assert.Throws<ArgumentNullException>(() => new StatCellConfiguration(Age, null!));
    }
}
