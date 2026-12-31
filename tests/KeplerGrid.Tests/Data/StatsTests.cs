using System.Collections.ObjectModel;
using KeplerGrid.Data;
using Xunit;

namespace KeplerGrid.Tests.Data;

public class StatItem
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string? City { get; set; }
    public double Value { get; set; }
    public double Other { get; set; }
    public DateTime When { get; set; }
}

public class StatsFunctionTests
{
    private static ItemProperty Property() => ItemProperty.Bound(typeof(StatItem), "Value");

    private static StatFunction Fed(StatFunction function, params double[] values)
    {
        var items = values.Select((v, i) => new StatItem { Id = i, Value = v }).ToList();
        function.Compute(items);
        return function;
    }

    private static double? D(StatFunction function, params double[] values) => Fed(function, values).Result as double?;

    private static void Almost(double expected, double? actual, double tol = 1e-9) =>
        Assert.True(actual is { } a && Math.Abs(a - expected) <= tol, $"Expected {expected} (±{tol}), got {actual}");

    // ---- Math ----------------------------------------------------------------------------

    [Fact]
    public void Count_counts_items()
    {
        Assert.Equal(8, Fed(Stats.Count(), 2, 4, 4, 4, 5, 5, 7, 9).Result);
    }

    [Fact]
    public void Count_over_a_property_counts_non_null_values()
    {
        var property = ItemProperty.Bound(typeof(StatItem), "City");
        var items = new List<StatItem> { new() { City = "London" }, new() { City = null } };

        var count = Stats.Count(property);
        count.Compute(items);

        Assert.Equal(1, count.Result);
    }

    [Fact]
    public void Sum_adds_the_values()
    {
        Assert.Equal(40, D(Stats.Sum(Property()), 2, 4, 4, 4, 5, 5, 7, 9));
    }

    [Fact]
    public void Minimum_and_Maximum_return_the_extremes()
    {
        Assert.Equal(2.0, D(Stats.Minimum(Property()), 2, 4, 4, 4, 5, 5, 7, 9));
        Assert.Equal(9.0, D(Stats.Maximum(Property()), 2, 4, 4, 4, 5, 5, 7, 9));
    }

    [Fact]
    public void Minimum_and_Maximum_work_on_dates_and_strings()
    {
        var dates = new List<StatItem>
        {
            new() { When = new DateTime(2024, 3, 1) }, new() { When = new DateTime(2024, 1, 1) }
        };
        var min = Stats.Minimum(ItemProperty.Bound(typeof(StatItem), "When"));
        min.Compute(dates);
        Assert.Equal(new DateTime(2024, 1, 1), min.Result);

        var names = new List<StatItem> { new() { Name = "Ada" }, new() { Name = "Grace" } };
        var max = Stats.Maximum(ItemProperty.Bound(typeof(StatItem), "Name"));
        max.Compute(names);
        Assert.Equal("Grace", max.Result);
    }

    [Fact]
    public void Average_divides_sum_by_count()
    {
        Assert.Equal(5.0, D(Stats.Average(Property()), 2, 4, 4, 4, 5, 5, 7, 9));
    }

    [Fact]
    public void Median_is_the_middle_value()
    {
        Assert.Equal(4.5, D(Stats.Median(Property()), 2, 4, 4, 4, 5, 5, 7, 9));   // (4+5)/2
        Assert.Equal(4.0, D(Stats.Median(Property()), 2, 3, 4, 5, 9));            // odd count
    }

    [Fact]
    public void Mode_is_the_most_frequent_value_and_ties_break_by_first_occurrence()
    {
        Assert.Equal(4.0, D(Stats.Mode(Property()), 2, 4, 4, 4, 5, 5, 7, 9));
        Assert.Equal(1.0, D(Stats.Mode(Property()), 1, 1, 2, 2));   // tie: first encountered
    }

    [Fact]
    public void Variance_sample_uses_n_minus_1_and_population_uses_n()
    {
        Almost(32.0 / 7.0, D(Stats.Variance(Property()), 2, 4, 4, 4, 5, 5, 7, 9));
        Almost(4.0, D(Stats.Variance(Property(), sample: false), 2, 4, 4, 4, 5, 5, 7, 9));
    }

    [Fact]
    public void StandardDeviation_is_the_square_root_of_variance()
    {
        Almost(2.0, D(Stats.StandardDeviation(Property(), sample: false), 2, 4, 4, 4, 5, 5, 7, 9));
        Almost(Math.Sqrt(32.0 / 7.0), D(Stats.StandardDeviation(Property()), 2, 4, 4, 4, 5, 5, 7, 9));
    }

    [Fact]
    public void RootMeanSquare()
    {
        Almost(Math.Sqrt(12.5), D(Stats.RootMeanSquare(Property()), 3, 4));   // sqrt((9+16)/2)
    }

    [Fact]
    public void GeometricMean_of_two_values_is_their_square_root_product()
    {
        Almost(4.0, D(Stats.GeometricMean(Property()), 2, 8));
    }

    [Fact]
    public void GeometricMean_is_null_when_any_value_is_not_positive()
    {
        Assert.Null(D(Stats.GeometricMean(Property()), 2, 0, 8));
        Assert.Null(D(Stats.GeometricMean(Property()), 2, -1, 8));
    }

    [Fact]
    public void HarmonicMean()
    {
        Almost(16.0 / 6.0, D(Stats.HarmonicMean(Property()), 2, 4));
    }

    [Fact]
    public void HarmonicMean_is_null_when_any_value_is_not_positive()
    {
        Assert.Null(D(Stats.HarmonicMean(Property()), 2, 0, 4));
    }

    [Fact]
    public void Covariance_between_two_properties()
    {
        var view = new DataGridCollectionView(new List<StatItem>());
        var x = view.ItemProperties["Value"]!;
        var y = view.ItemProperties["Other"]!;
        var items = new List<StatItem>
        {
            new() { Value = 1, Other = 2 }, new() { Value = 2, Other = 4 }, new() { Value = 3, Other = 5 },
            new() { Value = 4, Other = 4 }, new() { Value = 5, Other = 5 },
        };

        var cov = Stats.Covariance(x, y);
        cov.Compute(items);

        Almost(1.5, cov.Result as double?);
    }

    [Fact]
    public void CorrelationCoefficient_between_two_properties()
    {
        var view = new DataGridCollectionView(new List<StatItem>());
        var x = view.ItemProperties["Value"]!;
        var y = view.ItemProperties["Other"]!;
        var items = new List<StatItem>
        {
            new() { Value = 1, Other = 2 }, new() { Value = 2, Other = 4 }, new() { Value = 3, Other = 5 },
            new() { Value = 4, Other = 4 }, new() { Value = 5, Other = 5 },
        };

        var corr = Stats.CorrelationCoefficient(x, y);
        corr.Compute(items);

        Almost(1.5 / Math.Sqrt(2.5 * 1.5), corr.Result as double?);   // ≈ 0.7746
    }

    // ---- Empty and missing data -------------------------------------------------------------

    [Fact]
    public void Empty_input_yields_the_documented_defaults()
    {
        Assert.Equal(0, Stats.Count().Result);
        Assert.Equal(0.0, D(Stats.Sum(Property())));
        Assert.Null(D(Stats.Minimum(Property())));
        Assert.Null(D(Stats.Maximum(Property())));
        Assert.Null(D(Stats.Average(Property())));
        Assert.Null(D(Stats.Median(Property())));
        Assert.Null(D(Stats.Mode(Property())));
        Assert.Null(D(Stats.Variance(Property())));
        Assert.Null(D(Stats.StandardDeviation(Property())));
        Assert.Null(D(Stats.RootMeanSquare(Property())));
        Assert.Null(D(Stats.GeometricMean(Property())));
        Assert.Null(D(Stats.HarmonicMean(Property())));
    }

    [Fact]
    public void Sample_variance_needs_two_values_population_needs_one()
    {
        Assert.Null(D(Stats.Variance(Property()), 5));                       // sample: n < 2
        Assert.Equal(0.0, D(Stats.Variance(Property(), sample: false), 5));  // population: 0
    }

    [Fact]
    public void Null_and_non_numeric_values_are_skipped()
    {
        var view = new DataGridCollectionView(new List<StatItem>());
        var property = view.ItemProperties["City"]!;   // strings: Min works, Sum skips
        var items = new List<StatItem> { new() { City = "b" }, new() { City = null }, new() { City = "a" } };

        var min = Stats.Minimum(property);
        min.Compute(items);
        Assert.Equal("a", min.Result);

        var sum = Stats.Sum(property);
        sum.Compute(items);
        Assert.Equal(0.0, (double)sum.Result!);   // strings are not numeric: nothing to sum
    }

    // ---- Cumulative vs recompute ------------------------------------------------------------

    [Fact]
    public void Count_sum_and_average_are_cumulative()
    {
        Assert.True(Stats.Count().IsCumulative);
        Assert.True(Stats.Sum(Property()).IsCumulative);
        Assert.True(Stats.Average(Property()).IsCumulative);
        Assert.False(Stats.Median(Property()).IsCumulative);
        Assert.False(Stats.Minimum(Property()).IsCumulative);
    }

    [Fact]
    public void Interleaved_add_and_remove_matches_a_fresh_compute()
    {
        var items = Enumerable.Range(1, 10).Select(i => new StatItem { Id = i, Value = i * 1.5 }).ToList();

        var incremental = Stats.Average(Property());
        incremental.Compute(items);
        incremental.Remove(items[0]);
        incremental.Remove(items[5]);
        incremental.Add(new StatItem { Id = 99, Value = 100 });

        var expected = Stats.Average(Property());
        expected.Compute(items.Where(i => i.Id != 1 && i.Id != 6).Append(new StatItem { Id = 99, Value = 100 }));

        Almost((double)expected.Result!, incremental.Result as double?);
    }

    [Fact]
    public void Removing_from_a_recompute_class_function_is_supported()
    {
        var items = Enumerable.Range(1, 5).Select(i => new StatItem { Id = i, Value = i }).ToList();
        var median = Stats.Median(Property());
        median.Compute(items);

        median.Remove(items[4]);   // value 5

        Almost(2.5, median.Result as double?);   // median of 1..4
    }

    [Fact]
    public void Reset_clears_the_state()
    {
        var function = Fed(Stats.Sum(Property()), 1, 2, 3);
        function.Reset();

        Assert.Equal(0.0, (double)function.Result!);
    }

    [Fact]
    public void Instances_are_independent()
    {
        var function = Stats.Sum(Property());
        var second = function.CreateInstance();
        Fed(function, 1, 2);

        Assert.Equal(3.0, (double)function.Result!);
        Assert.Equal(0.0, (double)second.Result!);   // clone starts empty
    }

    // ---- Custom subclass -----------------------------------------------------------------------

    [Fact]
    public void A_custom_stat_function_is_just_a_subclass()
    {
        var range = new RangeFunction(Property());
        range.Compute(new List<StatItem> { new() { Value = 3 }, new() { Value = 10 }, new() { Value = 7 } });

        Assert.Equal(7.0, (double)range.Result!);
        Assert.False(range.IsCumulative);
    }

    private sealed class RangeFunction(ItemProperty property) : StatFunction("Range", property)
    {
        private readonly List<double> _values = new();

        public override bool IsCumulative => false;

        public override object? Result => _values.Count == 0 ? null : _values.Max() - _values.Min();

        public override void Reset() => _values.Clear();

        public override void Add(object item)
        {
            var v = ReadDouble(item);
            if (v is not null) _values.Add(v.Value);
        }

        public override void Remove(object item)
        {
            var v = ReadDouble(item);
            if (v is not null) _values.Remove(v.Value);
        }

        public override StatFunction CreateInstance() => new RangeFunction(Properties[0]);
    }

    // ---- View integration ------------------------------------------------------------------------

    [Fact]
    public void A_stat_added_to_the_view_is_seeded_with_the_current_items()
    {
        var view = new DataGridCollectionView(new ObservableCollection<StatItem>(
            Enumerable.Range(1, 5).Select(i => new StatItem { Id = i, Value = i })));

        var sum = Stats.Sum(view.ItemProperties["Value"]!);
        view.Stats.Add(sum);

        Assert.Equal(15.0, (double)sum.Result!);
    }

    [Fact]
    public void Adding_and_removing_items_updates_the_stat()
    {
        var source = new ObservableCollection<StatItem> { new() { Id = 1, Value = 1 } };
        var view = new DataGridCollectionView(source);
        var sum = Stats.Sum(view.ItemProperties["Value"]!);
        view.Stats.Add(sum);

        source.Add(new StatItem { Id = 2, Value = 10 });
        Assert.Equal(11.0, (double)sum.Result!);

        source.RemoveAt(0);
        Assert.Equal(10.0, (double)sum.Result!);
    }

    [Fact]
    public void A_property_change_updates_the_stat()
    {
        var item = new ObservableStatItem { Value = 5 };
        var view = new DataGridCollectionView(new ObservableCollection<ObservableStatItem> { item });
        var sum = Stats.Sum(view.ItemProperties["Value"]!);
        view.Stats.Add(sum);

        item.Value = 50;

        Assert.Equal(50.0, (double)sum.Result!);
    }

    [Fact]
    public void Stats_aggregate_the_filtered_view_not_the_source()
    {
        var source = new ObservableCollection<StatItem>
        {
            new() { Id = 1, City = "London", Value = 1 },
            new() { Id = 2, City = "Paris", Value = 10 },
        };
        var view = new DataGridCollectionView(source);
        var sum = Stats.Sum(view.ItemProperties["Value"]!);
        view.Stats.Add(sum);

        view.ItemProperties["City"]!.FilterCriterion = Filter.EqualTo("London");

        Assert.Equal(1.0, (double)sum.Result!);
    }

    [Fact]
    public void StatsChanged_is_raised_when_the_inputs_change()
    {
        var source = new ObservableCollection<StatItem> { new() { Id = 1, Value = 1 } };
        var view = new DataGridCollectionView(source);
        view.Stats.Add(Stats.Sum(view.ItemProperties["Value"]!));
        var raised = 0;
        view.StatsChanged += (_, _) => raised++;

        source.Add(new StatItem { Id = 2, Value = 2 });

        Assert.Equal(1, raised);
    }

    [Fact]
    public void StatsChanged_is_not_raised_when_no_stats_exist()
    {
        var source = new ObservableCollection<StatItem> { new() { Id = 1, Value = 1 } };
        var view = new DataGridCollectionView(source);
        var raised = 0;
        view.StatsChanged += (_, _) => raised++;

        source.Add(new StatItem { Id = 2, Value = 2 });

        Assert.Equal(0, raised);
    }

    [Fact]
    public void Removing_a_stat_stops_its_maintenance()
    {
        var source = new ObservableCollection<StatItem> { new() { Id = 1, Value = 1 } };
        var view = new DataGridCollectionView(source);
        var sum = Stats.Sum(view.ItemProperties["Value"]!);
        view.Stats.Add(sum);
        view.Stats.Remove(sum);

        source.Add(new StatItem { Id = 2, Value = 10 });

        Assert.Equal(1.0, (double)sum.Result!);   // frozen at its last update
    }

    // ---- Per-group aggregation -------------------------------------------------------------------

    [Fact]
    public void A_group_stat_aggregates_only_its_own_items()
    {
        var view = new DataGridCollectionView(new ObservableCollection<StatItem>
        {
            new() { Id = 1, City = "London", Value = 1 },
            new() { Id = 2, City = "London", Value = 3 },
            new() { Id = 3, City = "Paris", Value = 100 },
        });
        view.GroupDescriptions.Add(new GroupDescription("City"));

        var sum = Stats.Sum(view.ItemProperties["Value"]!);
        var london = view.RootGroup.Children.First(g => Equals(g.Key, "London"));

        Assert.Equal(4.0, (double)london.Stat(sum)!);
        Assert.Equal(100.0, (double)view.RootGroup.Children.First(g => Equals(g.Key, "Paris")).Stat(sum)!);
    }

    [Fact]
    public void A_nested_group_stat_aggregates_its_subtree()
    {
        var view = new DataGridCollectionView(new ObservableCollection<StatItem>
        {
            new() { Id = 1, City = "London", Value = 1 },
            new() { Id = 2, City = "London", Value = 3 },
            new() { Id = 3, City = "Paris", Value = 100 },
        });
        view.GroupDescriptions.Add(new GroupDescription("City"));

        var count = Stats.Count();
        Assert.Equal(3, view.RootGroup.Stat(count));
        Assert.Equal(2, view.RootGroup.Children[0].Stat(count));
    }

    [Fact]
    public void A_group_stat_does_not_disturb_the_view_maintained_instance()
    {
        var source = new ObservableCollection<StatItem>
        {
            new() { Id = 1, City = "London", Value = 1 },
            new() { Id = 2, City = "Paris", Value = 100 },
        };
        var view = new DataGridCollectionView(source);
        var sum = Stats.Sum(view.ItemProperties["Value"]!);
        view.Stats.Add(sum);

        view.GroupDescriptions.Add(new GroupDescription("City"));
        var london = view.RootGroup.Children.First(g => Equals(g.Key, "London"));
        Assert.Equal(1.0, (double)london.Stat(sum)!);

        Assert.Equal(101.0, (double)sum.Result!);   // the view instance is untouched
    }
}

public class ObservableStatItem : System.ComponentModel.INotifyPropertyChanged
{
    private double _value;
    public double Value
    {
        get => _value;
        set { if (_value != value) { _value = value; PropertyChanged?.Invoke(this, new(nameof(Value))); } }
    }
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
}
