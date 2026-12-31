using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using KeplerGrid.Controls;
using KeplerGrid.Data;

namespace KeplerGrid;

/// <summary>
/// The grid's built-in search: Ctrl+F opens the search strip (<see cref="OpenSearch"/>), typing
/// searches incrementally with a 250 ms debounce, F3 / Shift+F3 walk the matches. The match is
/// a case-insensitive "contains" over the cells' display text. Matching cells highlight
/// (backdrops the theme feeds), collapsed groups containing matches expand — and collapse back
/// when the search ends — and the currency moves to the current match without changing the
/// selection. The scan over big views runs in slices of at most 100 ms, resuming on the
/// dispatcher between slices.
/// </summary>
public partial class KeplerGrid
{
    /// <summary>Whether Ctrl+F opens the search strip. Default <see langword="true"/>.</summary>
    public static readonly StyledProperty<bool> AllowSearchProperty =
        AvaloniaProperty.Register<KeplerGrid, bool>(nameof(AllowSearch), defaultValue: true);

    /// <summary>The text the search looks for; the strip's box binds it two-way. Setting it restarts the debounced search.</summary>
    public static readonly StyledProperty<string> SearchTextProperty =
        AvaloniaProperty.Register<KeplerGrid, string>(nameof(SearchText), defaultValue: string.Empty);

    /// <summary>The debounce before a text change starts a scan.</summary>
    internal static readonly TimeSpan SearchDebounce = TimeSpan.FromMilliseconds(250);

    /// <summary>How long one scan slice may run before the rest resumes on the dispatcher.</summary>
    internal static readonly TimeSpan ScanSlice = TimeSpan.FromMilliseconds(100);

    private bool _isSearchOpen;
    private DispatcherTimer? _searchDebounce;
    private readonly List<(int Row, int Column)> _searchMatches = new();
    private readonly HashSet<(int Row, int Column)> _searchMatchSet = new();
    private readonly HashSet<object> _searchMatchItems = new();
    private readonly List<Group> _groupsExpandedBySearch = new();
    private int _currentMatchIndex = -1;
    private int _scanRow;
    private DateTime _scanSliceStart;
    private bool _scanning;
    private Border? _searchStrip;
    private TextBox? _searchBox;
    private TextBlock? _searchCount;

    /// <summary>Whether Ctrl+F opens the search strip.</summary>
    public bool AllowSearch
    {
        get => GetValue(AllowSearchProperty);
        set => SetValue(AllowSearchProperty, value);
    }

    /// <summary>The search text; setting it restarts the debounced scan (while the strip is open).</summary>
    public string SearchText
    {
        get => GetValue(SearchTextProperty);
        set => SetValue(SearchTextProperty, value);
    }

    /// <summary>Whether the search strip is open.</summary>
    public bool IsSearchOpen => _isSearchOpen;

    /// <summary>How many matches the active scan found.</summary>
    public int MatchCount => _searchMatches.Count;

    /// <summary>The match the search currently points at (0-based); -1 while no match is current.</summary>
    public int CurrentMatchIndex => _currentMatchIndex;

    // ---- The strip ------------------------------------------------------------------------------

    /// <summary>Opens the search strip and focuses its box. Does nothing while <see cref="AllowSearch"/> is off.</summary>
    public void OpenSearch()
    {
        if (!AllowSearch)
        {
            return;
        }

        _isSearchOpen = true;
        UpdateSearchStrip();
        _searchBox?.Focus();
    }

    /// <summary>Closes the search strip: highlights clear, groups expanded for the search collapse back.</summary>
    public void CloseSearch()
    {
        if (!_isSearchOpen)
        {
            return;
        }

        _isSearchOpen = false;
        ClearSearchHighlights();
        RestoreSearchGroups();
        SetSearchValue(string.Empty);
        UpdateSearchStrip();
        Focus();
    }

    private void SetSearchValue(string text)
    {
        if (SearchText != text)
        {
            SetCurrentValue(SearchTextProperty, text);
        }
    }

    private void UpdateSearchStrip()
    {
        if (_searchStrip is not null)
        {
            _searchStrip.IsVisible = _isSearchOpen;
        }

        if (_isSearchOpen)
        {
            _searchBox?.Focus();
        }
    }

    private void UpdateSearchCountLabel(object? sender, EventArgs e)
    {
        if (_searchCount is null)
        {
            return;
        }

        _searchCount.Text = _searchMatches.Count == 0
            ? (string.IsNullOrEmpty(SearchText) ? "" : "no matches")
            : $"{_currentMatchIndex + 1} of {_searchMatches.Count}";
    }

    // ---- The scan -------------------------------------------------------------------------------

    private void RestartDebounce()
    {
        _searchDebounce ??= new DispatcherTimer { Interval = SearchDebounce };
        _searchDebounce.Tick -= OnDebounceTick;
        _searchDebounce.Tick += OnDebounceTick;
        _searchDebounce.Stop();
        _searchDebounce.Start();
    }

    private void OnDebounceTick(object? sender, EventArgs e)
    {
        _searchDebounce?.Stop();
        BeginScan();
    }

    /// <summary>Restarts the scan from the first row: old matches and highlights drop first.</summary>
    private void BeginScan()
    {
        _searchDebounce?.Stop();
        ClearSearchHighlights();
        _searchMatches.Clear();
        _searchMatchSet.Clear();
        _searchMatchItems.Clear();
        RestoreSearchGroups();
        _currentMatchIndex = -1;
        UpdateSearchCount();

        if (string.IsNullOrEmpty(SearchText) || _view.Count == 0 || Columns.Count == 0)
        {
            RefreshCellStates();
            return;
        }

        _scanRow = 0;
        _scanning = true;
        ContinueScan();
    }

    /// <summary>Scans rows until the slice budget is spent, then resumes on the dispatcher — the surface stays responsive over huge views.</summary>
    private void ContinueScan()
    {
        if (!_scanning)
        {
            return;
        }

        _scanSliceStart = DateTime.UtcNow;
        while (_scanRow < _view.Count && DateTime.UtcNow - _scanSliceStart < ScanSlice)
        {
            ScanRow(_scanRow++);
        }

        if (_scanRow < _view.Count)
        {
            _ = Dispatcher.UIThread.InvokeAsync(ContinueScan, DispatcherPriority.Background);
            return;
        }

        _scanning = false;
        FinalizeScan();
    }

    private void ScanRow(int row)
    {
        var item = _view[row];
        foreach (var column in Columns)
        {
            if (!column.Visible || column.ItemProperty is not { } property)
            {
                continue;
            }

            var text = property.GetDisplayText(property.GetValue(item));
            if (text?.IndexOf(SearchText, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                _searchMatches.Add((row, Columns.IndexOf(column)));
                _searchMatchSet.Add((row, Columns.IndexOf(column)));
                _searchMatchItems.Add(item);
            }
        }
    }

    private void FinalizeScan()
    {
        ExpandGroupsContainingMatches();
        UpdateSearchCount();
        if (_searchMatches.Count > 0)
        {
            MoveToMatch(0);
        }
        else
        {
            RefreshCellStates();
        }
    }

    // ---- Matches --------------------------------------------------------------------------------

    /// <summary>The next (or previous) match becomes current, wrapping around; the currency follows without changing the selection.</summary>
    public void NextSearchMatch(bool backwards = false)
    {
        if (_searchMatches.Count == 0)
        {
            return;
        }

        MoveToMatch(((_currentMatchIndex + (backwards ? -1 : 1)) % _searchMatches.Count + _searchMatches.Count) % _searchMatches.Count);
    }

    private void MoveToMatch(int index)
    {
        _currentMatchIndex = index;
        var (row, column) = _searchMatches[index];

        // The currency follows the match; the selection stays as it is.
        SetCurrentSilently(row, column);
        BringCellIntoView(row, column);
        RefreshCellStates();
    }

    /// <summary>The currency move for search: no events, no selection, no edit triggers — just the marker.</summary>
    private void SetCurrentSilently(int row, int column)
    {
        _currentInsertionRow = false;
        _currentIndex = row;
        _currentItem = _view[row];
        _movingCurrency = true;
        try
        {
            SetCurrentValue(CurrentItemProperty, _currentItem);
            SetCurrentValue(CurrentColumnProperty, column >= 0 && column < Columns.Count ? Columns[column] : null);
        }
        finally
        {
            _movingCurrency = false;
        }

        RefreshCurrentVisualRow();
    }

    // ---- Groups ---------------------------------------------------------------------------------

    /// <summary>Collapsed groups holding a match expand for the search; they collapse back when it ends.</summary>
    private void ExpandGroupsContainingMatches()
    {
        if (!_view.IsGrouped || _searchMatchItems.Count == 0)
        {
            return;
        }

        ExpandGroupsUnder(_view.RootGroup);
    }

    private void ExpandGroupsUnder(Group group)
    {
        foreach (var child in group.Children)
        {
            if (!child.IsExpanded)
            {
                if (child.Items.Any(_searchMatchItems.Contains))
                {
                    _groupsExpandedBySearch.Add(child);
                    _view.ExpandGroup(child);
                }
                else
                {
                    continue;   // a collapsed group without matches stays closed — its subtree is skipped
                }
            }

            ExpandGroupsUnder(child);
        }
    }

    private void RestoreSearchGroups()
    {
        foreach (var group in _groupsExpandedBySearch)
        {
            _view.CollapseGroup(group);
        }

        _groupsExpandedBySearch.Clear();
    }

    private void ClearSearchHighlights()
    {
        _searchMatches.Clear();
        _searchMatchSet.Clear();
        _searchMatchItems.Clear();
        _currentMatchIndex = -1;
        UpdateSearchCount();
        RefreshCellStates();
    }

    private void UpdateSearchCount() => SearchCountChanged?.Invoke(this, EventArgs.Empty);

    /// <summary>Raised whenever the match count or the current match changed; the strip's label listens.</summary>
    internal event EventHandler? SearchCountChanged;
}
