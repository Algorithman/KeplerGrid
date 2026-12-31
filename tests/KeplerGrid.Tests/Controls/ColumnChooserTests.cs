using System.Linq;
using KeplerGrid;
using KeplerGrid.Controls;
using Xunit;

namespace KeplerGrid.Tests.Controls;

/// <summary>
/// The column chooser's staging: sections split the columns, show/hide never moves a slot,
/// moves stay within their section of the flat order, Apply weaves the staged order over the
/// collection's original slots, and columns excluded through ShowInColumnChooser are untouched.
/// </summary>
public class ColumnChooserTests
{
    /// <summary>A, B, C visible; D hidden; E visible but not in the chooser.</summary>
    private static ColumnCollection Columns()
    {
        var columns = new ColumnCollection();
        foreach (var name in new[] { "A", "B", "C" })
        {
            columns.Add(new Column { FieldName = name });
        }

        columns.Add(new Column { FieldName = "D", Visible = false });
        columns.Add(new Column { FieldName = "E", ShowInColumnChooser = false });
        return columns;
    }

    private static string[] Order(ColumnCollection columns) => columns.Select(c => c.FieldName!).ToArray();

    private static string[] Visible(ColumnCollection columns) => columns.Where(c => c.Visible).Select(c => c.FieldName!).ToArray();

    [Fact]
    public void Sections_split_the_columns_and_exclude_the_unmanaged()
    {
        var chooser = new ColumnChooser(Columns());

        Assert.Equal(new[] { "A", "B", "C", "D" }, chooser.StagedColumns.Select(c => c.FieldName));
        Assert.Equal(new[] { "A", "B", "C" }, chooser.StagedVisibleColumns.Select(c => c.FieldName));
        Assert.Equal(new[] { "D" }, chooser.StagedHiddenColumns.Select(c => c.FieldName));
    }

    [Fact]
    public void Staging_changes_nothing_until_Apply()
    {
        var columns = Columns();
        var chooser = new ColumnChooser(columns);

        chooser.SetVisible(columns[1], false);   // hide B
        chooser.MoveUp(columns[0]);              // move A below B

        Assert.True(columns[1].Visible);         // the staged state has not landed
        Assert.Equal(new[] { "A", "B", "C", "D", "E" }, Order(columns));
    }

    [Fact]
    public void Hiding_keeps_the_column_in_its_slot()
    {
        var columns = Columns();
        var chooser = new ColumnChooser(columns);

        chooser.SetVisible(columns[1], false);   // B
        chooser.Apply();

        Assert.Equal(new[] { "A", "B", "C", "D", "E" }, Order(columns));
        Assert.Equal(new[] { "A", "C", "E" }, Visible(columns));
    }

    [Fact]
    public void Showing_returns_the_column_to_its_slot()
    {
        var columns = Columns();
        var chooser = new ColumnChooser(columns);

        chooser.SetVisible(columns[3], true);   // D
        chooser.Apply();

        Assert.Equal(new[] { "A", "B", "C", "D", "E" }, Order(columns));
        Assert.Equal(new[] { "A", "B", "C", "D", "E" }, Visible(columns));
    }

    [Fact]
    public void Moves_reorder_the_visible_section()
    {
        var columns = Columns();
        var chooser = new ColumnChooser(columns);

        Assert.True(chooser.MoveUp(columns[1]));   // B above A
        chooser.Apply();

        Assert.Equal(new[] { "B", "A", "C", "D", "E" }, Order(columns));
        Assert.Equal(new[] { "B", "A", "C", "E" }, Visible(columns));
    }

    [Fact]
    public void Moves_stay_within_their_section()
    {
        var columns = Columns();
        var chooser = new ColumnChooser(columns);

        chooser.SetVisible(columns[1], false);     // hide B: visible A, C, D; hidden B
        Assert.True(chooser.MoveDown(columns[0])); // A steps over B (the other section) to C
        chooser.Apply();

        // The flat staged order is the truth: A sits past C now, B's hidden slot shifted
        // with the flat order. D was hidden all along, E stays visible.
        Assert.Equal(new[] { "B", "C", "A", "D", "E" }, Order(columns));
        Assert.Equal(new[] { "C", "A", "E" }, Visible(columns));
    }

    [Fact]
    public void Hidden_columns_move_among_themselves()
    {
        var columns = Columns();
        var chooser = new ColumnChooser(columns);

        chooser.SetVisible(columns[0], false);   // hide A: hidden section A, D
        chooser.SetVisible(columns[1], false);   // hide B
        Assert.False(chooser.MoveUp(columns[0])); // A is first in the hidden section
        Assert.True(chooser.MoveUp(columns[3]));  // D steps over C (the other section) to B
        Assert.True(chooser.MoveUp(columns[3]));  // D above A

        chooser.Apply();
        Assert.Equal(new[] { "D", "A", "B", "C", "E" }, Order(columns));
        Assert.Equal(new[] { "C", "E" }, Visible(columns));
    }

    [Fact]
    public void The_section_edges_refuse_to_move()
    {
        var columns = Columns();
        var chooser = new ColumnChooser(columns);

        Assert.False(chooser.MoveUp(columns[0]));                     // first visible
        Assert.False(chooser.MoveDown(columns[3]));                   // last (hidden) section
        Assert.False(chooser.MoveDown(columns[2]));                   // past the hidden D: the section ends
    }

    [Fact]
    public void Unmanaged_columns_refuse_everything_and_survive_Apply()
    {
        var columns = Columns();
        var chooser = new ColumnChooser(columns);
        var unmanaged = columns[4];

        chooser.SetVisible(unmanaged, false);
        Assert.False(chooser.MoveUp(unmanaged));
        chooser.Apply();

        Assert.True(unmanaged.Visible);   // visibility untouched
        Assert.Equal(new[] { "A", "B", "C", "D", "E" }, Order(columns));   // slot untouched
    }

    [Fact]
    public void Unmanaged_columns_keep_their_slot_when_managed_ones_reorder()
    {
        var columns = new ColumnCollection
        {
            new Column { FieldName = "A" },
            new Column { FieldName = "U", ShowInColumnChooser = false },
            new Column { FieldName = "B" },
        };
        var chooser = new ColumnChooser(columns);

        Assert.True(chooser.MoveUp(columns[2]));   // B above A
        chooser.Apply();

        Assert.Equal(new[] { "B", "U", "A" }, Order(columns));   // U keeps the middle slot
    }

    [Fact]
    public void An_empty_collection_chooses_nothing_and_applies_cleanly()
    {
        var columns = new ColumnCollection();
        var chooser = new ColumnChooser(columns);

        Assert.Empty(chooser.StagedColumns);
        chooser.Apply();
        Assert.Empty(columns);
    }
}
