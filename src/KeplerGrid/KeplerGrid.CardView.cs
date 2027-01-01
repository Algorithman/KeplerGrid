using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls.Templates;
using KeplerGrid.Controls;

namespace KeplerGrid;

/// <summary>The rows-surface presentation: the classic table, or record-per-card layouts.</summary>
public enum CardViewMode
{
    /// <summary>The table: one row per record, column headers above. Default.</summary>
    Off,
    /// <summary>Cards: each record renders as a fixed-width card whose fields (label + value) stack vertically. Cards wrap and flow.</summary>
    Card,
    /// <summary>Compact cards: like <see cref="Card"/> with a smaller default size and per-card resize grips (each card's size persists per item for the session).</summary>
    CompactCard,
}

/// <summary>
/// The card-view surface: <see cref="CardView"/> switches the rows surface from the table to
/// record-per-card layouts. A card carries a title (the item's string, or
/// <see cref="CardTitleTemplate"/>) and one field per visible column (label + value), stacked
/// vertically; cards flow left-to-right and wrap. The table-only surfaces (headers, filter row,
/// column manager, stat row) hide while a card mode is on — sorting, filtering and stats stay
/// available programmatically or from the group-by area. Cells, selection, currency and editing
/// are the table's own machinery: a card maps one-to-one onto its walk row, a field onto its
/// column.
/// </summary>
public partial class KeplerGrid
{
    public static readonly StyledProperty<CardViewMode> CardViewProperty =
        AvaloniaProperty.Register<KeplerGrid, CardViewMode>(nameof(CardView));

    public static readonly StyledProperty<double> CardWidthProperty =
        AvaloniaProperty.Register<KeplerGrid, double>(nameof(CardWidth), defaultValue: 220);

    /// <summary>The height of one card field row (label + value). Default 22.</summary>
    public static readonly StyledProperty<double> CardFieldHeightProperty =
        AvaloniaProperty.Register<KeplerGrid, double>(nameof(CardFieldHeight), defaultValue: 22);

    /// <summary>The height of the card's title band. Default 26.</summary>
    public static readonly StyledProperty<double> CardTitleHeightProperty =
        AvaloniaProperty.Register<KeplerGrid, double>(nameof(CardTitleHeight), defaultValue: 26);

    /// <summary>The width of a field's label column. Default 80.</summary>
    public static readonly StyledProperty<double> CardLabelWidthProperty =
        AvaloniaProperty.Register<KeplerGrid, double>(nameof(CardLabelWidth), defaultValue: 80);

    /// <summary>Whether fields whose value is empty drop out of the card. Cards keep their uniform height — empty fields leave blank space, not shorter cards.</summary>
    public static readonly StyledProperty<bool> CardHideEmptyCellsProperty =
        AvaloniaProperty.Register<KeplerGrid, bool>(nameof(CardHideEmptyCells));

    /// <summary>The template the card title renders with (data context: the row's item). Without it the title is the item's string.</summary>
    public static readonly StyledProperty<IDataTemplate?> CardTitleTemplateProperty =
        AvaloniaProperty.Register<KeplerGrid, IDataTemplate?>(nameof(CardTitleTemplate));

    /// <summary>The rows-surface presentation. Default <see cref="CardViewMode.Off"/> (the table).</summary>
    public CardViewMode CardView
    {
        get => GetValue(CardViewProperty);
        set => SetValue(CardViewProperty, value);
    }

    /// <summary>The width of a card in the card modes. Default 220.</summary>
    public double CardWidth
    {
        get => GetValue(CardWidthProperty);
        set => SetValue(CardWidthProperty, value);
    }

    public double CardFieldHeight
    {
        get => GetValue(CardFieldHeightProperty);
        set => SetValue(CardFieldHeightProperty, value);
    }

    public double CardTitleHeight
    {
        get => GetValue(CardTitleHeightProperty);
        set => SetValue(CardTitleHeightProperty, value);
    }

    public double CardLabelWidth
    {
        get => GetValue(CardLabelWidthProperty);
        set => SetValue(CardLabelWidthProperty, value);
    }

    public bool CardHideEmptyCells
    {
        get => GetValue(CardHideEmptyCellsProperty);
        set => SetValue(CardHideEmptyCellsProperty, value);
    }

    public IDataTemplate? CardTitleTemplate
    {
        get => GetValue(CardTitleTemplateProperty);
        set => SetValue(CardTitleTemplateProperty, value);
    }

    /// <summary>The per-item card sizes set through compact-card resize grips; keyed by item reference, session-scoped.</summary>
    private readonly Dictionary<object, Controls.RowsPresenter.CardSize> _cardSizes = new(System.Collections.Generic.ReferenceEqualityComparer.Instance);

    private int _cardSizeVersion;

    /// <summary>The minimum card size a resize grip can reach.</summary>
    internal static readonly Controls.RowsPresenter.CardSize CardMinSize = new(80, 40);

    private void OnCardResized(object item, double width, double height)
    {
        _cardSizes[item] = new Controls.RowsPresenter.CardSize(
            Math.Clamp(width, CardMinSize.Width, double.PositiveInfinity),
            Math.Clamp(height, CardMinSize.Height, double.PositiveInfinity));
        _cardSizeVersion++;
        _rowsPresenter?.InvalidateCardGeometry();
    }

    /// <summary>The table-only surfaces follow the card mode: headers, filter row, column manager and stat row show only over the table.</summary>
    private void UpdateSurfaceVisibilities()
    {
        var tableMode = CardView == CardViewMode.Off;
        if (_headersPresenter is not null)
        {
            _headersPresenter.IsVisible = tableMode;
        }

        if (_filterRow is not null)
        {
            _filterRow.IsVisible = tableMode && ShowFilterRow;
        }

        if (_columnManager is not null)
        {
            _columnManager.IsVisible = tableMode && ShowColumnManager;
        }

        if (_statRow is not null)
        {
            UpdateStatRowVisibility();
        }
    }
}
