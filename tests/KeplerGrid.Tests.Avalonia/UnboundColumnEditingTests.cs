using System.Collections.Generic;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using KeplerGrid.Data;
using KeplerGrid.Editing;
using Xunit;

namespace KeplerGrid.Tests.Avalonia;

/// <summary>
/// Unbound (calculated) columns: values come from <see cref="ItemProperty.QueryValue"/> and go
/// back through <see cref="ItemProperty.CommittingValue"/>; a calculated column nobody commits
/// to is display-only.
/// </summary>
public class UnboundColumnEditingTests
{
    private static KeplerGrid Grid(bool withCommitHandler, out List<EditablePerson> people, out List<string?> committed)
    {
        people = EditTestHelpers.People().ToList();
        var commits = new List<string?>();
        var grid = new KeplerGrid { AutoGenerateColumns = false, NavigationBehavior = NavigationBehavior.CellOnly, ItemsSource = people };

        // Added after the source: auto-creation fills the collection when the item type is known.
        var shout = ItemProperty.Unbound("Shout", typeof(string));
        shout.QueryValue += (_, e) => e.Value = ((EditablePerson)e.Item!).Name.ToUpperInvariant();
        if (withCommitHandler)
        {
            shout.CommittingValue += (_, e) => { commits.Add((string?)e.Value); e.Accept = true; };
        }

        committed = commits;

        grid.View.ItemProperties.Add(shout);
        grid.Columns.Add(new Column { FieldName = "Name", Width = new GridLength(150), CellEditor = EditTestHelpers.TextEditor() });
        grid.Columns.Add(new Column { FieldName = "Shout", Width = new GridLength(150), CellEditor = EditTestHelpers.TextEditor() });
        return grid;
    }

    [AvaloniaFact]
    public void An_unbound_column_shows_its_queried_value_and_edits_through_its_commit_handler()
    {
        var grid = Grid(withCommitHandler: true, out _, out var committed);
        var window = EditTestHelpers.Host(grid);

        Assert.Equal("PERSON 1", EditTestHelpers.Cell(grid, 0, 1).Content);
        Assert.False(grid.IsCellReadOnly(0, 1));

        grid.MoveCurrentToIndex(0, 1);
        Assert.True(grid.BeginEdit());
        Assert.Equal("PERSON 1", EditTestHelpers.EditorOf(grid, 0, 1).Text);

        EditTestHelpers.EditorOf(grid, 0, 1).Text = "ADA";
        Assert.Empty(committed);                       // RowEndingEdit: nothing committed yet

        EditTestHelpers.Press(grid, window, Key.Return);
        Assert.Equal(["ADA"], committed);
    }

    [AvaloniaFact]
    public void A_calculated_column_without_a_commit_handler_is_display_only()
    {
        var grid = Grid(withCommitHandler: false, out _, out _);
        var window = EditTestHelpers.Host(grid);

        Assert.Equal("PERSON 1", EditTestHelpers.Cell(grid, 0, 1).Content);
        Assert.True(grid.View.ItemProperties["Shout"]!.IsReadOnlyDuringEdit);
        Assert.True(grid.IsCellReadOnly(0, 1));
        Assert.True(EditTestHelpers.Cell(grid, 0, 1).IsReadOnly);

        grid.MoveCurrentToIndex(0, 1);
        EditTestHelpers.Press(grid, window, Key.F2);
        Assert.False(grid.IsEditingRow);
    }

    [AvaloniaFact]
    public void Escape_on_an_unbound_edit_restores_the_pre_edit_value_through_the_handler()
    {
        var grid = Grid(withCommitHandler: true, out _, out var committed);
        var window = EditTestHelpers.Host(grid);
        grid.MoveCurrentToIndex(0, 1);
        grid.BeginEdit();
        EditTestHelpers.EditorOf(grid, 0, 1).Text = "ADA";

        EditTestHelpers.Press(grid, window, Key.Escape);

        // Nothing was pushed before the cancel; the view's snapshot restore writes the pre-edit
        // value back through the handler, exactly as it does for a bound property.
        Assert.Equal(["PERSON 1"], committed);
        Assert.Equal("PERSON 1", EditTestHelpers.Cell(grid, 0, 1).Content);
    }

    [AvaloniaFact]
    public void Editing_a_bound_column_refreshes_a_calculated_one_on_the_same_row()
    {
        var grid = Grid(withCommitHandler: false, out _, out _);
        var window = EditTestHelpers.Host(grid);
        grid.UpdateSourceTrigger = EditUpdateSourceTrigger.CellContentChanged;
        grid.MoveCurrentToIndex(0, 0);
        grid.BeginEdit();

        EditTestHelpers.EditorOf(grid, 0, 0).Text = "Ada";
        EditTestHelpers.RunJobs();

        Assert.Equal("ADA", EditTestHelpers.Cell(grid, 0, 1).Content);   // re-queried through the in-place relay
        Assert.True(grid.IsEditingCell);
    }
}
