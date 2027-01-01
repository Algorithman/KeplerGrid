using System.Collections;
using System.Collections.Specialized;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using KeplerGrid.Controls;
using KeplerGrid.Data;
using KeplerGrid.Editing;

namespace KeplerGrid;

/// <summary>
/// The KeplerGrid control: a high-performance data grid for Avalonia.
/// </summary>
/// <remarks>
/// <para>
/// The control binds through a <see cref="DataGridCollectionView"/>: any <see cref="IEnumerable"/>
/// set as <see cref="ItemsSource"/> is wrapped in one, and a view passed as the source is used
/// directly. Columns describe the visible fields; with <see cref="AutoGenerateColumns"/> they are
/// created from the view's item properties automatically, and every column is bound to its
/// <see cref="ItemProperty"/> by <see cref="Column.FieldName"/>, so all value behaviour — display
/// text, foreign keys, converters, sort comparers — is configured on the data layer.
/// </para>
/// <para>
/// The default template hosts a <see cref="RowsPresenter"/> (named <c>PART_RowsPresenter</c>)
/// which realizes only the visible rows and cells, recycling containers through pools. Every
/// state-driven visual is a styled property with a built-in default, so the grid is usable
/// without a theme and a theme restyles it: <c>KeplerGrid.Themes</c> ships the default look
/// (light/dark) and a classic look, included with a <c>StyleInclude</c>.
/// </para>
/// </remarks>
public partial class KeplerGrid : TemplatedControl
{
    public static readonly StyledProperty<IEnumerable?> ItemsSourceProperty =
        AvaloniaProperty.Register<KeplerGrid, IEnumerable?>(nameof(ItemsSource));

    public static readonly StyledProperty<bool> AutoGenerateColumnsProperty =
        AvaloniaProperty.Register<KeplerGrid, bool>(nameof(AutoGenerateColumns), defaultValue: true);

    public static readonly StyledProperty<bool> ShowColumnManagerProperty =
        AvaloniaProperty.Register<KeplerGrid, bool>(nameof(ShowColumnManager), defaultValue: false);

    public static readonly StyledProperty<bool> ShowFilterRowProperty =
        AvaloniaProperty.Register<KeplerGrid, bool>(nameof(ShowFilterRow), defaultValue: false);

    public static readonly StyledProperty<int> ApplyFilterDelayProperty =
        AvaloniaProperty.Register<KeplerGrid, int>(nameof(ApplyFilterDelay), defaultValue: 700);

    public static readonly StyledProperty<Data.AutoFilterMode> AutoFilterModeProperty =
        AvaloniaProperty.Register<KeplerGrid, Data.AutoFilterMode>(nameof(AutoFilterMode), defaultValue: Data.AutoFilterMode.And);

    public static readonly StyledProperty<int> MaxGroupLevelsProperty =
        AvaloniaProperty.Register<KeplerGrid, int>(nameof(MaxGroupLevels), defaultValue: -1);

    public static readonly StyledProperty<ScrollBarVisibility> HorizontalScrollBarVisibilityProperty =
        AvaloniaProperty.Register<KeplerGrid, ScrollBarVisibility>(nameof(HorizontalScrollBarVisibility), defaultValue: ScrollBarVisibility.Auto);

    public static readonly StyledProperty<ScrollBarVisibility> VerticalScrollBarVisibilityProperty =
        AvaloniaProperty.Register<KeplerGrid, ScrollBarVisibility>(nameof(VerticalScrollBarVisibility), defaultValue: ScrollBarVisibility.Auto);

    public static readonly StyledProperty<int> FixedColumnCountProperty =
        AvaloniaProperty.Register<KeplerGrid, int>(nameof(FixedColumnCount), defaultValue: 0);

    public static readonly StyledProperty<bool> ShowSortIndexProperty =
        AvaloniaProperty.Register<KeplerGrid, bool>(nameof(ShowSortIndex), defaultValue: true);

    /// <summary>The row backdrop; the rows inherit it and paint it behind their cells. <see langword="null"/> leaves the grid's own background visible.</summary>
    public static readonly StyledProperty<IBrush?> RowBackgroundProperty =
        AvaloniaProperty.Register<KeplerGrid, IBrush?>(nameof(RowBackground), inherits: true);

    /// <summary>The backdrop of every other row (odd item positions) while <see cref="AlternatingRows"/> is on. Inherited by the rows.</summary>
    public static readonly StyledProperty<IBrush?> RowBackgroundAlternateProperty =
        AvaloniaProperty.Register<KeplerGrid, IBrush?>(nameof(RowBackgroundAlternate), inherits: true);

    /// <summary>Whether alternate rows are painted with <see cref="RowBackgroundAlternate"/>. Inherited by the rows.</summary>
    public static readonly StyledProperty<bool> AlternatingRowsProperty =
        AvaloniaProperty.Register<KeplerGrid, bool>(nameof(AlternatingRows), inherits: true);

    /// <summary>Lines between rows and between cells; <see langword="null"/> for none. Inherited by the rows, cells and headers, which paint it.</summary>
    public static readonly StyledProperty<IBrush?> GridLinesBrushProperty =
        AvaloniaProperty.Register<KeplerGrid, IBrush?>(nameof(GridLinesBrush), inherits: true);

    /// <summary>The default cell text's padding inside its cell. Inherited: the cell text blocks read it.</summary>
    public static readonly StyledProperty<Thickness> CellPaddingProperty =
        AvaloniaProperty.Register<KeplerGrid, Thickness>(nameof(CellPadding), defaultValue: new Thickness(4, 0), inherits: true);

    public static readonly StyledProperty<SelectionUnit> SelectionUnitProperty =
        AvaloniaProperty.Register<KeplerGrid, SelectionUnit>(nameof(SelectionUnit), defaultValue: SelectionUnit.Row);

    public static readonly StyledProperty<SelectionMode> SelectionModeProperty =
        AvaloniaProperty.Register<KeplerGrid, SelectionMode>(nameof(SelectionMode), defaultValue: SelectionMode.Extended);

    public static readonly StyledProperty<IEnumerable?> SelectedItemsSourceProperty =
        AvaloniaProperty.Register<KeplerGrid, IEnumerable?>(nameof(SelectedItemsSource));

    public static readonly StyledProperty<NavigationBehavior> NavigationBehaviorProperty =
        AvaloniaProperty.Register<KeplerGrid, NavigationBehavior>(nameof(NavigationBehavior), defaultValue: NavigationBehavior.RowOnly);

    public static readonly StyledProperty<AutoScrollCurrentItemTriggers> AutoScrollCurrentItemProperty =
        AvaloniaProperty.Register<KeplerGrid, AutoScrollCurrentItemTriggers>(nameof(AutoScrollCurrentItem), defaultValue: AutoScrollCurrentItemTriggers.All);

    public static readonly StyledProperty<object?> CurrentItemProperty =
        AvaloniaProperty.Register<KeplerGrid, object?>(nameof(CurrentItem));

    public static readonly StyledProperty<Column?> CurrentColumnProperty =
        AvaloniaProperty.Register<KeplerGrid, Column?>(nameof(CurrentColumn));

    public static readonly StyledProperty<bool> ShowRowSelectorProperty =
        AvaloniaProperty.Register<KeplerGrid, bool>(nameof(ShowRowSelector));

    public static readonly StyledProperty<bool> HideSelectionProperty =
        AvaloniaProperty.Register<KeplerGrid, bool>(nameof(HideSelection));

    public static readonly StyledProperty<bool> SynchronizeSelectionWithCurrentProperty =
        AvaloniaProperty.Register<KeplerGrid, bool>(nameof(SynchronizeSelectionWithCurrent), defaultValue: true);

    public static readonly StyledProperty<bool> PreserveExtendedSelectionProperty =
        AvaloniaProperty.Register<KeplerGrid, bool>(nameof(PreserveExtendedSelection), defaultValue: true);

    static KeplerGrid()
    {
        IControlTemplate template = new FuncControlTemplate<KeplerGrid>((parent, nameScope) =>
        {
            var groupBy = new GroupByPanel();
            var filterRow = new FilterRowPresenter();
            var manager = new ColumnManagerPanel();
            var headers = new HeadersPresenter();
            var rows = new RowsPresenter();
            nameScope.Register("PART_GroupByArea", groupBy);
            nameScope.Register("PART_FilterRow", filterRow);
            nameScope.Register("PART_ColumnManager", manager);
            nameScope.Register("PART_HeadersPresenter", headers);
            nameScope.Register("PART_RowsPresenter", rows);

            // The filter row and column manager show or hide through UpdateSurfaceVisibilities:
            // a card mode hides every table-only surface, so the plain flag bindings would fight it.
            filterRow.Bind(ColumnLayoutPanel.FixedColumnCountProperty, parent.GetObservable(FixedColumnCountProperty));
            filterRow.Bind(FilterRowPresenter.ApplyFilterDelayProperty, parent.GetObservable(ApplyFilterDelayProperty));
            manager.Bind(ColumnLayoutPanel.FixedColumnCountProperty, parent.GetObservable(FixedColumnCountProperty));
            headers.Bind(ColumnLayoutPanel.FixedColumnCountProperty, parent.GetObservable(FixedColumnCountProperty));
            headers.Bind(HeadersPresenter.ShowSortIndexProperty, parent.GetObservable(ShowSortIndexProperty));
            rows.Bind(ColumnLayoutPanel.FixedColumnCountProperty, parent.GetObservable(FixedColumnCountProperty));

            // The card-view knobs flow straight through; the grid manages which table-only
            // surfaces are visible over which mode (UpdateSurfaceVisibilities).
            rows.Bind(RowsPresenter.CardLayoutProperty, parent.GetObservable(CardViewProperty));
            rows.Bind(RowsPresenter.CardWidthProperty, parent.GetObservable(CardWidthProperty));
            rows.Bind(RowsPresenter.CardFieldHeightProperty, parent.GetObservable(CardFieldHeightProperty));
            rows.Bind(RowsPresenter.CardTitleHeightProperty, parent.GetObservable(CardTitleHeightProperty));
            rows.Bind(RowsPresenter.CardLabelWidthProperty, parent.GetObservable(CardLabelWidthProperty));
            rows.Bind(RowsPresenter.CardHideEmptyCellsProperty, parent.GetObservable(CardHideEmptyCellsProperty));
            rows.Bind(RowsPresenter.CardTitleTemplateProperty, parent.GetObservable(CardTitleTemplateProperty));

            // Each surface renders inside a clipping viewport; the surfaces themselves carry the
            // scroll transforms (headers only horizontal — pinned vertically — rows both ways).
            // The rows scroll through a real ScrollViewer: the surface is an ILogicalScrollable,
            // so the viewer drives its offset and paints the bars from the same extent/viewport.
            var groupByHost = new Border { ClipToBounds = true, Child = groupBy };
            var filterHost = new Border { ClipToBounds = true, Child = filterRow };
            var headersHost = new Border { ClipToBounds = true, Child = headers };
            var rowsScroll = new ScrollViewer
            {
                Content = rows,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            };
            rowsScroll.Bind(ScrollViewer.HorizontalScrollBarVisibilityProperty, parent.GetObservable(HorizontalScrollBarVisibilityProperty));
            rowsScroll.Bind(ScrollViewer.VerticalScrollBarVisibilityProperty, parent.GetObservable(VerticalScrollBarVisibilityProperty));
            nameScope.Register("PART_RowsScroll", rowsScroll);

            // The stat row sits under the rows: one cell per configured column, scrolling in
            // lockstep with the cells. Hidden until statistics are configured.
            var statRow = new StatRowPresenter { IsVisible = false, Columns = parent.Columns };
            statRow.Bind(ColumnLayoutPanel.FixedColumnCountProperty, parent.GetObservable(FixedColumnCountProperty));
            statRow.Bind(StatRowPresenter.CellsProperty, parent.GetObservable(StatCellsProperty));
            statRow.Bind(StatRowPresenter.AutoCreateCellsProperty, parent.GetObservable(AutoCreateStatCellsProperty));
            statRow.Bind(StatRowPresenter.ValueTextProperty, parent.GetObservable(StatValueTextProperty));
            statRow.Bind(StatRowPresenter.AutoValueTextProperty, parent.GetObservable(StatAutoValueTextProperty));
            var statHost = new Border { ClipToBounds = true, Child = statRow };
            nameScope.Register("PART_StatRow", statRow);

            var layout = new Grid();
            layout.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            layout.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            layout.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            layout.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            layout.RowDefinitions.Add(new RowDefinition(GridLength.Star));
            layout.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            Grid.SetRow(groupByHost, 0);
            Grid.SetRow(filterHost, 1);
            Grid.SetRow(manager, 2);
            Grid.SetRow(headersHost, 3);
            Grid.SetRow(rowsScroll, 4);
            Grid.SetRow(statHost, 5);
            layout.Children.Add(groupByHost);
            layout.Children.Add(filterHost);
            layout.Children.Add(manager);
            layout.Children.Add(headersHost);
            layout.Children.Add(rowsScroll);
            layout.Children.Add(statHost);

            // The drag layer floats over every surface: the column drag ghost lives here, above
            // headers, rows and the group-by area, without being clipped by any host.
            var dragLayer = new Panel { IsHitTestVisible = false, ClipToBounds = true };
            nameScope.Register("PART_DragLayer", dragLayer);

            // The search strip floats top-right, over the group-by area, while it is open.
            var searchBox = new TextBox { MinWidth = 220, PlaceholderText = "Search (Ctrl+F)" };
            AutomationProperties.SetName(searchBox, "Search");
            var searchCount = new TextBlock { VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, Opacity = 0.7 };
            var searchClose = new Button { Content = "✕", MinWidth = 24 };
            AutomationProperties.SetName(searchClose, "Close search");
            var searchContent = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 8 };
            searchContent.Children.Add(searchBox);
            searchContent.Children.Add(searchCount);
            var searchStripContent = new DockPanel();
            DockPanel.SetDock(searchClose, Dock.Right);
            searchStripContent.Children.Add(searchClose);
            searchStripContent.Children.Add(searchContent);
            var searchStrip = new Border
            {
                IsVisible = false,
                IsHitTestVisible = true,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top,
                Margin = new Thickness(0, 4, 12, 0),
                Padding = new Thickness(8, 4),
                CornerRadius = new CornerRadius(4),
                ZIndex = 20,
                Child = searchStripContent,
            };
            searchStrip.Bind(Border.BackgroundProperty, parent.GetResourceObservable("KeplerGridPopupBackgroundBrush"));
            searchStrip.Bind(Border.BorderBrushProperty, parent.GetResourceObservable("KeplerGridPopupBorderBrush"));
            searchStrip.BorderThickness = new Thickness(1);
            nameScope.Register("PART_SearchStrip", searchStrip);
            searchBox.Bind(TextBox.TextProperty, new Avalonia.Data.Binding(nameof(SearchText)) { Source = parent, Mode = Avalonia.Data.BindingMode.TwoWay });
            searchClose.Click += (_, _) => parent.CloseSearch();

            var overlay = new Panel();
            overlay.Children.Add(layout);
            overlay.Children.Add(dragLayer);
            overlay.Children.Add(searchStrip);

            // The root carries the control's own surface: the theme styles Background, BorderBrush,
            // BorderThickness and CornerRadius on the grid.
            var root = new Border { Child = overlay };
            root.Bind(Border.BackgroundProperty, parent.GetObservable(BackgroundProperty));
            root.Bind(Border.BorderBrushProperty, parent.GetObservable(BorderBrushProperty));
            root.Bind(Border.BorderThicknessProperty, parent.GetObservable(BorderThicknessProperty));
            root.Bind(Border.CornerRadiusProperty, parent.GetObservable(CornerRadiusProperty));
            return root;
        });
        TemplatedControl.TemplateProperty.OverrideDefaultValue(typeof(KeplerGrid), template);
    }

    /// <summary>Horizontal pixels per wheel notch.</summary>
    private const double HorizontalWheelStep = 48;

    /// <summary>Vertical rows per wheel notch.</summary>
    private const double RowsPerWheelStep = 3;

    /// <summary>The row-selector pane's width while <see cref="ShowRowSelector"/> is on.</summary>
    private const double RowSelectorWidth = 24;

    private DataGridCollectionView _view = new(null);
    private DataGridCollectionView? _sortHookedView;
    private readonly SelectionModel _selection = new();
    private readonly SelectedItemList _selectedItems;
    private bool _adoptingSelectedItemsSource;
    private bool _refreshingColumns;
    private int _currentIndex = -1;

    /// <summary>
    /// The current flattened detail item, or <see langword="null"/> when the currency sits on a
    /// master row. The view-space currency (<see cref="_currentIndex"/>) snaps to the detail
    /// row's owning master, so every view-index consumer stays coherent while the visual frame
    /// rides the child row; the visual row re-resolves by reference after every walk rebuild
    /// (a sort re-orders the children).
    /// </summary>
    private object? _currentDetailItem;

    /// <summary>Whether a currency move is landing on a flattened detail row (the owner master is the view-space target; the auto-edit triggers must not fire for it).</summary>
    private bool _movingToDetailRow;
    private object? _currentItem;
    private bool _movingCurrency;
    private (int Row, int Column)? _navigationAnchor;   // where Shift+arrow extends from
    private IRowProvider? _provider;
    private RowsPresenter? _rowsPresenter;
    private HeadersPresenter? _headersPresenter;
    private FilterRowPresenter? _filterRow;
    private readonly Data.GroupDescriptionCollection _groupDescriptions = new();
    private GroupByPanel? _groupByArea;
    private ColumnManagerPanel? _columnManager;
    private Panel? _dragLayer;
    private StatRowPresenter? _statRow;

    /// <summary>The top overlay the header drag ghost floats in; for tests and hosting surfaces.</summary>
    internal Panel? DragLayer => _dragLayer;

    /// <summary>The formatted stat values the stat row reads; refreshed by <see cref="RecomputeStats"/>.</summary>
    public static readonly StyledProperty<System.Func<Data.StatCellConfiguration, string>?> StatValueTextProperty =
        AvaloniaProperty.Register<KeplerGrid, System.Func<Data.StatCellConfiguration, string>?>(nameof(StatValueText));

    /// <summary>The value-text provider for the stat row (set once at construction).</summary>
    public System.Func<Data.StatCellConfiguration, string>? StatValueText
    {
        get => GetValue(StatValueTextProperty);
        set => SetValue(StatValueTextProperty, value);
    }

    /// <summary>The auto-count provider for the stat row (set once at construction).</summary>
    public static readonly StyledProperty<System.Func<Column, string>?> StatAutoValueTextProperty =
        AvaloniaProperty.Register<KeplerGrid, System.Func<Column, string>?>(nameof(StatAutoValueText));

    /// <summary>The auto-count provider for the stat row (set once at construction).</summary>
    public System.Func<Column, string>? StatAutoValueText
    {
        get => GetValue(StatAutoValueTextProperty);
        set => SetValue(StatAutoValueTextProperty, value);
    }
    private TranslateTransform? _rowsTransform;

    public KeplerGrid()
    {
        _selectedItems = new SelectedItemList(this);
        Focusable = true;
        Columns.CollectionChanged += OnColumnsChanged;
        _groupDescriptions.CollectionChanged += OnGroupDescriptionsChanged;
        HookSortNotifications(_view);
        _view.CollectionChanged += OnViewItemsChanged;
        _view.GroupsChanged += OnViewGroupsChanged;
        // The drag-out gesture rides the grid's bubbling pointer events; the press arms even
        // when a click trigger (say, click-on-current-cell editing) handles it first.
        PointerMoved += OnDragOutPointerMoved;
        PointerReleased += OnDragOutPointerReleased;
        AddHandler(PointerPressedEvent,
            (EventHandler<PointerPressedEventArgs>)((_, e) => OnRowsPointerPressedForDragOut(e)),
            RoutingStrategies.Bubble, handledEventsToo: true);
        _statCells.CollectionChanged += (_, _) => { RecomputeStats(); UpdateStatRowVisibility(); };
        _detailConfigurations.CollectionChanged += (_, _) =>
        {
            if (_syncingDetailConfigurations)
            {
                return;   // the sync's own writes do not re-enter it
            }

            // Both follow-ups can write to this collection (the sync re-creates auto
            // configurations, the walk's resolve creates them lazily); writing from within
            // one of the collection's own events would trip ObservableCollection's
            // re-entrancy check. Land them on the next dispatcher pass instead.
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (_syncingDetailConfigurations || _view.DetailDescriptions.Count == 0)
                {
                    return;   // a rebind in between has already synchronized
                }

                SynchronizeDetailConfigurations();
                RebuildVisibleRows();
            });
        };
        SetCurrentValue(StatCellsProperty, _statCells);
        SetCurrentValue(StatValueTextProperty, (System.Func<Data.StatCellConfiguration, string>)(configuration => StatTextOf(configuration)));
        SetCurrentValue(StatAutoValueTextProperty, (System.Func<Column, string>)(column => AutoCountText(column)));
        HookEditNotifications(_view);
        GotFocus += (_, _) => UpdateSelectionSuppression();
        LostFocus += (_, _) => UpdateSelectionSuppression();

        _selection.SelectionChanging += (_, e) => SelectionChanging?.Invoke(this, e);
        _selection.SelectionChanged += (_, e) =>
        {
            SyncSelectionProjections();
            SelectionChanged?.Invoke(this, e);
        };
        _selection.AfterSelectionChanged += (_, _) => AfterSelectionChanged?.Invoke(this, EventArgs.Empty);

        // A preview of every press, ahead of its target: an edit ends before anything else reacts.
        AddHandler(PointerPressedEvent, OnPointerPressedPreview, RoutingStrategies.Tunnel);

        // A preview of Enter, Escape and Tab ahead of a focused editor: most editors consume
        // Enter themselves (a button clicks, a combo opens), but in a cell Enter commits.
        AddHandler(KeyDownEvent, OnKeyDownPreview, RoutingStrategies.Tunnel);

        // ...and a second pass after the editor for the editors that read Enter first (a date
        // picker parses its text on Enter): the row commits once the editor has read the input.
        AddHandler(KeyDownEvent, OnKeyDownAfterEditor, RoutingStrategies.Bubble, handledEventsToo: true);
    }

    /// <summary>
    /// Sees Enter, Escape and Tab before a focused editor does (tunnel) while a cell edits, and
    /// applies the editing keys (<see cref="HandleEditingKey"/>). Steps back while an editor
    /// popup is open — Enter then picks the highlighted item and Escape closes the popup, which
    /// is the editor's business — and for an editor that reads Enter and Tab itself first (see
    /// <see cref="CellEditor.ProcessesEnterKey"/>), which gets them on the way up instead. Arrow
    /// keys are not claimed here: an editor that uses them (a closed combo changes its
    /// selection) keeps them, and one that does not lets them bubble.
    /// </summary>
    private void OnKeyDownPreview(object? sender, KeyEventArgs e)
    {
        if (_inEditOperation || !IsEditingCell || e.Key is not (Key.Return or Key.Escape or Key.Tab))
        {
            return;
        }

        if (EditorProcessesEnterKey && e.Key is Key.Return or Key.Tab)
        {
            return;
        }

        if (HandleEditingKey(e))
        {
            e.Handled = true;
        }
    }

    /// <summary>
    /// The second pass, after the editor had the key (handled or not): for an editor that reads
    /// Enter and Tab itself first, applies the grid's editing keys once the editor has processed
    /// the input — the date picker parses its text on Enter, then this commits the row.
    /// </summary>
    private void OnKeyDownAfterEditor(object? sender, KeyEventArgs e)
    {
        if (_inEditOperation || !IsEditingCell || !EditorProcessesEnterKey)
        {
            return;
        }

        if (HandleEditingKey(e))
        {
            e.Handled = true;
        }
    }

    /// <summary>Whether the active cell's editor shows a popup (an open combo dropdown, an open calendar).</summary>
    private bool EditorPopupIsOpen()
    {
        if (_editState?.EditingCell is not { } active || CellFor(_view.IndexOf(_editState.Item), Columns.IndexOf(active.Column)) is not { } cell)
        {
            return false;
        }

        foreach (var control in cell.GetVisualDescendants())
        {
            if (control is ComboBox { IsDropDownOpen: true } or CalendarDatePicker { IsDropDownOpen: true })
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The items the grid displays. A <see cref="DataGridCollectionView"/> is used directly; anything else is wrapped in one.</summary>
    public IEnumerable? ItemsSource
    {
        get => GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    /// <summary>Whether columns are generated automatically from the view's item properties. Suppressed once explicit columns exist.</summary>
    public bool AutoGenerateColumns
    {
        get => GetValue(AutoGenerateColumnsProperty);
        set => SetValue(AutoGenerateColumnsProperty, value);
    }

    /// <summary>Whether the column manager row (visibility list and drag-reorder) is available.</summary>
    public bool ShowColumnManager
    {
        get => GetValue(ShowColumnManagerProperty);
        set => SetValue(ShowColumnManagerProperty, value);
    }

    /// <summary>Whether the fixed-header filter row with per-column editors is shown.</summary>
    public bool ShowFilterRow
    {
        get => GetValue(ShowFilterRowProperty);
        set => SetValue(ShowFilterRowProperty, value);
    }

    /// <summary>
    /// The filter row's auto-apply delay in milliseconds: positive debounces the apply (default
    /// 700), zero applies on every keystroke, negative applies when the editor loses focus.
    /// </summary>
    public int ApplyFilterDelay
    {
        get => GetValue(ApplyFilterDelayProperty);
        set => SetValue(ApplyFilterDelayProperty, value);
    }

    /// <summary>
    /// How checked auto-filter values combine: an item must match them in every auto-filtered
    /// column (<see cref="Data.AutoFilterMode.And"/>), in at least one
    /// (<see cref="Data.AutoFilterMode.Or"/>), or auto-filters are ignored
    /// (<see cref="Data.AutoFilterMode.None"/>). Mirrored onto the view.
    /// </summary>
    public Data.AutoFilterMode AutoFilterMode
    {
        get => GetValue(AutoFilterModeProperty);
        set => SetValue(AutoFilterModeProperty, value);
    }

    /// <summary>
    /// Maximum number of group levels the group-by area accepts; -1 for unlimited. Mirrored
    /// onto the view — adding a level beyond the cap is refused.
    /// </summary>
    public int MaxGroupLevels
    {
        get => GetValue(MaxGroupLevelsProperty);
        set => SetValue(MaxGroupLevelsProperty, value);
    }

    /// <summary>The grouping levels, outermost first. Adding, moving and removing regroups the view; the grouping survives an ItemsSource change.</summary>
    public Data.GroupDescriptionCollection GroupDescriptions => _groupDescriptions;

    /// <summary>
    /// When the horizontal scrollbar shows: <see cref="ScrollBarVisibility.Auto"/> shows it when
    /// the columns overflow the viewport, <see cref="ScrollBarVisibility.Visible"/> always,
    /// <see cref="ScrollBarVisibility.Hidden"/> never (wheel and keyboard still scroll),
    /// <see cref="ScrollBarVisibility.Disabled"/> disables the axis.
    /// </summary>
    public ScrollBarVisibility HorizontalScrollBarVisibility
    {
        get => GetValue(HorizontalScrollBarVisibilityProperty);
        set => SetValue(HorizontalScrollBarVisibilityProperty, value);
    }

    /// <summary>When the vertical scrollbar shows — see <see cref="HorizontalScrollBarVisibility"/>.</summary>
    public ScrollBarVisibility VerticalScrollBarVisibility
    {
        get => GetValue(VerticalScrollBarVisibilityProperty);
        set => SetValue(VerticalScrollBarVisibilityProperty, value);
    }

    /// <summary>How many of the first visible columns are frozen on the left while the rest scroll.</summary>
    public int FixedColumnCount
    {
        get => GetValue(FixedColumnCountProperty);
        set => SetValue(FixedColumnCountProperty, value);
    }

    /// <summary>Whether sorted headers show their 1-based sort order number next to the direction glyph.</summary>
    public bool ShowSortIndex
    {
        get => GetValue(ShowSortIndexProperty);
        set => SetValue(ShowSortIndexProperty, value);
    }

    /// <summary>The row backdrop; <see langword="null"/> leaves the grid's own background visible.</summary>
    public IBrush? RowBackground
    {
        get => GetValue(RowBackgroundProperty);
        set => SetValue(RowBackgroundProperty, value);
    }

    /// <summary>The backdrop of every other row while <see cref="AlternatingRows"/> is on.</summary>
    public IBrush? RowBackgroundAlternate
    {
        get => GetValue(RowBackgroundAlternateProperty);
        set => SetValue(RowBackgroundAlternateProperty, value);
    }

    /// <summary>Whether alternate rows are painted with <see cref="RowBackgroundAlternate"/>. Default <see langword="false"/>.</summary>
    public bool AlternatingRows
    {
        get => GetValue(AlternatingRowsProperty);
        set => SetValue(AlternatingRowsProperty, value);
    }

    /// <summary>Lines between rows and between cells; <see langword="null"/> for none.</summary>
    public IBrush? GridLinesBrush
    {
        get => GetValue(GridLinesBrushProperty);
        set => SetValue(GridLinesBrushProperty, value);
    }

    /// <summary>The default cell text's padding inside its cell.</summary>
    public Thickness CellPadding
    {
        get => GetValue(CellPaddingProperty);
        set => SetValue(CellPaddingProperty, value);
    }

    /// <summary>Whether a narrow row-selector pane sits left of the rows (the current-row marker; clicking it selects the row).</summary>
    public bool ShowRowSelector
    {
        get => GetValue(ShowRowSelectorProperty);
        set => SetValue(ShowRowSelectorProperty, value);
    }

    /// <summary>Whether the selection and currency visuals are blanked while the grid does not own keyboard focus.</summary>
    public bool HideSelection
    {
        get => GetValue(HideSelectionProperty);
        set => SetValue(HideSelectionProperty, value);
    }

    /// <summary>Whether moving the currency with the keyboard moves the selection with it.</summary>
    public bool SynchronizeSelectionWithCurrent
    {
        get => GetValue(SynchronizeSelectionWithCurrentProperty);
        set => SetValue(SynchronizeSelectionWithCurrentProperty, value);
    }

    /// <summary>
    /// Whether an existing multi-row/cell selection survives plain keyboard navigation (the
    /// currency moves through it); off, every plain move collapses the selection onto the target.
    /// </summary>
    public bool PreserveExtendedSelection
    {
        get => GetValue(PreserveExtendedSelectionProperty);
        set => SetValue(PreserveExtendedSelectionProperty, value);
    }

    /// <summary>What a click selects: whole rows or individual cells.</summary>
    public SelectionUnit SelectionUnit
    {
        get => GetValue(SelectionUnitProperty);
        set => SetValue(SelectionUnitProperty, value);
    }

    /// <summary>Whether selection is one item at a time or ranges with Shift/Ctrl.</summary>
    public SelectionMode SelectionMode
    {
        get => GetValue(SelectionModeProperty);
        set => SetValue(SelectionModeProperty, value);
    }

    /// <summary>
    /// The selected items, editable: adding and removing (through the list or the
    /// <see cref="AddToSelection"/>/<see cref="RemoveFromSelection"/> methods) updates the grid's
    /// selection; items not part of the view are rejected. The list reflects the current
    /// selection at all times — including after sorts and live source changes.
    /// </summary>
    public IList SelectedItems => _selectedItems;

    /// <summary>
    /// An external collection the grid keeps in sync with the selection: on assignment its
    /// current contents are adopted (items present in the view), and every selection change is
    /// mirrored into it when it implements <see cref="IList"/>.
    /// </summary>
    public IEnumerable? SelectedItemsSource
    {
        get => GetValue(SelectedItemsSourceProperty);
        set => SetValue(SelectedItemsSourceProperty, value);
    }

    /// <summary>The first selected item; setting it replaces the selection. <see langword="null"/> clears it.</summary>
    public object? SelectedItem
    {
        get => _selection.FirstSelectedRowIndex >= 0 ? _view[_selection.FirstSelectedRowIndex] : null;
        set
        {
            if (value is null)
            {
                ClearSelection();
                return;
            }

            var index = _view.IndexOf(value);
            if (index < 0)
            {
                throw new ArgumentException("The item is not part of the view.", nameof(value));
            }

            _selection.ReplaceRows(new IndexRange(index, index), SelectionReason.Programmatic);
        }
    }

    /// <summary>The first selected row's index, or -1; setting it replaces the selection, a negative value clears it.</summary>
    public int SelectedIndex
    {
        get => _selection.FirstSelectedRowIndex;
        set
        {
            if (value < 0)
            {
                ClearSelection();
                return;
            }

            if (value >= _view.Count)
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "The index is outside the view.");
            }

            _selection.ReplaceRows(new IndexRange(value, value), SelectionReason.Programmatic);
        }
    }

    /// <summary>The selected row ranges (in cell unit: the rows any selected cell touches).</summary>
    public IReadOnlyList<IndexRange> SelectedItemRanges => _selection.CoveredRows;

    /// <summary>The selected cell rectangles (item index ranges × column positions).</summary>
    public IReadOnlyList<CellRange> SelectedCellRanges => _selection.Cells;

    /// <summary>The selection state the surfaces render against. Internal — visual wiring.</summary>
    internal SelectionModel Selection => _selection;

    /// <summary>Raised before the selection changes; cancel to keep it.</summary>
    public event EventHandler<SelectionChangingEventArgs>? SelectionChanging;

    /// <summary>Raised after an applied selection change, with the added/removed spans.</summary>
    public event EventHandler<SelectionChangedEventArgs>? SelectionChanged;

    /// <summary>Raised after every applied selection change.</summary>
    public event EventHandler? AfterSelectionChanged;

    /// <summary>Selects every row (or, in cell unit, every cell).</summary>
    public void SelectAll()
    {
        if (SelectionUnit == SelectionUnit.Row)
        {
            _selection.SelectAllRows(_view.Count, SelectionReason.Programmatic);
        }
        else
        {
            var columns = Math.Max(1, Columns.Count);
            _selection.ReplaceCells(new CellRange(new IndexRange(0, _view.Count - 1), new IndexRange(0, columns - 1)), SelectionReason.Programmatic);
        }
    }

    /// <summary>Empties the selection.</summary>
    public void ClearSelection() => _selection.Clear(SelectionReason.Programmatic);

    /// <summary>Clears every column's filter criterion and the filter row's texts.</summary>
    public void ClearFilter()
    {
        if (_filterRow is not null)
        {
            _filterRow.ClearAll();
            return;
        }

        foreach (var column in Columns)
        {
            if (column.FieldName is { } fieldName)
            {
                _view.SetFilterCriterion(fieldName, null);
            }
        }
    }

    /// <summary>Adds an item to the selection (in single mode it replaces it). The item must be part of the view.</summary>
    public void AddToSelection(object item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var index = ResolveViewIndex(item);
        if (SelectionMode == SelectionMode.Single)
        {
            _selection.ReplaceRows(new IndexRange(index, index), SelectionReason.Programmatic);
        }
        else
        {
            _selection.AddRows(new IndexRange(index, index), SelectionReason.Programmatic);
        }
    }

    /// <summary>Removes an item from the selection. The item must be part of the view.</summary>
    public void RemoveFromSelection(object item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var index = ResolveViewIndex(item);
        _selection.RemoveRows(new IndexRange(index, index), SelectionReason.Programmatic);
    }

    private int ResolveViewIndex(object item)
    {
        var index = _view.IndexOf(item);
        if (index < 0)
        {
            throw new ArgumentException("The item is not part of the view.", nameof(item));
        }

        return index;
    }

    // ---- Currency & navigation ---------------------------------------------------------------

    /// <summary>What the keyboard moves: nothing, whole rows, single cells, or both.</summary>
    public NavigationBehavior NavigationBehavior
    {
        get => GetValue(NavigationBehaviorProperty);
        set => SetValue(NavigationBehaviorProperty, value);
    }

    /// <summary>What makes the grid scroll the current item into view.</summary>
    public AutoScrollCurrentItemTriggers AutoScrollCurrentItem
    {
        get => GetValue(AutoScrollCurrentItemProperty);
        set => SetValue(AutoScrollCurrentItemProperty, value);
    }

    /// <summary>
    /// The item the grid's currency is on; <see langword="null"/> when the currency is unset or
    /// the view is empty. Setting an item of the view moves the currency to it (cancelable
    /// through <see cref="CurrentChanging"/>); null clears it.
    /// </summary>
    public object? CurrentItem
    {
        get => _currentItem;
        set
        {
            if (value is null)
            {
                MoveCurrent(-1, -1, SelectionReason.Programmatic);
                return;
            }

            var index = _view.IndexOf(value);
            if (index < 0)
            {
                throw new ArgumentException("The item is not part of the view.", nameof(value));
            }

            MoveCurrent(index, CurrentColumnIndex, SelectionReason.Programmatic);
        }
    }

    /// <summary>The column the grid's currency carries, or <see langword="null"/> for row-only currency.</summary>
    public Column? CurrentColumn
    {
        get => GetValue(CurrentColumnProperty);
        set => SetValue(CurrentColumnProperty, value);
    }

    /// <summary>The current column's position in the columns collection, or -1 for row-only currency.</summary>
    public int CurrentColumnIndex => CurrentColumn is { } column ? Columns.IndexOf(column) : -1;

    /// <summary>The current column's field name, or <see langword="null"/> for row-only currency.</summary>
    public string? CurrentColumnFieldName => CurrentColumn?.FieldName;

    /// <summary>Raised before the currency moves; cancel to keep it.</summary>
    public event EventHandler<CurrentChangingEventArgs>? CurrentChanging;

    /// <summary>Raised after the currency moved.</summary>
    public event EventHandler<CurrentChangedEventArgs>? CurrentChanged;

    /// <summary>Moves the currency to <paramref name="item"/>; an item outside the view is ignored, null clears it.</summary>
    public void MoveCurrentTo(object? item)
    {
        if (item is null)
        {
            MoveCurrent(-1, -1, SelectionReason.Programmatic);
            return;
        }

        var index = _view.IndexOf(item);
        if (index >= 0)
        {
            MoveCurrent(index, CurrentColumnIndex, SelectionReason.Programmatic);
        }
    }

    /// <summary>Moves the currency to a row (and optionally a column) index; both are clamped into the view.</summary>
    public void MoveCurrentToIndex(int row, int column = -1) => MoveCurrent(row, column, SelectionReason.Programmatic);

    /// <summary>Scrolls the row of <paramref name="item"/> into the viewport (and the current column with it).</summary>
    public void BringItemIntoView(object item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var visual = _provider?.GetVisualRow(_view.IndexOf(item));
        if (visual is { } visualRow)
        {
            _rowsPresenter?.BringIntoView(visualRow, CurrentColumnIndex >= 0 ? CurrentColumnIndex : null);
        }
    }

    /// <summary>
    /// The one currency mutation: validates and clamps the target, ends an edit the currency is
    /// leaving (a refused commit blocks the move), runs the cancelable <see cref="CurrentChanging"/>
    /// gate, applies and raises <see cref="CurrentChanged"/>, then updates the visuals and the
    /// auto-scroll and evaluates the currency edit triggers. Selection is not touched — callers
    /// that synchronize it (the keyboard) do so after the move succeeded. Returns
    /// <see langword="false"/> when <see cref="CurrentChanging"/> canceled the move or the edit
    /// being left could not commit.
    /// </summary>
    private bool MoveCurrent(int row, int column, SelectionReason reason)
    {
        if (_currentInsertionRow)
        {
            _currentInsertionRow = false;   // a real currency move leaves the insertion row
            RefreshCurrentVisualRow();
        }

        if (_view.Count == 0)
        {
            row = -1;
            column = -1;
        }
        else if (row >= 0)
        {
            row = Math.Clamp(row, 0, _view.Count - 1);
        }

        if (row < 0 || Columns.Count == 0)
        {
            column = -1;
        }
        else
        {
            column = Math.Clamp(column, -1, Columns.Count - 1);
        }

        if (row == _currentIndex && column == CurrentColumnIndex)
        {
            return true;
        }

        var previousRow = _currentIndex;

        if (!_inEditOperation && _editState is { } editing)
        {
            var targetItem = row >= 0 && row < _view.Count ? _view[row] : null;
            if (!ReferenceEquals(targetItem, editing.Item))
            {
                // Another row: the edited row commits first. The commit may have refreshed and
                // re-sorted the view, so the target is resolved again by identity.
                if (!EndEdit())
                {
                    return false;
                }

                if (targetItem is not null)
                {
                    row = _view.IndexOf(targetItem) is >= 0 and var resolved
                        ? resolved
                        : Math.Min(previousRow, _view.Count - 1);
                }
            }
            else if (editing.EditingCell is { } active && Columns.IndexOf(active.Column) != column)
            {
                // Another cell of the same row: the active cell's edit ends (its value pushes
                // under CellEndingEdit, else waits for the row).
                _inEditOperation = true;
                try
                {
                    if (!EndCellEdit(commit: true))
                    {
                        return false;
                    }
                }
                finally
                {
                    _inEditOperation = false;
                }
            }
        }

        var newItem = row >= 0 && row < _view.Count ? _view[row] : null;
        var changing = new CurrentChangingEventArgs(_currentItem, newItem, reason);
        CurrentChanging?.Invoke(this, changing);
        if (changing.Cancel)
        {
            return false;
        }

        _currentIndex = row;
        _currentItem = newItem;
        _currentDetailItem = null;   // a view-space currency move leaves any flattened detail row
        var newColumn = column >= 0 && column < Columns.Count ? Columns[column] : null;
        _movingCurrency = true;
        try
        {
            SetCurrentValue(CurrentItemProperty, newItem);
            SetCurrentValue(CurrentColumnProperty, newColumn);
        }
        finally
        {
            _movingCurrency = false;
        }

        if (_rowsPresenter is not null)
        {
            RefreshCurrentVisualRow();
        }

        CurrentChanged?.Invoke(this, new CurrentChangedEventArgs(newItem, reason));
        if ((AutoScrollCurrentItem & AutoScrollCurrentItemTriggers.CurrentChanged) != 0)
        {
            BringCurrentIntoView();
        }

        // The currency triggers: the cell that just became current starts editing at once. The
        // row trigger edits the row's first editable cell (the currency may carry no column under
        // row-only navigation, or a read-only one); the cell trigger edits the current cell only.
        // A move landing on a flattened detail row edits nothing (its owner master is the
        // view-space target).
        if (!_inEditOperation && !_movingToDetailRow && (EditTriggers & (Editing.EditTriggers.CellIsCurrent | Editing.EditTriggers.RowIsCurrent)) != 0)
        {
            var rowChanged = row != previousRow;
            var target = column;
            if ((EditTriggers & Editing.EditTriggers.RowIsCurrent) != 0 && rowChanged && (target < 0 || IsCellReadOnly(row, target)))
            {
                target = FirstEditableColumn(row);
            }

            if (target >= 0 && ((EditTriggers & Editing.EditTriggers.CellIsCurrent) != 0 || ((EditTriggers & Editing.EditTriggers.RowIsCurrent) != 0 && rowChanged)))
            {
                BeginEdit(row, target);
            }
        }

        return true;
    }

    /// <summary>Silently re-indexes the currency after a view mutation (structural shifts raise no events).</summary>
    private void SetCurrentIndexSilently(int index)
    {
        _currentInsertionRow = false;
        _currentIndex = index;
        _currentItem = index >= 0 && index < _view.Count ? _view[index] : null;
        _movingCurrency = true;
        try
        {
            SetCurrentValue(CurrentItemProperty, _currentItem);
        }
        finally
        {
            _movingCurrency = false;
        }

        if (_rowsPresenter is not null)
        {
            RefreshCurrentVisualRow();
        }
    }

    /// <summary>Shifts the currency down after items were inserted above it.</summary>
    private void ShiftCurrentAfterInsert(int index, int count)
    {
        if (_currentIndex >= index)
        {
            SetCurrentIndexSilently(_currentIndex + count);
        }
    }

    /// <summary>
    /// Shifts the currency up after items above it were removed; when the current item itself
    /// was removed, the currency moves to the item that took its place (clamped into the view).
    /// </summary>
    private void ShiftCurrentAfterRemove(int index, int count)
    {
        if (_currentIndex >= index + count)
        {
            SetCurrentIndexSilently(_currentIndex - count);
        }
        else if (_currentIndex >= index)
        {
            SetCurrentIndexSilently(Math.Min(index - 1, _view.Count - 1));
        }
    }

    /// <summary>Re-resolves the currency by item identity after a view reset (a sort or filter remap).</summary>
    private void RemapCurrencyByItem()
    {
        if (_currentItem is null)
        {
            return;
        }

        var index = _view.IndexOf(_currentItem);
        SetCurrentIndexSilently(index);

        // The keyboard anchor follows the item too, so Shift+arrow after a sort extends from
        // the current row rather than from its old slot.
        if (_navigationAnchor is { } anchor)
        {
            _navigationAnchor = index >= 0 ? (index, anchor.Column) : null;
        }
    }

    private void BringCurrentIntoView()
    {
        if (_rowsPresenter is null)
        {
            return;
        }

        if (_currentInsertionRow)
        {
            if (InsertionRowVisual() is { } ghostRow)
            {
                _rowsPresenter.BringIntoView(ghostRow, null);
            }

            return;
        }

        if (_currentIndex < 0)
        {
            return;
        }

        var visual = _provider?.GetVisualRow(_currentIndex);
        if (visual is not { } visualRow)
        {
            return;
        }

        var column = CurrentColumnIndex;
        _rowsPresenter.BringIntoView(
            visualRow,
            NavigationBehavior == NavigationBehavior.RowOnly || column < 0 ? null : column);
    }

    /// <summary>
    /// Selection flags that react to keyboard focus: <see cref="HideSelection"/> blanks the
    /// visuals while the grid does not own focus, and the <see cref="AutoScrollCurrentItem"/>
    /// focus trigger scrolls the current item in.
    /// </summary>
    private void UpdateSelectionSuppression()
    {
        if (_rowsPresenter is null)
        {
            return;
        }

        _rowsPresenter.SelectionSuppressed = HideSelection && !IsKeyboardFocusWithin;
        _rowsPresenter.RefreshSelectionVisuals();
        _rowsPresenter.RefreshCurrentVisuals();
        if ((AutoScrollCurrentItem & AutoScrollCurrentItemTriggers.FocusChanged) != 0
            && !_rowsPresenter.SelectionSuppressed
            && IsKeyboardFocusWithin)
        {
            BringCurrentIntoView();
        }
    }

    /// <summary>Refreshes the projections of the selection: the items list, the rows/cells visuals and the source mirror.</summary>
    private void SyncSelectionProjections()
    {
        _selectedItems.ResetFrom(_selection.SelectedRowIndexes.Select(i => _view[i]));

        if (_rowsPresenter is not null)
        {
            _rowsPresenter.Selection = _selection;
            _rowsPresenter.SelectionUnit = SelectionUnit;
            _rowsPresenter.RefreshSelectionVisuals();
        }

        if (SelectedItemsSource is IList source && !_adoptingSelectedItemsSource)
        {
            source.Clear();
            foreach (var item in _selectedItems)
            {
                source.Add(item);
            }
        }
    }

    /// <summary>Adopts an assigned <see cref="SelectedItemsSource"/>: its items present in the view become the selection.</summary>
    private void AdoptSelectedItemsSource(IEnumerable? source)
    {
        _selection.Reset();
        if (source is not null)
        {
            _selection.ResetRows(source.Cast<object?>()
                .Select(item => _view.IndexOf(item!))
                .Where(index => index >= 0));
        }

        _adoptingSelectedItemsSource = true;
        try
        {
            SyncSelectionProjections();
        }
        finally
        {
            _adoptingSelectedItemsSource = false;
        }
    }

    /// <summary>The visible columns, in display order.</summary>
    public ColumnCollection Columns { get; } = new();

    /// <summary>The collection view the grid is bound through. Never <see langword="null"/>.</summary>
    public DataGridCollectionView View => _view;

    /// <summary>The rows surface realizing the view's rows, once the control template is applied.</summary>
    public RowsPresenter? Rows => _rowsPresenter;

    /// <summary>The header strip above the rows, once the control template is applied.</summary>
    public HeadersPresenter? Headers => _headersPresenter;

    /// <summary>The column manager row, once the control template is applied. Visible while <see cref="ShowColumnManager"/> is on.</summary>
    public ColumnManagerPanel? ColumnManager => _columnManager;

    /// <summary>The filter row, once the control template is applied. Visible while <see cref="ShowFilterRow"/> is on.</summary>
    public FilterRowPresenter? FilterRow => _filterRow;

    /// <summary>The group-by area, once the control template is applied.</summary>
    public GroupByPanel? GroupByArea => _groupByArea;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == CardViewProperty
            || change.Property == ShowFilterRowProperty
            || change.Property == ShowColumnManagerProperty)
        {
            UpdateSurfaceVisibilities();
        }

        if (change.Property == ItemsSourceProperty)
        {
            RebindView(change.NewValue as IEnumerable);
        }
        else if (change.Property == AutoGenerateColumnsProperty)
        {
            RefreshColumns(allowAutoGenerate: true);
        }
        else if (change.Property == MasterDetailLayoutProperty)
        {
            // The caches are per-mode: dispose the side that is leaving, re-ensure the side
            // that is arriving for every still-expanded item (expansion state survives the
            // switch), then the walk re-injects in the new shape.
            if (MasterDetailLayout == MasterDetailLayoutMode.Flatten)
            {
                DisposeAllDetailGrids();
                foreach (var item in _expandedDetails)
                {
                    EnsureDetailItems(item);
                }
            }
            else
            {
                DisposeAllDetailItems();
                foreach (var item in _expandedDetails)
                {
                    EnsureDetailGrids(item);
                }
            }

            RebuildVisibleRows();
        }
        else if (change.Property == ShowInsertionRowProperty)
        {
            OnShowInsertionRowChanged(change.GetNewValue<bool>());
        }
        else if (change.Property == ReadOnlyProperty)
        {
            // A read-only grid hides the insertion row; opening it up brings it back.
            UpdateInsertionRowAvailability();
        }
        else if (change.Property == SearchTextProperty && _isSearchOpen)
        {
            RestartDebounce();   // search-as-you-type, debounced
        }
        else if (change.Property == AutoCreateStatCellsProperty)
        {
            RecomputeStats();
            UpdateStatRowVisibility();
        }
        else if (change.Property == ItemContainerStyleProperty || change.Property == ItemContainerStyleSelectorProperty)
        {
            RefreshCellStates();   // the row styles re-stamp at once
        }
        else if (change.Property == AllowDetailToggleProperty)
        {
            if (_provider is ViewRowProvider)
            {
                RebuildVisibleRows();   // the walk re-binds: the detail toggles re-stamp at once
            }
            else
            {
                RefreshCellStates();
            }
        }
        else if (change.Property == SelectionUnitProperty)
        {
            // Row and cell selections are different dimensions — switching starts clean.
            _selection.Reset();
            SyncSelectionProjections();
        }
        else if (change.Property == SelectedItemsSourceProperty)
        {
            AdoptSelectedItemsSource(change.NewValue as IEnumerable);
        }
        else if (change.Property == SelectionModeProperty && _rowsPresenter is not null)
        {
            _rowsPresenter.SelectionMode = SelectionMode;
        }
        else if (change.Property == CurrentItemProperty && !_movingCurrency)
        {
            // A binding pushed a new current item: route it through the cancelable move.
            if (change.NewValue is null)
            {
                MoveCurrent(-1, -1, SelectionReason.Programmatic);
            }
            else if (_view.IndexOf(change.NewValue) is >= 0 and var index)
            {
                MoveCurrent(index, CurrentColumnIndex, SelectionReason.Programmatic);
            }
        }
        else if (change.Property == CurrentColumnProperty && !_movingCurrency)
        {
            var column = change.NewValue as Column;
            if (column is null || Columns.Contains(column))
            {
                MoveCurrent(_currentIndex, column is null ? -1 : Columns.IndexOf(column), SelectionReason.Programmatic);
            }
        }
        else if (change.Property == ShowRowSelectorProperty && _rowsPresenter is not null)
        {
            _rowsPresenter.RowSelectorWidth = ShowRowSelector ? RowSelectorWidth : 0;
        }
        else if (change.Property == HideSelectionProperty)
        {
            UpdateSelectionSuppression();
        }
        else if (change.Property == AutoFilterModeProperty)
        {
            _view.AutoFilterMode = AutoFilterMode;
        }
        else if (change.Property == MaxGroupLevelsProperty)
        {
            _view.MaxGroupLevels = MaxGroupLevels;
        }
        else if (change.Property == ReadOnlyProperty
            || change.Property == CellEditorSelectorProperty
            || change.Property == CellEditorDisplayConditionsProperty
            || change.Property == UpdateSourceTriggerProperty)
        {
            RefreshCellStates();
        }
        else if (change.Property == RowReadOnlyPathProperty)
        {
            ValidateRowReadOnlyPath();
            RefreshCellStates();
        }
    }

    /// <summary>A row was entered or left by the pointer: only mouse-over editor display conditions care.</summary>
    private void OnRowPointerChanged(RowContainer row, bool entered) => OnPointerAffectsDisplay();

    /// <summary>A cell was entered or left by the pointer: only mouse-over editor display conditions care.</summary>
    private void OnCellPointerChanged(CellContainer cell, bool entered) => OnPointerAffectsDisplay();

    private void OnPointerAffectsDisplay()
    {
        var any = CellEditorDisplayConditions;
        foreach (var column in Columns)
        {
            any |= column.CellEditorDisplayConditions ?? CellEditorDisplayConditions;
        }

        if ((any & (Editing.CellEditorDisplayConditions.MouseOverCell | Editing.CellEditorDisplayConditions.MouseOverRow)) != 0)
        {
            RefreshCellStates();
        }
    }

    /// <summary>
    /// While a cell edits, only the editing keys are the grid's (<see cref="HandleEditingKey"/>);
    /// everything else is the editor's. Otherwise Ctrl+A selects everything, F2 begins an edit
    /// (<see cref="EditTriggers.BeginEditCommand"/>), and the navigation keys move the currency
    /// (see <see cref="HandleNavigationKey"/>).
    /// </summary>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        if (IsEditingCell)
        {
            // Keys the tunnel left (an open popup, or an editor that reads Enter and Tab itself
            // first): the latter are handled after the editor, by OnKeyDownAfterEditor.
            if (!EditorProcessesEnterKey && HandleEditingKey(e))
            {
                e.Handled = true;
            }

            return;
        }

        // A row still editing with no active cell (the user moved on within it): Enter commits
        // it, Escape cancels it, Tab walks on; the other keys navigate as usual.
        if (IsEditingRow && e.Key is Key.Return or Key.Escape or Key.Tab)
        {
            if (HandleEditingKey(e))
            {
                e.Handled = true;
            }

            return;
        }

        if (e.Key == Key.A && (e.KeyModifiers & KeyModifiers.Control) != 0)
        {
            SelectAll();
            e.Handled = true;
            return;
        }

        // Copy the selection, in every seeded clipboard format at once.
        if ((e.Key == Key.C || e.Key == Key.Insert) && (e.KeyModifiers & KeyModifiers.Control) != 0)
        {
            e.Handled = CopyToClipboard();
            if (e.Handled)
            {
                return;
            }
        }

        // The search: Ctrl+F opens the strip, Esc over it closes, F3 walks the matches.
        if (e.Key == Key.F && (e.KeyModifiers & KeyModifiers.Control) != 0 && AllowSearch && !IsSearchOpen)
        {
            OpenSearch();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.F3 && _searchMatches.Count > 0)
        {
            NextSearchMatch(backwards: (e.KeyModifiers & KeyModifiers.Shift) != 0);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape && _isSearchOpen && _searchStrip?.IsKeyboardFocusWithin == true)
        {
            CloseSearch();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Delete && IsDeleteCommandEnabled && !EditorPopupIsOpen())
        {
            // Not while a cell edits: the editor owns Delete (a caret key). A press on an
            // editing grid without an active editor deletes the selection.
            if (!IsEditingCell && DeleteSelectedItems())
            {
                e.Handled = true;
                return;
            }
        }

        if (e.Key == Key.F2 && (EditTriggers & Editing.EditTriggers.BeginEditCommand) != 0)
        {
            BeginEdit();
            e.Handled = true;
            return;
        }

        // The current cell's editor may claim a key as its activation gesture (Space on a check
        // box, F4 or Alt+Down on a combo): the edit begins and the key is replayed into the editor.
        if (_currentInsertionRow && (EditTriggers & Editing.EditTriggers.ActivationGesture) != 0)
        {
            var column = CurrentColumnIndex;
            var ghostEditor = column >= 0 ? ResolveCellEditor(Columns[column], null) : null;
            if (ghostEditor is { EditTemplate: not null } && ghostEditor.ActivationGestures.MatchesKey(e))
            {
                BeginInsertionEdit(column, focused => ReplayKey(focused, e));
                e.Handled = true;
                return;
            }
        }

        var activation = ActivationColumn();
        if (activation >= 0 && ActivationEditor(_currentIndex, activation) is { } editor && editor.ActivationGestures.MatchesKey(e))
        {
            ActivateWithKey(_currentIndex, activation, e);
            e.Handled = true;
            return;
        }

        if (HandleNavigationKey(e.Key, e.KeyModifiers))
        {
            e.Handled = true;
        }
    }

    /// <summary>
    /// Typed text on a current cell whose editor activates on text (type-to-edit): the edit
    /// begins, the editor's content is selected, and the text is replayed so it replaces it.
    /// </summary>
    protected override void OnTextInput(TextInputEventArgs e)
    {
        base.OnTextInput(e);

        if (IsEditingCell || _inEditOperation || string.IsNullOrEmpty(e.Text))
        {
            return;
        }

        // Typing over the insertion row starts the insertion; the text replays into the new
        // cell's editor once it exists (type-to-edit).
        if (_currentInsertionRow
            && (EditTriggers & Editing.EditTriggers.ActivationGesture) != 0
            && CurrentColumnIndex >= 0
            && ResolveCellEditor(Columns[CurrentColumnIndex], null) is { EditTemplate: not null } ghostEditor
            && ghostEditor.ActivationGestures.MatchesText(e))
        {
            BeginInsertionEdit(CurrentColumnIndex, focused => ReplayText(focused, e.Text));
            e.Handled = true;
            return;
        }

        var activation = ActivationColumn();
        if (activation >= 0 && ActivationEditor(_currentIndex, activation) is { } editor && editor.ActivationGestures.MatchesText(e))
        {
            ActivateWithText(_currentIndex, activation, e.Text);
            e.Handled = true;
        }
    }

    /// <summary>
    /// Sees every press before its target (tunnel): a press outside the active editor ends the
    /// edit — a refused commit swallows the press, Excel-style — and a press on a displayed but
    /// inactive editor applies the click itself, since that editor handles the press and the
    /// release path never runs. Presses inside the editing editor's popup (a calendar, a combo
    /// dropdown) are the popup's business: routed events cross the popup's logical parents, so
    /// this preview does see them — and must not end the row edit on them, or selecting a day
    /// would close the editor mid-pick.
    /// </summary>
    private void OnPointerPressedPreview(object? sender, PointerPressedEventArgs e)
    {
        if (e.Source is Visual pressed && !pressed.GetVisualAncestors().OfType<KeplerGrid>().Any())
        {
            return;   // a press outside the grid's own tree: the editing editor's popup (calendar, dropdown)
        }

        if (_rowsPresenter is null || !e.GetCurrentPoint(_rowsPresenter).Properties.IsLeftButtonPressed)
        {
            return;
        }

        var insideEditingCell = IsEditingCell
            && e.Source is Visual source
            && source.GetVisualAncestors().OfType<CellContainer>().FirstOrDefault() is { IsEditing: true };

        if (IsEditingRow && !insideEditingCell)
        {
            if (!EndEdit())
            {
                e.Handled = true;
                return;
            }
        }

        if (insideEditingCell || _rowsPresenter.HitTest(e.GetCurrentPoint(_rowsPresenter).Position) is not { } hit)
        {
            return;
        }

        if (hit.Column >= 0
            && hit.Column != RowsPresenter.SelectorColumn
            && _provider?.GetRowKind(hit.Row) == RowKind.Item
            && _rowsPresenter.CellAt(hit.Row, hit.Column) is { IsEditorDisplayed: true, IsEditing: false })
        {
            _rowsPresenter.ApplyEditorPress(hit.Row, hit.Column);
        }
    }

    /// <summary>
    /// The navigation keys: arrows and Tab move the currency per <see cref="NavigationBehavior"/>,
    /// PageUp/PageDown page over rows, Home/End jump to the ends, Space toggles the current
    /// row/cell. Shift extends the selection from the navigation anchor; Ctrl moves the currency
    /// without touching the selection; a plain move replaces the selection with the target unless
    /// an extended selection is preserved.
    /// </summary>
    private bool HandleNavigationKey(Key key, KeyModifiers modifiers)
    {
        var behavior = NavigationBehavior;
        if (behavior == NavigationBehavior.None || Columns.Count == 0)
        {
            return false;
        }

        if (key == Key.Space)
        {
            if (!_currentInsertionRow)   // the insertion row backs no item to toggle
            {
                ToggleCurrent();
            }

            return true;
        }

        if (behavior == NavigationBehavior.RowOnly && key is Key.Left or Key.Right or Key.Tab)
        {
            return false;
        }

        // On the insertion row, Left/Right only move the marker's column: the row backs no item,
        // and the walk resolution below would clamp the currency back onto the last data row.
        if (_currentInsertionRow && key is Key.Left or Key.Right)
        {
            var ghostColumn = key == Key.Left
                ? Math.Max(0, CurrentColumnIndex - 1)
                : Math.Min(Columns.Count - 1, CurrentColumnIndex + 1);
            if (ghostColumn != CurrentColumnIndex)
            {
                SetInsertionRowCurrent(ghostColumn);
            }

            return true;
        }

        // With no currency yet, the first key places it on the starting position (the
        // selection's first row, else the top-left) instead of moving off it. Vertical
        // movement walks the VISIBLE rows — grouping interleave headers and hide collapsed
        // members, so flat view indexes would jump the currency out of sight. The insertion
        // row participates as the walk's tail: Down/PageDown/Tab-wrap reach it, Up leaves it.
        if (behavior == NavigationBehavior.None || (WalkRowCount() == 0 && InsertionRowVisual() is null))
        {
            return false;
        }

        var hadCurrent = _currentIndex >= 0;
        var column = CurrentColumnIndex >= 0 ? CurrentColumnIndex : 0;
        var columnCount = Columns.Count;
        var pageRows = Math.Max(1, (int)((_rowsPresenter?.Viewport.Height ?? 0) / (_rowsPresenter?.RowHeight ?? 1)));
        var rowDelta = 0;
        var toStart = false;
        var toEnd = false;

        switch (key)
        {
            case Key.Up: rowDelta = -1; break;
            case Key.Down: rowDelta = 1; break;
            case Key.PageUp: rowDelta = -pageRows; break;
            case Key.PageDown: rowDelta = pageRows; break;
            case Key.Home:
                toStart = true;
                column = 0;
                break;
            case Key.End:
                toEnd = true;
                column = columnCount - 1;
                break;
            case Key.Left: column = hadCurrent ? Math.Max(0, column - 1) : 0; break;
            case Key.Right: column = hadCurrent ? Math.Min(columnCount - 1, column + 1) : 0; break;
            case Key.Tab:
                // Tab wraps like a spreadsheet: past the last column into the next visible row.
                if (hadCurrent)
                {
                    if ((modifiers & KeyModifiers.Shift) != 0)
                    {
                        column -= 1;
                        if (column < 0)
                        {
                            column = columnCount - 1;
                            rowDelta = -1;
                        }
                    }
                    else
                    {
                        column += 1;
                        if (column >= columnCount)
                        {
                            column = 0;
                            rowDelta = 1;
                        }
                    }
                }

                break;
            default:
                return false;
        }

        int row;
        if (toStart || toEnd)
        {
            var target = toStart ? FirstVisibleItemRow() : LastVisibleItemRow();
            if (target is not { } visual)
            {
                return true;   // no visible items at all (every group collapsed): the key does nothing
            }

            row = ItemRowToViewIndex(visual);
        }
        else
        {
            int? start;
            if (_currentInsertionRow)
            {
                start = InsertionRowVisual();   // the keyboard moves off the insertion row itself
            }
            else if (hadCurrent)
            {
                start = CurrentVisualRow(true, rowDelta);
            }
            else
            {
                // The first key places the currency on the selected row when it is visible,
                // else on the first (moving down) or last (moving up) visible item.
                var selected = _selection.FirstSelectedRowIndex;
                start = selected >= 0 && _provider?.GetVisualRow(selected) is { } selectedVisual
                    ? selectedVisual
                    : rowDelta < 0
                        ? LastVisibleItemRow()
                        : FirstVisibleItemRow();
            }

            if (start is not { } startVisual)
            {
                // Nothing visible to start from (an empty view): moving down reaches the
                // insertion row when it is shown; Shift keeps its selection out of it.
                if (rowDelta > 0 && (modifiers & KeyModifiers.Shift) == 0 && InsertionRowVisual() is { })
                {
                    SetInsertionRowCurrent(column);
                }

                return true;
            }

            // In an ungrouped (or flattened) walk the resolution clamps back onto the last item
            // instead of running past it — so moving down from the last visible row (a
            // flattened child included) lands on the insertion row here. Shift never points the
            // selection at it.
            if (rowDelta > 0
                && (modifiers & KeyModifiers.Shift) == 0
                && InsertionRowVisual() is { }
                && LastVisibleItemRow() is { } lastItem
                && startVisual >= lastItem)
            {
                SetInsertionRowCurrent(column);
                return true;
            }

            var viewIndex = ResolveItemRow(hadCurrent || _currentInsertionRow ? startVisual + rowDelta : startVisual, rowDelta);

            // The flattened layout: the currency walks onto detail rows too (Down from a master
            // reaches its first child, Up from a master reaches the previous master's last
            // child). Shift skips them and falls through to the master-space resolution —
            // selection stays master-space.
            if (ResolveCurrencyRow(hadCurrent || _currentInsertionRow ? startVisual + rowDelta : startVisual, rowDelta) is { } detailTarget
                && _flatRows is not null
                && _flatRows[detailTarget].IsDetailItem
                && (modifiers & KeyModifiers.Shift) == 0)
            {
                var detailColumn = behavior == NavigationBehavior.RowOnly ? -1 : Math.Clamp(column, 0, columnCount - 1);
                MoveCurrentToDetailRow(detailTarget, detailColumn);
                _navigationAnchor = (_currentIndex, detailColumn);
                return true;
            }

            if (viewIndex is not { } viewRow)
            {
                // No visible item in the travel direction (a grouped walk past its tail):
                // moving down lands on the insertion row when it is shown; Shift consumes the
                // key without pointing the selection at it.
                if (rowDelta > 0 && (modifiers & KeyModifiers.Shift) == 0 && InsertionRowVisual() is { })
                {
                    SetInsertionRowCurrent(column);
                }

                return true;
            }

            row = viewRow;
        }

        var cellColumn = behavior == NavigationBehavior.RowOnly ? -1 : Math.Clamp(column, 0, columnCount - 1);
        var anchor = _navigationAnchor ?? (row, cellColumn);
        var isShift = (modifiers & KeyModifiers.Shift) != 0;
        var isCtrl = (modifiers & KeyModifiers.Control) != 0;

        if (!MoveCurrent(row, cellColumn, SelectionReason.Keyboard))
        {
            return true;   // canceled: the key is consumed either way
        }

        if (!SynchronizeSelectionWithCurrent)
        {
            if (!isShift)
            {
                _navigationAnchor = (row, cellColumn);
            }

            return true;
        }

        if (isShift)
        {
            ExtendSelectionTo(row, cellColumn, anchor);
            return true;
        }

        _navigationAnchor = (row, cellColumn);
        if (isCtrl || (SelectionMode == SelectionMode.Extended && PreserveExtendedSelection && HasExtendedSelection))
        {
            return true;   // the currency moves; an existing extended selection is preserved
        }

        ReplaceSelectionAt(row, cellColumn);
        return true;
    }

    // ---- Visible-walk navigation --------------------------------------------------------------

    /// <summary>The flattened walk the rows surface renders; <see langword="null"/> when ungrouped.</summary>
    private IReadOnlyList<Controls.WalkRow>? _flatRows;

    private int WalkRowCount() => _flatRows?.Count ?? _view.Count;

    private bool IsItemRow(int visual) => _flatRows is null || (_flatRows[visual].IsItem && _flatRows[visual].Item is not null);

    private int ItemRowToViewIndex(int visual) => _flatRows is null ? visual : _provider?.GetItemIndex(visual) ?? -1;

    /// <summary>The first visible item row of the walk, or <see langword="null"/> when none exists (all groups collapsed).</summary>
    private int? FirstVisibleItemRow()
    {
        for (var i = 0; i < WalkRowCount(); i++)
        {
            if (IsItemRow(i))
            {
                return i;
            }
        }

        return null;
    }

    /// <summary>The last visible item row of the walk, or <see langword="null"/> when none exists.</summary>
    private int? LastVisibleItemRow()
    {
        for (var i = WalkRowCount() - 1; i >= 0; i--)
        {
            if (IsItemRow(i))
            {
                return i;
            }
        }

        return null;
    }

    /// <summary>
    /// The visual row the keyboard moves from: the current item's row, or — when the currency
    /// is unset or its item is hidden inside a collapsed group — the first (moving down) or
    /// last (moving up) visible item.
    /// </summary>
    private int? CurrentVisualRow(bool hadCurrent, int delta)
    {
        if (_currentDetailItem is { } detailItem
            && (_provider as ViewRowProvider)?.GetVisualRowOfItem(detailItem) is { } detailVisual)
        {
            return detailVisual;   // the keyboard moves from the flattened detail row itself
        }

        if (hadCurrent && _provider?.GetVisualRow(_currentIndex) is { } visual)
        {
            return visual;
        }

        return delta < 0 ? LastVisibleItemRow() : FirstVisibleItemRow();
    }

    /// <summary>
    /// Resolves a walked position to a view item index, skipping group rows in the travel
    /// direction. <see langword="null"/> when the walk holds no visible item that way.
    /// </summary>
    private int? ResolveItemRow(int visual, int delta)
    {
        var count = WalkRowCount();
        if (count == 0)
        {
            return null;
        }

        var index = Math.Clamp(visual, 0, count - 1);
        var step = delta >= 0 ? 1 : -1;
        while (index >= 0 && index < count && !IsItemRow(index))
        {
            index += step;
        }

        if (index < 0 || index >= count)
        {
            return null;
        }

        var viewIndex = ItemRowToViewIndex(index);
        return viewIndex >= 0 ? viewIndex : null;
    }

    /// <summary>
    /// Resolves a walked position to the visual row the currency lands on: a master item row —
    /// or, in the flattened layout, a detail item row. Group rows are skipped in the travel
    /// direction. <see langword="null"/> when the walk holds no currency target that way.
    /// </summary>
    private int? ResolveCurrencyRow(int visual, int delta)
    {
        var count = WalkRowCount();
        if (count == 0)
        {
            return null;
        }

        var index = Math.Clamp(visual, 0, count - 1);
        var step = delta >= 0 ? 1 : -1;
        while (index >= 0 && index < count && !IsItemRow(index) && _flatRows?[index].IsDetailItem != true)
        {
            index += step;
        }

        return index >= 0 && index < count ? index : null;
    }

    /// <summary>
    /// Moves the visual currency onto a flattened detail row: the view-space currency snaps to
    /// the row's owning master (every view consumer — <see cref="CurrentItem"/>, selection,
    /// editing — stays coherent) while the visual frame rides the child row. The column is a
    /// columns-collection index; the frame lands on the mapped detail cell at that column's
    /// slot (the derived layout substitutes columns in place). No auto-edit fires and the
    /// selection is untouched — detail-row selection is a later milestone.
    /// </summary>
    private void MoveCurrentToDetailRow(int visualRow, int column)
    {
        var ownerVisual = visualRow;
        while (ownerVisual > 0 && !IsItemRow(ownerVisual))
        {
            ownerVisual--;
        }

        var ownerViewIndex = ItemRowToViewIndex(ownerVisual);
        if (ownerViewIndex < 0)
        {
            return;
        }

        _movingToDetailRow = true;
        try
        {
            if (!MoveCurrent(ownerViewIndex, column, SelectionReason.Keyboard))
            {
                return;   // canceled by a handler
            }
        }
        finally
        {
            _movingToDetailRow = false;
        }

        _currentDetailItem = _flatRows is not null && visualRow < _flatRows.Count && _flatRows[visualRow].IsDetailItem
            ? _flatRows[visualRow].Item
            : null;
        RefreshCurrentVisualRow();
    }

    /// <summary>Whether the current selection spans more than one row (or cell) — the extended selection.</summary>
    private bool HasExtendedSelection =>
        SelectionUnit == SelectionUnit.Row
            ? _selection.Rows.Count > 1 || _selection.Rows.Any(r => r.Count > 1)
            : _selection.Cells.Count > 1 || _selection.Cells.Any(c => c.Rows.Count > 1 || c.Columns.Count > 1);

    /// <summary>
    /// Shift-move: the selection becomes the anchor-to-current span. Rows select the VISIBLE
    /// items between the two (collapsed groups' hidden members in view space are not part of
    /// the visual span); cells build the anchor-to-current rectangle.
    /// </summary>
    private void ExtendSelectionTo(int row, int column, (int Row, int Column) anchor)
    {
        var reason = SelectionReason.Keyboard;
        if (SelectionUnit == SelectionUnit.Cell && column >= 0 && anchor.Column >= 0)
        {
            _selection.ReplaceCells(
                new CellRange(
                    new IndexRange(Math.Min(anchor.Row, row), Math.Max(anchor.Row, row)),
                    new IndexRange(Math.Min(anchor.Column, column), Math.Max(anchor.Column, column))),
                reason);
            return;
        }

        var anchorVisual = _provider?.GetVisualRow(anchor.Row);
        var targetVisual = _provider?.GetVisualRow(row);
        if (anchorVisual is not { } from || targetVisual is not { } to)
        {
            // The anchor or the target is hidden (collapsed): fall back to the view span.
            _selection.ReplaceRows(new IndexRange(Math.Min(anchor.Row, row), Math.Max(anchor.Row, row)), reason);
            return;
        }

        var lo = Math.Min(from, to);
        var hi = Math.Max(from, to);
        List<IndexRange> indexes = new();
        for (var i = lo; i <= hi; i++)
        {
            if (IsItemRow(i) && _provider?.GetItemIndex(i) is { } viewIndex)
            {
                indexes.Add(new IndexRange(viewIndex, viewIndex));
            }
        }

        _selection.ReplaceRows(SelectionModel.NormalizeRowRanges(indexes), reason);
    }

    /// <summary>Plain move: the selection collapses onto the current row (or cell).</summary>
    private void ReplaceSelectionAt(int row, int column)
    {
        var reason = SelectionReason.Keyboard;
        if (SelectionUnit == SelectionUnit.Row || column < 0)
        {
            _selection.ReplaceRows(new IndexRange(row, row), reason);
        }
        else
        {
            _selection.ReplaceCells(new CellRange(row, column), reason);
        }
    }

    /// <summary>Space toggles the current row's selection (the current cell's, in cell unit — the selection's first cell when the currency carries no column).</summary>
    private void ToggleCurrent()
    {
        var reason = SelectionReason.Keyboard;
        var row = _currentIndex;
        var column = CurrentColumnIndex;

        if (SelectionUnit == SelectionUnit.Cell && (row < 0 || column < 0))
        {
            // Row-only currency still leaves the selection's first cell as the Space target.
            if (_selection.Cells.Count > 0)
            {
                var first = _selection.Cells[0];
                row = first.Rows.From;
                column = first.Columns.From;
            }
        }

        if (row < 0)
        {
            return;
        }

        if (SelectionUnit == SelectionUnit.Cell)
        {
            if (column >= 0)
            {
                _selection.ToggleCell(row, column, reason);
            }

            return;
        }

        if (SelectionMode == SelectionMode.Single && _selection.IsRowSelected(row))
        {
            _selection.RemoveRows(new IndexRange(row, row), reason);
        }
        else
        {
            _selection.ToggleRow(row, reason);
        }
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);

        if (_rowsPresenter is not null)
        {
            _rowsPresenter.PropertyChanged -= OnSurfacePropertyChanged;
        }

        if (_headersPresenter is not null)
        {
            _headersPresenter.PropertyChanged -= OnSurfacePropertyChanged;
        }

        _rowsPresenter = e.NameScope.Find<RowsPresenter>("PART_RowsPresenter");
        _headersPresenter = e.NameScope.Find<HeadersPresenter>("PART_HeadersPresenter");
        _filterRow = e.NameScope.Find<FilterRowPresenter>("PART_FilterRow");
        _groupByArea = e.NameScope.Find<GroupByPanel>("PART_GroupByArea");
        _columnManager = e.NameScope.Find<ColumnManagerPanel>("PART_ColumnManager");
        _dragLayer = e.NameScope.Find<Panel>("PART_DragLayer");
        _statRow = e.NameScope.Find<StatRowPresenter>("PART_StatRow");
        UpdateSurfaceVisibilities();
        if (e.NameScope.Find<ScrollViewer>("PART_RowsScroll") is { } rowsScroll)
        {
            HookScrollTips(rowsScroll);
        }
        _searchStrip = e.NameScope.Find<Border>("PART_SearchStrip");
        _searchBox = _searchStrip?.GetVisualDescendants().OfType<TextBox>().FirstOrDefault();
        _searchCount = _searchStrip?.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault();
        if (_searchCount is not null)
        {
            SearchCountChanged += UpdateSearchCountLabel;
        }

        UpdateSearchStrip();

        _rowsTransform = new TranslateTransform();
        if (_rowsPresenter is not null)
        {
            // The rows slide vertically only: horizontal movement is handled per region inside
            // the surfaces (fixed columns stay put), so a surface-level X transform would drag
            // the fixed cells along.
            _rowsPresenter.RenderTransform = _rowsTransform;
            _rowsPresenter.RowProvider = _provider;
            _rowsPresenter.Columns = Columns;
            _rowsPresenter.Selection = _selection;
            _rowsPresenter.SelectionUnit = SelectionUnit;
            _rowsPresenter.SelectionMode = SelectionMode;
            _rowsPresenter.RowSelectorWidth = ShowRowSelector ? RowSelectorWidth : 0;
            _rowsPresenter.Current = _currentIndex >= 0 ? (_currentIndex, CurrentColumnIndex) : null;
            _rowsPresenter.Navigated -= OnRowsNavigated;
            _rowsPresenter.Navigated += OnRowsNavigated;
            _rowsPresenter.PointerPressed -= OnRowsPointerPressed;
            _rowsPresenter.PointerPressed += OnRowsPointerPressed;
            _rowsPresenter.PropertyChanged -= OnSurfacePropertyChanged;
            _rowsPresenter.PropertyChanged += OnSurfacePropertyChanged;

            // Cell states (read-only, editor display) follow realization, pointer movement and
            // column surface changes; the grid is the one evaluator.
            _rowsPresenter.RowsRealized += OnRowsRealized;
            _rowsPresenter.RowPointerChanged += OnRowPointerChanged;
            _rowsPresenter.CellPointerChanged += OnCellPointerChanged;
            _rowsPresenter.EditSurfaceChanged += RefreshCellStates;
            _rowsPresenter.GotFocus += OnRowsGotFocus;   // focus landing in a displayed editor starts its edit
            _rowsPresenter.CardSizeLookup = item => _cardSizes.TryGetValue(item, out var size) ? size : null;
            _rowsPresenter.CardSizeChanged = OnCardResized;
        }

        if (_headersPresenter is not null)
        {
            _headersPresenter.Columns = Columns;
            _headersPresenter.View = _view;
            _headersPresenter.PropertyChanged -= OnSurfacePropertyChanged;
            _headersPresenter.PropertyChanged += OnSurfacePropertyChanged;
            SyncHeaderOffset();
        }

        if (_filterRow is not null)
        {
            _filterRow.Columns = Columns;
            _filterRow.View = _view;
            SyncHeaderOffset();
        }

        if (_groupByArea is not null)
        {
            _groupByArea.Columns = Columns;
            _groupByArea.View = _view;
            _groupByArea.DetailConfigurations = _detailConfigurations;
        }

        if (_headersPresenter is not null)
        {
            // The strip asks the group-by area whether a drag hovers or dropped over it.
            _headersPresenter.HeaderDragPreview = (column, point) =>
                _groupByArea is not null && _groupByArea.PreviewHeaderDrop(column, _headersPresenter, point);
            _headersPresenter.HeaderDragDropped = (column, point) =>
                _groupByArea is not null && _groupByArea.TryDropHeader(column, _headersPresenter, point);
            _headersPresenter.HeaderRightClicked = OnHeaderContextMenu;
            _headersPresenter.DragGhostLayer = _dragLayer;
        }

        if (_columnManager is not null)
        {
            _columnManager.Columns = Columns;
        }

        UpdateTransforms();
    }

    /// <summary>
    /// Surfaces report back: the rows' offset drives the header sync and the vertical slide,
    /// and a splitter drag on either surface feeds the new fixed boundary up to the grid.
    /// </summary>
    private void OnSurfacePropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == RowsPresenter.OffsetProperty && ReferenceEquals(sender, _rowsPresenter))
        {
            SyncHeaderOffset();
            UpdateTransforms();
        }
        else if (e.Property == ColumnLayoutPanel.FixedColumnCountProperty && sender is ColumnLayoutPanel surface)
        {
            SetCurrentValue(FixedColumnCountProperty, surface.FixedColumnCount);
        }
    }

    /// <summary>A press on the rows takes keyboard focus, so the navigation keys reach the grid.</summary>
    private void OnRowsPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        Focus();

        // The rows' context surface: report where the press landed. The chooser is the
        // header's default action only — a right-click on the rows offers nothing by default.
        if (e.GetCurrentPoint(null).Properties.IsRightButtonPressed)
        {
            OnRowsContextMenu(e);
        }
    }

    /// <summary>
    /// A pointer gesture landed on the rows: the currency follows it, per the navigation
    /// behavior. In cell selection unit the clicked cell focuses too, even under RowOnly —
    /// the behavior gates the keyboard, not the click. The gesture reports visual rows; the
    /// currency lives in view indexes, so the two are mapped (a group row carries no item).
    /// The click triggers are evaluated once the currency landed: a single click on an editable
    /// cell edits it, or a click on the cell that was already current.
    /// </summary>
    private void OnRowsNavigated(int row, int column)
    {
        if (NavigationBehavior == NavigationBehavior.None)
        {
            return;
        }

        var viewRow = _provider?.GetItemIndex(row);
        if (viewRow is not { } itemRow)
        {
            // A flattened detail row: the currency moves onto it (visual row; the view-space
            // currency snaps to its owning master), touching no selection.
            if (_provider?.GetRowKind(row) == Data.RowKind.DetailItem
                && column != RowsPresenter.SelectorColumn)
            {
                MoveCurrentToDetailRow(row, column >= 0 ? column : CurrentColumnIndex);
            }

            // The insertion row: currency lands on it — a UI-only move; it selects nothing —
            // The insertion row: currency lands on it — a UI-only move; it selects nothing —
            // and the click triggers begin the insertion: SingleClick on the first click,
            // ClickOnCurrentCell when the clicked cell was already the current one.
            if (_provider?.GetRowKind(row) == Data.RowKind.InsertionRow
                && column >= 0
                && column != RowsPresenter.SelectorColumn)
            {
                var wasGhostCurrent = _currentInsertionRow && CurrentColumnIndex == column;
                SetInsertionRowCurrent(column);
                if (!IsEditingCell
                    && ((EditTriggers & Editing.EditTriggers.SingleClick) != 0
                        || ((EditTriggers & Editing.EditTriggers.ClickOnCurrentCell) != 0 && wasGhostCurrent)))
                {
                    BeginInsertionEdit(column);
                }
            }

            return;
        }

        var carriesColumn = column >= 0
            && column != RowsPresenter.SelectorColumn
            && (NavigationBehavior != NavigationBehavior.RowOnly || SelectionUnit == SelectionUnit.Cell);
        var cellColumn = carriesColumn ? column : -1;
        var wasCurrent = itemRow == _currentIndex && cellColumn == CurrentColumnIndex;
        MoveCurrent(itemRow, cellColumn, SelectionReason.PointerClick);
        _navigationAnchor = (itemRow, cellColumn);

        if (cellColumn < 0 || IsEditingCell)
        {
            return;
        }

        var singleClick = (EditTriggers & Editing.EditTriggers.SingleClick) != 0;
        var clickOnCurrent = (EditTriggers & Editing.EditTriggers.ClickOnCurrentCell) != 0 && wasCurrent;
        if (singleClick || clickOnCurrent)
        {
            BeginEdit(itemRow, cellColumn);
        }
    }

    /// <summary>Slides the rows vertically with the scroll offset; horizontal movement is per region.</summary>
    private void UpdateTransforms()
    {
        if (_rowsPresenter is null)
        {
            return;
        }

        if (_rowsTransform is not null)
        {
            _rowsTransform.Y = -_rowsPresenter.Offset.Y;
        }
    }

    /// <summary>The mouse wheel scrolls: a vertical notch moves three rows, a horizontal notch 48px.</summary>
    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);

        if (_rowsPresenter is null)
        {
            return;
        }

        var offset = _rowsPresenter.Offset;
        var scrolled = new Vector(
            offset.X + e.Delta.X * HorizontalWheelStep,
            offset.Y - e.Delta.Y * _rowsPresenter.RowHeight * RowsPerWheelStep);
        _rowsPresenter.Offset = scrolled;
        e.Handled = true;
    }

    private void SyncHeaderOffset()
    {
        if (_rowsPresenter is null)
        {
            return;
        }

        if (_headersPresenter is not null)
        {
            _headersPresenter.Offset = new Vector(_rowsPresenter.Offset.X, 0);
        }

        if (_filterRow is not null)
        {
            _filterRow.Offset = new Vector(_rowsPresenter.Offset.X, 0);
        }

        if (_statRow is not null)
        {
            _statRow.OffsetX = _rowsPresenter.Offset.X;
        }
    }

    private void RebindView(IEnumerable? source)
    {
        // The edit in flight belongs to the old view's items and transaction: it ends first.
        if (IsEditingRow)
        {
            CancelEdit();
        }

        _view.ItemProperties.CollectionChanged -= OnItemPropertiesChanged;
        _view.CollectionChanged -= OnViewItemsChanged;
        _view.GroupsChanged -= OnViewGroupsChanged;
        _view.GroupDescriptions.CollectionChanged -= OnViewGroupDescriptionsChanged;
        UnhookEditNotifications(_view);

        ClearValidationState();   // the old view's items: their validation state goes with them
        DisposeAllDetailGrids();
        DisposeAllDetailItems();
        _expandedDetails.Clear();
        _view = source as DataGridCollectionView ?? new DataGridCollectionView(source);
        _view.ItemProperties.CollectionChanged += OnItemPropertiesChanged;
        _view.CollectionChanged += OnViewItemsChanged;
        _view.GroupsChanged += OnViewGroupsChanged;
        _view.GroupDescriptions.CollectionChanged += OnViewGroupDescriptionsChanged;
        _view.CollectionChanged += (_, _) => RecomputeStats();   // the stat row follows the view's items
        HookEditNotifications(_view);
        _view.AutoFilterMode = AutoFilterMode;
        _view.MaxGroupLevels = MaxGroupLevels;
        if (_view.GroupDescriptionsAdopted)
        {
            // The view owns a shared grouping collection (a detail configuration's, adopted by
            // the nested grids of the hierarchical group-by): the grid's mirror yields to it
            // once — pushing the mirror would wipe the shared levels — and follows it through
            // the view-changed hook from here on.
            _syncingDescriptions = true;
            try
            {
                _groupDescriptions.Clear();
                foreach (var description in _view.GroupDescriptions)
                {
                    _groupDescriptions.Add(description);
                }
            }
            finally
            {
                _syncingDescriptions = false;
            }
        }
        else
        {
            PushGroupDescriptions();   // the guarded overload: the mirror holds off
        }

        SynchronizeDetailConfigurations();
        RecomputeStats();
        HookSortNotifications(_view);

        _provider = new ViewRowProvider(_view);
        WireGroupProvider();
        WireDetailProvider();
        UpdateInsertionRowAvailability();
        if (_rowsPresenter is not null)
        {
            _rowsPresenter.RowProvider = _provider;
            _rowsPresenter.Columns = Columns;
        }

        if (_headersPresenter is not null)
        {
            _headersPresenter.View = _view;
        }

        if (_filterRow is not null)
        {
            _filterRow.View = _view;
        }

        if (_groupByArea is not null)
        {
            _groupByArea.View = _view;
        }

        RefreshColumns(allowAutoGenerate: true);
        RebuildVisibleRows();
    }

    // ---- Grouping UI -------------------------------------------------------------------------

    /// <summary>Wires the group row callbacks into the provider (expansion, body-click selection, markers).</summary>
    private void WireGroupProvider()
    {
        if (_provider is not ViewRowProvider viewProvider)
        {
            return;
        }

        viewProvider.GroupToggleRequested = _view.ToggleGroupExpansion;   // the raised GroupsChanged rebuilds the walk
        viewProvider.GroupSelectionRequested = OnGroupSelectionRequested;
        viewProvider.GroupCoverage = GetGroupCoverage;
        viewProvider.GroupStatsText = GroupStatsText;
    }

    /// <summary>Wires the detail callbacks: toggle, glyph state, band re-hosting.</summary>
    private void WireDetailProvider()
    {
        if (_provider is ViewRowProvider viewProvider)
        {
            viewProvider.DetailToggleRequested = OnDetailToggleRequested;
            viewProvider.DetailIsExpanded = DetailIsExpanded;
            viewProvider.DetailHasVisibleConfigs = DetailHasVisibleConfigs;
            viewProvider.DetailChildResolver = DetailChildResolver;
        }
    }

    /// <summary>The group tree changed (levels, expansion of items, edits): rebuild the flat walk.</summary>
    private void OnViewGroupsChanged(object? sender, EventArgs e) => RebuildVisibleRows();

    /// <summary>
    /// Rebuilds the flat display walk and re-realizes the rows surface against it. Detail bands
    /// are injected after every expanded master item's row — one per visible configuration —
    /// and the walk is materialized when the grid is grouped or any detail is expanded;
    /// otherwise it stays null and the provider serves the identity mapping.
    /// </summary>
    private void RebuildVisibleRows()
    {
        var grouped = _view.IsGrouped;
        var details = HasExpandedDetails && _provider is ViewRowProvider;
        _flatRows = grouped || details ? BuildWalk() : null;
        if (_provider is ViewRowProvider viewProvider)
        {
            viewProvider.SetFlatRows(_flatRows);
        }

        _rowsPresenter?.InvalidateRows();
        RefreshCurrentVisualRow();
    }

    /// <summary>The walk: group headers and items from the view's visible rows, plus a detail band after each expanded item.</summary>
    private List<Controls.WalkRow> BuildWalk()
    {
        var walk = new List<Controls.WalkRow>();
        var expandable = _view.DetailDescriptions.Count > 0;   // AllowDetailToggle gates the toggle UI, not the bands
        var flatten = MasterDetailLayout == MasterDetailLayoutMode.Flatten;
        foreach (var row in _view.GetVisibleRows())
        {
            if (!row.IsGroupFooter)
            {
                walk.Add(new Controls.WalkRow(row.Kind, row.Item, row.Group, row.Level));
            }

            if (expandable && row.IsItem && row.Item is not null && _expandedDetails.Contains(row.Item))
            {
                var level = row.Level + 1;
                if (flatten)
                {
                    foreach (var configuration in ResolveVisibleConfigurations(row.Item))
                    {
                        if (GetDetailItemsView(configuration, row.Item) is not { } childView)
                        {
                            continue;
                        }

                        // The children render in the relation's own sort (the child view
                        // adopts the configuration's collections), with the master's sort as
                        // the secondary order mapped through field names — stateless: nothing
                        // is written into the shared collections.
                        InjectDetailItems(walk, row.Group, level, configuration, OrderChildrenForFlatten(childView, _view.SortDescriptions.ToList()));
                    }
                }
                else
                {
                    foreach (var configuration in ResolveVisibleConfigurations(row.Item))
                    {
                        walk.Add(new Controls.WalkRow(RowKind.DetailBand, row.Item, row.Group, level, configuration));
                    }
                }
            }
        }

        return walk;
    }

    /// <summary>Appends one configuration's flattened children after their master (static for pure-testability of the walk shape).</summary>
    internal static void InjectDetailItems(List<Controls.WalkRow> walk, Group? group, int level, DetailConfiguration configuration, IEnumerable<object> children)
    {
        foreach (var child in children)
        {
            walk.Add(new Controls.WalkRow(RowKind.DetailItem, child, group, level, configuration));
        }
    }

    /// <summary>
    /// The flattened children's render order: the relation's own sort first (the child view's
    /// order), then the master's sort mapped through field names as the secondary order — read
    /// only, never written into the shared configuration collections.
    /// </summary>
    internal static List<object> OrderChildrenForFlatten(DataGridCollectionView childView, IReadOnlyList<SortDescription> masterSorts)
    {
        IEnumerable<object> ordered = childView;
        for (var i = masterSorts.Count - 1; i >= 0; i--)   // least significant first: stable OrderBy chains
        {
            var sort = masterSorts[i];
            var property = childView.ItemProperties[sort.PropertyName];
            var descending = sort.Direction == SortDirection.Descending;
            ordered = ordered.OrderBy(
                child => property?.GetValue(child),
                descending ? ReverseComparer.Instance : Comparer<object?>.Default);
        }

        return ordered.ToList();
    }

    private sealed class ReverseComparer : IComparer<object?>
    {
        public static readonly ReverseComparer Instance = new();

        public int Compare(object? x, object? y) => -Comparer<object?>.Default.Compare(x, y);
    }

    /// <summary>Body click on a group header: none/partial coverage selects the group's rows, full coverage deselects them.</summary>
    private void OnGroupSelectionRequested(Group group)
    {
        var members = MemberRanges(group);
        if (members.Count == 0)
        {
            return;
        }

        if (GetGroupCoverage(group) == SelectionCoverage.All)
        {
            _selection.RemoveRows(members, SelectionReason.PointerClick);
        }
        else
        {
            _selection.ReplaceRows(members, SelectionReason.PointerClick);
        }
    }

    /// <summary>A group header marker's three-state coverage over its member rows.</summary>
    private SelectionCoverage GetGroupCoverage(Group group)
    {
        var members = MemberRanges(group);
        if (members.Count == 0)
        {
            return SelectionCoverage.None;
        }

        var covered = 0;
        foreach (var range in _selection.Rows)
        {
            foreach (var member in members)
            {
                var from = Math.Max(range.From, member.From);
                var to = Math.Min(range.To, member.To);
                if (from <= to)
                {
                    covered += to - from + 1;
                }
            }
        }

        var total = members.Sum(r => r.Count);
        return covered == 0 ? SelectionCoverage.None
            : covered == total ? SelectionCoverage.All
            : SelectionCoverage.Partial;
    }

    /// <summary>
    /// The group's member rows as normalized view-index ranges. Grouping never imposes a sort,
    /// so members are not contiguous in general — the set is collected exactly.
    /// </summary>
    private List<IndexRange> MemberRanges(Group group)
    {
        List<IndexRange> indexes = new();
        foreach (var item in group.Items)
        {
            var viewIndex = _view.IndexOf(item);
            if (viewIndex >= 0)
            {
                indexes.Add(new IndexRange(viewIndex, viewIndex));
            }
        }

        return SelectionModel.NormalizeRowRanges(indexes);
    }

    /// <summary>Pushes the current item's visual row to the surface (the flat walk moves it around), and re-evaluates the cell states that follow the currency.</summary>
    private void RefreshCurrentVisualRow()
    {
        if (_rowsPresenter is null)
        {
            return;
        }

        int? visual;
        if (_currentInsertionRow)
        {
            visual = InsertionRowVisual();
        }
        else if (_currentDetailItem is { } detailItem
            && (_provider as ViewRowProvider)?.GetVisualRowOfItem(detailItem) is { } detailVisual)
        {
            visual = detailVisual;   // the frame rides the flattened child row
        }
        else
        {
            visual = _provider?.GetVisualRow(_currentIndex);
        }

        _rowsPresenter.Current = visual is { } v ? (v, CurrentColumnIndex) : null;
        RefreshCellStates();
    }

    /// <summary>
    /// Follows the view's sort criteria so every change — from header clicks, programmatic
    /// edits or a view passed in already sorted — mirrors into the columns' SortingLevel.
    /// Touching SortDescriptions materializes the lazily created collection.
    /// </summary>
    private void HookSortNotifications(DataGridCollectionView view)
    {
        if (_sortHookedView is not null)
        {
            _sortHookedView.SortDescriptions.CollectionChanged -= OnViewSortChanged;
        }

        view.SortDescriptions.CollectionChanged += OnViewSortChanged;
        _sortHookedView = view;
    }

    private void OnViewSortChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        RefreshSortLevels();
        if ((AutoScrollCurrentItem & AutoScrollCurrentItemTriggers.SortChanged) != 0 && _currentIndex >= 0)
        {
            BringCurrentIntoView();
        }
    }

    /// <summary>Column set changes: re-resolve the bindings, drop a removed current column, and cancel an edit whose column is gone.</summary>
    private void OnColumnsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        RefreshColumns(allowAutoGenerate: false);

        if (_editState?.EditingCell is { } active && !Columns.Contains(active.Column))
        {
            CancelEdit();
        }

        if (CurrentColumn is { } current && !Columns.Contains(current))
        {
            MoveCurrent(_currentIndex, -1, SelectionReason.SourceShift);
        }
    }

    /// <summary>Mirrors the view's sort index into each column's <see cref="Column.SortingLevel"/>.</summary>
    private void RefreshSortLevels()
    {
        foreach (var column in Columns)
        {
            column.SortingLevel = _view.SortIndex[column.FieldName ?? string.Empty];
        }
    }

    private void OnItemPropertiesChanged(object? sender, NotifyCollectionChangedEventArgs e) => RefreshColumns(allowAutoGenerate: true);

    /// <summary>
    /// The grid owns the group descriptions: they survive an ItemsSource change, where the old
    /// alias straight into the view's collection dropped them on the floor. The flow is
    /// two-way — the group-by chips edit the view's collection directly, and the mirror keeps
    /// the grid's copy in step; the flag breaks the echo.
    /// </summary>
    private bool _syncingDescriptions;

    private void OnGroupDescriptionsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_syncingDescriptions)
        {
            return;
        }

        _syncingDescriptions = true;
        try
        {
            PushGroupDescriptions();
        }
        finally
        {
            _syncingDescriptions = false;
        }
    }

    /// <summary>Writes the grid's descriptions into the current view's collection, with the mirror held off.</summary>
    private void PushGroupDescriptions()
    {
        _syncingDescriptions = true;
        try
        {
            PushGroupDescriptionsCore();
        }
        finally
        {
            _syncingDescriptions = false;
        }
    }

    private void PushGroupDescriptionsCore()
    {
        var view = _view.GroupDescriptions;
        if (view.SequenceEqual(_groupDescriptions))
        {
            return;
        }

        view.Clear();
        foreach (var description in _groupDescriptions)
        {
            view.Add(description);
        }
    }

    private void OnViewGroupDescriptionsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_syncingDescriptions)
        {
            return;
        }

        _syncingDescriptions = true;
        try
        {
            if (!_groupDescriptions.SequenceEqual(_view.GroupDescriptions))
            {
                _groupDescriptions.Clear();
                foreach (var description in _view.GroupDescriptions)
                {
                    _groupDescriptions.Add(description);
                }
            }
        }
        finally
        {
            _syncingDescriptions = false;
        }
    }

    /// <summary>
    /// The view's items changed under the grid (an edit on a live source, a sort or filter
    /// reset): the selection and the currency shift with the moved indexes, a reset remaps both
    /// by item identity (SelectedItems and CurrentItem hold the references), and the rows surface
    /// re-realizes, since kept indexes can alias other items. An in-place change of a tracked
    /// item (the Replace the view relays for a property change) rebinds only its row.
    /// </summary>
    private void OnViewItemsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        UpdateInsertionRowAvailability();   // AddNew (ours or the app's) hides the ghost; its cancel or a refresh brings it back
        var detailsLive = HasExpandedDetails && _provider is ViewRowProvider;
        var inPlace = false;
        switch (e.Action)
        {
            case NotifyCollectionChangedAction.Add:
                _selection.ItemsInserted(e.NewStartingIndex, e.NewItems?.Count ?? 0);
                ShiftCurrentAfterInsert(e.NewStartingIndex, e.NewItems?.Count ?? 0);
                break;
            case NotifyCollectionChangedAction.Remove:
                _selection.ItemsRemoved(e.OldStartingIndex, e.OldItems?.Count ?? 0);
                ShiftCurrentAfterRemove(e.OldStartingIndex, e.OldItems?.Count ?? 0);
                if (e.OldItems is not null)
                {
                    foreach (var removed in e.OldItems)
                    {
                        if (removed is { } item)
                        {
                            DropItemValidation(item);
                            if (_expandedDetails.Remove(item))
                            {
                                DisposeDetailGrids(item);
                                DisposeDetailItems(item);
                            }
                        }
                    }
                }

                break;
            case NotifyCollectionChangedAction.Replace:
                if (e.NewItems is { Count: 1 } && e.OldItems is { Count: 1 }
                    && e.NewStartingIndex == e.OldStartingIndex
                    && ReferenceEquals(e.NewItems[0], e.OldItems[0]))
                {
                    // The same item at the same place: no row moved, so nothing re-realizes and
                    // the selection is untouched (the Remove+Insert pair would cut its range).
                    inPlace = true;
                    RefreshCurrentItemAfterReplace();
                    RebindRow(e.NewItems[0]);
                }
                else
                {
                    _selection.ItemsRemoved(e.OldStartingIndex, e.OldItems?.Count ?? 0);
                    _selection.ItemsInserted(e.OldStartingIndex, e.NewItems?.Count ?? 0);
                    RefreshCurrentItemAfterReplace();
                }

                break;
            case NotifyCollectionChangedAction.Move:
                _selection.ItemsRemoved(e.OldStartingIndex, 1);
                _selection.ItemsInserted(e.NewStartingIndex, 1);
                if (_currentIndex == e.OldStartingIndex)
                {
                    SetCurrentIndexSilently(e.NewStartingIndex);
                }
                else
                {
                    ShiftCurrentAfterMove(e.OldStartingIndex, e.NewStartingIndex);
                }

                break;
            case NotifyCollectionChangedAction.Reset:
                RemapSelectionByItems();
                RemapCurrencyByItem();
                ClearValidationState();   // a refresh invalidates everything the old pass validated
                DisposeAllDetailGrids();
                DisposeAllDetailItems();
                break;
        }

        if (detailsLive)
        {
            RebuildVisibleRows();   // detail bands follow their (shifted) masters
        }

        // The editing row follows its item to wherever the view put it, before anything is
        // released; an item that left the view takes its edit with it.
        if (_editState is { } editing)
        {
            var newIndex = _view.IndexOf(editing.Item);
            if (newIndex < 0)
            {
                CancelEdit();
            }
            else
            {
                _rowsPresenter?.Pin(editing.Item, _provider?.GetVisualRow(newIndex));
            }
        }

        if (!inPlace)
        {
            _rowsPresenter?.InvalidateRows();
        }

        SyncSelectionProjections();
        if ((AutoScrollCurrentItem & AutoScrollCurrentItemTriggers.ItemsSourceChanged) != 0 && _currentIndex >= 0)
        {
            BringCurrentIntoView();
        }
    }

    /// <summary>A replace keeps the currency's index; the item behind it changed.</summary>
    private void RefreshCurrentItemAfterReplace()
    {
        if (_currentIndex >= 0)
        {
            SetCurrentIndexSilently(_currentIndex);
        }
    }

    /// <summary>Shifts the currency around a single moved item it was not on.</summary>
    private void ShiftCurrentAfterMove(int oldIndex, int newIndex)
    {
        if (_currentIndex > oldIndex && _currentIndex <= newIndex)
        {
            SetCurrentIndexSilently(_currentIndex - 1);
        }
        else if (_currentIndex > newIndex && _currentIndex < oldIndex)
        {
            SetCurrentIndexSilently(_currentIndex + 1);
        }
    }

    /// <summary>Rebuilds the selection from the item references after a view reset.</summary>
    private void RemapSelectionByItems()
    {
        var references = _selectedItems.Snapshot();
        _selection.Reset();

        _selection.ResetRows(references
            .Select(item => _view.IndexOf(item!))
            .Where(index => index >= 0));
    }

    /// <summary>
    /// Resolves every column's <see cref="Column.ItemProperty"/>; <paramref name="allowAutoGenerate"/>
    /// lets the view-driven paths fill an empty grid from the item properties. A Columns-collection
    /// change must not auto-generate: the user editing the column set (say, clearing it) would be
    /// undone at once — and writing into the collection from within its own change event trips
    /// ObservableCollection's re-entrancy check.
    /// </summary>
    private void RefreshColumns(bool allowAutoGenerate)
    {
        if (_refreshingColumns) return;
        _refreshingColumns = true;

        try
        {
            if (allowAutoGenerate && AutoGenerateColumns && Columns.Count == 0)
            {
                foreach (var property in _view.ItemProperties)
                {
                    Columns.Add(new Column { FieldName = property.Name });
                }
            }

            foreach (var column in Columns)
            {
                column.ItemProperty = string.IsNullOrEmpty(column.FieldName)
                    ? null
                    : _view.ItemProperties[column.FieldName];
            }

            // Columns that joined while a sort was already in place (auto-generation after a
            // view swap, explicit columns added later) need their SortingLevel initialized.
            RefreshSortLevels();
            RefreshCellStates();
        }
        finally
        {
            _refreshingColumns = false;
        }
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new KeplerGridAutomationPeer(this);

    /// <summary>
    /// The <see cref="KeplerGrid.SelectedItems"/> list: reads are plain reads of the projection;
    /// writes go through the selection (replacing in single mode), so the list, the ranges and
    /// the visuals stay one truth.
    /// </summary>
    private sealed class SelectedItemList : IList
    {
        private readonly KeplerGrid _grid;
        private List<object?> _items = new();

        public SelectedItemList(KeplerGrid grid) => _grid = grid;

        public int Count => _items.Count;

        public bool IsSynchronized => false;

        public object SyncRoot => this;

        public bool IsReadOnly => false;

        public bool IsFixedSize => false;

        public object? this[int index]
        {
            get => _items[index];
            set => throw new NotSupportedException("Selected items are replaced through the selection, not assigned.");
        }

        public int Add(object? value)
        {
            ArgumentNullException.ThrowIfNull(value);
            var index = _grid.ResolveViewIndex(value);
            if (_grid.SelectionMode == SelectionMode.Single)
            {
                _grid._selection.ReplaceRows(new IndexRange(index, index), SelectionReason.Programmatic);
            }
            else
            {
                _grid._selection.AddRows(new IndexRange(index, index), SelectionReason.Programmatic);
            }

            return index;
        }

        public void Clear() => _grid.ClearSelection();

        public bool Contains(object? value) =>
            value is not null
            && _grid._view.IndexOf(value) is var index
            && index >= 0
            && _grid._selection.CoveredRows.Any(r => r.Contains(index));

        public int IndexOf(object? value) => _items.IndexOf(value);

        public void CopyTo(Array array, int index) => ((ICollection)_items).CopyTo(array, index);

        public IEnumerator GetEnumerator() => _items.GetEnumerator();

        public void Insert(int index, object? value) => throw new NotSupportedException("Append through Add.");

        public void Remove(object? value)
        {
            ArgumentNullException.ThrowIfNull(value);
            var viewIndex = _grid.ResolveViewIndex(value);
            _grid._selection.RemoveRows(new IndexRange(viewIndex, viewIndex), SelectionReason.Programmatic);
        }

        public void RemoveAt(int index) => Remove(_items[index]);

        /// <summary>Replaces the backing items from an enumeration of view indexes (projection sync).</summary>
        internal void ResetFrom(IEnumerable<object?> items) => _items = items.ToList();

        /// <summary>The currently projected items — the item references a reset remaps through.</summary>
        internal object?[] Snapshot() => _items.ToArray();
    }
}
