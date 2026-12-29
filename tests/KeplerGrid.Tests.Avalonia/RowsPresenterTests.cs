using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using KeplerGrid.Controls;
using KeplerGrid.Data;
using Xunit;

namespace KeplerGrid.Tests.Avalonia;

public class RowsPresenterTests
{
    private sealed class TestProvider : IRowProvider
    {
        public List<object> Items { get; set; } = new();
        public int Count => Items.Count;
        public object? GetItem(int index) => index >= 0 && index < Items.Count ? Items[index] : null;
        public RowKind GetRowKind(int index) => RowKind.Item;
        public int? GetItemIndex(int index) => index >= 0 && index < Items.Count ? index : null;
        public int? GetVisualRow(int viewIndex) => viewIndex >= 0 && viewIndex < Items.Count ? viewIndex : null;
        public List<(RowContainer Container, int Index)> Binds { get; } = new();
        public void BindItemRow(RowContainer container, int index) => Binds.Add((container, index));
        public void BindGroupRow(GroupRowContainer container, int index) { }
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
}
