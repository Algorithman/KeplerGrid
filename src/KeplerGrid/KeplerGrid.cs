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
    private bool _refreshingColumns;
    private IRowProvider? _provider;
    private RowsPresenter? _rowsPresenter;
    private HeadersPresenter? _headersPresenter;
    private ColumnManagerPanel? _columnManager;
    private TranslateTransform? _rowsTransform;

    public KeplerGrid()
    {
        Columns.CollectionChanged += (_, _) => RefreshColumns();
        HookSortNotifications(_view);
        _view.CollectionChanged += OnViewItemsChanged;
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
    /// reset): the rows surface re-realizes, since kept indexes can alias other items.
    /// </summary>
    private void OnViewItemsChanged(object? sender, NotifyCollectionChangedEventArgs e) =>
        _rowsPresenter?.InvalidateRows();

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
}
