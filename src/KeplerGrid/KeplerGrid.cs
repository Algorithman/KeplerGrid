using System.Collections;
using System.Collections.Specialized;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Media;
using KeplerGrid.Controls;
using KeplerGrid.Data;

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
/// which realizes only the visible rows and cells, recycling containers through pools. Until the
/// control carries its own full theme, the template presents rows directly; scroll-host styling
/// arrives with the theming milestone.
/// </para>
/// </remarks>
public class KeplerGrid : TemplatedControl
{
    public static readonly StyledProperty<IEnumerable?> ItemsSourceProperty =
        AvaloniaProperty.Register<KeplerGrid, IEnumerable?>(nameof(ItemsSource));

    public static readonly StyledProperty<bool> AutoGenerateColumnsProperty =
        AvaloniaProperty.Register<KeplerGrid, bool>(nameof(AutoGenerateColumns), defaultValue: true);

    public static readonly StyledProperty<bool> ShowColumnManagerProperty =
        AvaloniaProperty.Register<KeplerGrid, bool>(nameof(ShowColumnManager), defaultValue: false);

    public static readonly StyledProperty<int> FixedColumnCountProperty =
        AvaloniaProperty.Register<KeplerGrid, int>(nameof(FixedColumnCount), defaultValue: 0);

    public static readonly StyledProperty<bool> ShowSortIndexProperty =
        AvaloniaProperty.Register<KeplerGrid, bool>(nameof(ShowSortIndex), defaultValue: true);

    public static readonly StyledProperty<SelectionUnit> SelectionUnitProperty =
        AvaloniaProperty.Register<KeplerGrid, SelectionUnit>(nameof(SelectionUnit), defaultValue: SelectionUnit.Row);

    public static readonly StyledProperty<SelectionMode> SelectionModeProperty =
        AvaloniaProperty.Register<KeplerGrid, SelectionMode>(nameof(SelectionMode), defaultValue: SelectionMode.Extended);

    public static readonly StyledProperty<IEnumerable?> SelectedItemsSourceProperty =
        AvaloniaProperty.Register<KeplerGrid, IEnumerable?>(nameof(SelectedItemsSource));

    static KeplerGrid()
    {
        IControlTemplate template = new FuncControlTemplate<KeplerGrid>((parent, nameScope) =>
        {
            var manager = new ColumnManagerPanel();
            var headers = new HeadersPresenter();
            var rows = new RowsPresenter();
            nameScope.Register("PART_ColumnManager", manager);
            nameScope.Register("PART_HeadersPresenter", headers);
            nameScope.Register("PART_RowsPresenter", rows);

            manager.Bind(Control.IsVisibleProperty, parent.GetObservable(ShowColumnManagerProperty));
            headers.Bind(ColumnLayoutPanel.FixedColumnCountProperty, parent.GetObservable(FixedColumnCountProperty));
            headers.Bind(HeadersPresenter.ShowSortIndexProperty, parent.GetObservable(ShowSortIndexProperty));
            rows.Bind(ColumnLayoutPanel.FixedColumnCountProperty, parent.GetObservable(FixedColumnCountProperty));

            // Each surface renders inside a clipping viewport; the surfaces themselves carry the
            // scroll transforms (headers only horizontal — pinned vertically — rows both ways).
            var headersHost = new Border { ClipToBounds = true, Child = headers };
            var rowsHost = new Border { ClipToBounds = true, Child = rows };

            var layout = new Grid();
            layout.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            layout.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            layout.RowDefinitions.Add(new RowDefinition(GridLength.Star));
            Grid.SetRow(manager, 0);
            Grid.SetRow(headersHost, 1);
            Grid.SetRow(rowsHost, 2);
            layout.Children.Add(manager);
            layout.Children.Add(headersHost);
            layout.Children.Add(rowsHost);

            return new Border { Child = layout };
        });
        TemplatedControl.TemplateProperty.OverrideDefaultValue(typeof(KeplerGrid), template);
    }

    /// <summary>Horizontal pixels per wheel notch.</summary>
    private const double HorizontalWheelStep = 48;

    /// <summary>Vertical rows per wheel notch.</summary>
    private const double RowsPerWheelStep = 3;

    private DataGridCollectionView _view = new(null);
    private DataGridCollectionView? _sortHookedView;
    private readonly SelectionModel _selection = new();
    private readonly SelectedItemList _selectedItems;
    private bool _adoptingSelectedItemsSource;
    private bool _refreshingColumns;
    private IRowProvider? _provider;
    private RowsPresenter? _rowsPresenter;
    private HeadersPresenter? _headersPresenter;
    private ColumnManagerPanel? _columnManager;
    private TranslateTransform? _rowsTransform;

    public KeplerGrid()
    {
        _selectedItems = new SelectedItemList(this);
        Focusable = true;
        Columns.CollectionChanged += (_, _) => RefreshColumns();
        HookSortNotifications(_view);
        _view.CollectionChanged += OnViewItemsChanged;

        _selection.SelectionChanging += (_, e) => SelectionChanging?.Invoke(this, e);
        _selection.SelectionChanged += (_, e) =>
        {
            SyncSelectionProjections();
            SelectionChanged?.Invoke(this, e);
        };
        _selection.AfterSelectionChanged += (_, _) => AfterSelectionChanged?.Invoke(this, EventArgs.Empty);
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

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == ItemsSourceProperty)
        {
            RebindView(change.NewValue as IEnumerable);
        }
        else if (change.Property == AutoGenerateColumnsProperty)
        {
            RefreshColumns();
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
    }

    /// <summary>Ctrl+A selects everything; the rest of the keyboard comes with currency (navigation).</summary>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        if (e.Key == Key.A && (e.KeyModifiers & KeyModifiers.Control) != 0)
        {
            SelectAll();
            e.Handled = true;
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
        _columnManager = e.NameScope.Find<ColumnManagerPanel>("PART_ColumnManager");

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
            _rowsPresenter.PropertyChanged -= OnSurfacePropertyChanged;
            _rowsPresenter.PropertyChanged += OnSurfacePropertyChanged;
        }

        if (_headersPresenter is not null)
        {
            _headersPresenter.Columns = Columns;
            _headersPresenter.View = _view;
            _headersPresenter.PropertyChanged -= OnSurfacePropertyChanged;
            _headersPresenter.PropertyChanged += OnSurfacePropertyChanged;
            SyncHeaderOffset();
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
        if (_headersPresenter is not null && _rowsPresenter is not null)
        {
            _headersPresenter.Offset = new Vector(_rowsPresenter.Offset.X, 0);
        }
    }

    private void RebindView(IEnumerable? source)
    {
        _view.ItemProperties.CollectionChanged -= OnItemPropertiesChanged;
        _view.CollectionChanged -= OnViewItemsChanged;

        _view = source as DataGridCollectionView ?? new DataGridCollectionView(source);
        _view.ItemProperties.CollectionChanged += OnItemPropertiesChanged;
        _view.CollectionChanged += OnViewItemsChanged;
        HookSortNotifications(_view);

        _provider = new ViewRowProvider(_view);
        if (_rowsPresenter is not null)
        {
            _rowsPresenter.RowProvider = _provider;
            _rowsPresenter.Columns = Columns;
        }

        if (_headersPresenter is not null)
        {
            _headersPresenter.View = _view;
        }

        RefreshColumns();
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

    private void OnViewSortChanged(object? sender, NotifyCollectionChangedEventArgs e) => RefreshSortLevels();

    /// <summary>Mirrors the view's sort index into each column's <see cref="Column.SortingLevel"/>.</summary>
    private void RefreshSortLevels()
    {
        foreach (var column in Columns)
        {
            column.SortingLevel = _view.SortIndex[column.FieldName ?? string.Empty];
        }
    }

    private void OnItemPropertiesChanged(object? sender, NotifyCollectionChangedEventArgs e) => RefreshColumns();

    /// <summary>
    /// The view's items changed under the grid (an edit on a live source, a sort or filter
    /// reset): the selection shifts with the moved indexes, a reset remaps it by item identity
    /// (SelectedItems holds the references), and the rows surface re-realizes, since kept
    /// indexes can alias other items.
    /// </summary>
    private void OnViewItemsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        switch (e.Action)
        {
            case NotifyCollectionChangedAction.Add:
                _selection.ItemsInserted(e.NewStartingIndex, e.NewItems?.Count ?? 0);
                break;
            case NotifyCollectionChangedAction.Remove:
                _selection.ItemsRemoved(e.OldStartingIndex, e.OldItems?.Count ?? 0);
                break;
            case NotifyCollectionChangedAction.Replace:
                _selection.ItemsRemoved(e.OldStartingIndex, e.OldItems?.Count ?? 0);
                _selection.ItemsInserted(e.OldStartingIndex, e.NewItems?.Count ?? 0);
                break;
            case NotifyCollectionChangedAction.Move:
                _selection.ItemsRemoved(e.OldStartingIndex, 1);
                _selection.ItemsInserted(e.NewStartingIndex, 1);
                break;
            case NotifyCollectionChangedAction.Reset:
                RemapSelectionByItems();
                break;
        }

        _rowsPresenter?.InvalidateRows();
        SyncSelectionProjections();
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

    /// <summary>Auto-generates columns (when allowed) and resolves every column's <see cref="Column.ItemProperty"/>.</summary>
    private void RefreshColumns()
    {
        if (_refreshingColumns) return;
        _refreshingColumns = true;

        try
        {
            if (AutoGenerateColumns && Columns.Count == 0)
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
