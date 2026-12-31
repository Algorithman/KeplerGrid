using System.Collections.Specialized;
using System.ComponentModel;

namespace KeplerGrid.Data;

/// <summary>Describes a property change on an item currently in view.</summary>
public sealed record ItemPropertyChangedEventArgs(object Item, string? PropertyName, int Index);

/// <summary>
/// Subscribes to <see cref="INotifyPropertyChanged"/> on the items a view holds and reports
/// their changes, without keeping items alive.
/// </summary>
/// <remarks>
/// Items are tracked by reference identity, so types that override <see cref="object.Equals"/>
/// (records, entities with key equality) never collide. Only the view's current items are
/// subscribed; an item that leaves the view is unsubscribed immediately so it can be collected.
/// </remarks>
public sealed class ItemChangeTracker : IDisposable
{
    private readonly Action<ItemPropertyChangedEventArgs> _onChanged;
    private readonly Dictionary<object, Subscription> _subscriptions = new(ReferenceEqualityComparer.Instance);

    private sealed record Subscription(INotifyPropertyChanged Notifiable, PropertyChangedEventHandler Handler);

    public ItemChangeTracker(Action<ItemPropertyChangedEventArgs> onChanged)
    {
        ArgumentNullException.ThrowIfNull(onChanged);
        _onChanged = onChanged;
    }

    /// <summary>The number of items currently subscribed.</summary>
    public int Count => _subscriptions.Count;

    /// <summary>Tracks an item if it is not already tracked and implements <see cref="INotifyPropertyChanged"/>.</summary>
    public void Track(object? item)
    {
        if (item is not INotifyPropertyChanged notifiable || _subscriptions.ContainsKey(item)) return;

        PropertyChangedEventHandler handler = (_, e) => _onChanged(new ItemPropertyChangedEventArgs(item, e.PropertyName, -1));
        notifiable.PropertyChanged += handler;
        _subscriptions.Add(item, new Subscription(notifiable, handler));
    }

    /// <summary>Stops tracking an item if it is tracked.</summary>
    public void Untrack(object? item)
    {
        if (item is null || !_subscriptions.Remove(item, out var subscription)) return;

        subscription.Notifiable.PropertyChanged -= subscription.Handler;
    }

    /// <summary>Reconciles tracking so that exactly <paramref name="items"/> are subscribed.</summary>
    public void Reconcile(IEnumerable<object> items)
    {
        var keep = new HashSet<object>(ReferenceEqualityComparer.Instance);
        foreach (var item in items)
        {
            keep.Add(item);
            Track(item);
        }

        // Unsubscribe everything that is no longer present.
        if (_subscriptions.Count == keep.Count) return;

        List<object>? stale = null;
        foreach (var key in _subscriptions.Keys)
        {
            if (!keep.Contains(key)) (stale ??= new()).Add(key);
        }

        if (stale is not null)
        {
            foreach (var item in stale) Untrack(item);
        }
    }

    /// <summary>Unsubscribes from every item.</summary>
    public void Clear()
    {
        foreach (var subscription in _subscriptions.Values)
        {
            subscription.Notifiable.PropertyChanged -= subscription.Handler;
        }

        _subscriptions.Clear();
    }

    public void Dispose() => Clear();
}

/// <summary>Compares objects by reference identity, ignoring <see cref="object.Equals(object?)"/> overrides.</summary>
public sealed class ReferenceEqualityComparer : IEqualityComparer<object>
{
    public static readonly ReferenceEqualityComparer Instance = new();

    private ReferenceEqualityComparer()
    {
    }

    public new bool Equals(object? x, object? y) => ReferenceEquals(x, y);

    public int GetHashCode(object obj) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj);
}
