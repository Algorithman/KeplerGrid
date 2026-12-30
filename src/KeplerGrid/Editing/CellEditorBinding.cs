using System.Globalization;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Markup.Xaml;
using KeplerGrid.Controls;

namespace KeplerGrid.Editing;

/// <summary>
/// Binds an editor control's value to the cell being edited. In an editor template:
/// <c>&lt;TextBox Text="{kge:CellEditorBinding}" /&gt;</c>. The binding is two-way against the
/// cell's edit buffer — the nearest <see cref="CellContainer"/> ancestor's
/// <see cref="CellContainer.EditValue"/> — never against the data item: the value reaches the
/// item only when <c>KeplerGrid.UpdateSourceTrigger</c> prescribes, and Escape restores the
/// pre-edit value. A converter, its parameter and culture, and a string format apply between
/// the buffer and the control. The template's data context stays the item, so sibling properties
/// bind with plain <c>{Binding}</c>.
/// </summary>
public sealed class CellEditorBinding : MarkupExtension
{
    /// <summary>Converts between the buffered cell value and the editor's value.</summary>
    public IValueConverter? Converter { get; set; }

    /// <summary>A parameter passed to <see cref="Converter"/>.</summary>
    public object? ConverterParameter { get; set; }

    /// <summary>The culture passed to <see cref="Converter"/>; <see langword="null"/> uses the current culture.</summary>
    public CultureInfo? ConverterCulture { get; set; }

    /// <summary>A format string applied to the editor's value.</summary>
    public string? StringFormat { get; set; }

    public override object ProvideValue(IServiceProvider serviceProvider) => Build();

    /// <summary>The binding an editor binds its value property to.</summary>
    public BindingBase Build() => new Binding(nameof(CellContainer.EditValue))
    {
        Mode = BindingMode.TwoWay,
        RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor)
        {
            AncestorType = typeof(CellContainer),
        },
        Converter = Converter,
        ConverterParameter = ConverterParameter,
        ConverterCulture = ConverterCulture,
        StringFormat = StringFormat,
    };
}
