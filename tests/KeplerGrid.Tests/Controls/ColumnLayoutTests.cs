using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using KeplerGrid;
using KeplerGrid.Controls;
using Xunit;

namespace KeplerGrid.Tests.Controls;

/// <summary>
/// The column layout engine: absolute widths keep their size, stars share the leftover space,
/// both clamped to Min/MaxWidth, invisible columns skipped. Pure — the presenter consumes slots.
/// </summary>
public class ColumnLayoutTests
{
    private static Column Pixel(string name, double width, double minWidth = 0, double maxWidth = double.PositiveInfinity, bool visible = true) =>
        new() { FieldName = name, Width = new GridLength(width), MinWidth = minWidth, MaxWidth = maxWidth, Visible = visible };

    private static Column Star(string name, double value = 1, double minWidth = 0, double maxWidth = double.PositiveInfinity) =>
        new() { FieldName = name, Width = new GridLength(value, GridUnitType.Star), MinWidth = minWidth, MaxWidth = maxWidth };

    private static string Field(ColumnSlot slot) => slot.Column.FieldName!;

    [Fact]
    public void Absolute_columns_keep_their_width_in_display_order()
    {
        var slots = ColumnLayout.Measure([Pixel("A", 100), Pixel("B", 50)], 300);

        Assert.Equal([("A", 0d, 100d), ("B", 100d, 50d)], slots.Select(s => (Field(s), s.X, s.Width)));
        Assert.Equal(150, ColumnLayout.TotalWidth(slots));
    }

    [Fact]
    public void Star_columns_share_the_space_proportionally()
    {
        var slots = ColumnLayout.Measure([Star("A", 1), Star("B", 2)], 300);

        Assert.Equal(100, slots[0].Width);
        Assert.Equal(200, slots[1].Width);
        Assert.Equal(300, ColumnLayout.TotalWidth(slots));
    }

    [Fact]
    public void Stars_split_the_space_left_by_absolute_columns()
    {
        var slots = ColumnLayout.Measure([Pixel("A", 100), Star("B", 1), Star("C", 1)], 300);

        Assert.Equal(100, slots[0].Width);
        Assert.Equal(100, slots[1].Width);
        Assert.Equal(100, slots[2].Width);
        Assert.Equal(300, ColumnLayout.TotalWidth(slots));
    }

    [Fact]
    public void A_star_floors_at_its_min_width()
    {
        var slots = ColumnLayout.Measure([Star("A", 1, minWidth: 50), Star("B", 1, minWidth: 50)], 40);

        Assert.Equal(50, slots[0].Width);
        Assert.Equal(50, slots[1].Width);
    }

    [Fact]
    public void A_star_is_capped_by_its_max_width()
    {
        var slots = ColumnLayout.Measure([Star("A", 1, maxWidth: 120)], 400);

        Assert.Equal(120, slots[0].Width);
    }

    [Fact]
    public void Absolute_widths_are_clamped_to_min_and_max()
    {
        var slots = ColumnLayout.Measure([Pixel("A", 10, minWidth: 30), Pixel("B", 500, maxWidth: 200)], 300);

        Assert.Equal(30, slots[0].Width);
        Assert.Equal(200, slots[1].Width);
    }

    [Fact]
    public void Invisible_columns_are_skipped()
    {
        var slots = ColumnLayout.Measure([Pixel("A", 100), Pixel("B", 50, visible: false), Pixel("C", 75)], 300);

        Assert.Equal(["A", "C"], slots.Select(Field));
        Assert.Equal([(0d, 100d), (100d, 75d)], slots.Select(s => (s.X, s.Width)));
    }

    [Fact]
    public void Pixels_exceeding_the_available_width_collapse_stars_to_their_min()
    {
        var slots = ColumnLayout.Measure([Pixel("A", 400), Star("B", 1, minWidth: 20)], 300);

        Assert.Equal(400, slots[0].Width);
        Assert.Equal(20, slots[1].Width);
        Assert.Equal(420, ColumnLayout.TotalWidth(slots));
    }

    [Fact]
    public void The_visible_range_follows_the_offset()
    {
        var slots = ColumnLayout.Measure(Enumerable.Range(0, 4).Select(i => Pixel(((char)('A' + i)).ToString(), 100)), 250);

        Assert.Equal((0, 3), ColumnLayout.GetVisibleRange(slots, 0, 250));
        Assert.Equal((1, 3), ColumnLayout.GetVisibleRange(slots, 100, 250));
        Assert.Equal((3, 1), ColumnLayout.GetVisibleRange(slots, 350, 250));
        Assert.Equal((0, 0), ColumnLayout.GetVisibleRange(slots, 1_000, 250));
        Assert.Equal((0, 0), ColumnLayout.GetVisibleRange(slots, 0, 0));
    }

    [Fact]
    public void An_empty_column_set_layouts_to_nothing()
    {
        var slots = ColumnLayout.Measure(Array.Empty<Column>(), 300);

        Assert.Empty(slots);
        Assert.Equal(0, ColumnLayout.TotalWidth(slots));
        Assert.Equal((0, 0), ColumnLayout.GetVisibleRange(slots, 0, 300));
    }

    // ---- Star redistribution ------------------------------------------------------------------

    [Fact]
    public void A_capped_star_redistributes_its_share_to_the_remaining_stars()
    {
        var slots = ColumnLayout.Measure([Star("A", 1, maxWidth: 50), Star("B", 1)], 300);

        Assert.Equal(50, slots[0].Width);
        Assert.Equal(250, slots[1].Width);
    }

    [Fact]
    public void A_floored_star_takes_what_the_others_give_up()
    {
        var slots = ColumnLayout.Measure([Star("A", 1, minWidth: 200), Star("B", 1)], 300);

        Assert.Equal(200, slots[0].Width);
        Assert.Equal(100, slots[1].Width);
    }

    [Fact]
    public void Redistribution_keeps_the_ratio_among_unclamped_stars()
    {
        var slots = ColumnLayout.Measure([Star("A", 2, maxWidth: 100), Star("B", 1), Star("C", 1)], 400);

        Assert.Equal(100, slots[0].Width);
        Assert.Equal(150, slots[1].Width);
        Assert.Equal(150, slots[2].Width);
    }

    [Fact]
    public void Chained_clamps_resolve_in_sequence()
    {
        var slots = ColumnLayout.Measure([Star("A", 1, maxWidth: 50), Star("B", 1, maxWidth: 60), Star("C", 1)], 300);

        Assert.Equal([50d, 60d, 190d], slots.Select(s => s.Width));
    }

    [Fact]
    public void Zero_weight_stars_still_clamp_to_their_min()
    {
        var slots = ColumnLayout.Measure([Star("A", 0, minWidth: 30), Star("B", 1)], 300);

        Assert.Equal(30, slots[0].Width);
        Assert.Equal(270, slots[1].Width);
    }

    // ---- Fixed region -------------------------------------------------------------------------

    [Fact]
    public void FixedWidth_sums_the_fixed_slots()
    {
        var slots = ColumnLayout.Measure(Enumerable.Range(0, 4).Select(i => Pixel(((char)('A' + i)).ToString(), 100)), 400);

        Assert.Equal(200, ColumnLayout.FixedWidth(slots, 2));
        Assert.Equal(0, ColumnLayout.FixedWidth(slots, 0));
        Assert.Equal(400, ColumnLayout.FixedWidth(slots, 99));   // clamped to the slot count
    }

    [Fact]
    public void The_visible_set_is_the_fixed_region_plus_the_scroll_window()
    {
        var slots = ColumnLayout.Measure(Enumerable.Range(0, 4).Select(i => Pixel(((char)('A' + i)).ToString(), 100)), 400);

        // Fixed 1, viewport 400: scroll window [100, 400) over the rest → B, C, D after A.
        Assert.Equal([0, 1, 2, 3], ColumnLayout.GetVisibleIndexes(slots, 1, 0, 400));
    }

    [Fact]
    public void The_scroll_window_shifts_with_the_offset()
    {
        var slots = ColumnLayout.Measure(Enumerable.Range(0, 8).Select(i => Pixel(((char)('A' + i)).ToString(), 100)), 400);

        // Fixed 2, viewport 400, offset 300: scroll window [500, 700) → F, G after A, B.
        Assert.Equal([0, 1, 5, 6], ColumnLayout.GetVisibleIndexes(slots, 2, 300, 400));
    }

    [Fact]
    public void Over_fixing_beyond_the_viewport_realizes_only_the_fixed_region()
    {
        var slots = ColumnLayout.Measure(Enumerable.Range(0, 4).Select(i => Pixel(((char)('A' + i)).ToString(), 100)), 250);

        // Fixed width 300 exceeds the 250 viewport: nothing scrollable remains visible.
        Assert.Equal([0, 1, 2], ColumnLayout.GetVisibleIndexes(slots, 3, 0, 250));
    }
}
