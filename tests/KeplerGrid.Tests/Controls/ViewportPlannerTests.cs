using KeplerGrid.Controls;
using Xunit;

namespace KeplerGrid.Tests.Controls;

/// <summary>
/// The recycling decision engine the realisation panel consumes: given the old and new viewport
/// windows, which containers are carried over, which are realised fresh, and which are released.
/// Pure logic — no UI — so the Avalonia panel can be thin and the algorithm testable here.
/// </summary>
public class ViewportPlannerTests
{
    [Fact]
    public void First_realization_realizes_the_whole_viewport()
    {
        var plan = ViewportPlanner.Plan(oldFirst: 0, oldCount: 0, newFirst: 0, newCount: 10, totalCount: 100);

        Assert.Empty(plan.Keep);
        Assert.Equal(Enumerable.Range(0, 10), plan.Realize);
        Assert.Empty(plan.Release);
    }

    [Fact]
    public void Scrolling_by_one_carries_the_overlap_and_moves_one_container()
    {
        var plan = ViewportPlanner.Plan(oldFirst: 0, oldCount: 10, newFirst: 1, newCount: 10, totalCount: 100);

        Assert.Equal(Enumerable.Range(1, 9), plan.Keep);      // containers 1..9 are reused
        Assert.Equal([10], plan.Realize);                     // exactly one fresh container
        Assert.Equal([0], plan.Release);
    }

    [Fact]
    public void A_page_jump_replaces_everything()
    {
        var plan = ViewportPlanner.Plan(oldFirst: 0, oldCount: 10, newFirst: 50, newCount: 10, totalCount: 100);

        Assert.Empty(plan.Keep);
        Assert.Equal(Enumerable.Range(50, 10), plan.Realize);
        Assert.Equal(Enumerable.Range(0, 10), plan.Release);
    }

    [Fact]
    public void Shrinking_the_viewport_releases_the_excess()
    {
        var plan = ViewportPlanner.Plan(oldFirst: 0, oldCount: 10, newFirst: 0, newCount: 4, totalCount: 100);

        Assert.Equal(Enumerable.Range(0, 4), plan.Keep);
        Assert.Empty(plan.Realize);
        Assert.Equal(Enumerable.Range(4, 6), plan.Release);
    }

    [Fact]
    public void Growing_the_viewport_realizes_more()
    {
        var plan = ViewportPlanner.Plan(oldFirst: 0, oldCount: 4, newFirst: 0, newCount: 10, totalCount: 100);

        Assert.Equal(Enumerable.Range(0, 4), plan.Keep);
        Assert.Equal(Enumerable.Range(4, 6), plan.Realize);
        Assert.Empty(plan.Release);
    }

    [Fact]
    public void A_new_first_beyond_the_data_is_clamped_to_the_last_full_viewport()
    {
        var plan = ViewportPlanner.Plan(oldFirst: 0, oldCount: 10, newFirst: 15, newCount: 10, totalCount: 20);

        // Window clamped to 10..19: nothing carries over.
        Assert.Empty(plan.Keep);
        Assert.Equal(Enumerable.Range(10, 10), plan.Realize);
        Assert.Equal(Enumerable.Range(0, 10), plan.Release);
    }

    [Fact]
    public void Clamping_keeps_a_partial_last_viewport_when_the_data_does_not_fill_one()
    {
        var plan = ViewportPlanner.Plan(oldFirst: 0, oldCount: 10, newFirst: 18, newCount: 10, totalCount: 20);

        Assert.Equal(Enumerable.Range(10, 10), plan.Realize);
    }

    [Fact]
    public void An_empty_viewport_releases_everything()
    {
        var plan = ViewportPlanner.Plan(oldFirst: 0, oldCount: 10, newFirst: 0, newCount: 0, totalCount: 100);

        Assert.Empty(plan.Keep);
        Assert.Empty(plan.Realize);
        Assert.Equal(Enumerable.Range(0, 10), plan.Release);
    }

    [Fact]
    public void No_data_at_all_produces_an_empty_plan()
    {
        var plan = ViewportPlanner.Plan(oldFirst: 0, oldCount: 0, newFirst: 0, newCount: 10, totalCount: 0);

        Assert.Empty(plan.Keep);
        Assert.Empty(plan.Realize);
        Assert.Empty(plan.Release);
    }

    [Fact]
    public void The_same_window_produces_a_no_op_plan()
    {
        var plan = ViewportPlanner.Plan(oldFirst: 5, oldCount: 10, newFirst: 5, newCount: 10, totalCount: 100);

        Assert.Equal(Enumerable.Range(5, 10), plan.Keep);
        Assert.Empty(plan.Realize);
        Assert.Empty(plan.Release);
    }

    // ---- Realized sets with a pinned row (editing) -------------------------------------------

    [Fact]
    public void A_pinned_row_inside_the_new_window_is_carried_over_not_realized_twice()
    {
        // Rows 0..2 plus a pinned row 7 (kept alive while edited); the window moves to 5..9.
        var plan = ViewportPlanner.Plan(new[] { 0, 1, 2, 7 }, newFirst: 5, newCount: 5, totalCount: 100);

        Assert.Equal([7], plan.Keep);
        Assert.Equal([5, 6, 8, 9], plan.Realize);   // 7 is kept, so it is not realized again
        Assert.Equal([0, 1, 2], plan.Release);
    }

    [Fact]
    public void A_pinned_row_outside_the_new_window_is_released()
    {
        var plan = ViewportPlanner.Plan(new[] { 0, 1, 2, 7 }, newFirst: 10, newCount: 10, totalCount: 100);

        Assert.Empty(plan.Keep);
        Assert.Equal(Enumerable.Range(10, 10), plan.Realize);
        Assert.Equal([0, 1, 2, 7], plan.Release);
    }

    [Fact]
    public void A_pinned_row_beyond_the_data_is_released_when_the_data_shrinks()
    {
        // The item count dropped below the pinned row's position (a filter exit).
        var plan = ViewportPlanner.Plan(new[] { 0, 1, 7 }, newFirst: 0, newCount: 10, totalCount: 3);

        Assert.Equal([0, 1], plan.Keep);
        Assert.Equal([2], plan.Realize);
        Assert.Equal([7], plan.Release);
    }

    [Fact]
    public void The_keys_overload_agrees_with_the_contiguous_one_for_a_plain_window()
    {
        var contiguous = ViewportPlanner.Plan(oldFirst: 0, oldCount: 10, newFirst: 1, newCount: 10, totalCount: 100);
        var keyed = ViewportPlanner.Plan(Enumerable.Range(0, 10).ToArray(), newFirst: 1, newCount: 10, totalCount: 100);

        Assert.Equal(contiguous.Keep, keyed.Keep);
        Assert.Equal(contiguous.Realize, keyed.Realize);
        Assert.Equal(contiguous.Release, keyed.Release);
    }

    [Fact]
    public void The_keys_overload_rejects_negative_indexes()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ViewportPlanner.Plan(new[] { 0, -1 }, newFirst: 0, newCount: 10, totalCount: 100));
    }

    // ---- ComputeWindow -----------------------------------------------------------------------

    [Fact]
    public void ComputeWindow_starts_at_the_first_row_for_a_zero_offset()
    {
        Assert.Equal((0, 5), ViewportPlanner.ComputeWindow(offsetY: 0, viewportHeight: 100, rowHeight: 24, rowCount: 10));
    }

    [Fact]
    public void ComputeWindow_moves_in_whole_rows()
    {
        Assert.Equal((1, 5), ViewportPlanner.ComputeWindow(24, 100, 24, 10));
        Assert.Equal((1, 5), ViewportPlanner.ComputeWindow(47.9, 100, 24, 10));   // still inside row 1
        Assert.Equal((2, 5), ViewportPlanner.ComputeWindow(48, 100, 24, 10));
    }

    [Fact]
    public void ComputeWindow_covers_partially_visible_rows()
    {
        Assert.Equal((0, 5), ViewportPlanner.ComputeWindow(0, 100, 24, 10));   // ceil(100/24)
        Assert.Equal((0, 4), ViewportPlanner.ComputeWindow(0, 96, 24, 10));    // exact fit
    }

    [Fact]
    public void ComputeWindow_clamps_to_the_last_window()
    {
        Assert.Equal((5, 5), ViewportPlanner.ComputeWindow(1_000, 100, 24, 10));
    }

    [Fact]
    public void ComputeWindow_keeps_the_first_row_when_the_viewport_exceeds_the_data()
    {
        // A 1000px viewport over 5 rows wants 42 rows; the window collapses onto all of them
        // starting at zero — the same clamp Plan applies, so the two always agree.
        Assert.Equal((0, 5), ViewportPlanner.ComputeWindow(50, 1_000, 24, 5));
    }

    [Fact]
    public void ComputeWindow_is_empty_without_data_or_viewport()
    {
        Assert.Equal((0, 0), ViewportPlanner.ComputeWindow(0, 100, 24, 0));
        Assert.Equal((0, 0), ViewportPlanner.ComputeWindow(0, 0, 24, 10));
    }

    [Fact]
    public void ComputeWindow_output_plans_cleanly_against_a_fresh_window()
    {
        var (first, count) = ViewportPlanner.ComputeWindow(48, 100, 24, 10);
        var plan = ViewportPlanner.Plan(oldFirst: 0, oldCount: 0, newFirst: first, newCount: count, totalCount: 10);

        Assert.Equal(Enumerable.Range(2, 5), plan.Realize);
        Assert.Empty(plan.Keep);
        Assert.Empty(plan.Release);
    }
}

// ---- ComputeVariableWindow --------------------------------------------------------------------

public class ComputeVariableWindowTests
{
    /// <summary>rowTops for [24, 180 (band), 24, 24]: tops = 0, 24, 204, 228, 252.</summary>
    private static readonly double[] Tops = [0, 24, 204, 228, 252];

    [Fact]
    public void A_zero_offset_starts_at_the_first_row()
    {
        Assert.Equal((0, 2), ViewportPlanner.ComputeVariableWindow(0, 100, Tops));   // row 0 + the band
    }

    [Fact]
    public void An_offset_inside_a_band_lands_on_the_band()
    {
        Assert.Equal((1, 1), ViewportPlanner.ComputeVariableWindow(100, 100, Tops));   // the band covers the whole viewport
    }

    [Fact]
    public void A_partially_visible_band_counts()
    {
        // Offset 20: row 0 ends at 24 (partially visible), the band starts at 24.
        var (first, count) = ViewportPlanner.ComputeVariableWindow(20, 10, Tops);
        Assert.Equal(0, first);
        Assert.Equal(2, count);
    }

    [Fact]
    public void A_short_tail_clamps()
    {
        Assert.Equal((3, 1), ViewportPlanner.ComputeVariableWindow(228, 500, Tops));   // only the last row remains
    }

    [Fact]
    public void A_viewport_taller_than_the_extent_yields_everything()
    {
        Assert.Equal((0, 4), ViewportPlanner.ComputeVariableWindow(0, 1000, Tops));
    }

    [Fact]
    public void A_zero_viewport_yields_no_rows()
    {
        Assert.Equal((0, 0), ViewportPlanner.ComputeVariableWindow(0, 0, Tops));
    }

    [Fact]
    public void An_offset_past_the_end_clamps_to_the_last_row_with_a_zero_count()
    {
        Assert.Equal((3, 0), ViewportPlanner.ComputeVariableWindow(252, 100, Tops));
    }
}
