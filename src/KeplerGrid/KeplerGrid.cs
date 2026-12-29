using System.Collections;
using System.Collections.Specialized;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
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

    static KeplerGrid()
    {
        IControlTemplate template = new FuncControlTemplate<KeplerGrid>((parent, nameScope) =>
        {
            var presenter = new RowsPresenter();
            nameScope.Register("PART_RowsPresenter", presenter);
            return new Border { Child = presenter };
        });
        TemplatedControl.TemplateProperty.OverrideDefaultValue(typeof(KeplerGrid), template);
    }

    private DataGridCollectionView _view = new(null);
    private bool _refreshingColumns;
    private IRowProvider? _provider;
    private RowsPresenter? _rowsPresenter;

    public KeplerGrid()
    {
        Columns.CollectionChanged += (_, _) => RefreshColumns();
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

    /// <summary>The visible columns, in display order.</summary>
    public ColumnCollection Columns { get; } = new();

    /// <summary>The collection view the grid is bound through. Never <see langword="null"/>.</summary>
    public DataGridCollectionView View => _view;

    /// <summary>The rows surface realizing the view's rows, once the control template is applied.</summary>
    public RowsPresenter? Rows => _rowsPresenter;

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

        _rowsPresenter = e.NameScope.Find<RowsPresenter>("PART_RowsPresenter");
        if (_rowsPresenter is not null)
        {
            _rowsPresenter.RowProvider = _provider;
            _rowsPresenter.Columns = Columns;
        }
    }

    private void RebindView(IEnumerable? source)
    {
        _view.ItemProperties.CollectionChanged -= OnItemPropertiesChanged;

        _view = source as DataGridCollectionView ?? new DataGridCollectionView(source);
        _view.ItemProperties.CollectionChanged += OnItemPropertiesChanged;

        _provider = new ViewRowProvider(_view);
        if (_rowsPresenter is not null)
        {
            _rowsPresenter.RowProvider = _provider;
            _rowsPresenter.Columns = Columns;
        }

        RefreshColumns();
    }

    private void OnItemPropertiesChanged(object? sender, NotifyCollectionChangedEventArgs e) => RefreshColumns();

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
        }
        finally
        {
            _refreshingColumns = false;
        }
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new KeplerGridAutomationPeer(this);
}
