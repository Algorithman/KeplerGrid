using System.Collections.ObjectModel;
using System.Collections.Specialized;

namespace KeplerGrid.Data;

/// <summary>The statistics a view maintains over its (filtered) items.</summary>
public sealed class StatFunctionCollection : ObservableCollection<StatFunction>
{
}

public sealed partial class DataGridCollectionView
{
    private bool _statsWired;

    /// <summary>
    /// The statistics maintained over the view's items (the filtered set — what is displayed is
    /// what is aggregated). Instances are updated automatically as items enter, leave or change.
    /// </summary>
    public StatFunctionCollection Stats { get; } = new();

    /// <summary>Raised when any maintained statistic's inputs changed.</summary>
    public event EventHandler? StatsChanged;

    private void EnsureStatsWired()
    {
        if (_statsWired) return;
        _statsWired = true;

        Stats.CollectionChanged += (_, e) =>
        {
            // Seed every newly added function with the current view.
            if (e.NewItems is not null)
            {
                foreach (var function in e.NewItems.Cast<StatFunction>())
                {
                    function.Compute(_items);
                }
            }

            if (Stats.Count > 0) StatsChanged?.Invoke(this, EventArgs.Empty);
        };
    }

    private void TrackStatsAdd(object item)
    {
        if (Stats.Count == 0) return;
        foreach (var function in Stats) function.Add(item);
        StatsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void TrackStatsRemove(object item)
    {
        if (Stats.Count == 0) return;
        foreach (var function in Stats) function.Remove(item);
        StatsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void TrackStatsPropertyChange(object item, string? propertyName)
    {
        if (Stats.Count == 0) return;

        var touched = false;
        foreach (var function in Stats)
        {
            if (!StatAffects(function, propertyName)) continue;
            function.Compute(_items);   // values were updated in place: recompute rather than undo
            touched = true;
        }

        if (touched) StatsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void RecomputeAllStats()
    {
        if (Stats.Count == 0) return;
        foreach (var function in Stats) function.Compute(_items);
        StatsChanged?.Invoke(this, EventArgs.Empty);
    }

    private static bool StatAffects(StatFunction function, string? propertyName)
    {
        if (propertyName is null) return true;

        foreach (var property in function.Properties)
        {
            if (string.Equals(property.Name, propertyName, StringComparison.OrdinalIgnoreCase)) return true;
        }

        return false;
    }
}

public sealed partial class Group
{
    /// <summary>
    /// Aggregates <paramref name="function"/> over this group's items (including nested groups).
    /// Uses a fresh instance, so the view-maintained function is not disturbed.
    /// </summary>
    public object? Stat(StatFunction function)
    {
        ArgumentNullException.ThrowIfNull(function);

        var instance = function.CreateInstance();
        instance.Compute(Items);
        return instance.Result;
    }
}
