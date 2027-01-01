using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using KeplerGrid.Controls;
using KeplerGrid.Data;

namespace KeplerGrid;

/// <summary>
/// The stats UI: a stat row under the rows surface showing one cell per configured column —
/// an M7 function computed over the view's filtered items, formatted per the configuration —
/// and inline per-group stats in the group headers. <see cref="AutoCreateStatCells"/> fills the
/// columns without an explicit configuration with counts. The "Statistics…" entry in the
/// header's context menu opens an editor that adds and removes cells.
/// </summary>
public partial class KeplerGrid
{
    /// <summary>Whether columns without an explicit configuration get an auto-created count cell. Default <see langword="false"/>.</summary>
    public static readonly StyledProperty<bool> AutoCreateStatCellsProperty =
        AvaloniaProperty.Register<KeplerGrid, bool>(nameof(AutoCreateStatCells));

    /// <summary>The stat cells surface for the template: the same list instance, observed for visibility and layout.</summary>
    public static readonly StyledProperty<System.Collections.Generic.IReadOnlyList<StatCellConfiguration>> StatCellsProperty =
        AvaloniaProperty.Register<KeplerGrid, System.Collections.Generic.IReadOnlyList<StatCellConfiguration>>(
            nameof(StatCells), defaultValue: System.Array.Empty<StatCellConfiguration>());

    /// <summary>The grid's stat cells, keyed to columns through their item properties.</summary>
    private readonly ObservableCollection<StatCellConfiguration> _statCells = new();

    /// <summary>The computed value texts by configuration; refreshed whenever the view's items change.</summary>
    private readonly Dictionary<StatCellConfiguration, string> _statTexts = new();

    private Window? _statsEditorWindow;

    /// <summary>The statistics editor window while it is open; for tests and hosting surfaces.</summary>
    internal Window? StatsEditorWindow => _statsEditorWindow;

    /// <summary>The stat row surface once the template applied; for tests and hosting surfaces.</summary>
    internal StatRowPresenter? StatRowSurface => _statRow;

    /// <summary>The grid's stat cells. Mutating the collection recomputes.</summary>
    public IList<StatCellConfiguration> StatCells => _statCells;

    /// <summary>Whether columns without a configuration get an auto-created count cell.</summary>
    public bool AutoCreateStatCells
    {
        get => GetValue(AutoCreateStatCellsProperty);
        set => SetValue(AutoCreateStatCellsProperty, value);
    }

    /// <summary>The formatted value for a configuration; the stat row reads these.</summary>
    private string StatTextOf(StatCellConfiguration configuration) =>
        _statTexts.TryGetValue(configuration, out var text) ? text : string.Empty;

    /// <summary>The auto-created count cell's value: the number of items the filtered view holds.</summary>
    private string AutoCountText(Column column) => _view.Count.ToString(CultureInfo.CurrentCulture);

    internal static bool? LastVisibilityRequest;

    /// <summary>The strip shows while statistics exist (explicit cells or auto-created ones).</summary>
    private void UpdateStatRowVisibility()
    {
        if (_statRow is not null)
        {
            var requested = (_statCells.Count > 0 || AutoCreateStatCells) && CardView == CardViewMode.Off;
            LastVisibilityRequest = requested;
            _statRow.IsVisible = requested;
        }
    }

    /// <summary>Recomputes every configured function over the view's filtered items.</summary>
    private void RecomputeStats()
    {
        _statTexts.Clear();
        var items = _view.ToList();
        foreach (var configuration in _statCells)
        {
            var instance = configuration.Function.CreateInstance();
            instance.Compute(items);
            _statTexts[configuration] = configuration.FormatValue(instance.Result);
        }

        _statRow?.InvalidateMeasure();
    }

    /// <summary>The stats text one group header shows: every configuration computed over the group's items.</summary>
    private string GroupStatsText(Group group)
    {
        if (_statCells.Count == 0)
        {
            return string.Empty;
        }

        var items = group.Items;
        return string.Join("  ·  ", _statCells.Select(configuration =>
        {
            var instance = configuration.Function.CreateInstance();
            instance.Compute(items);
            return $"{configuration.EffectiveLabel}: {configuration.FormatValue(instance.Result)}";
        }));
    }

    /// <summary>Opens the statistics editor: the configured cells and a picker to add more.</summary>
    public void ShowStatsEditor()
    {
        if (_statsEditorWindow is { IsVisible: true })
        {
            _statsEditorWindow.Activate();
            return;
        }

        var list = new ListBox { MinHeight = 120 };
        var columnBox = new ComboBox { MinWidth = 160 };
        foreach (var column in Columns.Where(c => c.ItemProperty is not null))
        {
            columnBox.Items.Add(column);
            columnBox.SelectedIndex = columnBox.SelectedIndex < 0 ? 0 : columnBox.SelectedIndex;
        }

        var functionBox = new ComboBox { MinWidth = 160 };
        foreach (var (label, factory) in StatFunctionChoices(columnBox))
        {
            var item = new ComboBoxItem { Content = label, Tag = factory };
            functionBox.Items.Add(item);
            if (functionBox.SelectedIndex < 0)
            {
                functionBox.SelectedItem = item;
            }
        }

        void RefreshList()
        {
            list.Items.Clear();
            foreach (var configuration in _statCells)
            {
                var column = Columns.FirstOrDefault(c => ReferenceEquals(c.ItemProperty, configuration.Property));
                list.Items.Add($"{(column?.EffectiveTitle ?? configuration.Property.Name)} — {configuration.EffectiveLabel}");
            }
        }

        var add = new Button { Content = "Add", MinWidth = 64 };
        add.Click += (_, _) =>
        {
            if (columnBox.SelectedItem is Column { ItemProperty: { } property }
                && functionBox.SelectedItem is ComboBoxItem { Tag: Func<ItemProperty, StatFunction> factory })
            {
                _statCells.Add(new StatCellConfiguration(property, factory(property)));
                RecomputeStats();
                RefreshList();
            }
        };

        var remove = new Button { Content = "Remove", MinWidth = 64 };
        remove.Click += (_, _) =>
        {
            if (list.SelectedIndex is >= 0 and var index && index < _statCells.Count)
            {
                _statCells.RemoveAt(index);
                RecomputeStats();
                RefreshList();
            }
        };

        var close = new Button { Content = "Close", MinWidth = 64 };
        close.Click += (_, _) => _statsEditorWindow?.Close();

        RefreshList();

        var pickers = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(8) };
        pickers.Children.Add(columnBox);
        pickers.Children.Add(functionBox);
        pickers.Children.Add(add);
        pickers.Children.Add(remove);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Margin = new Thickness(8) };
        buttons.Children.Add(close);

        var root = new DockPanel();
        DockPanel.SetDock(buttons, Dock.Bottom);
        DockPanel.SetDock(pickers, Dock.Top);
        root.Children.Add(buttons);
        root.Children.Add(pickers);
        root.Children.Add(list);

        var window = new Window
        {
            Title = "Statistics",
            Width = 420,
            Height = 360,
            ShowInTaskbar = false,
            Content = root,
        };
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(_statsEditorWindow, window))
            {
                _statsEditorWindow = null;
            }
        };

        _statsEditorWindow = window;
        window.Show();
    }

    /// <summary>The functions the editor offers, applicable to the selected column's property.</summary>
    private static IEnumerable<(string Label, Func<ItemProperty, StatFunction> Factory)> StatFunctionChoices(ComboBox columnBox)
    {
        yield return ("Count", p => Stats.Count());
        yield return ("Sum", p => Stats.Sum(p));
        yield return ("Average", p => Stats.Average(p));
        yield return ("Minimum", p => Stats.Minimum(p));
        yield return ("Maximum", p => Stats.Maximum(p));
        yield return ("Median", p => Stats.Median(p));
        yield return ("Mode", p => Stats.Mode(p));
        yield return ("Standard deviation", p => Stats.StandardDeviation(p));
        yield return ("Variance", p => Stats.Variance(p));
        yield return ("Root mean square", p => Stats.RootMeanSquare(p));
        yield return ("Geometric mean", p => Stats.GeometricMean(p));
        yield return ("Harmonic mean", p => Stats.HarmonicMean(p));
    }

    /// <summary>The context menu asks whether this header offers the statistics entry.</summary>
    internal bool OffersStatsEditor => _statCells.Count > 0 || AutoCreateStatCells || Columns.Any(c => c.ItemProperty is not null);

    /// <summary>The context menu's statistics entry was clicked.</summary>
    private void OnStatsEditorRequested() => ShowStatsEditor();
}
