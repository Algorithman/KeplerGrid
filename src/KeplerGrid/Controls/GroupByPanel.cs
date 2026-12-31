using System;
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
/// The group-by area at the top of the fixed header stack: a chip per grouping level over a
/// placeholder ("drag a column header here to group"). The header strip reports its header
/// drags to the grid, which relays them here — dragging a header onto the area groups by it,
/// at the chip boundary the pointer is over. Chips drag within the area to reorder their
/// level, drag out of it to remove the level, and a plain click toggles the level's field sort
/// like a header click. The view's <see cref="DataGridCollectionView.MaxGroupLevels"/> caps
/// the levels; additions beyond it are refused like every other edit.
/// </summary>
public class GroupByPanel : Panel
{
    /// <summary>Horizontal movement before a chip press becomes a drag.</summary>
    public const double DragThreshold = 4;

    /// <summary>The drop mark's width.</summary>
    public const double DropMarkWidth = 2;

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

    private readonly StackPanel _chips = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 2, 2, 0), Classes = { "kg-groupby-chips" } };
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
        IsVisible = false,
        IsHitTestVisible = false,
        Classes = { "kg-groupby-dropmark" },
    };

    private DataGridCollectionView? _view;
    private ColumnCollection? _columns;
    private INotifyCollectionChanged? _descriptionsHooked;
    private Border? _dragChip;
    private GroupDescription? _dragDescription;
    private bool _dragging;
    private Point _dragOrigin;
    private int _dropIndex;

    public GroupByPanel()
    {
        _dropMark.Background = DropMarkBrush;
        Children.Add(_chips);
        Children.Add(_placeholder);
        Children.Add(_dropMark);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == ChipBackgroundProperty || change.Property == ChipBorderBrushProperty
            || change.Property == ChipBorderThicknessProperty || change.Property == ChipCornerRadiusProperty)
        {
            foreach (var chip in _chips.Children.OfType<Border>())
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

    /// <summary>The view whose group levels the chips render; set by the grid.</summary>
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

    private void OnDescriptionsChanged(object? sender, NotifyCollectionChangedEventArgs e) => RebuildChips();

    /// <summary>Whether the placeholder is showing (no grouping levels).</summary>
    public bool PlaceholderVisible => _placeholder.IsVisible;

    /// <summary>The level chips, in display order (for tests and tooling).</summary>
    internal IReadOnlyList<Border> Chips => _chips.Children.OfType<Border>().ToList();

    /// <summary>The display title for a level's field: the column's title, else the property's, else the field name.</summary>
    private string TitleOf(string propertyName)
    {
        var column = _columns is not null && !string.IsNullOrEmpty(propertyName) ? _columns[propertyName] : null;
        return column?.EffectiveTitle ?? propertyName;
    }

    /// <summary>Rebuilds the chips from the view's group descriptions.</summary>
    private void RebuildChips()
    {
        _chips.Children.Clear();

        if (_view is null)
        {
            return;
        }

        foreach (var description in _view.GroupDescriptions)
        {
            _chips.Children.Add(CreateChip(description));
        }

        _placeholder.IsVisible = _view.GroupDescriptions.Count == 0;
        InvalidateMeasure();
    }

    /// <summary>Builds one level chip: the field title and a remove button.</summary>
    private Border CreateChip(GroupDescription description)
    {
        var label = new TextBlock
        {
            Text = TitleOf(description.PropertyName),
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
            RemoveLevel(description);
            e.Handled = true;
        };

        chip.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                return;
            }

            _dragChip = chip;
            _dragDescription = description;
            _dragOrigin = e.GetPosition(this);
            e.Pointer.Capture(chip);
            e.Handled = true;
        };

        chip.PointerMoved += (_, e) =>
        {
            if (!ReferenceEquals(_dragChip, chip) || _dragDescription is null)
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
            if (!ReferenceEquals(_dragChip, chip))
            {
                return;
            }

            var description = _dragDescription;
            var wasDragging = _dragging;
            var position = e.GetPosition(this);
            EndChipDrag();

            if (!wasDragging || description is null)
            {
                // A plain click toggles the level's field sort, like a header click.
                _view?.ToggleSort(description?.PropertyName ?? string.Empty);
                return;
            }

            if (IsInside(position))
            {
                MoveLevel(description, _dropIndex);
            }
            else
            {
                RemoveLevel(description);   // dragged out of the area
            }

            e.Handled = true;
        };

        chip.PointerCaptureLost += (_, _) => EndChipDrag();

        return chip;
    }

    private void EndChipDrag()
    {
        _dragChip = null;
        _dragDescription = null;
        _dragging = false;
        _dropMark.IsVisible = false;
    }

    private bool IsInside(Point position) =>
        position.X >= 0 && position.Y >= 0 && position.X <= Bounds.Width && position.Y <= Bounds.Height;

    /// <summary>The chip boundary the pointer sits behind (first half before it, second half after it).</summary>
    private int GetDropIndex(Point position)
    {
        for (var i = 0; i < _chips.Children.Count; i++)
        {
            var chip = (Border)_chips.Children[i];
            var x = chip.Bounds.X + chip.Bounds.Width / 2;
            if (position.X < x)
            {
                return i;
            }
        }

        return _chips.Children.Count;
    }

    private void UpdateDropMark(Point position)
    {
        if (_chips.Children.Count == 0)
        {
            _dropMark.IsVisible = false;
            return;
        }

        _dropIndex = Math.Clamp(GetDropIndex(position), 0, _chips.Children.Count);
        var x = _dropIndex == 0
            ? 2
            : ((Border)_chips.Children[Math.Min(_dropIndex, _chips.Children.Count) - 1]).Bounds.Right + 2;
        _dropMark.Margin = new Thickness(x, 2, 0, 2);
        _dropMark.IsVisible = true;
    }

    /// <summary>Removes a grouping level.</summary>
    private void RemoveLevel(GroupDescription description)
    {
        var index = _view?.GroupDescriptions.IndexOf(description) ?? -1;
        if (index >= 0)
        {
            _view!.GroupDescriptions.RemoveAt(index);
        }
    }

    /// <summary>Moves a grouping level to <paramref name="index"/> in the visible order.</summary>
    private void MoveLevel(GroupDescription description, int index)
    {
        var descriptions = _view?.GroupDescriptions;
        if (descriptions is null)
        {
            return;
        }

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

    // ---- Header drag drop target ---------------------------------------------------------------

    /// <summary>
    /// The header strip asks whether its drag is over this area: the drop mark previews the
    /// insertion position and the answer tells the strip to suppress its own reorder mark.
    /// </summary>
    public bool PreviewHeaderDrop(Column column, Control source, Point pointInSource)
    {
        var position = source.TranslatePoint(pointInSource, this);
        if (position is not { } local || !IsInside(local) || _view is null || string.IsNullOrEmpty(column.FieldName))
        {
            ClearHeaderDropMark();
            return false;
        }

        UpdateDropMark(local);
        return true;
    }

    /// <summary>
    /// The header strip asks whether its drag was dropped onto this area: grouping by the
    /// column begins (or its existing level moves) at the marked boundary, and the strip skips
    /// its own reorder.
    /// </summary>
    public bool TryDropHeader(Column column, Control source, Point pointInSource)
    {
        var position = source.TranslatePoint(pointInSource, this);
        ClearHeaderDropMark();
        if (position is not { } local || !IsInside(local) || _view is null || string.IsNullOrEmpty(column.FieldName))
        {
            return false;
        }

        var descriptions = _view.GroupDescriptions;
        var dropIndex = Math.Clamp(GetDropIndex(local), 0, descriptions.Count);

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

        if (_view.GroupDescriptions.MaxLevels < 0 || descriptions.Count < _view.GroupDescriptions.MaxLevels)
        {
            descriptions.Insert(dropIndex, new GroupDescription(column.FieldName!));
        }

        return true;
    }

    /// <summary>Hides the header-drop preview mark (a drag ended elsewhere).</summary>
    public void ClearHeaderDropMark() => _dropMark.IsVisible = false;
}
