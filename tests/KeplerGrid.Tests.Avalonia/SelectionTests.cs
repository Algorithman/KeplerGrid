using System.Collections.ObjectModel;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using KeplerGrid;
using KeplerGrid.Controls;
using KeplerGrid.Data;
using Xunit;

namespace KeplerGrid.Tests.Avalonia;

/// <summary>
/// The selection model wired into the grid: the API (SelectAll, the mutable SelectedItems,
/// SelectedItem/Index, Add/RemoveFromSelection) drives the engine and the realized rows and
/// cells follow; the cancelable changing event blocks; sorts remap the selection by item
/// identity; live source changes shift it; the unit switch starts clean; SelectedItemsSource
/// is adopted and mirrored.
/// </summary>
public class SelectionTests
{
    private static ObservableCollection<ControlPerson> People(params int[] ids) =>
        new(ids.Select(id => new ControlPerson { Id = id, Name = $"Person {id}", Age = 20 + id }));

    private static ObservableCollection<CellRow> CellRows(int count) =>
        new(Enumerable.Range(1, count).Select(i => new CellRow { F0 = $"R{i}", F1 = $"V{i}", F2 = $"W{i}", F3 = $"X{i}" }));

    private static KeplerGrid Grid<T>(ObservableCollection<T> items, int columns = 3)
    {
        var grid = new KeplerGrid();
        foreach (var i in Enumerable.Range(0, columns))
        {
            grid.Columns.Add(new Column { FieldName = $"F{i}", Width = new GridLength(100) });
        }

        grid.ItemsSource = items;
        return grid;
    }

    private static Window Host(KeplerGrid grid, double height = 120)
    {
        var window = new Window { Width = 400, Height = height, Content = grid };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static string[] SelectedShape(KeplerGrid grid) =>
        grid.SelectedItemRanges.Select(r => r.ToString()).ToArray();

    [AvaloniaFact]
    public void SelectAll_selects_every_row_and_fills_SelectedItems()
    {
        var people = People(1, 2, 3, 4, 5);
        var grid = Grid(people);
        var window = Host(grid);

        grid.SelectAll();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(["0..4"], SelectedShape(grid));
        Assert.Equal(5, grid.SelectedItems.Count);
        Assert.Equal(0, grid.SelectedIndex);
        Assert.Equal(people[0], grid.SelectedItem);
        Assert.All(grid.Rows!.RealizedRows, row => Assert.True(row.IsSelected));
    }

    [AvaloniaFact]
    public void SelectedItems_writes_drive_the_selection()
    {
        var people = People(1, 2, 3);
        var grid = Grid(people);
        var window = Host(grid);

        grid.SelectedItems.Add(people[2]);
        grid.SelectedItems.Add(people[0]);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(["0", "2"], SelectedShape(grid));
        Assert.All(grid.Rows!.RealizedRows, row => Assert.Equal(row.Index is 0 or 2, row.IsSelected));

        grid.RemoveFromSelection(people[0]);
        Assert.Equal(["2"], SelectedShape(grid));
    }

    [AvaloniaFact]
    public void Single_mode_replaces_on_every_write()
    {
        var people = People(1, 2, 3);
        var grid = Grid(people);
        grid.SelectionMode = SelectionMode.Single;
        var window = Host(grid);

        grid.SelectedItems.Add(people[0]);
        grid.SelectedItems.Add(people[1]);

        Assert.Equal(["1"], SelectedShape(grid));
        Assert.Single(grid.SelectedItems);
    }

    [AvaloniaFact]
    public void A_canceled_SelectionChanging_keeps_the_selection()
    {
        var people = People(1, 2, 3);
        var grid = Grid(people);
        grid.SelectionChanging += (_, e) => e.Cancel = true;
        var window = Host(grid);

        grid.SelectAll();

        Assert.Empty(SelectedShape(grid));
        Assert.Empty(grid.SelectedItems);
        Assert.All(grid.Rows!.RealizedRows, row => Assert.False(row.IsSelected));
    }

    [AvaloniaFact]
    public void SelectionChanged_reports_the_delta()
    {
        var people = People(1, 2, 3);
        var grid = Grid(people);
        var window = Host(grid);

        IReadOnlyList<IndexRange> added = Array.Empty<IndexRange>();
        IReadOnlyList<IndexRange> removed = Array.Empty<IndexRange>();
        var after = 0;
        grid.SelectionChanged += (_, e) => { added = e.AddedRows; removed = e.RemovedRows; };
        grid.AfterSelectionChanged += (_, _) => after++;

        grid.SelectedItems.Add(people[1]);
        Assert.Equal(["1"], added.Select(r => r.ToString()));
        Assert.Empty(removed);
        Assert.Equal(1, after);

        grid.SelectAll();
        Assert.Equal(["0", "2"], added.Select(r => r.ToString()));   // exact: only the uncovered parts
        Assert.Equal(["0..2"], SelectedShape(grid));   // state is the full range regardless
        Assert.Equal(2, after);
    }

    [AvaloniaFact]
    public void A_sort_preserves_the_selection_by_identity()
    {
        var people = People(2, 1, 3);   // out of order on purpose
        var grid = Grid(people);
        var window = Host(grid);

        grid.SelectedItems.Add(people[0]);   // Id 2, view index 0
        Assert.Equal(0, grid.SelectedIndex);

        grid.View.SortDescriptions.Add(new SortDescription("Name", SortDirection.Ascending));
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(1, grid.SelectedIndex);   // "Person 2" moved behind "Person 1"
        Assert.Equal(people[0], grid.SelectedItem);
        Assert.All(grid.Rows!.RealizedRows, row => Assert.Equal(ReferenceEquals(row.Item, people[0]), row.IsSelected));
    }

    [AvaloniaFact]
    public void Live_inserts_and_removes_shift_the_selection()
    {
        var people = People(1, 2, 3);
        var grid = Grid(people);
        var window = Host(grid);

        var selected = people[1];

        grid.SelectedItems.Add(selected);

        var inserted = new ControlPerson { Id = 9, Name = "Person 9", Age = 29 };
        people.Insert(0, inserted);   // shifts everything down
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(2, grid.SelectedIndex);
        Assert.Equal(selected, grid.SelectedItem);   // still the same item

        people.RemoveAt(0);   // the shift rolls back
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(1, grid.SelectedIndex);

        people.Remove(selected);   // the selected item itself leaves
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(SelectedShape(grid));
        Assert.Empty(grid.SelectedItems);
    }

    [AvaloniaFact]
    public void Cell_unit_selects_cells_not_rows()
    {
        var rows = CellRows(3);
        var grid = Grid(rows, columns: 4);
        grid.SelectionUnit = SelectionUnit.Cell;
        var window = Host(grid);

        grid.SelectAll();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(12, grid.SelectedCellRanges.Sum(r => r.Rows.Count * r.Columns.Count));
        var row = grid.Rows!.RealizedRows.First();
        Assert.False(row.IsSelected);
        Assert.All(row.Cells, cell => Assert.True(cell.IsSelected));
    }

    [AvaloniaFact]
    public void Switching_the_unit_clears_the_selection()
    {
        var people = People(1, 2, 3);
        var grid = Grid(people);
        var window = Host(grid);

        grid.SelectAll();
        Assert.NotEmpty(SelectedShape(grid));

        grid.SelectionUnit = SelectionUnit.Cell;

        Assert.Empty(SelectedShape(grid));
        Assert.Empty(grid.SelectedItems);
    }

    [AvaloniaFact]
    public void Recycled_rows_are_re_stamped_with_their_selection()
    {
        var rows = CellRows(30);
        var grid = Grid(rows, columns: 1);
        var window = Host(grid, height: 120);

        grid.SelectedItems.Add(rows[0]);
        grid.SelectedItems.Add(rows[29]);

        grid.Rows!.Offset = new Vector(0, 10_000);   // clamped to the bottom: row 29 on screen, row 0 recycled
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(grid.Rows.RealizedRows, row => row.Index == 29 && row.IsSelected);

        grid.Rows.Offset = new Vector(0, 0);
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(grid.Rows.RealizedRows, row => row.Index == 0 && row.IsSelected);
        Assert.DoesNotContain(grid.Rows.RealizedRows, row => row.Index == 29 && row.IsSelected);
    }

    [AvaloniaFact]
    public void SelectedItemsSource_is_adopted_and_mirrored()
    {
        var people = People(1, 2, 3, 4, 5);
        var grid = Grid(people);
        var window = Host(grid);

        var source = new ObservableCollection<ControlPerson> { people[3] };
        grid.SelectedItemsSource = source;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(["3"], SelectedShape(grid));

        grid.SelectAll();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(5, source.Count);   // mirrored back into the bound collection
        Assert.Equal(5, grid.SelectedItems.Count);
    }
}
