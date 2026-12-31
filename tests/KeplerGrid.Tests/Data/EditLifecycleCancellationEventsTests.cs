using System.Collections.ObjectModel;
using KeplerGrid.Data;
using Xunit;

namespace KeplerGrid.Tests.Data;

/// <summary>
/// The "canceled" notifications and explicit transaction endings. The reference silently dropped an
/// edit on Refresh without telling anyone; these pin down that every ending is observable.
/// </summary>
public class EditLifecycleCancellationEventsTests
{
    private static DataGridCollectionView View() => new(new ObservableCollection<EditableItem>
    {
        new() { Id = 1, Name = "Ada" }, new() { Id = 2, Name = "Grace" }
    });

    [Fact]
    public void CancelEdit_raises_EditCanceled()
    {
        var view = View();
        var item = view[0];
        view.EditItem(item);
        object? reported = null;
        view.EditCanceled += (_, e) => reported = e.Item;

        view.CancelEdit();

        Assert.Same(item, reported);
    }

    [Fact]
    public void Refresh_ending_an_edit_raises_EditCanceled_and_restores_values()
    {
        var view = View();
        var item = (EditableItem)view[0];
        view.EditItem(item);
        item.Name = "changed";
        var raised = 0;
        view.EditCanceled += (_, _) => raised++;

        view.Refresh();

        Assert.Equal(1, raised);
        Assert.Equal("Ada", ((EditableItem)view[0]).Name);
    }

    [Fact]
    public void CancelNew_raises_NewItemCanceled()
    {
        var view = View();
        var item = view.AddNew()!;
        object? reported = null;
        view.NewItemCanceled += (_, e) => reported = e.Item;

        view.CancelNew();

        Assert.Same(item, reported);
    }

    [Fact]
    public void Refresh_discarding_a_pending_new_item_raises_NewItemCanceled()
    {
        var view = View();
        view.AddNew();
        var raised = 0;
        view.NewItemCanceled += (_, _) => raised++;

        view.Refresh();

        Assert.Equal(1, raised);
        Assert.Equal(2, view.Count);
    }

    [Fact]
    public void Editing_another_item_cancels_the_first_with_notification()
    {
        var view = View();
        var first = view[0];
        view.EditItem(first);
        object? cancelled = null;
        view.EditCanceled += (_, e) => cancelled = e.Item;

        view.EditItem(view[1]);

        Assert.Same(first, cancelled);
        Assert.Same(view[1], view.CurrentEditItem);
    }

    [Fact]
    public void EditItem_commits_a_pending_new_item_first()
    {
        var source = new ObservableCollection<EditableItem> { new() { Id = 1, Name = "Ada" } };
        var view = new DataGridCollectionView(source);
        var added = (EditableItem)view.AddNew()!;

        view.EditItem(view[0]);

        Assert.False(view.IsAddingNew);
        Assert.Contains(added, source);
    }

    [Fact]
    public void AddNew_cancels_an_in_flight_edit_first()
    {
        var view = View();
        view.EditItem(view[0]);

        view.AddNew();

        Assert.False(view.IsEditingItem);
        Assert.True(view.IsAddingNew);
    }
}
