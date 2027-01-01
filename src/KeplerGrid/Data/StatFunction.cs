using System.Globalization;

namespace KeplerGrid.Data;

/// <summary>
/// A statistic computed over the items of a view or a group: Count, Sum, Average, Median,
/// StandardDeviation, Covariance, and so on — plus any custom subclass.
/// </summary>
/// <remarks>
/// <para>
/// A function instance holds state. The view maintains the instances in its
/// <see cref="DataGridCollectionView.Stats"/> collection automatically (items entering or leaving
/// the view update the result); per-group aggregation uses <see cref="Group.Stat"/>, which feeds a
/// fresh instance (<see cref="CreateInstance"/>) with the group's items.
/// </para>
/// <para>
/// Numeric functions read the property's value as a number; null and non-numeric values are
/// skipped. <c>Minimum</c>/<c>Maximum</c> work on any comparable values (dates, strings). An
/// aggregate without enough data (an empty set, a sample variance with one value) yields
/// <see langword="null"/>; Sum of nothing is 0, Count of nothing is 0.
/// </para>
/// <para>
/// <see cref="IsCumulative"/> distinguishes the two function classes: a cumulative function
/// (Count, Sum, Average) maintains its result incrementally; a recompute-class function buffers
/// the values and recomputes lazily. The Add/Remove/Result contract is identical for both.
/// </para>
/// </remarks>
public abstract class StatFunction
{
    protected StatFunction(string name, params ItemProperty[] properties)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        Name = name;
        Properties = properties;
    }

    /// <summary>The function's name, used as a default label by the UI.</summary>
    public string Name { get; }

    /// <summary>The properties the function reads. One for most functions, two for Covariance/Correlation, none for Count.</summary>
    public IReadOnlyList<ItemProperty> Properties { get; }

    /// <summary>
    /// Whether the statistical formulas use the sample (n−1) or the entire-population (n) form —
    /// the Excel exporter reads it to emit STDEV vs. STDEVP and VAR vs. VARP. Default <see
    /// langword="true"/> (sample); only the variance-family functions override it.
    /// </summary>
    public virtual bool IsSample => true;

    /// <summary>The current result, or <see langword="null"/> when there is no data for one.</summary>
    public abstract object? Result { get; }

    /// <summary><see langword="true"/> when removals are applied incrementally rather than by recompute.</summary>
    public virtual bool IsCumulative => false;

    public abstract void Reset();

    /// <summary>Feeds an item into the statistic (an item that entered the view or group).</summary>
    public abstract void Add(object item);

    /// <summary>Withdraws an item from the statistic (an item that left the view or group).</summary>
    public abstract void Remove(object item);

    /// <summary>Recomputes from scratch over <paramref name="items"/>.</summary>
    public void Compute(IEnumerable<object> items)
    {
        Reset();
        foreach (var item in items) Add(item);
    }

    /// <summary>A fresh, empty instance of the same function (used for per-group aggregation).</summary>
    public abstract StatFunction CreateInstance();

    /// <summary>Reads the index-th property's value as a number; null or non-numeric yields <see langword="null"/>.</summary>
    protected double? ReadDouble(object item, int index = 0) => ToDouble(Properties[index].GetValue(item));

    internal static double? ToDouble(object? value) => value switch
    {
        null => null,
        byte or sbyte or short or ushort or int or uint or long or ulong or float or double or decimal
            => Convert.ToDouble(value, CultureInfo.InvariantCulture),
        _ => null
    };

    /// <summary>Withdraws one occurrence of a value from a list; exact double equality is expected because the value was read the same way.</summary>
    protected static void RemoveOne<T>(List<T> list, T value)
    {
        var index = list.FindIndex(v => EqualityComparer<T>.Default.Equals(v, value));
        if (index >= 0) list.RemoveAt(index);
    }
}

/// <summary>Factories for the built-in statistics.</summary>
public static class Stats
{
    /// <summary>Counts the items.</summary>
    public static StatFunction Count() => new CountFunction();

    /// <summary>Counts the non-null values of a property.</summary>
    public static StatFunction Count(ItemProperty property) => new CountFunction(property);

    public static StatFunction Sum(ItemProperty property) => new SumFunction(property);

    public static StatFunction Minimum(ItemProperty property) => new MinMaxFunction(property, minimum: true);

    public static StatFunction Maximum(ItemProperty property) => new MinMaxFunction(property, minimum: false);

    public static StatFunction Average(ItemProperty property) => new AverageFunction(property);

    public static StatFunction Median(ItemProperty property) => new MedianFunction(property);

    public static StatFunction Mode(ItemProperty property) => new ModeFunction(property);

    /// <summary>Variance. <paramref name="sample"/> divides by n−1 (default) instead of n.</summary>
    public static StatFunction Variance(ItemProperty property, bool sample = true) => new VarianceFunction(property, sample, standardDeviation: false);

    /// <summary>Standard deviation: the square root of the variance.</summary>
    public static StatFunction StandardDeviation(ItemProperty property, bool sample = true) => new VarianceFunction(property, sample, standardDeviation: true);

    /// <summary>Square root of the mean of the squares.</summary>
    public static StatFunction RootMeanSquare(ItemProperty property) => new RootMeanSquareFunction(property);

    /// <summary>Nth root of the product; <see langword="null"/> when any value is not positive.</summary>
    public static StatFunction GeometricMean(ItemProperty property) => new GeometricMeanFunction(property);

    /// <summary>N divided by the sum of reciprocals; <see langword="null"/> when any value is not positive.</summary>
    public static StatFunction HarmonicMean(ItemProperty property) => new HarmonicMeanFunction(property);

    /// <summary>Covariance of two properties. Sample (n−1) by default.</summary>
    public static StatFunction Covariance(ItemProperty x, ItemProperty y, bool sample = true) => new CovarianceFunction(x, y, sample);

    /// <summary>Pearson correlation coefficient of two properties; <see langword="null"/> when either has no spread.</summary>
    public static StatFunction CorrelationCoefficient(ItemProperty x, ItemProperty y) => new CorrelationFunction(x, y);

    // ---- Implementations ---------------------------------------------------------------------

    private sealed class CountFunction : StatFunction
    {
        private readonly ItemProperty? _property;
        private int _count;

        public CountFunction() : base("Count")
        {
        }

        public CountFunction(ItemProperty property) : base("Count", property) => _property = property;

        public override bool IsCumulative => true;

        public override object? Result => _count;

        public override void Reset() => _count = 0;

        public override void Add(object item)
        {
            if (_property is null || _property.GetValue(item) is not null) _count++;
        }

        public override void Remove(object item)
        {
            if (_property is null || _property.GetValue(item) is not null) _count--;
        }

        public override StatFunction CreateInstance() => _property is null ? new CountFunction() : new CountFunction(_property);
    }

    private sealed class SumFunction(ItemProperty property) : StatFunction("Sum", property)
    {
        private double _sum;

        public override bool IsCumulative => true;

        public override object? Result => _sum;

        public override void Reset() => _sum = 0;

        public override void Add(object item) => _sum += ReadDouble(item) ?? 0;

        public override void Remove(object item) => _sum -= ReadDouble(item) ?? 0;

        public override StatFunction CreateInstance() => new SumFunction(Properties[0]);
    }

    private sealed class AverageFunction(ItemProperty property) : StatFunction("Average", property)
    {
        private double _sum;
        private int _count;

        public override bool IsCumulative => true;

        public override object? Result => _count == 0 ? null : _sum / _count;

        public override void Reset()
        {
            _sum = 0;
            _count = 0;
        }

        public override void Add(object item)
        {
            if (ReadDouble(item) is not { } value) return;
            _sum += value;
            _count++;
        }

        public override void Remove(object item)
        {
            if (ReadDouble(item) is not { } value) return;
            _sum -= value;
            _count--;
        }

        public override StatFunction CreateInstance() => new AverageFunction(Properties[0]);
    }

    /// <summary>Buffers the values and picks the extreme lazily, so removals stay correct.</summary>
    private sealed class MinMaxFunction(ItemProperty property, bool minimum)
        : StatFunction(minimum ? "Minimum" : "Maximum", property)
    {
        private readonly List<object> _values = new();

        public override object? Result
        {
            get
            {
                if (_values.Count == 0) return null;

                object best = _values[0];
                for (var i = 1; i < _values.Count; i++)
                {
                    if (Compare(_values[i], best, minimum) < 0) best = _values[i];
                }

                return best;
            }
        }

        public override void Reset() => _values.Clear();

        public override void Add(object item)
        {
            if (Properties[0].GetValue(item) is { } value) _values.Add(value);
        }

        public override void Remove(object item)
        {
            if (Properties[0].GetValue(item) is not { } value) return;
            RemoveOne(_values, value);
        }

        public override StatFunction CreateInstance() => new MinMaxFunction(Properties[0], minimum);

        private static int Compare(object x, object y, bool minimum)
        {
            var c = DefaultValueComparer.Instance.Compare(x, y);
            return minimum ? c : -c;
        }
    }

    private sealed class MedianFunction(ItemProperty property) : StatFunction("Median", property)
    {
        private readonly List<double> _values = new();

        public override object? Result
        {
            get
            {
                if (_values.Count == 0) return null;

                var sorted = _values.OrderBy(v => v).ToList();
                var mid = sorted.Count / 2;
                return sorted.Count % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2;
            }
        }

        public override void Reset() => _values.Clear();

        public override void Add(object item)
        {
            if (ReadDouble(item) is { } value) _values.Add(value);
        }

        public override void Remove(object item)
        {
            if (ReadDouble(item) is { } value) RemoveOne(_values, value);
        }

        public override StatFunction CreateInstance() => new MedianFunction(Properties[0]);
    }

    private sealed class ModeFunction(ItemProperty property) : StatFunction("Mode", property)
    {
        private readonly List<object> _values = new();

        public override object? Result
        {
            get
            {
                if (_values.Count == 0) return null;

                var counts = new Dictionary<object, int>();
                foreach (var v in _values) counts[v] = counts.GetValueOrDefault(v) + 1;

                // First occurrence wins ties: walk the insertion order.
                object? best = null;
                var bestCount = 0;
                foreach (var v in _values)
                {
                    var count = counts[v];
                    if (count > bestCount)
                    {
                        best = v;
                        bestCount = count;
                    }
                }

                return best;
            }
        }

        public override void Reset() => _values.Clear();

        public override void Add(object item)
        {
            if (Properties[0].GetValue(item) is { } value) _values.Add(value);
        }

        public override void Remove(object item)
        {
            if (Properties[0].GetValue(item) is not { } value) return;
            RemoveOne(_values, value);
        }

        public override StatFunction CreateInstance() => new ModeFunction(Properties[0]);
    }

    /// <summary>Variance (and standard deviation) computed lazily from the buffered values.</summary>
    private sealed class VarianceFunction(ItemProperty property, bool sample, bool standardDeviation)
        : StatFunction(standardDeviation ? "StandardDeviation" : "Variance", property)
    {
        private readonly List<double> _values = new();

        public override bool IsSample => sample;

        public override object? Result
        {
            get
            {
                var n = _values.Count;
                if (n == 0 || (sample && n < 2)) return null;

                var mean = _values.Average();
                var m2 = _values.Sum(v => (v - mean) * (v - mean));
                var variance = m2 / (sample ? n - 1 : n);
                return standardDeviation ? Math.Sqrt(variance) : variance;
            }
        }

        public override void Reset() => _values.Clear();

        public override void Add(object item)
        {
            if (ReadDouble(item) is { } value) _values.Add(value);
        }

        public override void Remove(object item)
        {
            if (ReadDouble(item) is { } value) RemoveOne(_values, value);
        }

        public override StatFunction CreateInstance() => new VarianceFunction(Properties[0], sample, standardDeviation);
    }

    private sealed class RootMeanSquareFunction(ItemProperty property) : StatFunction("RootMeanSquare", property)
    {
        private readonly List<double> _values = new();

        public override object? Result => _values.Count == 0 ? null : Math.Sqrt(_values.Sum(v => v * v) / _values.Count);

        public override void Reset() => _values.Clear();

        public override void Add(object item)
        {
            if (ReadDouble(item) is { } value) _values.Add(value);
        }

        public override void Remove(object item)
        {
            if (ReadDouble(item) is { } value) RemoveOne(_values, value);
        }

        public override StatFunction CreateInstance() => new RootMeanSquareFunction(Properties[0]);
    }

    private abstract class PositiveMeanFunction : StatFunction
    {
        protected readonly List<double> Values = new();
        private bool _poisoned;

        protected PositiveMeanFunction(string name, ItemProperty property) : base(name, property)
        {
        }

        public override object? Result
        {
            get
            {
                if (Values.Count == 0 || _poisoned) return null;
                return ComputeMean(Values);
            }
        }

        protected abstract double ComputeMean(List<double> values);

        public override void Reset()
        {
            Values.Clear();
            _poisoned = false;
        }

        public override void Add(object item)
        {
            if (ReadDouble(item) is not { } value) return;
            if (value <= 0) _poisoned = true;
            else Values.Add(value);
        }

        public override void Remove(object item)
        {
            if (ReadDouble(item) is not { } value) return;
            if (value <= 0)
            {
                // A removed non-positive value may have been the only poison; recheck.
                _poisoned = Values.Any(v => v <= 0);
            }
            else
            {
                RemoveOne(Values, value);
            }
        }
    }

    private sealed class GeometricMeanFunction(ItemProperty property) : PositiveMeanFunction("GeometricMean", property)
    {
        protected override double ComputeMean(List<double> values) => Math.Exp(values.Average(v => Math.Log(v)));

        public override StatFunction CreateInstance() => new GeometricMeanFunction(Properties[0]);
    }

    private sealed class HarmonicMeanFunction(ItemProperty property) : PositiveMeanFunction("HarmonicMean", property)
    {
        protected override double ComputeMean(List<double> values) => values.Count / values.Sum(v => 1 / v);

        public override StatFunction CreateInstance() => new HarmonicMeanFunction(Properties[0]);
    }

    /// <summary>Shared buffer of (x, y) pairs for the two-property functions.</summary>
    private abstract class PairFunction : StatFunction
    {
        protected readonly List<(double X, double Y)> Pairs = new();

        protected PairFunction(string name, ItemProperty x, ItemProperty y) : base(name, x, y)
        {
        }

        public override void Reset() => Pairs.Clear();

        public override void Add(object item)
        {
            if (ReadDouble(item, 0) is { } x && ReadDouble(item, 1) is { } y) Pairs.Add((x, y));
        }

        public override void Remove(object item)
        {
            if (ReadDouble(item, 0) is not { } x || ReadDouble(item, 1) is not { } y) return;

            var index = Pairs.FindIndex(p => p.X == x && p.Y == y);
            if (index >= 0) Pairs.RemoveAt(index);
        }

        /// <summary>The sums Σx², Σy², Σxy used by both covariance and correlation.</summary>
        protected (int N, double Mx, double My, double M2x, double M2y, double C) Moments()
        {
            var n = Pairs.Count;
            var mx = Pairs.Average(p => p.X);
            var my = Pairs.Average(p => p.Y);
            var m2x = Pairs.Sum(p => (p.X - mx) * (p.X - mx));
            var m2y = Pairs.Sum(p => (p.Y - my) * (p.Y - my));
            var c = Pairs.Sum(p => (p.X - mx) * (p.Y - my));
            return (n, mx, my, m2x, m2y, c);
        }
    }

    private sealed class CovarianceFunction(ItemProperty x, ItemProperty y, bool sample)
        : PairFunction("Covariance", x, y)
    {
        public override bool IsSample => sample;

        public override object? Result
        {
            get
            {
                if (Pairs.Count < 2) return null;
                var (_, _, _, _, _, c) = Moments();
                return c / (sample ? Pairs.Count - 1 : Pairs.Count);
            }
        }

        public override StatFunction CreateInstance() => new CovarianceFunction(Properties[0], Properties[1], sample);
    }

    private sealed class CorrelationFunction(ItemProperty x, ItemProperty y)
        : PairFunction("CorrelationCoefficient", x, y)
    {
        public override object? Result
        {
            get
            {
                if (Pairs.Count < 2) return null;
                var (_, _, _, m2x, m2y, c) = Moments();
                var denominator = Math.Sqrt(m2x * m2y);
                return denominator == 0 ? null : c / denominator;
            }
        }

        public override StatFunction CreateInstance() => new CorrelationFunction(Properties[0], Properties[1]);
    }
}
