using System.Collections.ObjectModel;
using System.ComponentModel;
using KeplerGrid.Data;
using Xunit;

namespace KeplerGrid.Tests.Data;

public class EditableItem : IEditableObject
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int Age { get; set; }

    public int BeginEditCalls { get; private set; }
    public int EndEditCalls { get; private set; }
    public int CancelEditCalls { get; private set; }

    private (int Id, string Name, int Age)? _snapshot;

    public void BeginEdit() { BeginEditCalls++; _snapshot = (Id, Name, Age); }
    public void EndEdit() { EndEditCalls++; _snapshot = null; }
    public void CancelEdit() { CancelEditCalls++; if (_snapshot is { } s) { (Id, Name, Age) = s; } }
}

public class EditLifecycleTests
{
    private static ObservableCollection<EditableItem> Source() =>
    [
        new() { Id = 1, Name = "Ada", Age = 36 },
        new() { Id = 2, Name = "Grace", Age = 45 },
    ];

    private static DataGridCollectionView View(out ObservableCollection<EditableItem> source)
    {
        source = Source();
        return new DataGridCollectionView(source);
    }

    // ---- Capability ------------------------------------------------------------------------

    [Fact]
    public void An_IList_source_can_add_edit_and_remove()
    {
        var view = View(out _);

        Assert.True(view.CanAddNewItems);
        Assert.True(view.CanEditItems);
        Assert.True(view.CanRemoveItems);
    }

    [Fact]
    public void A_read_only_list_source_cannot_be_mutated()
    {
        var view = new DataGridCollectionView(new ReadOnlyCollection<EditableItem>(Source().ToList()));

        Assert.False(view.CanAddNewItems);
        Assert.False(view.CanRemoveItems);
    }

    [Fact]
    public void A_null_source_cannot_be_mutated()
    {
        var view = new DataGridCollectionView(null);

        Assert.False(view.CanAddNewItems);
        Assert.False(view.CanEditItems);
        Assert.False(view.CanRemoveItems);
    }

    [Fact]
    public void Editing_can_be_disabled_on_the_view()
    {
        var view = View(out _);
        view.AllowEdit = false;

        Assert.False(view.CanEditItems);
    }

    // ---- New item pipeline ----------------------------------------------------------------

    [Fact]
    public void AddNew_creates_an_item_of_the_item_type_and_raises_the_chain_in_order()
    {
        var view = View(out _);
        var log = new List<string>();
        view.CreatingNewItem += (_, _) => log.Add("creating");
        view.InitializingNewItem += (_, _) => log.Add("initializing");

        var item = view.AddNew()!;

        Assert.Equal(typeof(EditableItem), item.GetType());
        Assert.Equal(["creating", "initializing"], log);
    }

    [Fact]
    public void The_new_item_is_visible_at_the_end_of_the_view_before_commit()
    {
        var view = View(out _);

        var item = view.AddNew()!;

        Assert.True(view.IsAddingNew);
        Assert.Same(item, view.CurrentAddItem);
        Assert.Same(item, view[^1]);
        Assert.Equal(3, view.Count);
    }

    [Fact]
    public void The_new_item_is_not_in_the_source_until_committed()
    {
        var view = View(out var source);

        view.AddNew();

        Assert.Equal(2, source.Count);
    }

    [Fact]
    public void InitializingNewItem_can_seed_defaults()
    {
        var view = View(out _);
        view.InitializingNewItem += (_, e) => ((EditableItem)e.Item).Name = "new";

        Assert.Equal("new", ((EditableItem)view.AddNew()!).Name);
    }

    [Fact]
    public void CreatingNewItem_can_supply_the_item()
    {
        var view = View(out _);
        var custom = new EditableItem { Name = "factory-made" };
        view.CreatingNewItem += (_, e) => e.Item = custom;

        Assert.Same(custom, view.AddNew());
    }

    [Fact]
    public void A_new_item_factory_replaces_activation()
    {
        var view = View(out _);
        view.NewItemFactory = () => new EditableItem { Name = "from factory" };

        Assert.Equal("from factory", ((EditableItem)view.AddNew()!).Name);
    }

    [Fact]
    public void CreatingNewItem_can_cancel_the_add()
    {
        var view = View(out _);
        view.CreatingNewItem += (_, e) => e.Cancel = true;

        Assert.Null(view.AddNew());
        Assert.False(view.IsAddingNew);
        Assert.Equal(2, view.Count);
    }

    [Fact]
    public void CommitNew_adds_to_the_source_and_raises_CommittingNewItem_then_NewItemCommitted()
    {
        var view = View(out var source);
        var item = (EditableItem)view.AddNew()!;
        item.Name = "committed";
        var log = new List<string>();
        int? reportedIndex = null, reportedCount = null;
        view.CommittingNewItem += (_, e) => { log.Add("committing"); reportedIndex = e.Index; reportedCount = e.NewItemCount; };
        view.NewItemCommitted += (_, _) => log.Add("committed");

        view.CommitNew();

        Assert.Equal(["committing", "committed"], log);
        Assert.Equal(2, reportedIndex);
        Assert.Equal(1, reportedCount);
        Assert.False(view.IsAddingNew);
        Assert.Equal(3, source.Count);
        Assert.Equal("committed", source[2].Name);
    }

    [Fact]
    public void CommittingNewItem_can_cancel_which_keeps_the_item_pending()
    {
        var view = View(out var source);
        var item = view.AddNew()!;
        view.CommittingNewItem += (_, e) => e.Cancel = true;

        Assert.Throws<InvalidOperationException>(() => view.CommitNew());

        Assert.True(view.IsAddingNew);
        Assert.Same(item, view.CurrentAddItem);
        Assert.Equal(2, source.Count);
    }

    [Fact]
    public void CancelNew_discards_the_pending_item_without_touching_the_source()
    {
        var view = View(out var source);

        view.AddNew();
        view.CancelNew();

        Assert.False(view.IsAddingNew);
        Assert.Null(view.CurrentAddItem);
        Assert.Equal(2, view.Count);
        Assert.Equal(2, source.Count);
    }

    [Fact]
    public void CommittingNewItem_Handled_means_the_handler_added_it_to_the_source()
    {
        var view = View(out var source);
        view.AddNew();
        view.CommittingNewItem += (_, e) => e.Handled = true;

        view.CommitNew();

        Assert.False(view.IsAddingNew);
        Assert.Equal(2, source.Count);   // the view did not touch the source
    }

    [Fact]
    public void A_second_AddNew_while_one_is_pending_commits_the_first()
    {
        var view = View(out var source);

        var first = view.AddNew()!;
        var second = view.AddNew()!;

        Assert.NotSame(first, second);
        Assert.Same(second, view.CurrentAddItem);
        Assert.Equal(3, source.Count);   // first was committed
    }

    [Fact]
    public void Committing_a_pending_item_on_a_notifying_source_does_not_duplicate_the_row()
    {
        // AddNew mirrors the item so the pending row is visible; the source's own Add echo of
        // the commit must not mirror it a second time.
        var view = View(out var source);
        var item = (EditableItem)view.AddNew()!;
        item.Name = "once";

        view.CommitNew();

        Assert.Equal(3, source.Count);
        Assert.Equal(3, view.Count);
        Assert.Equal(1, view.Count(i => ReferenceEquals(i, item)));
    }

    [Fact]
    public void Committing_a_pending_item_on_a_sorted_non_notifying_source_places_it_in_sort_position()
    {
        // A non-notifying source raises no echo, so the commit itself must re-place the item.
        var view = new DataGridCollectionView(Source().ToList());
        view.SortDescriptions.Add(new SortDescription("Age", SortDirection.Ascending));
        var item = (EditableItem)view.AddNew()!;
        item.Age = 10;

        view.CommitNew();

        Assert.Equal(0, view.IndexOf(item));
        Assert.Equal(3, view.Count);
        Assert.Equal(1, view.Count(i => ReferenceEquals(i, item)));
    }

    [Fact]
    public void AddNew_throws_when_the_source_cannot_accept_items()
    {
        var view = new DataGridCollectionView(new ReadOnlyCollection<EditableItem>(Source().ToList()));

        Assert.Throws<InvalidOperationException>(() => view.AddNew());
    }

    // ---- Edit pipeline -----------------------------------------------------------------------

    [Fact]
    public void EditItem_raises_BeginningEdit_which_can_cancel()
    {
        var view = View(out _);
        var item = view[0];
        view.BeginningEdit += (_, e) => e.Cancel = true;

        Assert.False(view.EditItem(item));
        Assert.False(view.IsEditingItem);
    }

    [Fact]
    public void EditItem_marks_the_item_as_current_and_calls_IEditableObject_BeginEdit()
    {
        var view = View(out _);
        var item = (EditableItem)view[0];

        view.EditItem(item);

        Assert.True(view.IsEditingItem);
        Assert.Same(item, view.CurrentEditItem);
        Assert.Equal(1, item.BeginEditCalls);
    }

    [Fact]
    public void CancelEdit_restores_pre_edit_values_from_the_snapshot()
    {
        var view = View(out _);
        var item = (EditableItem)view[0];
        view.EditItem(item);

        item.Name = "changed";
        item.Age = 99;
        view.CancelEdit();

        Assert.Equal("Ada", item.Name);
        Assert.Equal(36, item.Age);
        Assert.False(view.IsEditingItem);
    }

    [Fact]
    public void The_snapshot_works_without_IEditableObject()
    {
        var items = new ObservableCollection<PlainItem> { new() { Id = 1, Name = "Ada" } };
        var view = new DataGridCollectionView(items);
        var item = items[0];
        view.EditItem(item);

        item.Name = "changed";
        view.CancelEdit();

        Assert.Equal("Ada", item.Name);
    }

    [Fact]
    public void CancelEdit_also_calls_IEditableObject_CancelEdit()
    {
        var view = View(out _);
        var item = (EditableItem)view[0];
        view.EditItem(item);

        view.CancelEdit();

        Assert.Equal(1, item.CancelEditCalls);
    }

    [Fact]
    public void CommitEdit_raises_CommittingEdit_then_EditCommitted_and_EndEdit()
    {
        var view = View(out _);
        var item = (EditableItem)view[0];
        var log = new List<string>();
        view.CommittingEdit += (_, _) => log.Add("committing");
        view.EditCommitted += (_, _) => log.Add("committed");
        view.EditItem(item);
        item.Name = "changed";

        view.CommitEdit();

        Assert.Equal(["committing", "committed"], log);
        Assert.Equal("changed", item.Name);   // kept
        Assert.Equal(1, item.EndEditCalls);
        Assert.False(view.IsEditingItem);
    }

    [Fact]
    public void CommittingEdit_can_cancel_which_keeps_the_item_in_edit()
    {
        var view = View(out _);
        var item = (EditableItem)view[0];
        view.EditItem(item);
        item.Name = "changed";
        view.CommittingEdit += (_, e) => e.Cancel = true;

        Assert.Throws<InvalidOperationException>(() => view.CommitEdit());

        Assert.True(view.IsEditingItem);
        Assert.Equal("changed", item.Name);   // values are not rolled back by a failed commit
    }

    [Fact]
    public void Only_one_item_can_be_in_edit_at_a_time()
    {
        var view = View(out _);

        view.EditItem(view[0]);
        view.EditItem(view[1]);

        Assert.Same(view[1], view.CurrentEditItem);
    }

    [Fact]
    public void Editing_an_item_not_in_the_view_throws()
    {
        var view = View(out _);

        Assert.Throws<InvalidOperationException>(() => view.EditItem(new EditableItem()));
    }

    [Fact]
    public void EditItem_throws_when_editing_is_not_allowed()
    {
        var view = View(out _);
        view.AllowEdit = false;

        Assert.Throws<InvalidOperationException>(() => view.EditItem(view[0]));
    }

    [Fact]
    public void CommitEdit_without_an_edit_in_flight_is_a_no_op()
    {
        var view = View(out _);

        view.CommitEdit();   // must not throw

        Assert.False(view.IsEditingItem);
    }

    // ---- Remove pipeline -----------------------------------------------------------------------

    [Fact]
    public void Remove_raises_RemovingItem_then_removes_then_ItemRemoved()
    {
        var view = View(out var source);
        var log = new List<string>();
        object? reported = null;
        view.RemovingItem += (_, e) => { log.Add("removing"); reported = e.Item; };
        view.ItemRemoved += (_, _) => log.Add("removed");
        var item = view[0];

        view.Remove(item);

        Assert.Equal(["removing", "removed"], log);
        Assert.Same(item, reported);
        Assert.Single(source);
    }

    [Fact]
    public void RemovingItem_can_cancel()
    {
        var view = View(out var source);
        view.RemovingItem += (_, e) => e.Cancel = true;

        Assert.False(view.Remove(view[0]));

        Assert.Equal(2, source.Count);
        Assert.Equal(2, view.Count);
    }

    [Fact]
    public void RemovingItem_Handled_means_the_handler_removed_it()
    {
        var view = View(out var source);
        var removed = false;
        view.RemovingItem += (_, e) => e.Handled = true;
        source.CollectionChanged += (_, _) => removed = true;

        view.Remove(view[0]);

        Assert.False(removed);   // the view never touched the source
    }

    [Fact]
    public void Removing_an_item_that_is_in_edit_cancels_the_edit_first()
    {
        var view = View(out _);
        var item = (EditableItem)view[0];
        view.EditItem(item);

        view.Remove(item);

        Assert.False(view.IsEditingItem);
    }

    [Fact]
    public void Removing_the_pending_new_item_cancels_it()
    {
        var view = View(out _);
        var item = view.AddNew()!;

        view.Remove(item);

        Assert.False(view.IsAddingNew);
        Assert.Null(view.CurrentAddItem);
    }

    [Fact]
    public void Remove_returns_false_for_an_item_not_in_the_view()
    {
        var view = View(out _);

        Assert.False(view.Remove(new EditableItem()));
    }

    [Fact]
    public void Remove_throws_when_the_source_cannot_remove()
    {
        var view = new DataGridCollectionView(new ReadOnlyCollection<EditableItem>(Source().ToList()));

        Assert.Throws<InvalidOperationException>(() => view.Remove(view[0]));
    }

    // ---- Interplay with refresh / sort / filter ---------------------------------------------------

    [Fact]
    public void A_committed_new_item_is_placed_by_the_active_sort()
    {
        var view = View(out _);
        view.SortDescriptions.Add(new SortDescription("Age", SortDirection.Ascending));
        var item = (EditableItem)view.AddNew()!;
        item.Age = 10;

        view.CommitNew();

        Assert.Equal(0, view.IndexOf(item));
    }

    [Fact]
    public void A_pending_new_item_that_fails_the_filter_is_still_visible()
    {
        // The insertion row must remain usable under a filter until the user commits.
        var view = View(out _);
        view.ItemProperties["Age"]!.FilterCriterion = Filter.GreaterThan(40);

        var item = view.AddNew()!;

        Assert.Contains(item, view);
    }

    [Fact]
    public void Refresh_cancels_an_in_flight_edit()
    {
        var view = View(out _);
        view.EditItem(view[0]);

        view.Refresh();

        Assert.False(view.IsEditingItem);
    }

    [Fact]
    public void SetSource_cancels_in_flight_edit_and_new()
    {
        var view = View(out _);
        view.EditItem(view[0]);
        view.AddNew();

        view.SetSource(Source());

        Assert.False(view.IsEditingItem);
        Assert.False(view.IsAddingNew);
    }

    // ---- Unbound properties in the snapshot ----------------------------------------------------

    [Fact]
    public void CancelEdit_restores_an_unbound_property_through_its_CommittingValue_handler()
    {
        var view = View(out _);
        var total = ItemProperty.Unbound("Total", typeof(decimal));
        var current = 10m;
        decimal? committed = null;
        total.QueryValue += (_, e) => e.Value = current;
        total.CommittingValue += (_, e) => { committed = (decimal?)e.Value; e.Accept = true; };
        view.ItemProperties.Add(total);
        var item = (EditableItem)view[0];
        view.EditItem(item);

        current = 99m;   // the value changed after the snapshot
        view.CancelEdit();

        Assert.Equal(10m, committed);   // the pre-edit value went back through the handler
    }

    [Fact]
    public void A_calculated_property_without_a_handler_is_neither_queried_nor_restored()
    {
        var view = View(out _);
        var computed = ItemProperty.Unbound("Label", typeof(string));
        var queries = 0;
        computed.QueryValue += (_, e) => { queries++; e.Value = "x"; };
        view.ItemProperties.Add(computed);

        view.EditItem(view[0]);
        Assert.Equal(0, queries);   // an expensive calculation is not read for the snapshot

        view.CancelEdit();          // and nothing is written back, so no rejection either

        Assert.Equal(0, queries);
    }

    [Fact]
    public void CancelEdit_raises_EditCanceled_even_when_a_restore_throws()
    {
        var view = View(out _);
        var broken = ItemProperty.Unbound("Broken", typeof(string));
        broken.CommittingValue += (_, _) => throw new InvalidOperationException("boom");
        view.ItemProperties.Add(broken);
        var item = (EditableItem)view[0];
        var canceled = false;
        view.EditCanceled += (_, _) => canceled = true;
        view.EditItem(item);

        Assert.Throws<InvalidOperationException>(() => view.CancelEdit());

        Assert.True(canceled);
        Assert.False(view.IsEditingItem);
        Assert.Equal(1, item.CancelEditCalls);   // the item's own hook still ran
    }

    // ---- The edited item leaving the source ----------------------------------------------------

    [Fact]
    public void Removing_the_edited_item_from_the_source_cancels_the_edit()
    {
        var view = View(out var source);
        var item = (EditableItem)view[0];
        var canceled = false;
        view.EditCanceled += (_, e) => canceled = ReferenceEquals(e.Item, item);
        view.EditItem(item);

        source.Remove(item);

        Assert.False(view.IsEditingItem);
        Assert.Null(view.CurrentEditItem);
        Assert.True(canceled);
        Assert.Equal(1, item.CancelEditCalls);
    }

    [Fact]
    public void Replacing_the_edited_item_in_the_source_cancels_the_edit()
    {
        var view = View(out var source);
        var item = (EditableItem)view[0];
        view.EditItem(item);

        source[0] = new EditableItem { Id = 3, Name = "New" };

        Assert.False(view.IsEditingItem);
        Assert.Equal(1, item.CancelEditCalls);
    }

    [Fact]
    public void Replacing_an_item_with_itself_keeps_the_edit()
    {
        var view = View(out var source);
        var item = (EditableItem)view[0];
        view.EditItem(item);

        source[0] = item;

        Assert.True(view.IsEditingItem);
        Assert.Same(item, view.CurrentEditItem);
    }

    // ---- Plain POCO source (manual mode) -----------------------------------------------------------

    [Fact]
    public void Full_cycle_on_a_plain_ObservableCollection_of_POCOs()
    {
        var items = new ObservableCollection<PlainItem> { new() { Id = 1, Name = "Ada" } };
        var view = new DataGridCollectionView(items);

        var added = (PlainItem)view.AddNew()!;
        added.Name = "Grace";
        view.CommitNew();
        Assert.Equal(2, items.Count);

        var edited = items[0];
        view.EditItem(edited);
        edited.Name = "Ada L.";
        view.CommitEdit();
        Assert.Equal("Ada L.", edited.Name);

        view.Remove(items[1]);
        Assert.Single(items);
    }
}

public class PlainItem
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
}
