using System;
using System.Collections.Generic;
using System.Linq;
using KeplerGrid;
using Xunit;

namespace KeplerGrid.Tests.Controls;

/// <summary>
/// The selection state machine: range normalization and merged containment, the standard set
/// and toggle operations with exact row deltas, the cancelable changing event, and the index
/// arithmetic that keeps ranges aligned across source inserts and removes.
/// </summary>
public class SelectionModelTests
{
    private static string[] Shape(SelectionModel selection) =>
        selection.Rows.Select(r => r.ToString()).ToArray();

    [Fact]
    public void Replace_rows_swaps_the_whole_selection()
    {
        var selection = new SelectionModel();
        selection.AddRows(new IndexRange(2, 4), SelectionReason.Programmatic);

        Assert.True(selection.ReplaceRows(7, SelectionReason.Programmatic));

        Assert.Equal(["7"], Shape(selection));
        Assert.True(selection.IsRowSelected(7));
        Assert.False(selection.IsRowSelected(3));
        Assert.Equal(1, selection.SelectedRowCount);
        Assert.Equal(7, selection.FirstSelectedRowIndex);
    }

    [Fact]
    public void Add_rows_merges_touching_and_overlapping_ranges()
    {
        var selection = new SelectionModel();
        selection.AddRows(new IndexRange(2, 4), SelectionReason.Programmatic);
        selection.AddRows(new IndexRange(5, 8), SelectionReason.Programmatic);   // touching
        selection.AddRows(new IndexRange(10, 12), SelectionReason.Programmatic);
        selection.AddRows(new IndexRange(11, 14), SelectionReason.Programmatic); // overlapping

        Assert.Equal(["2..8", "10..14"], Shape(selection));
        Assert.Equal(12, selection.SelectedRowCount);
        Assert.Equal([2, 3, 4, 5, 6, 7, 8, 10, 11, 12, 13, 14], selection.SelectedRowIndexes);
    }

    [Fact]
    public void Toggling_reports_the_exact_delta()
    {
        var selection = new SelectionModel();
        IReadOnlyList<IndexRange>? added = null;
        IReadOnlyList<IndexRange>? removed = null;
        selection.SelectionChanged += (_, e) => { added = e.AddedRows; removed = e.RemovedRows; };

        Assert.True(selection.ToggleRow(3, SelectionReason.PointerClick));
        Assert.Equal(["3"], added!.Select(r => r.ToString()));
        Assert.Empty(removed!);

        Assert.True(selection.ToggleRow(3, SelectionReason.PointerClick));
        Assert.Empty(added!);
        Assert.Equal(["3"], removed!.Select(r => r.ToString()));
        Assert.False(selection.HasSelection);
    }

    [Fact]
    public void Removing_a_span_splits_a_straddling_range()
    {
        var selection = new SelectionModel();
        selection.AddRows(new IndexRange(2, 10), SelectionReason.Programmatic);

        Assert.True(selection.RemoveRows(new IndexRange(4, 6), SelectionReason.Programmatic));

        Assert.Equal(["2..3", "7..10"], Shape(selection));
    }

    [Fact]
    public void Adding_a_partially_covered_span_reports_only_the_new_part()
    {
        var selection = new SelectionModel();
        selection.AddRows(new IndexRange(2, 5), SelectionReason.Programmatic);

        IReadOnlyList<IndexRange>? added = null;
        selection.SelectionChanged += (_, e) => added = e.AddedRows;
        selection.AddRows(new IndexRange(4, 8), SelectionReason.Programmatic);

        Assert.Equal(["6..8"], added!.Select(r => r.ToString()));
        Assert.Equal(["2..8"], Shape(selection));
    }

    [Fact]
    public void Select_all_selects_every_row()
    {
        var selection = new SelectionModel();

        Assert.True(selection.SelectAllRows(4, SelectionReason.Keyboard));

        Assert.Equal(["0..3"], Shape(selection));
        Assert.True(selection.SelectAllRows(0, SelectionReason.Keyboard));
        Assert.False(selection.HasSelection);
    }

    [Fact]
    public void A_canceled_changing_event_keeps_the_state()
    {
        var selection = new SelectionModel();
        selection.AddRows(new IndexRange(1, 2), SelectionReason.Programmatic);
        selection.SelectionChanging += (_, e) => e.Cancel = true;

        Assert.False(selection.ReplaceRows(5, SelectionReason.PointerClick));
        Assert.False(selection.ToggleRow(5, SelectionReason.PointerClick));

        Assert.Equal(["1..2"], Shape(selection));
    }

    [Fact]
    public void Events_fire_in_order_changing_changed_after()
    {
        var selection = new SelectionModel();
        var order = new List<string>();
        selection.SelectionChanging += (_, _) => order.Add("changing");
        selection.SelectionChanged += (_, _) => order.Add("changed");
        selection.AfterSelectionChanged += (_, _) => order.Add("after");

        selection.ReplaceRows(0, SelectionReason.Programmatic);

        Assert.Equal(["changing", "changed", "after"], order);
    }

    [Fact]
    public void No_op_selections_raise_nothing()
    {
        var selection = new SelectionModel();
        var events = 0;
        selection.SelectionChanging += (_, _) => events++;

        Assert.False(selection.RemoveRows(new IndexRange(0, 1), SelectionReason.Programmatic));   // nothing to remove
        Assert.False(selection.ClearRows(SelectionReason.Programmatic));

        Assert.True(selection.AddRows(new IndexRange(1, 2), SelectionReason.Programmatic));
        Assert.False(selection.AddRows(new IndexRange(1, 2), SelectionReason.Programmatic));   // fully covered now
        Assert.False(selection.RemoveRows(new IndexRange(5, 6), SelectionReason.Programmatic));
        Assert.Equal(1, events);
    }

    // ---- Structural shifts -------------------------------------------------------------------

    [Fact]
    public void Inserting_before_a_range_shifts_it_down()
    {
        var selection = new SelectionModel();
        selection.AddRows(new IndexRange(5, 7), SelectionReason.Programmatic);

        selection.ItemsInserted(2, 3);

        Assert.Equal(["8..10"], Shape(selection));
    }

    [Fact]
    public void Inserting_inside_a_range_grows_it()
    {
        var selection = new SelectionModel();
        selection.AddRows(new IndexRange(2, 5), SelectionReason.Programmatic);

        selection.ItemsInserted(3, 2);

        Assert.Equal(["2..7"], Shape(selection));
    }

    [Fact]
    public void Inserting_after_a_range_leaves_it()
    {
        var selection = new SelectionModel();
        selection.AddRows(new IndexRange(1, 3), SelectionReason.Programmatic);

        selection.ItemsInserted(5, 2);

        Assert.Equal(["1..3"], Shape(selection));
    }

    [Fact]
    public void Removing_below_inside_and_above_shifts_correctly()
    {
        var selection = new SelectionModel();
        selection.AddRows(new IndexRange(0, 1), SelectionReason.Programmatic);    // untouched (below)
        selection.AddRows(new IndexRange(3, 8), SelectionReason.Programmatic);    // straddles the cut 5..6

        selection.ItemsRemoved(5, 2);

        Assert.Equal(["0..1", "3..6"], Shape(selection));
    }

    [Fact]
    public void Removing_a_fully_selected_range_drops_it()
    {
        var selection = new SelectionModel();
        selection.AddRows(new IndexRange(4, 6), SelectionReason.Programmatic);
        selection.AddRows(new IndexRange(9, 10), SelectionReason.Programmatic);

        selection.ItemsRemoved(4, 3);

        Assert.Equal(["6..7"], Shape(selection));   // 9..10 shifted down by 3
    }

    [Fact]
    public void Cell_ranges_shift_with_their_rows()
    {
        var selection = new SelectionModel();
        selection.ResetCells([new CellRange(new IndexRange(2, 3), new IndexRange(0, 1))]);

        selection.ItemsInserted(1, 2);

        Assert.Single(selection.Cells);
        Assert.Equal("4..5", selection.Cells[0].Rows.ToString());
        Assert.Equal("0..1", selection.Cells[0].Columns.ToString());
        Assert.True(selection.IsCellSelected(4, 0));
        Assert.False(selection.IsCellSelected(2, 0));
    }

    [Fact]
    public void Reset_rows_replaces_state_silently()
    {
        var selection = new SelectionModel();
        selection.AddRows(new IndexRange(1, 2), SelectionReason.Programmatic);
        var events = 0;
        selection.SelectionChanged += (_, _) => events++;

        selection.ResetRows([5, 9]);

        Assert.Equal(["5", "9"], Shape(selection));
        Assert.Equal(0, events);
    }

    // ---- Cell operations ---------------------------------------------------------------------

    [Fact]
    public void Cell_selection_tracks_rectangles()
    {
        var selection = new SelectionModel();

        Assert.True(selection.ReplaceCells(new CellRange(new IndexRange(1, 3), new IndexRange(0, 1)), SelectionReason.PointerClick));

        Assert.True(selection.IsCellSelected(1, 0));
        Assert.True(selection.IsCellSelected(3, 1));
        Assert.False(selection.IsCellSelected(1, 2));
        Assert.False(selection.IsRowSelected(1));   // rows untouched by cell ops
        Assert.Equal(3, selection.SelectedRowCount);   // covered rows
        Assert.Equal([1, 2, 3], selection.SelectedRowIndexes);
    }

    [Fact]
    public void Toggling_a_cell_removes_only_its_span()
    {
        var selection = new SelectionModel();
        selection.ReplaceCells(new CellRange(new IndexRange(1, 3), new IndexRange(0, 1)), SelectionReason.PointerClick);

        Assert.True(selection.ToggleCell(2, 0, SelectionReason.PointerClick));

        Assert.True(selection.IsCellSelected(1, 0));
        Assert.False(selection.IsCellSelected(2, 0));
        Assert.True(selection.IsCellSelected(3, 0));
    }

    [Fact]
    public void Clear_empties_both_dimensions()
    {
        var selection = new SelectionModel();
        selection.AddRows(new IndexRange(1, 2), SelectionReason.Programmatic);
        selection.AddCells(new CellRange(3, 0), SelectionReason.Programmatic);

        Assert.True(selection.Clear(SelectionReason.Programmatic));

        Assert.False(selection.HasSelection);
        Assert.Equal(-1, selection.FirstSelectedRowIndex);
    }

    // ---- Three-state coverage (the M16 group-selection UI renders this) -----------------------

    [Fact]
    public void Coverage_of_reports_the_three_states()
    {
        var selection = new SelectionModel();
        selection.AddRows(new IndexRange(2, 4), SelectionReason.Programmatic);

        Assert.Equal(SelectionCoverage.All, selection.CoverageOf(new IndexRange(2, 4)));
        Assert.Equal(SelectionCoverage.Partial, selection.CoverageOf(new IndexRange(3, 6)));
        Assert.Equal(SelectionCoverage.Partial, selection.CoverageOf(new IndexRange(0, 10)));
        Assert.Equal(SelectionCoverage.None, selection.CoverageOf(new IndexRange(5, 8)));
        Assert.Equal(SelectionCoverage.None, selection.CoverageOf(new IndexRange(0, 1)));
    }

    [Fact]
    public void Coverage_of_reads_cell_selections_through_their_covered_rows()
    {
        var selection = new SelectionModel();
        selection.ReplaceCells(new CellRange(new IndexRange(1, 3), new IndexRange(0, 1)), SelectionReason.PointerClick);

        Assert.Equal(SelectionCoverage.All, selection.CoverageOf(new IndexRange(1, 3)));
        Assert.Equal(SelectionCoverage.Partial, selection.CoverageOf(new IndexRange(1, 4)));
    }

    // ---- Multi-range operations (a group's members are not contiguous in general) -------------

    [Fact]
    public void Replace_rows_accepts_disjoint_ranges()
    {
        var selection = new SelectionModel();

        selection.ReplaceRows([new IndexRange(1, 2), new IndexRange(7, 7)], SelectionReason.Programmatic);

        Assert.Equal(["1..2", "7"], Shape(selection));
        Assert.True(selection.IsRowSelected(7));
        Assert.False(selection.IsRowSelected(3));
    }

    [Fact]
    public void Removing_multiple_spans_splits_each()
    {
        var selection = new SelectionModel();
        selection.ReplaceRows([new IndexRange(1, 5), new IndexRange(8, 10)], SelectionReason.Programmatic);

        selection.RemoveRows([new IndexRange(2, 3), new IndexRange(9, 9)], SelectionReason.Programmatic);

        Assert.Equal(["1", "4..5", "8", "10"], Shape(selection));
    }
}
