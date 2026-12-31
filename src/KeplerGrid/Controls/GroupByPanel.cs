using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using KeplerGrid;
using KeplerGrid.Data;

namespace KeplerGrid.Controls;

/// <summary>
/// The group-by area at the top of the fixed header stack — hierarchical since the
/// master-detail milestone: a row of level chips per grouping context. The root row serves the
/// view's group descriptions; below it, one indented row per visible detail configuration
/// (recursively) serves that relation's <see cref="DetailConfiguration.GroupDescriptions"/>,
/// titled with the configuration's title. A header drag groups when dropped on the root row
/// only (the strip falls back to reordering over detail rows — detail grouping starts in the
/// band's own bar). Chips drag within their row to reorder their level, onto another row to
/// move the level across contexts, out of the area to remove it, and a plain click toggles the
/// level's field sort like a header click. The view's
/// <see cref="DataGridCollectionView.MaxGroupLevels"/> caps the root's levels; each
/// configuration's collection caps its own. Edits on a configuration's collection flow in from
/// the bands (the nested grids share the very collection) and rebuild the rows live.
/// </summary>
public class GroupByPanel : Panel
{
    /// <summary>Horizontal movement before a chip press becomes a drag.</summary>
    public const double DragThreshold = 4;

    /// <summary>The drop mark's width.</summary>
    public const double DropMarkWidth = 2;

    /// <summary>The indent per detail level, matching the group rows.</summary>
    public const double IndentWidth = 16;

    private const double ChipHeight = 22;

    /// <summary>A level chip's backdrop. Themeable.</summary>
    public static readonly StyledProperty<IBrush?> ChipBackgroundProperty =
        AvaloniaProperty.Register<GroupByPanel, IBrush?>(nameof(ChipBackground), defaultValue: new SolidColorBrush(Color.FromRgb(0xDD, 0xDD, 0xDD)));

    /// <summary>A level chip's border brush; <see langword="null"/> for none. Themeable.</summary>
    public static readonly StyledProperty<IBrush?> ChipBorderBrushProperty =
        AvaloniaProperty.Register<GroupByPanel, IBrush?>(nameof(ChipBorderBrush));

    /// <summary>A level chip's border thickness. Themeable.</summary>
    public static readonly StyledProperty<Thickness> ChipBorderThicknessProperty =
        AvaloniaProperty.Register<GroupByPanel, Thickness>(nameof(ChipBorderThickness));

    /// <summary>A level chip's corner radius. Themeable.</summary>
    public static readonly StyledProperty<CornerRadius> ChipCornerRadiusProperty =
        AvaloniaProperty.Register<GroupByPanel, CornerRadius>(nameof(ChipCornerRadius), defaultValue: new CornerRadius(3));

    /// <summary>The chip-reorder drop mark. Themeable.</summary>
    public static readonly StyledProperty<IBrush?> DropMarkBrushProperty =
        AvaloniaProperty.Register<GroupByPanel, IBrush?>(nameof(DropMarkBrush), defaultValue: Brushes.Gray);

    static GroupByPanel()
    {
        // The area's own backdrop: neutral until a theme styles it (the classic look paints it gray).
        BackgroundProperty.OverrideDefaultValue<GroupByPanel>(Brushes.Gray);
    }

    /// <summary>A level chip's backdrop.</summary>
    public IBrush? ChipBackground
    {
        get => GetValue(ChipBackgroundProperty);
        set => SetValue(ChipBackgroundProperty, value);
    }

    /// <summary>A level chip's border brush.</summary>
    public IBrush? ChipBorderBrush
    {
        get => GetValue(ChipBorderBrushProperty);
        set => SetValue(ChipBorderBrushProperty, value);
    }

    /// <summary>A level chip's border thickness.</summary>
    public Thickness ChipBorderThickness
    {
        get => GetValue(ChipBorderThicknessProperty);
        set => SetValue(ChipBorderThicknessProperty, value);
    }

    /// <summary>A level chip's corner radius.</summary>
    public CornerRadius ChipCornerRadius
    {
        get => GetValue(ChipCornerRadiusProperty);
        set => SetValue(ChipCornerRadiusProperty, value);
    }

    /// <summary>The chip-reorder drop mark.</summary>
    public IBrush? DropMarkBrush
    {
        get => GetValue(DropMarkBrushProperty);
        set => SetValue(DropMarkBrushProperty, value);
    }

    /// <summary>One grouping context of the tree: the root's view, or a detail configuration.</summary>
    private sealed class GroupNode
    {
        public required bool IsRoot { get; init; }
        public required int Level { get; init; }
        public required string? Title { get; init; }
        /// <summary>The relation behind the node; <see langword="null"/> on the root.</summary>
        public required string? RelationName { get; init; }
        public required ColumnCollection? Columns { get; init; }
        public required GroupDescriptionCollection Descriptions { get; init; }
        /// <summary><see langword="null"/> on the root: its chip clicks sort through the view's ToggleSort (full cycle and events).</summary>
        public required SortDescriptionCollection? Sorts { get; init; }
        public StackPanel Row { get; set; } = null!;
        public StackPanel Chips { get; set; } = null!;
    }

    private readonly StackPanel _rows = new() { Margin = new Thickness(2, 2, 2, 0), Classes = { "kg-groupby-rows" } };
    private readonly TextBlock _placeholder = new()
    {
        Text = "Drag a column header here to group",
        Opacity = 0.55,
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(8, 0, 0, 0),
        Classes = { "kg-groupby-placeholder" },
    };
    private readonly Border _dropMark = new()
    {
        Width = DropMarkWidth,
        // A sized element in a Stretch slot centers itself in Avalonia — without Left, the
        // mark paints mid-panel instead of at its margin offset.
        HorizontalAlignment = HorizontalAlignment.Left,
        IsVisible = false,
        IsHitTestVisible = false,
        Classes = { "kg-groupby-dropmark" },
    };

    private DataGridCollectionView? _view;
    private ColumnCollection? _columns;
    private DetailConfigurationCollection? _configurations;
    private INotifyCollectionChanged? _descriptionsHooked;
    private INotifyCollectionChanged? _configurationsHooked;
    private readonly List<INotifyCollectionChanged> _nodeCollectionsHooked = new();
    private List<GroupNode> _nodes = new();
    private Border? _dragChip;
    private GroupNode? _dragNode;
    private GroupDescription? _dragDescription;
    private bool _dragging;
    private Point _dragOrigin;
    private GroupNode? _dropNode;
    private int _dropIndex;

    public GroupByPanel()
    {
        Children.Add(_rows);
        Children.Add(_dropMark);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == ChipBackgroundProperty || change.Property == ChipBorderBrushProperty
            || change.Property == ChipBorderThicknessProperty || change.Property == ChipCornerRadiusProperty)
        {
            foreach (var chip in _nodes.SelectMany(n => n.Chips.Children).OfType<Border>())
            {
                ApplyChipChrome(chip);
            }
        }
        else if (change.Property == DropMarkBrushProperty)
        {
            _dropMark.Background = DropMarkBrush;
        }
    }

    /// <summary>Applies the chip chrome to one chip.</summary>
    private void ApplyChipChrome(Border chip)
    {
        chip.Background = ChipBackground;
        chip.BorderBrush = ChipBorderBrush;
        chip.BorderThickness = ChipBorderThickness;
        chip.CornerRadius = ChipCornerRadius;
    }

    /// <summary>The view whose group levels the root row renders; set by the grid.</summary>
    public DataGridCollectionView? View
    {
        get => _view;
        set
        {
            if (ReferenceEquals(_view, value))
            {
                return;
            }

            if (_descriptionsHooked is not null)
            {
                _descriptionsHooked.CollectionChanged -= OnDescriptionsChanged;
            }

            _view = value;
            _descriptionsHooked = _view?.GroupDescriptions;
            if (_descriptionsHooked is not null)
            {
                _descriptionsHooked.CollectionChanged += OnDescriptionsChanged;
            }

            RebuildChips();
        }
    }

    /// <summary>The column collection, for the chips' display titles. Set by the grid.</summary>
    public ColumnCollection? Columns
    {
        get => _columns;
        set
        {
            if (!ReferenceEquals(_columns, value))
            {
                _columns = value;
                RebuildChips();
            }
        }
    }

    /// <summary>
    /// The detail configurations whose visible, recursive set forms the rows below the root;
    /// set by the grid. A configuration's own GroupDescriptions changes (from the bands, which
    /// share the collection) also rebuild — the hook rides the rebuild.
    /// </summary>
    public DetailConfigurationCollection? DetailConfigurations
    {
        get => _configurations;
        set
        {
            if (ReferenceEquals(_configurations, value))
            {
                return;
            }

            if (_configurationsHooked is not null)
            {
                _configurationsHooked.CollectionChanged -= OnConfigurationsChanged;
            }

            _configurations = value;
            _configurationsHooked = value;
            if (_configurationsHooked is not null)
            {
                _configurationsHooked.CollectionChanged += OnConfigurationsChanged;
            }

            RebuildChips();
        }
    }

    private void OnDescriptionsChanged(object? sender, NotifyCollectionChangedEventArgs e) => RebuildChips();

    private void OnConfigurationsChanged(object? sender, NotifyCollectionChangedEventArgs e) => RebuildChips();

    private void OnNodeCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => RebuildChips();

    /// <summary>Whether the root row's placeholder is showing (no grouping levels on the view).</summary>
    public bool PlaceholderVisible => _placeholder.IsVisible;

    /// <summary>The root row's level chips, in display order (for tests and tooling).</summary>
    internal IReadOnlyList<Border> Chips => RootNode()?.Chips.Children.OfType<Border>().ToList() ?? new List<Border>();

    /// <summary>A relation row's level chips, in display order; the root row is <see cref="string.Empty"/> (for tests).</summary>
    internal IReadOnlyList<Border> ChipsOf(string relationName) =>
        _nodes.FirstOrDefault(n => n.IsRoot ? relationName.Length == 0 : string.Equals(n.RelationName, relationName, StringComparison.OrdinalIgnoreCase))
            ?.Chips.Children.OfType<Border>().ToList() ?? new List<Border>();

    /// <summary>The tree's rows: root first, then each visible configuration recursively (for tests).</summary>
    internal System.Collections.Generic.IReadOnlyList<(bool IsRoot, int Level, string? Title, int ChipCount)> Nodes =>
        _nodes.Select(n => (n.IsRoot, n.Level, n.Title, n.Chips.Children.OfType<Border>().Count())).ToList();

    /// <summary>The row the drag currently previews, and the chip boundary it marks (for tests).</summary>
    internal (string? Relation, int Index)? ActiveDrop =>
        _dropNode is null ? null : (_dropNode.RelationName, _dropIndex);

    internal Thickness DropMarkMargin => _dropMark.Margin;

    /// <summary>The mark's arranged position in panel coordinates (for tests: the margin alone lies when alignment centers the element).</summary>
    internal Rect DropMarkBounds => _dropMark.Bounds;

    private GroupNode? RootNode() => _nodes.FirstOrDefault(n => n.IsRoot);

    /// <summary>Rebuilds the tree's rows from the view, the configurations and their collections.</summary>
    private void RebuildChips()
    {
        // The placeholder moves to the fresh root row on every rebuild: detach it from the
        // discarded one first (a control can hold only one visual parent).
        if (_placeholder.Parent is Panel holder)
        {
            holder.Children.Remove(_placeholder);
        }

        foreach (var hooked in _nodeCollectionsHooked)
        {
            hooked.CollectionChanged -= OnNodeCollectionChanged;
        }

        _nodeCollectionsHooked.Clear();
        _rows.Children.Clear();
        _nodes = new List<GroupNode>();

        if (_view is not null)
        {
            var root = new GroupNode
            {
                IsRoot = true,
                Level = 0,
                Title = null,
                RelationName = null,
                Columns = _columns,
                Descriptions = _view.GroupDescriptions,
                Sorts = null,
            };
            BuildRow(root);
            _nodes.Add(root);
            if (_configurations is not null)
            {
                AppendConfigurationRows(_configurations, level: 1);
            }
        }

        _placeholder.IsVisible = (_view?.GroupDescriptions.Count ?? 0) == 0;
        InvalidateMeasure();
    }

    private void AppendConfigurationRows(DetailConfigurationCollection configurations, int level)
    {
        foreach (var configuration in configurations)
        {
            if (!configuration.Visible)
            {
                continue;
            }

            var node = new GroupNode
            {
                IsRoot = false,
                Level = level,
                Title = configuration.Title ?? configuration.RelationName,
                RelationName = configuration.RelationName,
                Columns = configuration.Columns,
                Descriptions = configuration.GroupDescriptions,
                Sorts = configuration.SortDescriptions,
            };
            BuildRow(node);
            _nodes.Add(node);
            AppendConfigurationRows(configuration.DetailConfigurations, level + 1);
        }
    }

    /// <summary>Builds one row (indent, optional title, chips) and hooks its collection for live rebuilds.</summary>
    private void BuildRow(GroupNode node)
    {
        var chips = new StackPanel { Orientation = Orientation.Horizontal, Classes = { "kg-groupby-chips" } };
        foreach (var description in node.Descriptions)
        {
            chips.Children.Add(CreateChip(node, description));
        }

        node.Chips = chips;
        node.Descriptions.CollectionChanged += OnNodeCollectionChanged;
        _nodeCollectionsHooked.Add(node.Descriptions);

        var row = new StackPanel { Orientation = Orientation.Horizontal, Classes = { "kg-groupby-row" } };
        if (node.Level > 0)
        {
            row.Children.Add(new Border { Width = node.Level * IndentWidth });
        }

        if (node.Title is not null)
        {
            // A detail row shows its title whether or not it has chips: the muted title is the
            // discovery affordance for the level's grouping context.
            row.Children.Add(new TextBlock
            {
                Text = node.Title,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 4, 0),
                Classes = { "kg-groupby-node-title" },
            });
        }

        if (node.IsRoot)
        {
            chips.Children.Add(_placeholder);   // the placeholder flows after the root's chips
        }

        row.Children.Add(chips);
        node.Row = row;
        _rows.Children.Add(row);
    }

    /// <summary>Builds one level chip: the field title and a remove button.</summary>
    private Border CreateChip(GroupNode node, GroupDescription description)
    {
        var label = new TextBlock
        {
            Text = TitleOf(node, description.PropertyName),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(6, 0, 0, 0),
            Classes = { "kg-chip-title" },
        };
        var remove = new Button
        {
            Content = "✕",
            MinWidth = 0,
            MinHeight = 0,
            Padding = new Thickness(2, 0),
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            Focusable = false,
            VerticalAlignment = VerticalAlignment.Center,
            Classes = { "kg-clear", "kg-chip-remove" },
        };

        var chip = new Border
        {
            Margin = new Thickness(2, 2, 2, 2),
            Padding = new Thickness(2, 0, 2, 0),
            Tag = description,
            Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { label, remove } },
            Classes = { "kg-chip" },
        };
        ApplyChipChrome(chip);

        remove.Click += (_, e) =>
        {
            RemoveLevel(node, description);
            e.Handled = true;
        };

        chip.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                return;
            }

            _dragChip = chip;
            _dragNode = node;
            _dragDescription = description;
            _dragOrigin = e.GetPosition(this);
            e.Pointer.Capture(chip);
            e.Handled = true;
        };

        chip.PointerMoved += (_, e) =>
        {
            if (!ReferenceEquals(_dragChip, chip) || _dragNode is null || _dragDescription is null)
            {
                return;
            }

            if (!_dragging)
            {
                if (Math.Abs(e.GetPosition(this).X - _dragOrigin.X) < DragThreshold
                    && Math.Abs(e.GetPosition(this).Y - _dragOrigin.Y) < DragThreshold)
                {
                    return;
                }

                _dragging = true;
            }

            UpdateDropMark(e.GetPosition(this));
            e.Handled = true;
        };

        chip.PointerReleased += (_, e) =>
        {
            if (!ReferenceEquals(_dragChip, chip) || _dragNode is null)
            {
                return;
            }

            var sourceNode = _dragNode;
            var description = _dragDescription;
            var wasDragging = _dragging;
            var position = e.GetPosition(this);
            var dropNode = _dropNode;
            var dropIndex = _dropIndex;
            EndChipDrag();

            if (!wasDragging || description is null)
            {
                // A plain click toggles the level's field sort, like a header click.
                ToggleSort(sourceNode, description?.PropertyName ?? string.Empty);
                return;
            }

            if (!IsInside(position))
            {
                RemoveLevel(sourceNode, description!);   // dragged out of the area
            }
            else if (dropNode is null)
            {
                // over a gap between rows: nothing to do
            }
            else if (ReferenceEquals(dropNode, sourceNode))
            {
                MoveLevel(sourceNode, description!, dropIndex);
            }
            else
            {
                MoveAcross(sourceNode, dropNode, description!, dropIndex);
            }

            e.Handled = true;
        };

        chip.PointerCaptureLost += (_, _) => EndChipDrag();

        return chip;
    }

    private void EndChipDrag()
    {
        _dragChip = null;
        _dragNode = null;
        _dragDescription = null;
        _dragging = false;
        _dropNode = null;
        _dropMark.IsVisible = false;
    }

    private bool IsInside(Point position) =>
        position.X >= 0 && position.Y >= 0 && position.X <= Bounds.Width && position.Y <= Bounds.Height;

    /// <summary>The display title for a level's field: the node's column's title, else the property's, else the field name.</summary>
    private string TitleOf(GroupNode node, string propertyName)
    {
        var columns = node.Columns ?? _columns;
        var column = columns is not null && !string.IsNullOrEmpty(propertyName) ? columns[propertyName] : null;
        return column?.EffectiveTitle ?? propertyName;
    }

    /// <summary>
    /// The row the pointer is over, with the point re-expressed in the row's coordinates —
    /// <see langword="null"/> when the pointer is between rows or outside them.
    /// </summary>
    private (GroupNode Node, Point RowLocal)? NodeAt(Point position)
    {
        foreach (var node in _nodes)
        {
            var origin = node.Row.TranslatePoint(new Point(0, 0), this);
            if (origin is { } rowOrigin
                && position.Y >= rowOrigin.Y && position.Y <= rowOrigin.Y + node.Row.Bounds.Height
                && position.X >= 0 && position.X <= Bounds.Width)
            {
                return (node, new Point(position.X - rowOrigin.X, position.Y - rowOrigin.Y));
            }
        }

        return null;
    }

    /// <summary>
    /// The chip boundary the pointer sits behind (first half before it, second half after it).
    /// Chip bounds are chips-panel-relative while the pointer arrives row-relative — cross the
    /// indent + title offset once, or every boundary on a titled row skews right by it.
    /// </summary>
    private int GetDropIndex(GroupNode node, Point rowLocal)
    {
        var chipsLocal = rowLocal.X - node.Chips.Bounds.X;
        for (var i = 0; i < node.Chips.Children.Count; i++)
        {
            if (node.Chips.Children[i] is not Border chip)
            {
                continue;
            }

            var x = chip.Bounds.X + chip.Bounds.Width / 2;
            if (chipsLocal < x)
            {
                return i;
            }
        }

        return node.Chips.Children.OfType<Border>().Count();
    }

    private void UpdateDropMark(Point position)
    {
        var hit = NodeAt(position);
        if (hit is not { } target)
        {
            _dropNode = null;
            _dropMark.IsVisible = false;
            return;
        }

        var chips = target.Node.Chips.Children.OfType<Border>().ToList();
        _dropNode = target.Node;
        _dropIndex = Math.Clamp(GetDropIndex(target.Node, target.RowLocal), 0, chips.Count);
        var chipsX = target.Node.Chips.Bounds.X;   // the chips sit after the indent and title
        var x = _dropIndex == 0 || chips.Count == 0
            ? chipsX + 2
            : chipsX + chips[Math.Min(_dropIndex, chips.Count) - 1].Bounds.Right + 2;
        var rowOrigin = target.Node.Row.TranslatePoint(new Point(0, 0), this) ?? default;
        _dropMark.Margin = new Thickness(rowOrigin.X + x, rowOrigin.Y + 2, 0, 2);
        _dropMark.IsVisible = true;
    }

    /// <summary>Toggles the level's field sort: the root through the view (full cycle and events), a detail through its configuration's sort.</summary>
    private void ToggleSort(GroupNode node, string propertyName)
    {
        if (node.Sorts is null)
        {
            _view?.ToggleSort(propertyName);
            return;
        }

        var current = node.Sorts.FirstOrDefault(d =>
            string.Equals(d.PropertyName, propertyName, StringComparison.OrdinalIgnoreCase));
        var direction = current?.Direction ?? SortDirection.None;
        var next = direction switch
        {
            SortDirection.None => SortDirection.Ascending,
            SortDirection.Ascending => SortDirection.Descending,
            _ => SortDirection.None,
        };

        if (next == SortDirection.None && current is not null)
        {
            node.Sorts.Remove(current);
        }
        else if (current is not null)
        {
            node.Sorts[node.Sorts.IndexOf(current)] = new SortDescription(propertyName, next);
        }
        else if (next != SortDirection.None)
        {
            node.Sorts.Add(new SortDescription(propertyName, next));
        }
    }

    /// <summary>Removes a grouping level from its node's collection.</summary>
    private void RemoveLevel(GroupNode node, GroupDescription description)
    {
        var index = node.Descriptions.IndexOf(description);
        if (index >= 0)
        {
            node.Descriptions.RemoveAt(index);
        }
    }

    /// <summary>Moves a grouping level to <paramref name="index"/> within its own node.</summary>
    private void MoveLevel(GroupNode node, GroupDescription description, int index)
    {
        var descriptions = node.Descriptions;
        var current = descriptions.IndexOf(description);
        if (current < 0)
        {
            return;
        }

        index = Math.Clamp(index > current ? index - 1 : index, 0, descriptions.Count - 1);
        if (index != current)
        {
            descriptions.Move(current, index);
        }
    }

    /// <summary>
    /// Moves a level from one context to another: the same description instance leaves the
    /// source's collection and joins the target's (a relation's levels cannot duplicate across
    /// contexts, so no collision arises). A full target (its MaxLevels) refuses and the chip
    /// stays where it was.
    /// </summary>
    private void MoveAcross(GroupNode source, GroupNode target, GroupDescription description, int index)
    {
        var cap = target.Descriptions.MaxLevels;
        if (cap >= 0 && target.Descriptions.Count >= cap)
        {
            return;
        }

        var current = source.Descriptions.IndexOf(description);
        if (current < 0)
        {
            return;
        }

        source.Descriptions.RemoveAt(current);
        target.Descriptions.Insert(Math.Clamp(index, 0, target.Descriptions.Count), description);
    }

    // ---- Header drag drop target ---------------------------------------------------------------

    /// <summary>
    /// The header strip asks whether its drag is over this area's <b>root row</b>: the drop
    /// mark previews the insertion position and the answer tells the strip to suppress its own
    /// reorder mark. Detail rows reject — the strip falls back to column reordering (detail
    /// grouping starts in the band's own bar).
    /// </summary>
    public bool PreviewHeaderDrop(Column column, Control source, Point pointInSource)
    {
        var position = source.TranslatePoint(pointInSource, this);
        if (position is not { } local || !IsInside(local) || _view is null || string.IsNullOrEmpty(column.FieldName))
        {
            ClearHeaderDropMark();
            return false;
        }

        if (NodeAt(local) is not { } hit || !hit.Node.IsRoot)
        {
            ClearHeaderDropMark();
            return false;
        }

        UpdateDropMark(local);
        return true;
    }

    /// <summary>
    /// The header strip asks whether its drag was dropped onto this area's root row: grouping
    /// by the column begins (or its existing level moves) at the marked boundary, and the strip
    /// skips its own reorder. A drop over a detail row is refused for the same reason.
    /// </summary>
    public bool TryDropHeader(Column column, Control source, Point pointInSource)
    {
        var position = source.TranslatePoint(pointInSource, this);
        ClearHeaderDropMark();
        if (position is not { } local || !IsInside(local) || _view is null || string.IsNullOrEmpty(column.FieldName))
        {
            return false;
        }

        if (NodeAt(local) is not { } hit || !hit.Node.IsRoot)
        {
            return false;
        }

        var descriptions = hit.Node.Descriptions;
        var dropIndex = Math.Clamp(GetDropIndex(hit.Node, hit.RowLocal), 0, descriptions.Count);

        var existing = descriptions.FirstOrDefault(d =>
            string.Equals(d.PropertyName, column.FieldName, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            var current = descriptions.IndexOf(existing);
            var target = Math.Clamp(dropIndex > current ? dropIndex - 1 : dropIndex, 0, descriptions.Count - 1);
            if (target != current)
            {
                descriptions.Move(current, target);
            }

            return true;
        }

        if (descriptions.MaxLevels < 0 || descriptions.Count < descriptions.MaxLevels)
        {
            descriptions.Insert(dropIndex, new GroupDescription(column.FieldName!));
        }

        return true;
    }

    /// <summary>Hides the header-drop preview mark (a drag ended elsewhere).</summary>
    public void ClearHeaderDropMark() => _dropMark.IsVisible = false;
}
