using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;

namespace KeplerGrid;

/// <summary>What a grid selects: whole rows, or individual cells.</summary>
public enum SelectionUnit
{
    Row,
    Cell
}

/// <summary>Whether selection is one row/cell at a time or ranges with Shift/Ctrl as usual.</summary>
public enum SelectionMode
{
    Single,
    Extended
}

/// <summary>The gesture or API call a selection change came from.</summary>
public enum SelectionReason
{
    Programmatic,
    PointerClick,
    RubberBand,
    Keyboard,
    SourceShift
}

/// <summary>An inclusive index range <c>[From..To]</c>. The base unit of selection state.</summary>
public readonly struct IndexRange : IEquatable<IndexRange>
{
    public IndexRange(int from, int to)
    {
        if (to < from)
        {
            throw new ArgumentException("A range's end cannot precede its start.", nameof(to));
        }

        From = from;
        To = to;
    }

    public int From { get; }

    public int To { get; }

    public int Count => To - From + 1;

    public bool Contains(int index) => index >= From && index <= To;

    public bool Intersects(IndexRange other) => From <= other.To && To >= other.From;

    public bool Equals(IndexRange other) => From == other.From && To == other.To;

    public override bool Equals(object? obj) => obj is IndexRange other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(From, To);

    public override string ToString() => Count == 1 ? $"{From}" : $"{From}..{To}";
}

/// <summary>An inclusive rectangular selection span: item indexes × column indexes.</summary>
/// <remarks>Column indexes are positions in the grid's column collection, so they keep their
/// meaning when columns are hidden and shift only when the collection itself changes.</remarks>
public readonly struct CellRange : IEquatable<CellRange>
{
    public CellRange(IndexRange rows, IndexRange columns)
    {
        Rows = rows;
        Columns = columns;
    }

    public CellRange(int row, int column)
        : this(new IndexRange(row, row), new IndexRange(column, column))
    {
    }

    public IndexRange Rows { get; }

    public IndexRange Columns { get; }

    public bool Contains(int rowIndex, int columnIndex) =>
        Rows.Contains(rowIndex) && Columns.Contains(columnIndex);

    public bool IntersectsRows(IndexRange rows) => Rows.Intersects(rows);

    public bool Equals(CellRange other) => Rows.Equals(other.Rows) && Columns.Equals(other.Columns);

    public override bool Equals(object? obj) => obj is CellRange other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(Rows, Columns);

    public override string ToString() => $"rows {Rows} × columns {Columns}";
}

/// <summary>Data for the selection events: the added/removed spans of the change, per dimension.</summary>
/// <remarks>
/// Row deltas and cell removals are exact. Cell additions are coarse: an additive span reports
/// the whole span as added even when parts of it were selected already, and a replace reports
/// the previous selection wholesale as removed. Refine when a consumer needs per-cell precision.
/// </remarks>
public class SelectionChangingEventArgs : CancelEventArgs
{
    public SelectionChangingEventArgs(
        IReadOnlyList<IndexRange> addedRows,
        IReadOnlyList<IndexRange> removedRows,
        IReadOnlyList<CellRange> addedCells,
        IReadOnlyList<CellRange> removedCells,
        SelectionReason reason)
    {
        AddedRows = addedRows;
        RemovedRows = removedRows;
        AddedCells = addedCells;
        RemovedCells = removedCells;
        Reason = reason;
    }

    public IReadOnlyList<IndexRange> AddedRows { get; }

    public IReadOnlyList<IndexRange> RemovedRows { get; }

    public IReadOnlyList<CellRange> AddedCells { get; }

    public IReadOnlyList<CellRange> RemovedCells { get; }

    public SelectionReason Reason { get; }
}

/// <summary>Raised after an applied selection change, carrying the same delta as the changing event.</summary>
public class SelectionChangedEventArgs : SelectionChangingEventArgs
{
    public SelectionChangedEventArgs(
        IReadOnlyList<IndexRange> addedRows,
        IReadOnlyList<IndexRange> removedRows,
        IReadOnlyList<CellRange> addedCells,
        IReadOnlyList<CellRange> removedCells,
        SelectionReason reason)
        : base(addedRows, removedRows, addedCells, removedCells, reason)
    {
    }
}

/// <summary>
/// The selection state machine behind the grid: row and cell ranges, the standard set, toggle
/// and range operations with cancelable changing/changed events, and the index arithmetic that
/// keeps ranges aligned when the source inserts or removes items. Index-only — it knows
/// nothing about items or columns; the grid owns both mappings and the policy (unit, mode,
/// Single-mode collapse) and calls in with resolved indexes.
/// </summary>
/// <remarks>
/// The structural operations (<see cref="ItemsInserted"/>, <see cref="ItemsRemoved"/>,
/// <see cref="ResetRows"/>, <see cref="ResetCells"/>) shift or replace state without raising
/// events — the caller repaints and syncs its own projections. Everything interactive goes
/// through <see cref="SelectionChanging"/> (cancelable) → mutate → <see cref="SelectionChanged"/>
/// → <see cref="AfterSelectionChanged"/>.
/// </remarks>
public sealed class SelectionModel
{
    private List<IndexRange> _rows = new();
    private List<CellRange> _cells = new();

    /// <summary>Raised before a selection change; cancel to keep the current selection.</summary>
    public event EventHandler<SelectionChangingEventArgs>? SelectionChanging;

    /// <summary>Raised after an applied selection change, with the same delta.</summary>
    public event EventHandler<SelectionChangedEventArgs>? SelectionChanged;

    /// <summary>Raised after every applied change, with no payload.</summary>
    public event EventHandler? AfterSelectionChanged;

    /// <summary>The selected row ranges, sorted and merged.</summary>
    public IReadOnlyList<IndexRange> Rows => _rows;

    /// <summary>The selected cell ranges, sorted by rows then columns.</summary>
    public IReadOnlyList<CellRange> Cells => _cells;

    public bool IsRowSelected(int index) => _rows.Any(r => r.Contains(index));

    public bool IsCellSelected(int rowIndex, int columnIndex) =>
        _cells.Any(r => r.Contains(rowIndex, columnIndex));

    /// <summary>How many row indexes are selected (cell unit: the rows any selected cell touches).</summary>
    public int SelectedRowCount => CoveredRows.Sum(r => r.Count);

    /// <summary>The flattened selected row indexes (cell unit: rows covered by selected cells).</summary>
    public IEnumerable<int> SelectedRowIndexes => CoveredRows.SelectMany(r => Enumerable.Range(r.From, r.Count));

    /// <summary>The row selection normalized into merged ranges; in cell use, the rows any selected cell touches.</summary>
    public IReadOnlyList<IndexRange> CoveredRows =>
        _cells.Count > 0 ? NormalizeRowRanges(_cells.Select(c => c.Rows).ToList()) : _rows;

    public int FirstSelectedRowIndex => CoveredRows.Count > 0 ? CoveredRows[0].From : -1;

    public bool HasSelection => _rows.Count > 0 || _cells.Count > 0;

    /// <summary>
    /// How completely <paramref name="rows"/> is selected (the row dimension; in cell use, the
    /// rows any selected cell touches) — the three states a group header renders for its members.
    /// </summary>
    public SelectionCoverage CoverageOf(IndexRange rows)
    {
        var covered = 0;
        foreach (var range in CoveredRows)
        {
            var from = Math.Max(range.From, rows.From);
            var to = Math.Min(range.To, rows.To);
            if (from <= to)
            {
                covered += to - from + 1;
            }
        }

        return covered == 0 ? SelectionCoverage.None
            : covered == rows.Count ? SelectionCoverage.All
            : SelectionCoverage.Partial;
    }

    // ---- Row operations ----------------------------------------------------------------------

    public bool ReplaceRows(int index, SelectionReason reason) => ReplaceRows(new IndexRange(index, index), reason);

    /// <summary>Replaces the whole selection with <paramref name="range"/>; the added span is reported whole.</summary>
    public bool ReplaceRows(IndexRange range, SelectionReason reason)
    {
        var removed = _rows.ToList();
        return CommitRows([range], [range], removed, reason);
    }

    public bool ToggleRow(int index, SelectionReason reason)
    {
        if (IsRowSelected(index))
        {
            return RemoveRows(new IndexRange(index, index), reason);
        }

        return AddRows(new IndexRange(index, index), reason);
    }

    public bool AddRows(IndexRange range, SelectionReason reason)
    {
        var added = SubtractFromSpan(range, _rows);
        if (added.Count == 0)
        {
            return false;
        }

        var newState = NormalizeRowRanges(_rows.Append(range).ToList());
        return CommitRows(newState, added, Array.Empty<IndexRange>(), reason);
    }

    public bool RemoveRows(IndexRange span, SelectionReason reason)
    {
        var removed = IntersectSpan(span, _rows);
        if (removed.Count == 0)
        {
            return false;
        }

        var newState = CutSpan(_rows, span);
        return CommitRows(newState, Array.Empty<IndexRange>(), removed, reason);
    }

    public bool SelectAllRows(int itemCount, SelectionReason reason) => itemCount > 0
        ? AddRows(new IndexRange(0, itemCount - 1), reason)
        : ClearRows(reason);

    /// <summary>
    /// Replaces the whole selection with a set of ranges (normalized and merged); the added
    /// span is reported whole and the previous selection as removed, like every replace.
    /// </summary>
    public bool ReplaceRows(IReadOnlyList<IndexRange> ranges, SelectionReason reason)
    {
        var normalized = NormalizeRowRanges(ranges.ToList());
        var removed = _rows.ToList();
        return CommitRows(normalized, normalized, removed, reason);
    }

    /// <summary>Cuts every span out of the selection (exact removed delta over all spans).</summary>
    public bool RemoveRows(IReadOnlyList<IndexRange> spans, SelectionReason reason)
    {
        List<IndexRange> removed = new();
        foreach (var span in spans)
        {
            removed.AddRange(IntersectSpan(span, _rows));
        }

        if (removed.Count == 0)
        {
            return false;
        }

        var newState = _rows.ToList();
        foreach (var span in spans)
        {
            newState = CutSpan(newState, span);
        }

        return CommitRows(newState, Array.Empty<IndexRange>(), removed, reason);
    }

    public bool ClearRows(SelectionReason reason)
    {
        if (_rows.Count == 0)
        {
            return false;
        }

        var removed = _rows.ToList();
        return CommitRows(new List<IndexRange>(), Array.Empty<IndexRange>(), removed, reason);
    }

    // ---- Cell operations ---------------------------------------------------------------------

    public bool ReplaceCells(int rowIndex, int columnIndex, SelectionReason reason) =>
        ReplaceCells(new CellRange(rowIndex, columnIndex), reason);

    /// <summary>Replaces the whole cell selection with <paramref name="range"/>.</summary>
    public bool ReplaceCells(CellRange range, SelectionReason reason)
    {
        var removed = _cells.ToList();
        return CommitCells([range], [range], removed, reason);
    }

    public bool ToggleCell(int rowIndex, int columnIndex, SelectionReason reason)
    {
        if (IsCellSelected(rowIndex, columnIndex))
        {
            return RemoveCells(new CellRange(rowIndex, columnIndex), reason);
        }

        return AddCells(new CellRange(rowIndex, columnIndex), reason);
    }

    public bool AddCells(CellRange range, SelectionReason reason)
    {
        if (range.Rows.Count == 1 && range.Columns.Count == 1 && IsCellSelected(range.Rows.From, range.Columns.From))
        {
            return false;   // a single already-selected cell adds nothing
        }

        var newState = NormalizeCellRanges(_cells.Append(range).ToList());
        return CommitCells(newState, [range], Array.Empty<CellRange>(), reason);
    }

    /// <summary>Cuts the span out of the cell selection (rectangle subtraction, exact removed delta).</summary>
    public bool RemoveCells(CellRange span, SelectionReason reason)
    {
        List<CellRange> removed = new();
        foreach (var range in _cells)
        {
            if (range.IntersectsRows(span.Rows) && range.Columns.Intersects(span.Columns))
            {
                removed.Add(Overlap(range, span));
            }
        }

        if (removed.Count == 0)
        {
            return false;
        }

        return CommitCells(CutCellSpan(_cells, span), Array.Empty<CellRange>(), removed, reason);
    }

    public bool ClearCells(SelectionReason reason)
    {
        if (_cells.Count == 0)
        {
            return false;
        }

        var removed = _cells.ToList();
        return CommitCells(new List<CellRange>(), Array.Empty<CellRange>(), removed, reason);
    }

    /// <summary>Clears both dimensions (a unit switch, a full deselect).</summary>
    public bool Clear(SelectionReason reason)
    {
        var changedRows = ClearRows(reason);
        var changedCells = ClearCells(reason);
        return changedRows || changedCells;
    }

    // ---- Structural shifts (silent) ----------------------------------------------------------

    /// <summary>Shifts the selection after <paramref name="count"/> items were inserted at <paramref name="index"/>.</summary>
    public void ItemsInserted(int index, int count)
    {
        if (count <= 0)
        {
            return;
        }

        _rows = _rows.Select(r => ShiftOne(r, index, count)).ToList();
        if (_cells.Count > 0)
        {
            _cells = _cells
                .Select(c => new CellRange(ShiftOne(c.Rows, index, count), c.Columns))
                .ToList();
        }
    }

    /// <summary>Shifts the selection after <paramref name="count"/> items were removed at <paramref name="index"/>.</summary>
    public void ItemsRemoved(int index, int count)
    {
        if (count <= 0)
        {
            return;
        }

        _rows = NormalizeRowRanges(CutAndShiftRows(_rows, index, count));
        if (_cells.Count > 0)
        {
            _cells = _cells
                .Select(c => (Parts: CutAndShiftOne(c.Rows, index, count).ToList(), c.Columns))
                .Where(p => p.Parts.Count > 0)
                .Select(p => new CellRange(p.Parts[0], p.Columns))
                .ToList();
        }
    }

    /// <summary>Silently replaces the row selection with <paramref name="indexes"/> — how a view reset remaps by item identity.</summary>
    public void ResetRows(IEnumerable<int> indexes) =>
        _rows = NormalizeRowRanges(indexes.Select(i => new IndexRange(i, i)).ToList());

    /// <summary>Silently replaces the cell selection with <paramref name="ranges"/>.</summary>
    public void ResetCells(IEnumerable<CellRange> ranges) => _cells = ranges.ToList();

    /// <summary>Silently empties the selection.</summary>
    public void Reset()
    {
        _rows = new List<IndexRange>();
        _cells = new List<CellRange>();
    }

    // ---- Commit ------------------------------------------------------------------------------

    private bool CommitRows(
        IReadOnlyList<IndexRange> newState,
        IReadOnlyList<IndexRange> added,
        IReadOnlyList<IndexRange> removed,
        SelectionReason reason)
    {
        var changing = new SelectionChangingEventArgs(added, removed, Array.Empty<CellRange>(), Array.Empty<CellRange>(), reason);
        SelectionChanging?.Invoke(this, changing);
        if (changing.Cancel)
        {
            return false;
        }

        _rows = newState.ToList();
        SelectionChanged?.Invoke(this, new SelectionChangedEventArgs(added, removed, Array.Empty<CellRange>(), Array.Empty<CellRange>(), reason));
        AfterSelectionChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    private bool CommitCells(
        IReadOnlyList<CellRange> newState,
        IReadOnlyList<CellRange> added,
        IReadOnlyList<CellRange> removed,
        SelectionReason reason)
    {
        var changing = new SelectionChangingEventArgs(Array.Empty<IndexRange>(), Array.Empty<IndexRange>(), added, removed, reason);
        SelectionChanging?.Invoke(this, changing);
        if (changing.Cancel)
        {
            return false;
        }

        _cells = newState.ToList();
        SelectionChanged?.Invoke(this, new SelectionChangedEventArgs(Array.Empty<IndexRange>(), Array.Empty<IndexRange>(), added, removed, reason));
        AfterSelectionChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    // ---- 1-D range algebra -------------------------------------------------------------------

    internal static List<IndexRange> NormalizeRowRanges(List<IndexRange> ranges)
    {
        var sorted = ranges.OrderBy(r => r.From).ToList();
        List<IndexRange> merged = new();
        foreach (var range in sorted)
        {
            if (merged.Count > 0 && range.From <= merged[^1].To + 1)
            {
                var last = merged[^1];
                if (range.To > last.To)
                {
                    merged[^1] = new IndexRange(last.From, range.To);
                }
            }
            else
            {
                merged.Add(range);
            }
        }

        return merged;
    }

    internal static List<CellRange> NormalizeCellRanges(List<CellRange> ranges)
    {
        var sorted = ranges.OrderBy(r => r.Rows.From).ThenBy(r => r.Columns.From).ToList();
        List<CellRange> merged = new();
        foreach (var range in sorted)
        {
            if (merged.Count > 0
                && merged[^1].Rows.Equals(range.Rows)
                && range.Columns.From <= merged[^1].Columns.To + 1)
            {
                var last = merged[^1];
                if (range.Columns.To > last.Columns.To)
                {
                    merged[^1] = new CellRange(last.Rows, new IndexRange(last.Columns.From, range.Columns.To));
                }
            }
            else
            {
                merged.Add(range);
            }
        }

        return merged;
    }

    /// <summary>The parts of <paramref name="span"/> not already covered by <paramref name="ranges"/> (sorted, merged).</summary>
    private static IReadOnlyList<IndexRange> SubtractFromSpan(IndexRange span, IReadOnlyList<IndexRange> ranges)
    {
        List<IndexRange> parts = new();
        var cursor = span.From;
        foreach (var range in ranges.OrderBy(r => r.From))
        {
            if (range.To < cursor)
            {
                continue;
            }

            if (range.From > cursor)
            {
                parts.Add(new IndexRange(cursor, Math.Min(range.From - 1, span.To)));
            }

            if (range.To >= span.To)
            {
                return parts.Where(p => p.From <= p.To).ToList();
            }

            cursor = range.To + 1;
        }

        if (cursor <= span.To)
        {
            parts.Add(new IndexRange(cursor, span.To));
        }

        return parts.Where(p => p.From <= p.To).ToList();
    }

    /// <summary>The parts of <paramref name="ranges"/> inside <paramref name="span"/>.</summary>
    private static IReadOnlyList<IndexRange> IntersectSpan(IndexRange span, IReadOnlyList<IndexRange> ranges)
    {
        List<IndexRange> parts = new();
        foreach (var range in ranges)
        {
            var from = Math.Max(range.From, span.From);
            var to = Math.Min(range.To, span.To);
            if (from <= to)
            {
                parts.Add(new IndexRange(from, to));
            }
        }

        return parts;
    }

    /// <summary><paramref name="ranges"/> with everything inside <paramref name="span"/> cut out (ranges split around it).</summary>
    private static List<IndexRange> CutSpan(IReadOnlyList<IndexRange> ranges, IndexRange span)
    {
        List<IndexRange> result = new();
        foreach (var range in ranges)
        {
            if (range.To < span.From || range.From > span.To)
            {
                result.Add(range);
                continue;
            }

            if (range.From < span.From)
            {
                result.Add(new IndexRange(range.From, span.From - 1));
            }

            if (range.To > span.To)
            {
                result.Add(new IndexRange(span.To + 1, range.To));
            }
        }

        return result;
    }

    private static IndexRange ShiftOne(IndexRange range, int index, int count) =>
        range.From >= index ? new IndexRange(range.From + count, range.To + count)
            : range.To >= index ? new IndexRange(range.From, range.To + count)
            : range;

    /// <summary>The rectangular intersection of two cell ranges.</summary>
    private static CellRange Overlap(CellRange a, CellRange b) => new(
        new IndexRange(Math.Max(a.Rows.From, b.Rows.From), Math.Min(a.Rows.To, b.Rows.To)),
        new IndexRange(Math.Max(a.Columns.From, b.Columns.From), Math.Min(a.Columns.To, b.Columns.To)));

    /// <summary><paramref name="ranges"/> with <paramref name="span"/> cut out: each intersecting
    /// rectangle splits into its up-to-four outside strips.</summary>
    private static List<CellRange> CutCellSpan(IReadOnlyList<CellRange> ranges, CellRange span)
    {
        List<CellRange> result = new();
        foreach (var range in ranges)
        {
            if (!range.IntersectsRows(span.Rows) || !range.Columns.Intersects(span.Columns))
            {
                result.Add(range);
                continue;
            }

            var rowOverlapFrom = Math.Max(range.Rows.From, span.Rows.From);
            var rowOverlapTo = Math.Min(range.Rows.To, span.Rows.To);

            if (range.Rows.From < span.Rows.From)
            {
                result.Add(new CellRange(new IndexRange(range.Rows.From, span.Rows.From - 1), range.Columns));
            }

            if (range.Rows.To > span.Rows.To)
            {
                result.Add(new CellRange(new IndexRange(span.Rows.To + 1, range.Rows.To), range.Columns));
            }

            if (range.Columns.From < span.Columns.From)
            {
                result.Add(new CellRange(new IndexRange(rowOverlapFrom, rowOverlapTo), new IndexRange(range.Columns.From, span.Columns.From - 1)));
            }

            if (range.Columns.To > span.Columns.To)
            {
                result.Add(new CellRange(new IndexRange(rowOverlapFrom, rowOverlapTo), new IndexRange(span.Columns.To + 1, range.Columns.To)));
            }
        }

        return result;
    }

    private static List<IndexRange> CutAndShiftRows(IReadOnlyList<IndexRange> ranges, int index, int count) =>
        ranges.SelectMany(r => CutAndShiftOne(r, index, count)).ToList();

    /// <summary>The parts of one range that survive removing <c>[index..index+count-1]</c>, re-indexed after the removal.</summary>
    private static IEnumerable<IndexRange> CutAndShiftOne(IndexRange range, int index, int count)
    {
        if (range.From <= index - 1)
        {
            yield return new IndexRange(range.From, Math.Min(range.To, index - 1));   // below the cut: keeps its indexes
        }

        if (range.To >= index + count)
        {
            var from = Math.Max(range.From, index + count) - count;   // above the cut: shifts down by count
            yield return new IndexRange(from, range.To - count);
        }
    }
}
