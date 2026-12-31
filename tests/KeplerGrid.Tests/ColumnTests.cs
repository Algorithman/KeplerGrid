using System;
using System.Linq;
using KeplerGrid;
using Xunit;

namespace KeplerGrid.Tests;

/// <summary>
/// Column identity and order: <see cref="Column.VisiblePosition"/> is the display position
/// among its collection, movable and clamped; an unattached column has no position.
/// </summary>
public class ColumnTests
{
    private static ColumnCollection Columns(params string[] names)
    {
        var columns = new ColumnCollection();
        foreach (var name in names)
        {
            columns.Add(new Column { FieldName = name });
        }
        return columns;
    }

    private static string[] Order(ColumnCollection columns) => columns.Select(c => c.FieldName!).ToArray();

    [Fact]
    public void VisiblePosition_reads_the_display_position()
    {
        var columns = Columns("A", "B", "C");

        Assert.Equal(0, columns[0].VisiblePosition);
        Assert.Equal(2, columns[2].VisiblePosition);
        Assert.Equal(-1, new Column { FieldName = "X" }.VisiblePosition);
    }

    [Fact]
    public void Setting_VisiblePosition_moves_the_column()
    {
        var columns = Columns("A", "B", "C");

        columns[0].VisiblePosition = 2;

        Assert.Equal(["B", "C", "A"], Order(columns));
        Assert.Equal(2, columns[2].VisiblePosition);
    }

    [Fact]
    public void VisiblePosition_is_clamped_to_the_collection_bounds()
    {
        var columns = Columns("A", "B", "C");

        columns[0].VisiblePosition = 99;
        Assert.Equal(["B", "C", "A"], Order(columns));

        columns[2].VisiblePosition = -5;
        Assert.Equal(["A", "B", "C"], Order(columns));
    }

    [Fact]
    public void An_unattached_column_rejects_position_changes()
    {
        var column = new Column { FieldName = "X" };

        Assert.Throws<InvalidOperationException>(() => column.VisiblePosition = 0);
    }

    [Fact]
    public void Removing_a_column_detaches_it()
    {
        var columns = Columns("A", "B");
        var column = columns[0];

        columns.Remove(column);

        Assert.Equal(-1, column.VisiblePosition);
    }

    [Fact]
    public void Replacing_and_clearing_detach_the_old_columns()
    {
        var columns = Columns("A", "B");
        var replaced = columns[0];
        var kept = columns[1];

        columns[0] = new Column { FieldName = "C" };
        Assert.Equal(-1, replaced.VisiblePosition);
        Assert.Equal(0, columns[0].VisiblePosition);

        columns.Clear();
        Assert.Equal(-1, replaced.VisiblePosition);
        Assert.Equal(-1, kept.VisiblePosition);
    }

    [Fact]
    public void Sorting_starts_enabled_and_unsorted()
    {
        var column = new Column { FieldName = "A" };

        Assert.True(column.AllowSort);
        Assert.Equal(-1, column.SortingLevel);   // the grid mirrors the view's sort index into it
    }
}
