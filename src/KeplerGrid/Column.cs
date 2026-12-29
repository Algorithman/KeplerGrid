using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using KeplerGrid.Data;

namespace KeplerGrid;

/// <summary>
/// One visible column of the grid. Bound to its <see cref="ItemProperty"/> by
/// <see cref="FieldName"/>; everything about the values (display text, foreign keys, converters,
/// comparers, read-only-ness) is configured on the data-layer property, while the column owns the
/// presentation (title, width, visibility, templates — the latter from M9 part 3 onward).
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

    public static readonly StyledProperty<IDataTemplate?> CellTemplateProperty =
        AvaloniaProperty.Register<Column, IDataTemplate?>(nameof(CellTemplate));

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

    /// <summary>
    /// The template cells of this column use to render their value; the template receives the
    /// cell content (the display value — see <see cref="ItemProperty.GetDisplayText"/> semantics)
    /// as its data context. Without a template, the content's text is shown.
    /// </summary>
    public IDataTemplate? CellTemplate
    {
        get => GetValue(CellTemplateProperty);
        set => SetValue(CellTemplateProperty, value);
    }

    /// <summary>
    /// The item property this column resolves to, assigned by the grid. <see langword="null"/>
    /// while unbound or when <see cref="FieldName"/> matches nothing — see <see cref="HasFieldError"/>.
    /// </summary>
    public ItemProperty? ItemProperty { get; internal set; }

    /// <summary>The header text this column displays.</summary>
    public string? EffectiveTitle => Title ?? ItemProperty?.Title ?? FieldName;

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

        base.InsertItem(index, item);
    }
}
