using System;
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using KeplerGrid.Data;
using KeplerGrid.Editing;

namespace KeplerGrid;

/// <summary>
/// One visible column of the grid. Bound to its <see cref="ItemProperty"/> by
/// <see cref="FieldName"/>; everything about the values (display text, foreign keys, converters,
/// comparers) is configured on the data-layer property, while the column owns the presentation
/// (title, width, visibility, templates), the editing surface (<see cref="CellEditor"/>,
/// <see cref="CellEditorSelector"/>, <see cref="CellEditorDisplayConditions"/>) and the
/// interaction gates (<see cref="AllowSort"/>, <see cref="ReadOnly"/>; group/filter gates join
/// with their features).
/// </summary>
public class Column : AvaloniaObject
{
    public static readonly StyledProperty<string?> FieldNameProperty =
        AvaloniaProperty.Register<Column, string?>(nameof(FieldName));

    public static readonly StyledProperty<string?> TitleProperty =
        AvaloniaProperty.Register<Column, string?>(nameof(Title));

    public static readonly StyledProperty<GridLength> WidthProperty =
        AvaloniaProperty.Register<Column, GridLength>(nameof(Width), new GridLength(1, GridUnitType.Star));

    public static readonly StyledProperty<double> MinWidthProperty =
        AvaloniaProperty.Register<Column, double>(nameof(MinWidth), defaultValue: 0);

    public static readonly StyledProperty<double> MaxWidthProperty =
        AvaloniaProperty.Register<Column, double>(nameof(MaxWidth), defaultValue: double.PositiveInfinity);

    public static readonly StyledProperty<bool> VisibleProperty =
        AvaloniaProperty.Register<Column, bool>(nameof(Visible), defaultValue: true);

    /// <summary>The direction the column's cells may span across in the flattened-tree layout (the spanning engine itself arrives with cell spanning; declaring it here is the per-column hook). Default <see cref="Data.CellSpanningDirection.None"/>.</summary>
    public static readonly StyledProperty<Data.CellSpanningDirection> CellSpanningDirectionProperty =
        AvaloniaProperty.Register<Column, Data.CellSpanningDirection>(nameof(CellSpanningDirection), Data.CellSpanningDirection.None);

    /// <summary>Whether the file exporters (CSV, Excel) include the column. Default <see langword="true"/>; a column hidden in the grid still exports — this gate is the export's own.</summary>
    public static readonly StyledProperty<bool> ExportableProperty =
        AvaloniaProperty.Register<Column, bool>(nameof(Exportable), defaultValue: true);

    public static readonly StyledProperty<IDataTemplate?> CellTemplateProperty =
        AvaloniaProperty.Register<Column, IDataTemplate?>(nameof(CellTemplate));

    /// <summary>The column-level read-only gate: cells of this column never edit. The item property's own read-only-ness applies on top.</summary>
    public static readonly StyledProperty<bool> ReadOnlyProperty =
        AvaloniaProperty.Register<Column, bool>(nameof(ReadOnly));

    /// <summary>Whether the column's <see cref="ReadOnly"/> gate is lifted on the insertion row, so new items can fill it while existing rows cannot edit it.</summary>
    public static readonly StyledProperty<bool> OverrideReadOnlyForInsertionProperty =
        AvaloniaProperty.Register<Column, bool>(nameof(OverrideReadOnlyForInsertion));

    /// <summary>The editor the column's cells edit with: a template plus the inputs that activate it. <see langword="null"/> falls back to the default editor for the property's data type.</summary>
    public static readonly StyledProperty<CellEditor?> CellEditorProperty =
        AvaloniaProperty.Register<Column, CellEditor?>(nameof(CellEditor));

    /// <summary>Chooses an editor per cell for this column before <see cref="CellEditor"/> and the default editor.</summary>
    public static readonly StyledProperty<ICellEditorSelector?> CellEditorSelectorProperty =
        AvaloniaProperty.Register<Column, ICellEditorSelector?>(nameof(CellEditorSelector));

    /// <summary>When this column's cells show their editor without editing; <see langword="null"/> follows the grid's default.</summary>
    public static readonly StyledProperty<CellEditorDisplayConditions?> CellEditorDisplayConditionsProperty =
        AvaloniaProperty.Register<Column, CellEditorDisplayConditions?>(nameof(CellEditorDisplayConditions));

    public static readonly StyledProperty<TextAlignment> TextAlignmentProperty =
        AvaloniaProperty.Register<Column, TextAlignment>(nameof(TextAlignment));

    public static readonly StyledProperty<TextTrimming> TextTrimmingProperty =
        AvaloniaProperty.Register<Column, TextTrimming>(nameof(TextTrimming));

    public static readonly StyledProperty<TextWrapping> TextWrappingProperty =
        AvaloniaProperty.Register<Column, TextWrapping>(nameof(TextWrapping));

    public static readonly StyledProperty<string?> TooltipProperty =
        AvaloniaProperty.Register<Column, string?>(nameof(Tooltip));

    public static readonly StyledProperty<bool> AllowSortProperty =
        AvaloniaProperty.Register<Column, bool>(nameof(AllowSort), defaultValue: true);

    public static readonly StyledProperty<bool> AllowFilterProperty =
        AvaloniaProperty.Register<Column, bool>(nameof(AllowFilter), defaultValue: true);

    /// <summary>Whether the column chooser lists this column. A hidden-from-chooser column keeps its slot and visibility untouched.</summary>
    public static readonly StyledProperty<bool> ShowInColumnChooserProperty =
        AvaloniaProperty.Register<Column, bool>(nameof(ShowInColumnChooser), defaultValue: true);

    public static readonly StyledProperty<IDataTemplate?> FilterEditorTemplateProperty =
        AvaloniaProperty.Register<Column, IDataTemplate?>(nameof(FilterEditorTemplate));

    public static readonly StyledProperty<IDataTemplate?> AutoFilterItemTemplateProperty =
        AvaloniaProperty.Register<Column, IDataTemplate?>(nameof(AutoFilterItemTemplate));

    public static readonly StyledProperty<int> SortingLevelProperty =
        AvaloniaProperty.Register<Column, int>(nameof(SortingLevel), defaultValue: -1);

    /// <summary>The name of the item property this column shows. Case-insensitive.</summary>
    public string? FieldName
    {
        get => GetValue(FieldNameProperty);
        set => SetValue(FieldNameProperty, value);
    }

    /// <summary>The header text. <see langword="null"/> falls back to the item property's title, then the field name.</summary>
    public string? Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    /// <summary>The column width: pixels or star. Default is 1*.</summary>
    public GridLength Width
    {
        get => GetValue(WidthProperty);
        set => SetValue(WidthProperty, value);
    }

    public double MinWidth
    {
        get => GetValue(MinWidthProperty);
        set => SetValue(MinWidthProperty, value);
    }

    public double MaxWidth
    {
        get => GetValue(MaxWidthProperty);
        set => SetValue(MaxWidthProperty, value);
    }

    /// <summary>Whether the column participates in the layout. Hidden columns keep their position.</summary>
    public bool Visible
    {
        get => GetValue(VisibleProperty);
        set => SetValue(VisibleProperty, value);
    }

    /// <summary>Whether the file exporters (CSV, Excel) include the column. Default <see langword="true"/>.</summary>
    public bool Exportable
    {
        get => GetValue(ExportableProperty);
        set => SetValue(ExportableProperty, value);
    }

    /// <summary>The direction the column's cells may span across in the flattened-tree layout (declared now; the spanning engine arrives with cell spanning).</summary>
    public Data.CellSpanningDirection CellSpanningDirection
    {
        get => GetValue(CellSpanningDirectionProperty);
        set => SetValue(CellSpanningDirectionProperty, value);
    }

    /// <summary>
    /// The template cells of this column use to render their value; the template receives the
    /// cell content (the display value — see <see cref="ItemProperty.GetDisplayText"/> semantics)
    /// as its data context. Without a template, the default text template is used, honoring the
    /// text presentation properties below.
    /// </summary>
    public IDataTemplate? CellTemplate
    {
        get => GetValue(CellTemplateProperty);
        set => SetValue(CellTemplateProperty, value);
    }

    /// <summary>
    /// Whether the column's cells are read-only. One layer of the read-only decision — the grid's
    /// <c>ReadOnly</c>, the item property's own read-only-ness and the row's read-only path apply
    /// on top; a column with no editor is read-only regardless.
    /// </summary>
    public bool ReadOnly
    {
        get => GetValue(ReadOnlyProperty);
        set => SetValue(ReadOnlyProperty, value);
    }

    /// <summary>
    /// Whether this column's <see cref="ReadOnly"/> gate is lifted on the insertion row: a new
    /// item can fill the column while existing rows cannot edit it. The grid's own
    /// <c>ReadOnly</c>, the row read-only path and the item property's settability still apply.
    /// </summary>
    public bool OverrideReadOnlyForInsertion
    {
        get => GetValue(OverrideReadOnlyForInsertionProperty);
        set => SetValue(OverrideReadOnlyForInsertionProperty, value);
    }

    /// <summary>
    /// The editor the column's cells edit with. A column selector's answer wins over it; without
    /// either, the grid's selector, then the default editor for the property's data type apply —
    /// a property with no default editor (and no converter from string) is read-only.
    /// </summary>
    public CellEditor? CellEditor
    {
        get => GetValue(CellEditorProperty);
        set => SetValue(CellEditorProperty, value);
    }

    /// <summary>Asks per cell which editor to use; an answer of <see langword="null"/> falls through to <see cref="CellEditor"/> and the defaults.</summary>
    public ICellEditorSelector? CellEditorSelector
    {
        get => GetValue(CellEditorSelectorProperty);
        set => SetValue(CellEditorSelectorProperty, value);
    }

    /// <summary>When this column's cells show their editor without editing; <see langword="null"/> follows the grid's <c>CellEditorDisplayConditions</c>.</summary>
    public CellEditorDisplayConditions? CellEditorDisplayConditions
    {
        get => GetValue(CellEditorDisplayConditionsProperty);
        set => SetValue(CellEditorDisplayConditionsProperty, value);
    }

    /// <summary>The alignment of the default cell text.</summary>
    public TextAlignment TextAlignment
    {
        get => GetValue(TextAlignmentProperty);
        set => SetValue(TextAlignmentProperty, value);
    }

    /// <summary>The trimming applied to overflowing default cell text.</summary>
    public TextTrimming TextTrimming
    {
        get => GetValue(TextTrimmingProperty);
        set => SetValue(TextTrimmingProperty, value);
    }

    /// <summary>The wrapping applied to overflowing default cell text.</summary>
    public TextWrapping TextWrapping
    {
        get => GetValue(TextWrappingProperty);
        set => SetValue(TextWrappingProperty, value);
    }

    /// <summary>The header tooltip.</summary>
    public string? Tooltip
    {
        get => GetValue(TooltipProperty);
        set => SetValue(TooltipProperty, value);
    }

    /// <summary>
    /// The template the auto-filter dropdown builds each value row's content from. The content
    /// is the text the user sees — the display-text projection (a foreign key's display value),
    /// so templates style the visible text. Without a template the text is shown as is.
    /// </summary>
    public IDataTemplate? AutoFilterItemTemplate
    {
        get => GetValue(AutoFilterItemTemplateProperty);
        set => SetValue(AutoFilterItemTemplateProperty, value);
    }

    /// <summary>Whether header clicks may sort by this column. The item property's own <see cref="ItemProperty.AllowSort"/> gate applies on top.</summary>
    public bool AllowSort
    {
        get => GetValue(AllowSortProperty);
        set => SetValue(AllowSortProperty, value);
    }

    /// <summary>Whether the filter row offers an editor for this column. The item property's own <see cref="ItemProperty.AllowAutoFilter"/> gate applies on top.</summary>
    public bool AllowFilter
    {
        get => GetValue(AllowFilterProperty);
        set => SetValue(AllowFilterProperty, value);
    }

    /// <summary>Whether the column chooser lists this column. Default <see langword="true"/>.</summary>
    public bool ShowInColumnChooser
    {
        get => GetValue(ShowInColumnChooserProperty);
        set => SetValue(ShowInColumnChooserProperty, value);
    }

    /// <summary>
    /// The template the filter row builds this column's editor from. The template's data
    /// context is the <see cref="Controls.FilterCell"/>, so an editor binds to its
    /// <see cref="Controls.FilterCell.Text"/> two-way; without a template the default text box
    /// bound to the same property is used.
    /// </summary>
    public IDataTemplate? FilterEditorTemplate
    {
        get => GetValue(FilterEditorTemplateProperty);
        set => SetValue(FilterEditorTemplateProperty, value);
    }

    /// <summary>The column's validation rules, consulted after the grid's for every cell of the column.</summary>
    public IList<Validation.CellValidationRule> CellValidationRules { get; } = new List<Validation.CellValidationRule>();

    /// <summary>
    /// The column's sort level in the view's multi-sort (0 = primary), mirrored from the view
    /// whenever its sort changes; -1 while unsorted. Headers render the level as a 1-based
    /// order number next to the direction glyph. Managed by the grid — assignment is internal.
    /// </summary>
    public int SortingLevel
    {
        get => GetValue(SortingLevelProperty);
        internal set => SetValue(SortingLevelProperty, value);
    }

    /// <summary>
    /// The item property this column resolves to, assigned by the grid. <see langword="null"/>
    /// while unbound or when <see cref="FieldName"/> matches nothing — see <see cref="HasFieldError"/>.
    /// </summary>
    public ItemProperty? ItemProperty { get; internal set; }

    private IDataTemplate? _defaultCellTemplate;

    /// <summary>
    /// The template cells render their content with: the column's <see cref="CellTemplate"/>, or
    /// the default text template honoring the text presentation properties. The default is
    /// rebuilt lazily whenever a presentation property changes; the presenter refreshes the
    /// realized cells when it does.
    /// </summary>
    internal IDataTemplate EffectiveCellTemplate =>
        CellTemplate ?? (_defaultCellTemplate ??= CreateDefaultCellTemplate());

    private IDataTemplate CreateDefaultCellTemplate() =>
        new FuncDataTemplate<object>((value, _) => new Controls.CellTextBlock
        {
            Text = value?.ToString(),
            TextAlignment = TextAlignment,
            TextTrimming = TextTrimming,
            TextWrapping = TextWrapping,
            VerticalAlignment = VerticalAlignment.Center,
        });

    private IDataTemplate? _defaultFilterTemplate;

    /// <summary>
    /// The template the filter row builds this column's editor with: the
    /// <see cref="FilterEditorTemplate"/>, or the default text box bound two-way to the filter
    /// cell's <see cref="Controls.FilterCell.Text"/>.
    /// </summary>
    internal IDataTemplate EffectiveFilterTemplate =>
        FilterEditorTemplate ?? (_defaultFilterTemplate ??= CreateDefaultFilterTemplate());

    private IDataTemplate CreateDefaultFilterTemplate() =>
        new FuncDataTemplate<Controls.FilterCell>((cell, _) =>
        {
            var box = new TextBox
            {
                VerticalAlignment = VerticalAlignment.Stretch,
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            box.Bind(TextBox.TextProperty, new Binding(nameof(Controls.FilterCell.Text))
            {
                Source = cell,
                Mode = BindingMode.TwoWay,
            });
            return box;
        });

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == TextAlignmentProperty
            || change.Property == TextTrimmingProperty
            || change.Property == TextWrappingProperty)
        {
            _defaultCellTemplate = null;
        }
    }

    /// <summary>The column collection this column currently belongs to, if any. Managed by the collection.</summary>
    internal ColumnCollection? Owner { get; set; }

    /// <summary>
    /// A fresh column carrying this column's presentation (field name, title, width, visibility,
    /// templates, editing surface, gates) for a nested detail grid — a column instance lives in
    /// exactly one <see cref="ColumnCollection"/>, so each grid needs its own instances. The
    /// item property is NOT copied: the nested grid resolves it against its own view.
    /// </summary>
    internal Column CloneForDetail()
    {
        var clone = new Column
        {
            FieldName = FieldName,
            Title = Title,
            Width = Width,
            MinWidth = MinWidth,
            MaxWidth = MaxWidth,
            Visible = Visible,
            Exportable = Exportable,
            CellTemplate = CellTemplate,
            ReadOnly = ReadOnly,
            OverrideReadOnlyForInsertion = OverrideReadOnlyForInsertion,
            CellEditor = CellEditor,
            CellEditorSelector = CellEditorSelector,
            CellEditorDisplayConditions = CellEditorDisplayConditions,
            TextAlignment = TextAlignment,
            TextTrimming = TextTrimming,
            TextWrapping = TextWrapping,
            Tooltip = Tooltip,
            AllowSort = AllowSort,
            AllowFilter = AllowFilter,
            FilterEditorTemplate = FilterEditorTemplate,
            AutoFilterItemTemplate = AutoFilterItemTemplate,
            ShowInColumnChooser = ShowInColumnChooser,
        };
        return clone;
    }

    /// <summary>
    /// The column's display position among the grid's columns (0-based). Hidden columns keep
    /// their position. Assigning moves the column within its collection; the value is clamped
    /// to the collection's bounds.
    /// </summary>
    public int VisiblePosition
    {
        get => Owner?.IndexOf(this) ?? -1;
        set
        {
            if (Owner is null)
            {
                throw new InvalidOperationException("The column is not attached to a grid's column collection.");
            }

            var index = Math.Clamp(value, 0, Owner.Count - 1);
            var current = Owner.IndexOf(this);
            if (index != current)
            {
                Owner.Move(current, index);
            }
        }
    }

    /// <summary>The header text this column displays.</summary>
    public string? EffectiveTitle => Title ?? ItemProperty?.Title ?? FieldName;

    /// <summary>
    /// Whether the column offers auto-filtering (the header dropdown and a filter-row editor):
    /// its own <see cref="AllowFilter"/> gate, the property's <see cref="ItemProperty.AllowAutoFilter"/>
    /// gate, and a known field name with a backing property.
    /// </summary>
    internal bool IsAutoFilterable(DataGridCollectionView? view)
    {
        if (!AllowFilter || string.IsNullOrEmpty(FieldName))
        {
            return false;
        }

        var property = view?.ItemProperties[FieldName];
        return property is not null && property.AllowAutoFilter;
    }

    /// <summary><see langword="true"/> when a field name was set but no matching item property exists.</summary>
    public bool HasFieldError => !string.IsNullOrEmpty(FieldName) && ItemProperty is null;
}

/// <summary>The grid's columns, in display order, with case-insensitive field-name lookup.</summary>
public sealed class ColumnCollection : ObservableCollection<Column>
{
    /// <summary>Looks a column up by field name. Returns <see langword="null"/> when absent.</summary>
    public Column? this[string fieldName] =>
        this.FirstOrDefault(c => string.Equals(c.FieldName, fieldName, StringComparison.OrdinalIgnoreCase));

    /// <summary>Tries to look a column up by field name.</summary>
    public bool TryGetValue(string fieldName, [NotNullWhen(true)] out Column? column)
    {
        column = this[fieldName];
        return column is not null;
    }

    protected override void InsertItem(int index, Column item)
    {
        ArgumentNullException.ThrowIfNull(item);

        if (!string.IsNullOrEmpty(item.FieldName) && this[item.FieldName] is not null)
        {
            throw new InvalidOperationException($"A column for '{item.FieldName}' is already in the collection.");
        }

        item.Owner = this;
        base.InsertItem(index, item);
    }

    protected override void RemoveItem(int index)
    {
        this[index].Owner = null;
        base.RemoveItem(index);
    }

    protected override void SetItem(int index, Column item)
    {
        ArgumentNullException.ThrowIfNull(item);

        this[index].Owner = null;
        item.Owner = this;
        base.SetItem(index, item);
    }

    protected override void ClearItems()
    {
        foreach (var column in this)
        {
            column.Owner = null;
        }

        base.ClearItems();
    }
}
