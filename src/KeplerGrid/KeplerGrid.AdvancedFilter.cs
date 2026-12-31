using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using KeplerGrid.Controls;
using KeplerGrid.Data;

namespace KeplerGrid;

/// <summary>
/// The advanced filter: a tool window with a nested AND/OR editor over one column's criterion,
/// opened from the header's context menu ("Advanced filter…", gated by
/// <see cref="AdvancedFilterMode"/> and the property's <c>AllowAdvancedFilter</c>) or
/// programmatically through <see cref="ShowAdvancedFilter"/>. Applying writes the built
/// criterion into the view; in <see cref="Data.AdvancedFilterMode.Always"/> it also clears the
/// column's auto-filter values, the criterion being the column's whole filter.
/// </summary>
public partial class KeplerGrid
{
    /// <summary>How the advanced filter relates to the column's auto-filter values. Default <see cref="Data.AdvancedFilterMode.WithAutoFilter"/>.</summary>
    public static readonly StyledProperty<Data.AdvancedFilterMode> AdvancedFilterModeProperty =
        AvaloniaProperty.Register<KeplerGrid, Data.AdvancedFilterMode>(nameof(AdvancedFilterMode),
            defaultValue: Data.AdvancedFilterMode.WithAutoFilter);

    private Window? _advancedFilterWindow;

    /// <summary>The advanced filter window while it is open; for tests and hosting surfaces.</summary>
    internal Window? AdvancedFilterWindow => _advancedFilterWindow;

    /// <summary>How the advanced filter relates to the column's auto-filter values.</summary>
    public Data.AdvancedFilterMode AdvancedFilterMode
    {
        get => GetValue(AdvancedFilterModeProperty);
        set => SetValue(AdvancedFilterModeProperty, value);
    }

    /// <summary>Whether the advanced filter entry is offered at all: the mode is not None.</summary>
    public bool CanShowAdvancedFilter => AdvancedFilterMode != Data.AdvancedFilterMode.None;

    /// <summary>Opens the advanced filter editor for <paramref name="column"/>. Does nothing when the mode is None or the column does not allow it.</summary>
    public void ShowAdvancedFilter(Column column)
    {
        if (!CanShowAdvancedFilter
            || column.ItemProperty is not { } property
            || !property.AllowAdvancedFilter)
        {
            return;
        }

        if (_advancedFilterWindow is { IsVisible: true })
        {
            _advancedFilterWindow.Activate();
            return;
        }

        var editor = new AdvancedFilterEditor
        {
            Column = column,
            CellEditorResolver = column => ResolveCellEditor(column, null),
        };
        editor.Load(property.FilterCriterion);

        var ok = new Button { MinWidth = 64, Content = "Apply" };
        var cancel = new Button { MinWidth = 64, Content = "Cancel" };
        ok.Click += (_, _) => editor.OkCommand.Execute(null);
        cancel.Click += (_, _) => editor.CancelCommand.Execute(null);
        editor.Applied += (_, _) =>
        {
            var criterion = editor.BuiltCriterion;
            _view.SetFilterCriterion(property.Name, criterion is MatchAllCriterion ? null : criterion);
            if (AdvancedFilterMode == Data.AdvancedFilterMode.Always)
            {
                property.AutoFilterValues.Clear();
            }

            _advancedFilterWindow?.Close();
        };
        editor.CancelRequested += (_, _) => _advancedFilterWindow?.Close();

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
            Spacing = 8,
            Margin = new Thickness(8),
            Children = { ok, cancel },
        };
        var root = new DockPanel();
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        root.Children.Add(new ScrollViewer { Content = editor });

        var window = new Window
        {
            Title = "Advanced filter — " + (column.EffectiveTitle ?? property.Name),
            Width = 520,
            Height = 420,
            ShowInTaskbar = false,
            Content = root,
        };
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(_advancedFilterWindow, window))
            {
                _advancedFilterWindow = null;
            }
        };

        _advancedFilterWindow = window;
        window.Show();
    }

    /// <summary>The context menu asks whether this header offers the advanced filter entry.</summary>
    internal bool OffersAdvancedFilter(Column column) =>
        CanShowAdvancedFilter
        && column.ItemProperty is { } property
        && property.AllowAdvancedFilter;

    /// <summary>The context menu's advanced filter entry was clicked.</summary>
    private void OnAdvancedFilterRequested(Column? column)
    {
        if (column is not null)
        {
            ShowAdvancedFilter(column);
        }
    }
}
