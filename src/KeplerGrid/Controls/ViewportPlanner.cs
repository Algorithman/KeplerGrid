namespace KeplerGrid.Controls;

/// <summary>
/// The outcome of comparing two viewport windows: which container slots are carried over
/// (recycled in place), which need fresh containers, and which are released back to the pool.
/// </summary>
/// <param name="Keep">Old slots still visible (their containers are reused untouched).</param>
/// <param name="Realize">New slots needing a container (reused from the pool or created).</param>
/// <param name="Release">Old slots no longer visible (containers returned to the pool).</param>
public readonly record struct ViewportPlan(
    IReadOnlyList<int> Keep,
    IReadOnlyList<int> Realize,
    IReadOnlyList<int> Release);

/// <summary>
/// The recycling decision engine behind row and column realization: compares the old and new
/// viewport windows and produces the minimal container churn. Pure logic, deliberately free of
/// Avalonia — the realisation panel (M9 part 3) executes the plan against its container pools,
/// and the same planner serves the fixed-region sub-panels and the per-column cell pools.
/// </summary>
public static class ViewportPlanner
{
    /// <summary>
    /// Plans the transition between two contiguous viewport windows. <paramref name="newFirst"/>
    /// is clamped so the window never starts beyond the data.
    /// </summary>
    public static ViewportPlan Plan(int oldFirst, int oldCount, int newFirst, int newCount, int totalCount) =>
        Plan(Enumerable.Range(oldFirst, oldCount).ToArray(), newFirst, newCount, totalCount);

    /// <summary>
    /// Plans the transition from an arbitrary set of realized slots — a contiguous window plus any
    /// slots pinned outside it (a row kept alive while it is being edited). <paramref name="newFirst"/>
    /// is clamped so the window never starts beyond the data. A pinned slot inside the new window is
    /// carried over, one outside it is released like any other; it is never realized twice.
    /// </summary>
    public static ViewportPlan Plan(IReadOnlyCollection<int> oldIndexes, int newFirst, int newCount, int totalCount)
    {
        ArgumentNullException.ThrowIfNull(oldIndexes);
        foreach (var index in oldIndexes)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(index);
        }

        ArgumentOutOfRangeException.ThrowIfNegative(newCount);
        ArgumentOutOfRangeException.ThrowIfNegative(totalCount);

        var maxFirst = Math.Max(0, totalCount - newCount);
        newFirst = Math.Clamp(newFirst, 0, maxFirst);

        // The window must never exceed the data: a short tail (or no data at all) shrinks it.
        newCount = Math.Min(newCount, Math.Max(0, totalCount - newFirst));

        var old = new HashSet<int>(oldIndexes);
        var news = new HashSet<int>(Enumerable.Range(newFirst, newCount));

        var keep = new List<int>(news.Where(old.Contains).OrderBy(i => i));
        var realize = new List<int>(news.Where(i => !old.Contains(i)).OrderBy(i => i));
        var release = new List<int>(old.Where(i => !news.Contains(i)).OrderBy(i => i));

        return new ViewportPlan(keep, realize, release);
    }

    /// <summary>
    /// Computes the row window a viewport needs: the first row index and how many rows cover the
    /// viewport, both clamped to the data. Pure arithmetic — the presenter feeds the result into
    /// <see cref="Plan"/> together with the window it currently has realized.
    /// </summary>
    /// <param name="offsetY">The vertical scroll offset in pixels.</param>
    /// <param name="viewportHeight">The visible height in pixels; zero yields an empty window.</param>
    /// <param name="rowHeight">The uniform row height; must be positive.</param>
    /// <param name="rowCount">The total number of rows.</param>
    /// <returns>The window as (first row index, row count).</returns>
    public static (int First, int Count) ComputeWindow(double offsetY, double viewportHeight, double rowHeight, int rowCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offsetY);
        ArgumentOutOfRangeException.ThrowIfNegative(viewportHeight);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(rowHeight);
        ArgumentOutOfRangeException.ThrowIfNegative(rowCount);

        var rawCount = (int)Math.Ceiling(viewportHeight / rowHeight);
        var maxFirst = Math.Max(0, rowCount - rawCount);
        var first = Math.Clamp((int)Math.Floor(offsetY / rowHeight), 0, maxFirst);
        var count = Math.Min(rawCount, rowCount - first);

        return (first, count);
    }

    /// <summary>
    /// The variable-height sibling of <see cref="ComputeWindow"/>: <paramref name="rowTops"/>
    /// holds each row's top offset (length rowCount + 1, rowTops[0] == 0, rowTops[^1] == total
    /// height), so detail bands of arbitrary height contribute their real size. The window is
    /// the first row containing or following <paramref name="offsetY"/> plus every row
    /// intersecting the viewport — a partially visible band counts.
    /// </summary>
    public static (int First, int Count) ComputeVariableWindow(double offsetY, double viewportHeight, double[] rowTops)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offsetY);
        ArgumentOutOfRangeException.ThrowIfNegative(viewportHeight);
        ArgumentNullException.ThrowIfNull(rowTops);
        if (rowTops.Length < 2)
        {
            throw new ArgumentException("rowTops must hold rowCount + 1 entries.", nameof(rowTops));
        }

        var rowCount = rowTops.Length - 1;

        // The first row whose top is >= offsetY: the upper bound over the tops (rowTops is
        // non-decreasing).
        var lo = 0;
        var hi = rowCount;
        while (lo < hi)
        {
            var mid = (lo + hi) / 2;
            if (rowTops[mid + 1] <= offsetY)
            {
                lo = mid + 1;
            }
            else
            {
                hi = mid;
            }
        }

        var first = Math.Min(lo, Math.Max(0, rowCount - 1));
        if (rowTops[rowCount] <= offsetY || viewportHeight <= 0)
        {
            return (first, 0);   // the offset is past the last row, or there is nothing to see
        }

        var bottom = offsetY + viewportHeight;
        var count = 1;
        var next = first + 1;
        while (next < rowCount && rowTops[next] < bottom)
        {
            count++;
            next++;
        }

        return (first, count);
    }
}
