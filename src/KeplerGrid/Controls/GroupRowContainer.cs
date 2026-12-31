using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using KeplerGrid.Data;

namespace KeplerGrid.Controls;

/// <summary>
/// One recycled group header row inside a <see cref="RowsPresenter"/>: an indent by level, the
/// three-state selection marker, the expand/collapse toggle, the group key (its display text)
/// and the item count. Clicking the body asks the host to select the group's member rows
/// (none/partial → select them all, all → deselect — the M13 selection engine computes the
/// state); the toggle asks it to expand or collapse. Containers are pooled and rebound — the
/// callback delegates are reassigned on every bind, never assume an instance keeps its group.
/// The backdrop, border and marker brushes are themeable styled properties with a light default.
/// </summary>
public class GroupRowContainer : Panel
{
    /// <summary>Horizontal indent per nesting level.</summary>
    public const double IndentWidth = 16;

    private const double ToggleWidth = 16;
    private const double MarkerSize = 10;

    /// <summary>The marker's outline. Themeable.</summary>
    public static readonly StyledProperty<IBrush?> MarkerBorderBrushProperty =
        AvaloniaProperty.Register<GroupRowContainer, IBrush?>(nameof(MarkerBorderBrush), defaultValue: new SolidColorBrush(Color.FromRgb(0x99, 0x99, 0x99)));

    /// <summary>The marker's fill when every member row is selected. Themeable.</summary>
    public static readonly StyledProperty<IBrush?> MarkerCheckedBrushProperty =
        AvaloniaProperty.Register<GroupRowContainer, IBrush?>(nameof(MarkerCheckedBrush), defaultValue: new SolidColorBrush(Color.FromRgb(0x00, 0x6C, 0xE0)));

    /// <summary>The marker's fill when some member rows are selected. Themeable.</summary>
    public static readonly StyledProperty<IBrush?> MarkerPartialBrushProperty =
        AvaloniaProperty.Register<GroupRowContainer, IBrush?>(nameof(MarkerPartialBrush), defaultValue: new SolidColorBrush(Color.FromArgb(0x66, 0x00, 0x6C, 0xE0)));

    /// <summary>The grid lines, inherited from the grid; the group row paints its bottom line.</summary>
    public static readonly StyledProperty<IBrush?> GridLinesBrushProperty = KeplerGrid.GridLinesBrushProperty.AddOwner<GroupRowContainer>();

    static GroupRowContainer()
    {
        // The header rows' default backdrop: a light band. A theme overrides Background through styles.
        BackgroundProperty.OverrideDefaultValue<GroupRowContainer>(new SolidColorBrush(Color.FromRgb(0xE8, 0xE8, 0xE8)));
    }

    /// <summary>The grid lines, inherited from the grid.</summary>
    public IBrush? GridLinesBrush
    {
        get => GetValue(GridLinesBrushProperty);
        set => SetValue(GridLinesBrushProperty, value);
    }

    /// <summary>The marker's outline.</summary>
    public IBrush? MarkerBorderBrush
    {
        get => GetValue(MarkerBorderBrushProperty);
        set => SetValue(MarkerBorderBrushProperty, value);
    }

    /// <summary>The marker's fill when every member row is selected.</summary>
    public IBrush? MarkerCheckedBrush
    {
        get => GetValue(MarkerCheckedBrushProperty);
        set => SetValue(MarkerCheckedBrushProperty, value);
    }

    /// <summary>The marker's fill when some member rows are selected.</summary>
    public IBrush? MarkerPartialBrush
    {
        get => GetValue(MarkerPartialBrushProperty);
        set => SetValue(MarkerPartialBrushProperty, value);
    }

    private readonly Button _toggle = new()
    {
        MinWidth = 0,
        MinHeight = 0,
        Padding = new Thickness(0),
        HorizontalContentAlignment = HorizontalAlignment.Center,
        VerticalContentAlignment = VerticalAlignment.Center,
        BorderThickness = new Thickness(0),
        Background = Brushes.Transparent,
        Focusable = false,
        Classes = { "kg-group-toggle" },
    };
    private readonly Border _marker = new()
    {
        Width = MarkerSize,
        Height = MarkerSize,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(2),
        VerticalAlignment = VerticalAlignment.Center,
        Classes = { "kg-group-marker" },
    };
    private readonly TextBlock _key = new() { VerticalAlignment = VerticalAlignment.Center, Classes = { "kg-group-key" } };
    private readonly TextBlock _stats = new() { VerticalAlignment = VerticalAlignment.Center, Opacity = 0.75, IsVisible = false, Classes = { "kg-group-stats" } };
    private readonly TextBlock _count = new()
    {
        VerticalAlignment = VerticalAlignment.Center,
        Opacity = 0.6,
        Margin = new Thickness(6, 0, 0, 0),
        Classes = { "kg-group-count" },
    };
    private readonly ChromeLayer _lines;

    /// <summary>The group this container currently displays; <see langword="null"/> while pooled.</summary>
    public Group? Group { get; internal set; }

    /// <summary>The visual row position this container currently displays; -1 while pooled.</summary>
    public int Index { get; internal set; } = -1;

    /// <summary>The group's rendered selection state (drives the marker).</summary>
    public SelectionCoverage SelectionState
    {
        get;
        private set
        {
            if (field == value)
            {
                return;
            }

            field = value;
            UpdateMarker();
        }
    }

    /// <summary>Paints the marker from the coverage and the marker brushes.</summary>
    private void UpdateMarker()
    {
        _marker.BorderBrush = MarkerBorderBrush;
        _marker.Background = SelectionState switch
        {
            SelectionCoverage.All => MarkerCheckedBrush,
            SelectionCoverage.Partial => MarkerPartialBrush,
            _ => null,
        };
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == MarkerBorderBrushProperty || change.Property == MarkerCheckedBrushProperty || change.Property == MarkerPartialBrushProperty)
        {
            UpdateMarker();
        }
        else if (change.Property == GridLinesBrushProperty)
        {
            _lines.InvalidateVisual();
        }
    }

    /// <summary>Paints the group row's bottom grid line, like the item rows.</summary>
    private void PaintLines(DrawingContext context)
    {
        if (GridLinesBrush is { } lines && Bounds.Width > 0 && Bounds.Height > 0)
        {
            GridChrome.PaintLine(context, lines, new Rect(Bounds.Size), bottom: true, right: false);
        }
    }

    /// <summary>Called when the toggle is clicked — expand or collapse the group.</summary>
    internal Action<Group>? ToggleRequested;

    /// <summary>Called when the body is clicked — select or deselect the group's member rows.</summary>
    internal Action<Group>? SelectionRequested;

    public GroupRowContainer()
    {
        UpdateMarker();
        _lines = new ChromeLayer(PaintLines);
        Children.Add(_marker);
        Children.Add(_toggle);
        Children.Add(_key);
        Children.Add(_count);
        Children.Add(_stats);
        Children.Add(_lines);

        _toggle.Click += (_, _) => { if (Group is { } group) ToggleRequested?.Invoke(group); };

        // The toggle button consumes its own press/release, so a release here is a body click.
        PointerReleased += (_, e) =>
        {
            if (Group is { } group)
            {
                SelectionRequested?.Invoke(group);
                e.Handled = true;
            }
        };
    }

    /// <summary>Rebinds the header's content. Callback delegates are reassigned by the caller.</summary>
    public void Bind(int level, string display, int count, bool isExpanded, SelectionCoverage selection)
    {
        var indent = level * IndentWidth;
        _marker.Margin = new Thickness(indent, 0, 4, 0);
        _toggle.Margin = new Thickness(0, 0, 4, 0);
        _toggle.Content = isExpanded ? "▼" : "▶";
        _key.Text = display;
        _count.Text = $"×{count}";
        SelectionState = selection;
        InvalidateMeasure();
    }

    /// <summary>Refreshes the selection marker without rebuilding the content.</summary>
    public void RefreshSelection(SelectionCoverage selection) => SelectionState = selection;

    /// <summary>The rendered item count text, for tests and tooling.</summary>
    public string? CountText => _count.Text;

    /// <summary>The inline stats text shown after the count; empty hides it.</summary>
    public string? StatsText => _stats.Text;

    /// <summary>Sets the inline stats text (computed per configuration over the group's items).</summary>
    public void SetStatsText(string text)
    {
        _stats.Text = string.IsNullOrEmpty(text) ? null : text;
        _stats.IsVisible = !string.IsNullOrEmpty(text);
        InvalidateMeasure();
    }

    /// <summary>The rendered key text, for tests and tooling.</summary>
    public string? KeyText => _key.Text;

    internal void Reset()
    {
        Group = null;
        Index = -1;
        _key.Text = null;
        _count.Text = null;
        _stats.Text = null;
        _stats.IsVisible = false;
        SelectionState = SelectionCoverage.None;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var indent = Group is { } g ? g.Level * IndentWidth : 0;
        var rest = Math.Max(0, availableSize.Width - indent);
        _marker.Measure(new Size(MarkerSize, availableSize.Height));
        _toggle.Measure(new Size(ToggleWidth, availableSize.Height));
        _key.Measure(new Size(double.PositiveInfinity, availableSize.Height));
        _count.Measure(new Size(double.PositiveInfinity, availableSize.Height));
        _lines.Measure(default);

        var width = double.IsFinite(availableSize.Width)
            ? indent + MarkerSize + 4 + ToggleWidth + 4 + _key.DesiredSize.Width + _count.DesiredSize.Width + 4
            : double.PositiveInfinity;
        return new Size(width, Math.Max(_key.DesiredSize.Height, _toggle.DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var x = Group?.Level * IndentWidth ?? 0;
        var y = (finalSize.Height - MarkerSize) / 2;
        _marker.Arrange(new Rect(x, y, MarkerSize, MarkerSize));
        x += MarkerSize + 4;
        _toggle.Arrange(new Rect(x, 0, ToggleWidth, finalSize.Height));
        x += ToggleWidth + 4;
        _key.Arrange(new Rect(x, 0, _key.DesiredSize.Width, finalSize.Height));
        x += _key.DesiredSize.Width + 6;
        _count.Arrange(new Rect(x, 0, _count.DesiredSize.Width, finalSize.Height));
        _lines.Arrange(new Rect(finalSize));
        return finalSize;
    }
}
