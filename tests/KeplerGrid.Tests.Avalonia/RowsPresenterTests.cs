using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using KeplerGrid.Controls;
using KeplerGrid.Data;
using Xunit;

namespace KeplerGrid.Tests.Avalonia;

public class RowsPresenterTests
{
    internal sealed class TestProvider : IRowProvider
    {
        public List<object> Items { get; set; } = new();

        /// <summary>Whether one blank insertion row is synthesized past the items (as the grid's provider does).</summary>
        public bool GhostRow { get; set; }

        public int Count => Items.Count + (GhostRow ? 1 : 0);
        public object? GetItem(int index) => IsGhost(index) ? null : index >= 0 && index < Items.Count ? Items[index] : null;
        public RowKind GetRowKind(int index) => IsGhost(index) ? RowKind.InsertionRow : RowKind.Item;
        public int? GetItemIndex(int index) => IsGhost(index) ? null : index >= 0 && index < Items.Count ? index : null;
        public int? GetVisualRow(int viewIndex) => viewIndex >= 0 && viewIndex < Items.Count ? viewIndex : null;
        public List<(RowContainer Container, int Index)> Binds { get; } = new();
        public void BindItemRow(RowContainer container, int index) => Binds.Add((container, index));
        public void BindGroupRow(GroupRowContainer container, int index) { }
        public bool HasDetailBands => false;
        public double GetDetailHeight(int index) => 0;
        public void BindDetailRow(DetailBandContainer container, int index) { }

        private bool IsGhost(int index) => GhostRow && index == Count - 1;
    }

    private static TestProvider Provider(int count) =>
        new() { Items = Enumerable.Range(1, count).Select(i => $"Row {i}").Cast<object>().ToList() };

    private static (Window Window, RowsPresenter Presenter, TestProvider Provider) Host(
        int count, double rowHeight = 24, double height = 120)
    {
        var provider = Provider(count);
        var presenter = new RowsPresenter { RowProvider = provider, RowHeight = rowHeight };
        var window = new Window { Width = 400, Height = height, Content = presenter };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, presenter, provider);
    }

    private static IEnumerable<int> RealizedIndexes(RowsPresenter presenter) =>
        presenter.RealizedRows.Select(r => r.Index).OrderBy(i => i);

    // ---- Realization -------------------------------------------------------------------------

    [AvaloniaFact]
    public void Realizes_the_rows_the_viewport_needs()
    {
        var (_, presenter, provider) = Host(10);

        Assert.Equal(5, presenter.RealizedCount);
        Assert.Equal(0, presenter.FirstIndex);
        Assert.Equal(Enumerable.Range(0, 5), RealizedIndexes(presenter));
        Assert.All(presenter.RealizedRows, r => Assert.Equal(provider.GetItem(r.Index), r.Item));
    }

    [AvaloniaFact]
    public void Short_data_clamps_the_window_to_the_items()
    {
        var (_, presenter, _) = Host(3);

        Assert.Equal(3, presenter.RealizedCount);
        Assert.Equal(72, presenter.Extent.Height);
        Assert.Equal(0, presenter.Extent.Width);   // no Columns set: the rows carry no cells
    }

    [AvaloniaFact]
    public void An_empty_provider_realizes_nothing()
    {
        var (_, presenter, _) = Host(0);

        Assert.Empty(presenter.RealizedRows);
        Assert.Equal(0, presenter.Extent.Height);
    }

    [AvaloniaFact]
    public void Taller_rows_rerealize_fewer_containers()
    {
        var (_, presenter, _) = Host(10, rowHeight: 48);

        Assert.Equal(3, presenter.RealizedCount);   // ceil(120/48)
    }

    // ---- Scrolling ---------------------------------------------------------------------------

    [AvaloniaFact]
    public void Scrolling_one_row_recycles_exactly_one_container()
    {
        var (_, presenter, provider) = Host(10);
        var recycled = presenter.RealizedRows.Single(r => r.Index == 0);

        presenter.Offset = new Vector(0, 24);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(1, presenter.FirstIndex);
        Assert.Equal(Enumerable.Range(1, 5), RealizedIndexes(presenter));
        Assert.Same(recycled, presenter.RealizedRows.Single(r => r.Index == 5));
        Assert.Contains((recycled, 5), provider.Binds);
    }

    [AvaloniaFact]
    public void Scrolling_a_full_page_rebinds_every_container()
    {
        var (_, presenter, provider) = Host(20);
        var bindsBefore = provider.Binds.Count;

        presenter.Offset = new Vector(0, 240);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(10, presenter.FirstIndex);
        Assert.Equal(Enumerable.Range(10, 5), RealizedIndexes(presenter));
        Assert.Equal(bindsBefore + 5, provider.Binds.Count);
    }

    [AvaloniaFact]
    public void Offsets_beyond_the_extent_clamp_to_the_last_window()
    {
        var (_, presenter, _) = Host(10);

        presenter.Offset = new Vector(0, 10_000);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(5, presenter.FirstIndex);
        Assert.Equal(Enumerable.Range(5, 5), RealizedIndexes(presenter));
    }

    // ---- Row set changes ---------------------------------------------------------------------

    [AvaloniaFact]
    public void Replacing_the_provider_rerealizes_and_raises_scroll_invalidated()
    {
        var (_, presenter, _) = Host(10);
        var invalidated = 0;
        presenter.ScrollInvalidated += (_, _) => invalidated++;

        presenter.RowProvider = Provider(4);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(4, presenter.RealizedCount);
        Assert.Equal(0, presenter.FirstIndex);
        Assert.True(invalidated >= 1);
    }

    [AvaloniaFact]
    public void InvalidateRows_picks_up_a_grown_row_set()
    {
        var (_, presenter, provider) = Host(3);

        provider.Items.Add("Row 4");
        provider.Items.Add("Row 5");
        presenter.InvalidateRows();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(5, presenter.RealizedCount);
        Assert.Equal(Enumerable.Range(0, 5), RealizedIndexes(presenter));
    }

    // ---- Layout ------------------------------------------------------------------------------

    [AvaloniaFact]
    public void Rows_are_arranged_at_their_logical_position()
    {
        var (_, presenter, _) = Host(10);

        var row = presenter.RealizedRows.Single(r => r.Index == 2);
        Assert.Equal(48, row.Bounds.Y);
        Assert.Equal(24, row.Bounds.Height);
    }

    // ---- Scroll surface ----------------------------------------------------------------------

    [AvaloniaFact]
    public void Scroll_size_is_one_column_and_three_rows_a_page_is_the_viewport()
    {
        var (_, presenter, _) = Host(10);

        Assert.Equal(new Size(1, 72), presenter.ScrollSize);   // one row column-wise, three rows per wheel notch
        Assert.Equal(presenter.Viewport, presenter.PageScrollSize);
        Assert.Equal(new Size(presenter.Bounds.Width, 120), presenter.Viewport);
        Assert.True(presenter.IsLogicalScrollEnabled);
    }

    [AvaloniaFact]
    public void BringIntoView_is_a_no_op_for_a_fully_visible_row()
    {
        var (_, presenter, _) = Host(10);
        var row = presenter.RealizedRows.Single(r => r.Index == 1);

        Assert.False(presenter.BringIntoView(row, new Rect(0, 0, 10, 24)));
        Assert.Equal(0, presenter.Offset.Y);
    }

    [AvaloniaFact]
    public void BringIntoView_scrolls_a_partially_visible_row_into_view()
    {
        var (_, presenter, _) = Host(10, height: 60);   // window [0,3): row 2 is clipped at y 60
        var row = presenter.RealizedRows.Single(r => r.Index == 2);

        Assert.True(presenter.BringIntoView(row, new Rect(0, 0, 10, 24)));
        Assert.Equal(12, presenter.Offset.Y);           // row bottom (72) - viewport (60)
        Assert.False(presenter.BringIntoView(row, new Rect(0, 0, 10, 24)));
    }

    [AvaloniaFact]
    public void GetControlInDirection_returns_the_neighbouring_realized_row()
    {
        var (_, presenter, _) = Host(20);
        var row = presenter.RealizedRows.Single(r => r.Index == 3);

        var down = presenter.GetControlInDirection(NavigationDirection.Down, row);
        Assert.NotNull(down);
        Assert.Equal(4, Assert.IsType<RowContainer>(down).Index);

        var up = presenter.GetControlInDirection(NavigationDirection.Up, row);
        Assert.NotNull(up);
        Assert.Equal(2, Assert.IsType<RowContainer>(up).Index);

        // Page jumps land outside the realized window; realizing them on demand comes with
        // keyboard selection (M13). Horizontal movement belongs to the cells.
        Assert.Null(presenter.GetControlInDirection(NavigationDirection.PageDown, row));
        var first = presenter.RealizedRows.Single(r => r.Index == 0);
        Assert.Null(presenter.GetControlInDirection(NavigationDirection.Up, first));
        Assert.Null(presenter.GetControlInDirection(NavigationDirection.Right, row));
    }

    // ---- The pinned (editing) row -------------------------------------------------------------

    [AvaloniaFact]
    public void A_pinned_row_stays_realized_when_scrolled_out_of_the_window()
    {
        var (_, presenter, provider) = Host(20);
        var pinned = presenter.RealizedRows.Single(r => r.Index == 1);
        presenter.Pin(provider.Items[1], visualRow: 1);

        presenter.Offset = new Vector(0, 10 * 24);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(10, presenter.FirstIndex);
        Assert.Equal(new[] { 1, 10, 11, 12, 13, 14 }, RealizedIndexes(presenter));
        Assert.Contains(presenter.RealizedRows, r => ReferenceEquals(r, pinned));
        Assert.Same(provider.Items[1], pinned.Item);   // untouched: never reset or rebound
        Assert.Equal(1, presenter.RealizedRows.Count(r => Equals(r.Item, "Row 2")));   // and never duplicated
    }

    [AvaloniaFact]
    public void Scrolling_back_rejoins_the_pinned_row_with_the_window_without_a_hole()
    {
        var (_, presenter, provider) = Host(20);
        presenter.Pin(provider.Items[1], visualRow: 1);

        presenter.Offset = new Vector(0, 6 * 24);   // window [6, 11) with row 1 pinned outside it
        Dispatcher.UIThread.RunJobs();
        presenter.Offset = new Vector(0, 0);        // back to [0, 5)
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(Enumerable.Range(0, 5), RealizedIndexes(presenter));
        Assert.Equal(5, presenter.RealizedCount);
        Assert.All(presenter.RealizedRows, r => Assert.Equal(provider.GetItem(r.Index), r.Item));
    }

    [AvaloniaFact]
    public void InvalidateRows_keeps_the_pinned_row_and_rereleases_the_rest()
    {
        var (_, presenter, provider) = Host(20);
        var pinned = presenter.RealizedRows.Single(r => r.Index == 2);
        presenter.Pin(provider.Items[2], visualRow: 2);

        presenter.InvalidateRows();
        Dispatcher.UIThread.RunJobs();

        Assert.Contains(presenter.RealizedRows, r => ReferenceEquals(r, pinned));
        Assert.Same(provider.Items[2], pinned.Item);
        Assert.Equal(Enumerable.Range(0, 5), RealizedIndexes(presenter));
    }

    [AvaloniaFact]
    public void Pin_again_after_a_reset_rekeys_the_pinned_row_to_its_new_visual_row()
    {
        var (_, presenter, provider) = Host(20);
        var pinned = presenter.RealizedRows.Single(r => r.Index == 1);
        presenter.Pin(provider.Items[1], visualRow: 1);

        // The view re-sorted: the item now sits at row 12.
        presenter.Pin(provider.Items[1], visualRow: 12);

        Assert.Equal(12, pinned.Index);
        Assert.Equal(12, pinned.ItemIndex);
        Assert.Same(pinned, presenter.RealizedRows.Single(r => r.Index == 12));
        Assert.DoesNotContain(presenter.RealizedRows, r => r.Index == 1);

        presenter.InvalidateRows();
        Dispatcher.UIThread.RunJobs();

        Assert.Contains(presenter.RealizedRows, r => ReferenceEquals(r, pinned));   // out of window, still kept
        Assert.Equal(12, pinned.Index);
    }

    [AvaloniaFact]
    public void Unpin_releases_the_row_when_it_is_out_of_the_window()
    {
        var (_, presenter, provider) = Host(20);
        presenter.Pin(provider.Items[1], visualRow: 1);
        presenter.Offset = new Vector(0, 10 * 24);
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(presenter.RealizedRows, r => r.Index == 1);

        presenter.Unpin();
        Dispatcher.UIThread.RunJobs();

        Assert.Null(presenter.PinnedItem);
        Assert.Equal(Enumerable.Range(10, 5), RealizedIndexes(presenter));
    }

    [AvaloniaFact]
    public void Replacing_the_provider_releases_the_pinned_row()
    {
        var (_, presenter, provider) = Host(20);
        presenter.Pin(provider.Items[1], visualRow: 1);

        presenter.RowProvider = Provider(4);
        Dispatcher.UIThread.RunJobs();

        Assert.Null(presenter.PinnedItem);
        Assert.Equal(4, presenter.RealizedCount);
    }

    [AvaloniaFact]
    public void A_pinned_row_inside_the_window_is_kept_not_realized_twice()
    {
        var (_, presenter, provider) = Host(20);
        var pinned = presenter.RealizedRows.Single(r => r.Index == 1);
        presenter.Pin(provider.Items[1], visualRow: 1);

        presenter.Offset = new Vector(0, 24);   // window [1, 6): the pinned row is its first row
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(1, presenter.FirstIndex);
        Assert.Equal(Enumerable.Range(1, 5), RealizedIndexes(presenter));
        Assert.Same(pinned, presenter.RealizedRows.Single(r => r.Index == 1));
    }

    [AvaloniaFact]
    public void RowsRealized_fires_after_every_realization_pass()
    {
        var (_, presenter, _) = Host(20);
        var realized = 0;
        presenter.RowsRealized += () => realized++;
        Assert.Equal(0, realized);

        presenter.Offset = new Vector(0, 24);
        Dispatcher.UIThread.RunJobs();

        Assert.True(realized >= 1);   // one per measure pass that planned rows; layout may run more than one
    }

    // ---- The editing cell ----------------------------------------------------------------------

    private static ColumnCollection WideColumns(int count)
    {
        var columns = new ColumnCollection();
        for (var i = 0; i < count; i++)
        {
            columns.Add(new Column { FieldName = $"C{i}", Width = new GridLength(100) });
        }

        return columns;
    }

    [AvaloniaFact]
    public void An_editing_cell_survives_a_horizontal_scroll_out_of_the_window_and_hides()
    {
        var provider = Provider(3);
        var presenter = new RowsPresenter { RowProvider = provider, RowHeight = 24, Columns = WideColumns(8) };
        var window = new Window { Width = 400, Height = 120, Content = presenter };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        presenter.Offset = new Vector(300, 0);   // columns 3..6 visible
        Dispatcher.UIThread.RunJobs();
        var row = presenter.RealizedRows.Single(r => r.Index == 0);
        var editing = presenter.CellAt(0, 5)!;
        editing.IsEditing = true;
        editing.EditorTemplate = new FuncDataTemplate<object>((_, _) => new TextBlock());

        presenter.Offset = new Vector(0, 0);     // columns 0..3 visible: column 5 left the window
        Dispatcher.UIThread.RunJobs();

        Assert.False(editing.IsVisible);
        Assert.True(editing.IsEditing);
        Assert.Contains(editing, row.Cells);

        presenter.Offset = new Vector(300, 0);   // back
        Dispatcher.UIThread.RunJobs();

        Assert.True(editing.IsVisible);
        Assert.Same(editing, presenter.CellAt(0, 5));
        Assert.True(editing.IsEditing);
    }

    [AvaloniaFact]
    public void A_non_editing_cell_that_leaves_the_window_is_recycled_as_before()
    {
        var provider = Provider(3);
        var presenter = new RowsPresenter { RowProvider = provider, RowHeight = 24, Columns = WideColumns(8) };
        var window = new Window { Width = 400, Height = 120, Content = presenter };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var row = presenter.RealizedRows.Single(r => r.Index == 0);
        Assert.Equal(4, row.Cells.Count);

        presenter.Offset = new Vector(300, 0);
        Dispatcher.UIThread.RunJobs();

        var cells = row.Cells.ToList();
        Assert.Equal(4, cells.Count);
        Assert.DoesNotContain(cells, c => c.Column!.FieldName == "C0");
    }

    [AvaloniaFact]
    public void CellAt_resolves_the_realized_cell_of_a_row_and_column()
    {
        var provider = Provider(3);
        var presenter = new RowsPresenter { RowProvider = provider, RowHeight = 24, Columns = WideColumns(8) };
        var window = new Window { Width = 400, Height = 120, Content = presenter };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("C2", presenter.CellAt(0, 2)?.Column?.FieldName);
        Assert.Null(presenter.CellAt(0, 7));      // not visible
        Assert.Null(presenter.CellAt(9, 0));      // no such row
    }

    // ---- Insertion row -----------------------------------------------------------------------

    [AvaloniaFact]
    public void The_insertion_row_realizes_at_the_bottom_and_survives_scrolling()
    {
        var (_, presenter, provider) = Host(10);
        provider.GhostRow = true;
        presenter.InvalidateRows();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(5, presenter.RealizedCount);   // the window shows items only; the ghost is off-window
        presenter.Offset = new Vector(0, (11 - 5) * 24);   // scroll to the bottom: the ghost slides in
        Dispatcher.UIThread.RunJobs();

        Assert.Equal([6, 7, 8, 9, 10], RealizedIndexes(presenter));
        var ghost = presenter.RealizedRows.Single(r => r.Index == 10);
        Assert.True(ghost.IsInsertionRow);
        Assert.False(ghost.IsEditing);
        Assert.Null(ghost.Item);
        Assert.Equal(-1, ghost.ItemIndex);
    }

    [AvaloniaFact]
    public void An_empty_source_with_an_insertion_row_still_realizes_it()
    {
        var (_, presenter, provider) = Host(0);
        provider.GhostRow = true;
        presenter.InvalidateRows();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(1, presenter.RealizedCount);
        var ghost = presenter.RealizedRows.Single();
        Assert.True(ghost.IsInsertionRow);
        Assert.Null(ghost.Item);
    }

    [AvaloniaFact]
    public void A_ghost_row_flipping_to_the_pending_item_rebinds_in_place()
    {
        // The insertion edit lands the pending item in the ghost's visual slot; a kept
        // container must flip its identity and pick up the item without a re-realize.
        var (_, presenter, provider) = Host(4);
        provider.GhostRow = true;
        presenter.InvalidateRows();
        Dispatcher.UIThread.RunJobs();
        var ghost = presenter.RealizedRows.Single(r => r.Index == 4);

        provider.Items.Add("pending");
        provider.GhostRow = false;
        presenter.InvalidateMeasure();   // a re-plan that keeps the containers: the flip runs in the Keep path
        Dispatcher.UIThread.RunJobs();

        Assert.False(ghost.IsInsertionRow);
        Assert.Equal("pending", presenter.RealizedRows.Single(r => r.Index == 4).Item);
        Assert.Contains((ghost, 4), provider.Binds);   // the item row was rebound
    }

    [AvaloniaFact]
    public void A_pending_row_flipping_back_to_the_ghost_loses_the_stale_content()
    {
        var (_, presenter, provider) = Host(5);
        presenter.InvalidateRows();
        Dispatcher.UIThread.RunJobs();
        var row = presenter.RealizedRows.Single(r => r.Index == 4);
        Assert.False(row.IsInsertionRow);

        // The insertion ended by cancel: the last item is gone and the ghost takes the slot.
        provider.Items.RemoveAt(4);
        provider.GhostRow = true;
        presenter.InvalidateMeasure();
        Dispatcher.UIThread.RunJobs();

        Assert.True(row.IsInsertionRow);
        Assert.Null(row.Item);
        Assert.Equal(-1, row.ItemIndex);
    }
}

// ---- Variable heights (detail bands) -----------------------------------------------------------

public class VariableHeightPresenterTests
{
    /// <summary>A provider over mixed uniform rows and one tall band.</summary>
    private sealed class BandProvider : IRowProvider
    {
        public List<object> Items { get; } = new() { "Row 0", "Row 1", "Row 2", "Row 3", "Row 4", "Row 5", "Row 6", "Row 7" };

        /// <summary>Row 1 is a band of DetailHeight; the rest are uniform rows.</summary>
        public double DetailHeight { get; set; } = 120;

        public int Count => Items.Count;
        public object? GetItem(int index) => GetRowKind(index) == RowKind.DetailBand ? null : Items[index];
        public RowKind GetRowKind(int index) => index == 1 ? RowKind.DetailBand : RowKind.Item;
        public int? GetItemIndex(int index) => GetRowKind(index) == RowKind.DetailBand ? null : index;
        public int? GetVisualRow(int viewIndex) => viewIndex;
        public bool HasDetailBands => true;
        public double GetDetailHeight(int index) => DetailHeight;
        public void BindItemRow(RowContainer container, int index) { }
        public void BindGroupRow(GroupRowContainer container, int index) { }
        public void BindDetailRow(DetailBandContainer container, int index) { }
    }

    private static (Window Window, RowsPresenter Presenter, BandProvider Provider) Host(double height = 160)
    {
        var provider = new BandProvider();
        var presenter = new RowsPresenter { RowProvider = provider, RowHeight = 24 };
        var window = new Window { Width = 300, Height = height, Content = presenter };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, presenter, provider);
    }

    [AvaloniaFact]
    public void The_extent_sums_uniform_rows_and_band_heights()
    {
        var (_, presenter, provider) = Host();
        Assert.Equal(7 * 24 + provider.DetailHeight, presenter.Extent.Height);   // 168 + 120 = 288
    }

    [AvaloniaFact]
    public void The_band_arranges_at_its_cumulative_top()
    {
        var (_, presenter, _) = Host();
        var band = presenter.RealizedDetailRows.Single();
        Assert.Equal(24, band.Bounds.Top);      // after row 0
        Assert.Equal(120, band.Bounds.Height);
    }

    [AvaloniaFact]
    public void A_uniform_provider_keeps_the_old_geometry_exactly()
    {
        var provider = new RowsPresenterTests.TestProvider { Items = Enumerable.Range(0, 10).Select(i => $"Row {i}").Cast<object>().ToList() };
        var presenter = new RowsPresenter { RowProvider = provider, RowHeight = 24 };
        var window = new Window { Width = 300, Height = 120, Content = presenter };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(240, presenter.Extent.Height);   // 10 rows * 24, no bands
        Assert.False(presenter.HasDetailBandsPublic);
    }

    [AvaloniaFact]
    public void HitTest_inside_the_band_returns_the_band_row()
    {
        var (_, presenter, _) = Host();
        var hit = presenter.HitTest(new Point(50, 100));   // 100 is inside the band [24, 144]
        Assert.Equal(1, hit?.Row);
    }

    [AvaloniaFact]
    public void Scrolling_realizes_and_releases_the_band_shell()
    {
        var (_, presenter, _) = Host(height: 60);   // the initial window covers row 0 + most of the band

        Assert.Single(presenter.RealizedDetailRows);   // the band is in view

        // Scrolling past the band releases its shell; scrolling back re-realizes it.
        presenter.Offset = new Vector(0, 228);   // rows 6+ only: the band [24,144] is far above
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(presenter.RealizedDetailRows);

        presenter.Offset = new Vector(0, 0);
        Dispatcher.UIThread.RunJobs();
        Assert.Single(presenter.RealizedDetailRows);
    }

    [AvaloniaFact]
    public void BringIntoView_targets_the_cumulative_top()
    {
        var (_, presenter, _) = Host(height: 60);
        presenter.BringIntoView(3, null);   // row 3 top = 24 + 120 + 24 = 168; bottom = 192
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(132, presenter.Offset.Y);   // bottom-aligned to the viewport: 192 - 60 = 132 (the scrollable maximum)
    }
}
