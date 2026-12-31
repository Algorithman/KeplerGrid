using KeplerGrid.Data;

namespace KeplerGrid.Controls;

/// <summary>
/// The row provider over a <see cref="DataGridCollectionView"/>. Without grouping, rows are the
/// view's items and every mapping is the identity. With grouping, the grid hands in the
/// flattened <see cref="GroupRow"/> walk (headers interleaved, footers filtered out); the
/// provider then serves that walk and translates between visual rows and the view's item
/// indexes, which group rows shift. Binding a row refreshes every realized cell from the row's
/// item, so recycled cells always show their current item — and cells realized mid-flight (a
/// horizontal scroll) pick their content up from the row they landed on. Group rows get their
/// callbacks wired per bind, so recycled containers are rewired every realize.
/// </summary>
public sealed class ViewRowProvider : IRowProvider
{
    private readonly DataGridCollectionView _view;
    private IReadOnlyList<WalkRow>? _flatRows;
    private Dictionary<object, int> _visualByItem = new(Data.ReferenceEqualityComparer.Instance);

    /// <summary>Expands or collapses a group whose toggle was clicked; the host refreshes the rows.</summary>
    public Action<Group>? GroupToggleRequested { get; set; }

    /// <summary>Selects or deselects a group whose header body was clicked.</summary>
    public Action<Group>? GroupSelectionRequested { get; set; }

    /// <summary>Computes a group's three-state selection coverage for its marker.</summary>
    public Func<Group, SelectionCoverage>? GroupCoverage { get; set; }

    public ViewRowProvider(DataGridCollectionView view) => _view = view;

    /// <summary>
    /// Whether the provider synthesizes the grid's insertion row past the data. The grid
    /// maintains it: shown while its <c>ShowInsertionRow</c> is on and the view has no pending
    /// new item — during an insertion the pending item itself is the row in that slot.
    /// </summary>
    public bool GhostRowVisible { get; set; }

    /// <summary>Whether the insertion row is currently part of the walk.</summary>
    public bool HasGhostRow => GhostRowVisible && !_view.IsAddingNew;

    /// <summary>The visual row of the insertion row, or <see langword="null"/> when it is not shown.</summary>
    public int? InsertionRowIndex => HasGhostRow ? Count - 1 : null;

    /// <summary>
    /// Installs the flattened walk to serve (a footerless list of the view's
    /// <see cref="DataGridCollectionView.GetVisibleRows"/>); <see langword="null"/> reverts to
    /// the ungrouped identity mapping.
    /// </summary>
    public void SetFlatRows(IReadOnlyList<WalkRow>? rows)
    {
        _flatRows = rows;
        _visualByItem = new Dictionary<object, int>(Data.ReferenceEqualityComparer.Instance);
        if (rows is not null)
        {
            for (var i = 0; i < rows.Count; i++)
            {
                var item = rows[i].Item;
                if (item is not null && !_visualByItem.ContainsKey(item))
                {
                    _visualByItem.Add(item, i);
                }
            }
        }
    }

    public int Count => (_flatRows?.Count ?? _view.Count) + (HasGhostRow ? 1 : 0);

    public object? GetItem(int index) => IsGhostRow(index) ? null
        : _flatRows is null ? _view[index] : _flatRows[index].Item;

    public RowKind GetRowKind(int index) => IsGhostRow(index) ? RowKind.InsertionRow
        : _flatRows is null ? RowKind.Item : _flatRows[index].Kind;

    public int? GetItemIndex(int index)
    {
        if (IsGhostRow(index))
        {
            return null;   // the insertion row has no view item behind it
        }

        if (_flatRows is null)
        {
            return index >= 0 && index < _view.Count ? index : null;
        }

        var row = _flatRows[index];
        if (row.Kind == RowKind.DetailItem)
        {
            return null;   // a flattened child belongs to its relation, not the view — short-circuit before the O(n) miss-scan
        }

        var item = row.Item;
        if (item is null)
        {
            return null;
        }

        var viewIndex = _view.IndexOf(item);
        return viewIndex >= 0 ? viewIndex : null;
    }

    public int? GetVisualRow(int viewIndex)
    {
        if (viewIndex < 0 || viewIndex >= _view.Count)
        {
            return null;
        }

        if (_flatRows is null)
        {
            return viewIndex;
        }

        return _visualByItem.TryGetValue(_view[viewIndex], out var visual) ? visual : null;
    }

    /// <summary>The visual row showing <paramref name="item"/> (by reference), or <see langword="null"/> — the flattened currency's frame re-resolves through this after walk rebuilds.</summary>
    internal int? GetVisualRowOfItem(object item) =>
        _visualByItem.TryGetValue(item, out var visual) && visual < Count ? visual : null;

    private bool IsGhostRow(int index) => HasGhostRow && index == Count - 1;

    public void BindItemRow(RowContainer container, int index)
    {
        foreach (var cell in container.Cells)
        {
            cell.UpdateContent(container.Item);
        }

        // The detail toggle: visible when the item offers a visible detail relation and the
        // grid allows toggling — shown expanded (▼) too, so the user can collapse. A flattened
        // detail item never carries one: the relation resolves by name regardless of the item's
        // type, so stamping it would offer an expandable toggle on every child row. Instead it
        // steps one indent level past its master.
        var isDetailItem = _flatRows is not null && index < _flatRows.Count && _flatRows[index].IsDetailItem;
        container.IsDetailItem = isDetailItem;
        container.DetailIndent = isDetailItem ? RowContainer.DetailToggleIndent : 0d;
        if (container.Item is { } item && !isDetailItem)
        {
            var expanded = DetailIsExpanded?.Invoke(item) == true;
            container.SetDetailToggle(DetailHasVisibleConfigs?.Invoke(item) == true, expanded);
            container.DetailToggleRequested = DetailToggleRequested;
        }
        else
        {
            container.SetDetailToggle(false, false);
            container.DetailToggleRequested = null;
        }
    }

    /// <summary>Computes the inline stats text a group header shows; the grid owns the configurations.</summary>
    public Func<Group, string>? GroupStatsText { get; set; }

    /// <summary>Expands or collapses a master item whose detail toggle was clicked; the host rebuilds the walk.</summary>
    public Action<object>? DetailToggleRequested { get; set; }

    /// <summary>Whether the item's detail is expanded (the toggle's glyph).</summary>
    public Func<object, bool>? DetailIsExpanded { get; set; }

    /// <summary>Whether the item offers a visible detail configuration (the toggle shows).</summary>
    public Func<object, bool>? DetailHasVisibleConfigs { get; set; }

    /// <summary>Resolves the item's cached nested grid for a relation; the band re-hosts it.</summary>
    public Func<object, string, KeplerGrid?>? DetailChildResolver { get; set; }

    public bool HasDetailBands => _flatRows?.Any(r => r.Kind == RowKind.DetailBand) == true;

    public double GetDetailHeight(int index) =>
        _flatRows is { } rows && rows[index].Detail is { } configuration ? configuration.DetailHeight : 0;

    public void BindDetailRow(DetailBandContainer container, int index)
    {
        var row = _flatRows![index];
        var configuration = row.Detail!;
        container.Bind(configuration, row.Item, DetailChildResolver?.Invoke(row.Item!, configuration.RelationName));
    }

    // ---- Per-row column layouts (flattened detail rows) ------------------------------------------

    private IReadOnlyList<ColumnSlot> _masterSlots = Array.Empty<ColumnSlot>();
    private IReadOnlyList<int> _masterVisible = Array.Empty<int>();
    private int _masterFixedCount;
    private double _masterFixedWidth;
    private double _masterColumnsWidth;
    private readonly Dictionary<DetailConfiguration, RowLayout> _layoutCache = new();

    /// <summary>The presenter's freshly computed master layout for this measure pass; derivations are keyed per configuration and never survive the pass.</summary>
    public void UpdateColumnLayout(IReadOnlyList<ColumnSlot> slots, IReadOnlyList<int> visibleIndexes, int fixedCount, double fixedWidth, double columnsWidth)
    {
        _masterSlots = slots;
        _masterVisible = visibleIndexes;
        _masterFixedCount = fixedCount;
        _masterFixedWidth = fixedWidth;
        _masterColumnsWidth = columnsWidth;
        _layoutCache.Clear();
    }

    /// <summary>Flattened detail rows carry their configuration's derived layout; every other row uses the presenter's own.</summary>
    public RowLayout? GetRowLayout(int index)
    {
        if (_flatRows is null || index >= _flatRows.Count
            || _flatRows[index].Kind != RowKind.DetailItem
            || _flatRows[index].Detail is not { } configuration)
        {
            return null;
        }

        if (!_layoutCache.TryGetValue(configuration, out var layout))
        {
            layout = DeriveDetailLayout(configuration);
            _layoutCache[configuration] = layout;
        }

        return layout;
    }

    /// <summary>
    /// Derives the configuration's layout from the master's: each master slot whose field name
    /// matches one of the configuration's columns carries the detail column at the master's
    /// x/width; unmapped master strips stay empty. The fixed boundary and the visible window
    /// recompute over the mapped subset, so the triple stays coherent.
    /// </summary>
    private RowLayout DeriveDetailLayout(DetailConfiguration configuration)
    {
        var detailColumns = configuration.Columns;
        List<(int MasterIndex, ColumnSlot Slot)> derived = new();
        for (var i = 0; i < _masterSlots.Count; i++)
        {
            var masterSlot = _masterSlots[i];
            var detail = string.IsNullOrEmpty(masterSlot.Column.FieldName)
                ? null
                : detailColumns[masterSlot.Column.FieldName];
            if (detail is null || !detail.Visible)
            {
                continue;
            }

            derived.Add((i, new ColumnSlot(detail, masterSlot.X, masterSlot.Width)));
        }

        var masterToDerived = new Dictionary<int, int>();
        var slots = new List<ColumnSlot>(derived.Count);
        var fixedCount = 0;
        for (var i = 0; i < derived.Count; i++)
        {
            masterToDerived[derived[i].MasterIndex] = i;
            slots.Add(derived[i].Slot);
            if (derived[i].MasterIndex < _masterFixedCount)
            {
                fixedCount++;
            }
        }

        var visibleIndexes = new List<int>(_masterVisible.Count);
        foreach (var masterIndex in _masterVisible)
        {
            if (masterToDerived.TryGetValue(masterIndex, out var derivedIndex))
            {
                visibleIndexes.Add(derivedIndex);
            }
        }

        var fixedWidth = 0d;
        for (var i = 0; i < fixedCount; i++)
        {
            fixedWidth += slots[i].Width;
        }

        return new RowLayout(slots, visibleIndexes, fixedCount, fixedWidth, ColumnLayout.TotalWidth(slots));
    }

    public void BindGroupRow(GroupRowContainer container, int index)
    {
        var row = _flatRows![index];
        var group = row.Group!;
        var property = _view.ItemProperties[group.Description?.PropertyName ?? string.Empty];

        container.Group = group;
        container.ToggleRequested = GroupToggleRequested;
        container.SelectionRequested = GroupSelectionRequested;
        var display = group.Key is null
            ? AutoFilterDropdown.NullItemText
            : property?.GetDisplayText(group.Key) ?? group.Key.ToString() ?? string.Empty;
        container.Bind(
            group.Level,
            display,
            group.ItemCount,
            group.IsExpanded,
            GroupCoverage?.Invoke(group) ?? SelectionCoverage.None);
        container.SetStatsText(GroupStatsText?.Invoke(group) ?? string.Empty);
    }
}
