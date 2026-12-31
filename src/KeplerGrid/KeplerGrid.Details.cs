using Avalonia;
using KeplerGrid.Controls;
using KeplerGrid.Data;

namespace KeplerGrid;

/// <summary>How a master row's details render: nested child grids in bands, or flattened child rows inline under the master.</summary>
public enum MasterDetailLayoutMode
{
    /// <summary>Nested child grids in detail bands (the classic look). Default.</summary>
    Nested,
    /// <summary>Flattened tree: each expanded master's children render as inline rows in the master's rows surface, mapped onto the master columns.</summary>
    Flatten
}

/// <summary>
/// Master-detail: master rows whose detail relations expand into nested child grids, each with
/// its own columns, headers and state (recursively — a nested grid's
/// <see cref="DetailConfigurations"/> configure the children's own details). The data half
/// lives on the view (<c>DetailDescriptions</c>: how to obtain the children, lazily); this half
/// configures the presentation and owns the expansion state, the nested-grid cache and the
/// cancelable expansion events.
/// </summary>
public partial class KeplerGrid
{
    /// <summary>Whether master rows offer a detail toggle at all. Default <see langword="true"/>.</summary>
    public static readonly StyledProperty<bool> AllowDetailToggleProperty =
        AvaloniaProperty.Register<KeplerGrid, bool>(nameof(AllowDetailToggle), defaultValue: true);

    /// <summary>Whether detail configurations are created automatically for the view's detail descriptions. Default <see langword="true"/>.</summary>
    public static readonly StyledProperty<bool> AutoCreateDetailConfigurationsProperty =
        AvaloniaProperty.Register<KeplerGrid, bool>(nameof(AutoCreateDetailConfigurations), defaultValue: true);

    /// <summary>Presentation defaults applied to auto-created configurations.</summary>
    public static readonly StyledProperty<DetailConfiguration?> DefaultDetailConfigurationProperty =
        AvaloniaProperty.Register<KeplerGrid, DetailConfiguration?>(nameof(DefaultDetailConfiguration));

    /// <summary>Chooses a configuration per item and relation; <see langword="null"/> suppresses the relation for that item.</summary>
    public static readonly StyledProperty<DetailConfigurationSelector?> DetailConfigurationSelectorProperty =
        AvaloniaProperty.Register<KeplerGrid, DetailConfigurationSelector?>(nameof(DetailConfigurationSelector));

    /// <summary>How a master row's details render. Default <see cref="MasterDetailLayoutMode.Nested"/>.</summary>
    public static readonly StyledProperty<MasterDetailLayoutMode> MasterDetailLayoutProperty =
        AvaloniaProperty.Register<KeplerGrid, MasterDetailLayoutMode>(nameof(MasterDetailLayout), MasterDetailLayoutMode.Nested);

    private readonly DetailConfigurationCollection _detailConfigurations = new();
    private bool _syncingDetailConfigurations;
    private readonly HashSet<object> _expandedDetails = new(Data.ReferenceEqualityComparer.Instance);
    private readonly Dictionary<DetailConfiguration, Dictionary<object, KeplerGrid>> _detailGridCache = new();
    private readonly Dictionary<DetailConfiguration, Dictionary<object, DataGridCollectionView>> _detailItemsCache = new();

    /// <summary>How a master row's details render.</summary>
    public MasterDetailLayoutMode MasterDetailLayout
    {
        get => GetValue(MasterDetailLayoutProperty);
        set => SetValue(MasterDetailLayoutProperty, value);
    }

    /// <summary>The detail configurations of this grid's master rows, keyed by relation name.</summary>
    public DetailConfigurationCollection DetailConfigurations => _detailConfigurations;

    /// <summary>Whether master rows offer a detail toggle. Default <see langword="true"/>.</summary>
    public bool AllowDetailToggle
    {
        get => GetValue(AllowDetailToggleProperty);
        set => SetValue(AllowDetailToggleProperty, value);
    }

    /// <summary>Whether detail configurations auto-create for the view's detail descriptions.</summary>
    public bool AutoCreateDetailConfigurations
    {
        get => GetValue(AutoCreateDetailConfigurationsProperty);
        set => SetValue(AutoCreateDetailConfigurationsProperty, value);
    }

    /// <summary>Presentation defaults for auto-created configurations.</summary>
    public DetailConfiguration? DefaultDetailConfiguration
    {
        get => GetValue(DefaultDetailConfigurationProperty);
        set => SetValue(DefaultDetailConfigurationProperty, value);
    }

    /// <summary>Chooses a configuration per item and relation.</summary>
    public DetailConfigurationSelector? DetailConfigurationSelector
    {
        get => GetValue(DetailConfigurationSelectorProperty);
        set => SetValue(DetailConfigurationSelectorProperty, value);
    }

    /// <summary>Whether the item's detail is expanded.</summary>
    public bool IsDetailExpanded(object item) => _expandedDetails.Contains(item);

    /// <summary>Whether any detail is expanded (the walk is materialized when it is).</summary>
    public bool HasExpandedDetails => _expandedDetails.Count > 0;

    /// <summary>The nested grids currently cached (expanded at least once, not collapsed); for tests.</summary>
    internal int CachedDetailGridCount => _detailGridCache.Values.Sum(d => d.Count);

    /// <summary>Raised before an item's details expand; cancel to refuse.</summary>
    public event EventHandler<DetailsExpansionCancelEventArgs>? DetailsExpanding;

    /// <summary>Raised after an item's details expanded.</summary>
    public event EventHandler<DetailsExpansionEventArgs>? DetailsExpanded;

    /// <summary>Raised before an item's details collapse; cancel to refuse.</summary>
    public event EventHandler<DetailsExpansionCancelEventArgs>? DetailsCollapsing;

    /// <summary>Raised after an item's details collapsed.</summary>
    public event EventHandler<DetailsExpansionEventArgs>? DetailsCollapsed;

    /// <summary>Expands the item's details (creates the nested grids or the flattened child views; the lazy hooks fire here).</summary>
    public void ExpandDetails(object item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (_expandedDetails.Contains(item) || !HasVisibleDetailConfigurations(item))
        {
            return;
        }

        var e = new DetailsExpansionCancelEventArgs(item);
        DetailsExpanding?.Invoke(this, e);
        if (e.Cancel)
        {
            return;
        }

        if (MasterDetailLayout == MasterDetailLayoutMode.Flatten)
        {
            EnsureDetailItems(item);
        }
        else
        {
            EnsureDetailGrids(item);
        }

        _expandedDetails.Add(item);
        RebuildVisibleRows();
        DetailsExpanded?.Invoke(this, new DetailsExpansionEventArgs(item));
    }

    /// <summary>Collapses the item's details (the nested grids or flattened child views are disposed).</summary>
    public void CollapseDetails(object item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (!_expandedDetails.Contains(item))
        {
            return;
        }

        var e = new DetailsExpansionCancelEventArgs(item);
        DetailsCollapsing?.Invoke(this, e);
        if (e.Cancel)
        {
            return;
        }

        _expandedDetails.Remove(item);
        if (MasterDetailLayout == MasterDetailLayoutMode.Flatten)
        {
            DisposeDetailItems(item);
        }
        else
        {
            DisposeDetailGrids(item);
        }

        RebuildVisibleRows();
        DetailsCollapsed?.Invoke(this, new DetailsExpansionEventArgs(item));
    }

    /// <summary>Expands or collapses the item's details.</summary>
    public void ToggleDetails(object item)
    {
        if (IsDetailExpanded(item))
        {
            CollapseDetails(item);
        }
        else
        {
            ExpandDetails(item);
        }
    }

    /// <summary>Collapses every expanded detail (each raises its cancelable collapse; the nested grids are disposed).</summary>
    public void CollapseAllDetails()
    {
        foreach (var item in _expandedDetails.ToList())   // a copy: CollapseDetails mutates the set
        {
            CollapseDetails(item);
        }
    }

    // ---- Configuration sync ---------------------------------------------------------------------

    /// <summary>Aligns the grid's configurations with the view's detail descriptions: auto-create, inherit defaults, drop orphans.</summary>
    private void SynchronizeDetailConfigurations()
    {
        if (_syncingDetailConfigurations)
        {
            return;
        }

        _syncingDetailConfigurations = true;
        try
        {
            SynchronizeDetailConfigurationsCore();
        }
        finally
        {
            _syncingDetailConfigurations = false;
        }
    }

    private void SynchronizeDetailConfigurationsCore()
    {
        foreach (var description in _view.DetailDescriptions)
        {
            var existing = _detailConfigurations[description.RelationName];
            if (existing is not null && !existing.IsAutoCreated)
            {
                continue;   // a hand-added configuration stays
            }

            var created = AutoCreateDetailConfigurations ? new DetailConfiguration(description.RelationName) : null;
            if (created is null)
            {
                if (existing is not null)
                {
                    DisposeDetailGrids(existing);
                    _detailConfigurations.Remove(existing);
                }

                continue;
            }

            _syncingDetailConfigurations = true;   // the write below is this sync's own; the echo must not restart it
            try
            {

            created.IsAutoCreated = true;
            if (DefaultDetailConfiguration is { } defaults)
            {
                created.DetailHeight = defaults.DetailHeight;
                created.AllowDetailToggle = defaults.AllowDetailToggle;
                created.AutoCreateColumns = defaults.AutoCreateColumns;
                created.Title = defaults.Title;
            }

            if (existing is not null)
            {
                var index = _detailConfigurations.IndexOf(existing);
                DisposeDetailGrids(existing);
                _detailConfigurations[index] = created;
            }
            else
            {
                _detailConfigurations.Add(created);
            }
            }
            finally
            {
                _syncingDetailConfigurations = false;
            }
        }

        // Auto-created configurations whose description disappeared are dropped.
        for (var i = _detailConfigurations.Count - 1; i >= 0; i--)
        {
            var configuration = _detailConfigurations[i];
            if (configuration.IsAutoCreated && _view.DetailDescriptions[configuration.RelationName] is null)
            {
                DisposeDetailGrids(configuration);
                _detailConfigurations.RemoveAt(i);
            }
        }
    }

    private bool HasVisibleDetailConfigurations(object item)
    {
        return ResolveVisibleConfigurations(item).Count > 0;
    }

    /// <summary>The configurations that render for <paramref name="item"/>: selector answer (or the existing/auto config per relation), visible ones only.</summary>
    private List<DetailConfiguration> ResolveVisibleConfigurations(object item)
    {
        var configurations = new List<DetailConfiguration>();
        foreach (var description in _view.DetailDescriptions)
        {
            var configuration = DetailConfigurationSelector?.Invoke(item, description.RelationName)
                ?? _detailConfigurations[description.RelationName]
                ?? SynchronizeSingle(description);
            if (configuration is { Visible: true })
            {
                configurations.Add(configuration);
            }
        }

        return configurations;
    }

    /// <summary>Creates (or returns) the auto-created configuration for one description — used when the item asks before the sync has run.</summary>
    private DetailConfiguration SynchronizeSingle(DetailDescription description)
    {
        var existing = _detailConfigurations[description.RelationName];
        if (existing is not null)
        {
            return existing;
        }

        var created = new DetailConfiguration(description.RelationName) { IsAutoCreated = true };
        if (DefaultDetailConfiguration is { } defaults)
        {
            created.DetailHeight = defaults.DetailHeight;
            created.AllowDetailToggle = defaults.AllowDetailToggle;
            created.AutoCreateColumns = defaults.AutoCreateColumns;
        }

        _detailConfigurations.Add(created);
        return created;
    }

    // ---- The nested grids -----------------------------------------------------------------------

    /// <summary>Creates the nested grids for the item's visible configurations (the lazy hooks fire here).</summary>
    private void EnsureDetailGrids(object item)
    {
        foreach (var configuration in ResolveVisibleConfigurations(item))
        {
            var byItem = _detailGridCache.TryGetValue(configuration, out var map) ? map : null;
            if (byItem is null || !byItem.TryGetValue(item, out _))
            {
                var grid = CreateDetailGrid(configuration, item);
                byItem = _detailGridCache.TryGetValue(configuration, out var existing) ? existing : null;
                if (byItem is null)
                {
                    byItem = new Dictionary<object, KeplerGrid>(Data.ReferenceEqualityComparer.Instance);
                    _detailGridCache[configuration] = byItem;
                }

                byItem[item] = grid;
            }
        }
    }

    private KeplerGrid CreateDetailGrid(DetailConfiguration configuration, object item)
    {
        var childView = CreateDetailView(configuration, item);

        var nested = new KeplerGrid
        {
            // Columns: the configuration's explicit set (cloned — a column lives in one
            // collection), else generated from the child items when AutoCreateColumns allows.
            AutoGenerateColumns = configuration.AutoCreateColumns && configuration.Columns.Count == 0,
            ShowFilterRow = false,
            ShowColumnManager = false,
            ShowInsertionRow = false,
            AllowDetailToggle = AllowDetailToggle,
            ItemsSource = childView,
        };

        foreach (var column in configuration.Columns)
        {
            nested.Columns.Add(column.CloneForDetail());
        }

        foreach (var childConfiguration in configuration.DetailConfigurations)
        {
            nested.DetailConfigurations.Add(childConfiguration);   // recursion: the nested grid serves the children's details
        }

        return nested;
    }

    /// <summary>
    /// Builds the detail's child view over the parent item's children — the lazy
    /// <c>QueryDetails</c>-style hook fires here. The relation's grouping and sort are the
    /// configuration's own collections (the hierarchical group-by edits them, the master's
    /// group-by tree shows them): every consumer of the relation adopts the very instances, so
    /// a level or sort added from any side applies to all of them.
    /// </summary>
    private DataGridCollectionView CreateDetailView(DetailConfiguration configuration, object item)
    {
        var description = _view.DetailDescriptions[configuration.RelationName];
        var details = description?.GetDetailsForParentItem(item);
        var childView = new DataGridCollectionView(
            details ?? Enumerable.Empty<object>(),
            null,
            description is null || description.AutoCreateItemProperties,
            configuration.GroupDescriptions,
            configuration.SortDescriptions);
        if (description is { ItemProperties: { } explicitProperties })
        {
            childView.ItemProperties.Clear();
            foreach (var property in explicitProperties)
            {
                childView.ItemProperties.Add(property);
            }
        }

        return childView;
    }

    // ---- The flattened child views ---------------------------------------------------------------

    /// <summary>Creates (or reuses) the flattened child views of the item's visible configurations (the lazy hooks fire here).</summary>
    private void EnsureDetailItems(object item)
    {
        foreach (var configuration in ResolveVisibleConfigurations(item))
        {
            if (!_detailItemsCache.TryGetValue(configuration, out var byItem))
            {
                byItem = new Dictionary<object, DataGridCollectionView>(Data.ReferenceEqualityComparer.Instance);
                _detailItemsCache[configuration] = byItem;
            }

            if (!byItem.ContainsKey(item))
            {
                var view = CreateDetailView(configuration, item);
                byItem[item] = view;
                WireDetailConfiguration(configuration, view);
            }
        }
    }

    private readonly HashSet<DetailConfiguration> _wiredDetailConfigurations = new(Data.ReferenceEqualityComparer.Instance);

    /// <summary>
    /// Wires a configuration for the flattened layout, once per configuration: auto-creates the
    /// detail columns from the child schema when none are declared, resolves every detail
    /// column's <see cref="Column.ItemProperty"/> against the child view (the master grid's
    /// <see cref="RefreshColumns"/> resolves master columns the same way), and follows the
    /// relation's sort and column-set edits (the hierarchical group-by tree edits the sort; the
    /// walk must re-emit). v1 limitation: one schema per configuration — heterogeneous child
    /// types across masters share the first view's properties.
    /// </summary>
    private void WireDetailConfiguration(DetailConfiguration configuration, DataGridCollectionView sampleView)
    {
        if (!_wiredDetailConfigurations.Add(configuration))
        {
            return;
        }

        if (configuration.AutoCreateColumns && configuration.Columns.Count == 0)
        {
            foreach (var property in sampleView.ItemProperties)
            {
                configuration.Columns.Add(new Column { FieldName = property.Name });
            }
        }

        foreach (var column in configuration.Columns)
        {
            column.ItemProperty = string.IsNullOrEmpty(column.FieldName)
                ? null
                : sampleView.ItemProperties[column.FieldName];
        }

        configuration.SortDescriptions.CollectionChanged += (_, _) => RebuildVisibleRows();
        configuration.Columns.CollectionChanged += (_, _) => RebuildVisibleRows();
    }

    /// <summary>The cached child view for the (configuration, master) pair, or <see langword="null"/> (collapsed, or never ensured).</summary>
    private DataGridCollectionView? GetDetailItemsView(DetailConfiguration configuration, object item) =>
        _detailItemsCache.TryGetValue(configuration, out var byItem) && byItem.TryGetValue(item, out var view) ? view : null;

    private void DisposeDetailItems(object item)
    {
        foreach (var byItem in _detailItemsCache.Values)
        {
            if (byItem.Remove(item, out var view))
            {
                view.Dispose();
            }
        }
    }

    private void DisposeAllDetailItems()
    {
        foreach (var byItem in _detailItemsCache.Values)
        {
            foreach (var view in byItem.Values)
            {
                view.Dispose();
            }

            byItem.Clear();
        }

        _detailItemsCache.Clear();
    }

    private void DisposeDetailGrids(object item)
    {
        foreach (var byItem in _detailGridCache.Values)
        {
            if (byItem.Remove(item, out var grid))
            {
                grid.View.Dispose();
            }
        }
    }

    private void DisposeDetailGrids(DetailConfiguration configuration)
    {
        if (_detailGridCache.Remove(configuration, out var byItem))
        {
            foreach (var grid in byItem.Values)
            {
                grid.View.Dispose();
            }
        }
    }

    private void DisposeAllDetailGrids()
    {
        foreach (var byItem in _detailGridCache.Values)
        {
            foreach (var grid in byItem.Values)
            {
                grid.View.Dispose();
            }

            byItem.Clear();
        }

        _detailGridCache.Clear();
    }

    // ---- Provider callbacks ---------------------------------------------------------------------

    /// <summary>Whether the item offers a visible detail configuration and the grid allows the toggle (the master row's toggle shows).</summary>
    private bool DetailHasVisibleConfigs(object item) => AllowDetailToggle && HasVisibleDetailConfigurations(item);

    /// <summary>Whether the item's detail is expanded (the toggle's glyph).</summary>
    private bool DetailIsExpanded(object item) => _expandedDetails.Contains(item);

    /// <summary>The master row's toggle was clicked.</summary>
    private void OnDetailToggleRequested(object item) => ToggleDetails(item);

    /// <summary>The band realize asked for the item's cached nested grid.</summary>
    private KeplerGrid? DetailChildResolver(object item, string relationName)
    {
        if (_detailConfigurations[relationName] is not { } configuration)
        {
            return null;
        }

        if (_detailGridCache.TryGetValue(configuration, out var byItem)
            && byItem.TryGetValue(item, out var grid))
        {
            return grid;
        }

        // A view refresh (sort, filter, Reset) disposed the cached grids but kept the
        // expansion state: recreate on demand so the band re-hosts a live nested grid
        // instead of an empty shell.
        if (!_expandedDetails.Contains(item))
        {
            return null;
        }

        EnsureDetailGrids(item);
        return _detailGridCache.TryGetValue(configuration, out byItem)
            && byItem.TryGetValue(item, out grid) ? grid : null;
    }
}
