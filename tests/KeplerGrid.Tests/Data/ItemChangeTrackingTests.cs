using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using KeplerGrid.Data;
using Xunit;

namespace KeplerGrid.Tests.Data;

public class ObservablePerson : INotifyPropertyChanged
{
    private string _name = "";
    private int _age;

    public int Id { get; set; }

    public string Name
    {
        get => _name;
        set { if (_name != value) { _name = value; OnPropertyChanged(nameof(Name)); } }
    }

    public int Age
    {
        get => _age;
        set { if (_age != value) { _age = value; OnPropertyChanged(nameof(Age)); } }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public class ItemChangeTrackingTests
{
    private static ObservableCollection<ObservablePerson> Source() =>
    [
        new() { Id = 1, Name = "Ada", Age = 36 },
        new() { Id = 2, Name = "Grace", Age = 45 }
    ];

    [Fact]
    public void A_property_change_on_an_item_raises_ItemPropertyChanged_with_the_item_and_property()
    {
        var source = Source();
        var view = new DataGridCollectionView(source);
        object? changedItem = null;
        string? changedProperty = null;
        view.ItemPropertyChanged += (_, e) => { changedItem = e.Item; changedProperty = e.PropertyName; };

        source[0].Name = "Augusta";

        Assert.Same(source[0], changedItem);
        Assert.Equal("Name", changedProperty);
    }

    [Fact]
    public void A_property_change_on_an_item_that_is_not_in_the_view_is_not_reported()
    {
        var source = Source();
        var view = new DataGridCollectionView(source);
        var reported = 0;
        view.ItemPropertyChanged += (_, _) => reported++;

        var stranger = new ObservablePerson { Name = "x" };
        source.CollectionChanged += (_, _) => { };   // keep source alive
        stranger.Name = "y";

        Assert.Equal(0, reported);
    }

    [Fact]
    public void Only_known_properties_are_reported()
    {
        var source = Source();
        var view = new DataGridCollectionView(source);
        var names = new List<string?>();
        view.ItemPropertyChanged += (_, e) => names.Add(e.PropertyName);

        source[0].Name = "Augusta";
        source[0].Age = 50;

        Assert.Equal(["Name", "Age"], names);
    }

    [Fact]
    public void Items_added_later_are_tracked_too()
    {
        var source = Source();
        var view = new DataGridCollectionView(source);
        var reported = 0;
        view.ItemPropertyChanged += (_, _) => reported++;

        var late = new ObservablePerson { Name = "Alan" };
        source.Add(late);
        late.Name = "Alan T.";

        Assert.Equal(1, reported);
    }

    [Fact]
    public void Items_removed_from_the_source_are_no_longer_tracked()
    {
        var source = Source();
        var view = new DataGridCollectionView(source);
        var reported = 0;
        view.ItemPropertyChanged += (_, _) => reported++;

        var removed = source[0];
        source.RemoveAt(0);
        removed.Name = "Changed after removal";

        Assert.Equal(0, reported);
    }

    [Fact]
    public void Tracking_does_not_keep_removed_items_alive()
    {
        var source = new ObservableCollection<ObservablePerson>();
        var view = new DataGridCollectionView(source);

        var weak = CreateAndRemove(source);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        Assert.False(weak.IsAlive);
    }

    // Separated so the JIT cannot extend the local's lifetime across the GC calls.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static WeakReference CreateAndRemove(ObservableCollection<ObservablePerson> source)
    {
        var item = new ObservablePerson { Name = "x" };
        source.Add(item);
        source.Remove(item);
        return new WeakReference(item);
    }

    [Fact]
    public void Replacing_an_item_switches_tracking_to_the_new_item()
    {
        var source = Source();
        var view = new DataGridCollectionView(source);
        var reported = new List<object?>();
        view.ItemPropertyChanged += (_, e) => reported.Add(e.Item);

        var replacement = new ObservablePerson { Name = "Barbara" };
        var old = source[0];
        source[0] = replacement;

        old.Name = "ignored";
        replacement.Name = "Barbara L.";

        Assert.Equal([replacement], reported);
    }

    [Fact]
    public void Clearing_the_source_stops_all_tracking()
    {
        var source = Source();
        var view = new DataGridCollectionView(source);
        var reported = 0;
        view.ItemPropertyChanged += (_, _) => reported++;

        var first = source[0];
        source.Clear();
        first.Name = "after clear";

        Assert.Equal(0, reported);
    }

    [Fact]
    public void Disposing_the_view_stops_tracking()
    {
        var source = Source();
        var view = new DataGridCollectionView(source);
        var reported = 0;
        view.ItemPropertyChanged += (_, _) => reported++;

        view.Dispose();
        source[0].Name = "after dispose";

        Assert.Equal(0, reported);
    }

    [Fact]
    public void Item_property_changes_are_also_surfaced_as_a_Replace_for_generic_consumers()
    {
        // Consumers that only listen to CollectionChanged (e.g. a plain ItemsControl-like
        // rebinder) still learn that an item changed, as a Replace at its index.
        var source = Source();
        var view = new DataGridCollectionView(source);
        NotifyCollectionChangedAction? action = null;
        var index = -1;
        view.CollectionChanged += (_, e) => { action = e.Action; index = e.NewStartingIndex; };

        source[1].Age = 46;

        Assert.Equal(NotifyCollectionChangedAction.Replace, action);
        Assert.Equal(1, index);
    }

    [Fact]
    public void A_full_Refresh_resubscribes_to_current_items()
    {
        var source = Source();
        var view = new DataGridCollectionView(source);
        var reported = 0;
        view.ItemPropertyChanged += (_, _) => reported++;

        view.Refresh();

        source[1].Name = "changed";
        Assert.Equal(1, reported);
    }

    [Fact]
    public void SetSource_switches_tracking_to_the_new_source()
    {
        var first = Source();
        var view = new DataGridCollectionView(first);
        var reported = new List<object?>();
        view.ItemPropertyChanged += (_, e) => reported.Add(e.Item);

        var second = Source();
        view.SetSource(second);

        first[0].Name = "old source, must be ignored";
        second[1].Name = "Grace H.";

        Assert.Single(reported);
        Assert.Same(second[1], reported[0]);
    }
}
