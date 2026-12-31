using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Templates;
using Avalonia.Media;
using Avalonia.Styling;
using KeplerGrid;
using KeplerGrid.Data;

namespace KeplerGrid.Controls;

/// <summary>
/// One recycled cell: shows the row item's value for its column. The content is the value the
/// user sees — the display-text projection or the foreign-key display value when configured,
/// the raw field value otherwise — and <see cref="Column.CellTemplate"/> renders it. Without a
/// template the value's text is shown. Cells are pooled per column
/// (<see cref="CellPools"/>) and rebound by <see cref="UpdateContent"/>; never
/// assume an instance keeps the item it was created for.
/// <para>
/// While a cell is edited (or its editor is displayed, see <c>CellEditorDisplayConditions</c>)
/// the cell shows its editor instead: <see cref="EditorTemplate"/> with the row's item as data
/// context, reaching the value through <see cref="EditValue"/>. <see cref="ApplyPresentation"/>
/// is the only writer of <see cref="Content"/> and <see cref="ContentTemplate"/>.
/// </para>
/// </summary>
public class CellContainer : ContentPresenter
{
    /// <summary>The selected-cell backdrop (cell unit), painted under the content. Themeable.</summary>
    public static readonly StyledProperty<IBrush?> SelectedBackgroundProperty =
        AvaloniaProperty.Register<CellContainer, IBrush?>(nameof(SelectedBackground), defaultValue: new SolidColorBrush(Color.FromArgb(0x3D, 0x00, 0x6C, 0xE0)));

    /// <summary>The current-cell frame; <see langword="null"/> for none.</summary>
    public static readonly StyledProperty<IBrush?> CurrentBorderBrushProperty =
        AvaloniaProperty.Register<CellContainer, IBrush?>(nameof(CurrentBorderBrush), defaultValue: new SolidColorBrush(Color.FromArgb(0xFF, 0x00, 0x6C, 0xE0)));

    /// <summary>The frame a validation error paints; the theme feeds it. Errors frame over the current marker.</summary>
    public static readonly StyledProperty<IBrush?> ValidationErrorBrushProperty =
        AvaloniaProperty.Register<CellContainer, IBrush?>(nameof(ValidationErrorBrush), defaultValue: new SolidColorBrush(Color.FromArgb(0xFF, 0xD3, 0x2F, 0x2F)));

    /// <summary>The search-match backdrop; the theme feeds it.</summary>
    public static readonly StyledProperty<IBrush?> MatchBackgroundProperty =
        AvaloniaProperty.Register<CellContainer, IBrush?>(nameof(MatchBackground), defaultValue: new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xD5, 0x4F)));

    /// <summary>The stronger backdrop of the match the search currently points at.</summary>
    public static readonly StyledProperty<IBrush?> CurrentMatchBackgroundProperty =
        AvaloniaProperty.Register<CellContainer, IBrush?>(nameof(CurrentMatchBackground), defaultValue: new SolidColorBrush(Color.FromArgb(0x99, 0xFF, 0xD5, 0x4F)));

    /// <summary>Whether the cell's value contains the active search text. Drives the <c>:match</c> pseudo-class; the grid drives it.</summary>
    public static readonly StyledProperty<bool> IsMatchProperty =
        AvaloniaProperty.Register<CellContainer, bool>(nameof(IsMatch));

    /// <summary>Whether this cell is the match the search currently points at. Drives the <c>:current-match</c> pseudo-class.</summary>
    public static readonly StyledProperty<bool> IsCurrentMatchProperty =
        AvaloniaProperty.Register<CellContainer, bool>(nameof(IsCurrentMatch));

    /// <summary>Whether the cell shows a validation error. Drives the <c>:error</c> pseudo-class; the grid drives it.</summary>
    public static readonly StyledProperty<bool> HasValidationErrorProperty =
        AvaloniaProperty.Register<CellContainer, bool>(nameof(HasValidationError));

    /// <summary>Whether the cell's validation error blocks its row's commit (a rule error), or only styles it (a data-object error).</summary>
    public static readonly StyledProperty<bool> IsValidationErrorRestrictiveProperty =
        AvaloniaProperty.Register<CellContainer, bool>(nameof(IsValidationErrorRestrictive));

    /// <summary>The validation error the grid stamped on the cell, or <see langword="null"/>.</summary>
    public static readonly StyledProperty<Validation.CellValidationError?> ValidationErrorProperty =
        AvaloniaProperty.Register<CellContainer, Validation.CellValidationError?>(nameof(ValidationError));

    /// <summary>The style the grid applies to invalid cells, inherited from the grid.</summary>
    public static readonly StyledProperty<Style?> CellErrorStyleProperty =
        KeplerGrid.CellErrorStyleProperty.AddOwner<CellContainer>();

    /// <summary>
    /// The cell's edit buffer: what its editor shows and writes through <see cref="Editing.CellEditorBinding"/>.
    /// Seeded from the item when an edit begins, written by the editor while it edits, and pushed
    /// into the item by the grid at the moment its <c>UpdateSourceTrigger</c> prescribes. The grid
    /// owns the staged values; this property is the editor's window onto them.
    /// </summary>
    public static readonly StyledProperty<object?> EditValueProperty =
        AvaloniaProperty.Register<CellContainer, object?>(nameof(EditValue));

    /// <summary>Whether the cell is being edited: the editor is shown and owns the cell's input. Drives the <c>:editing</c> pseudo-class.</summary>
    public static readonly StyledProperty<bool> IsEditingProperty =
        AvaloniaProperty.Register<CellContainer, bool>(nameof(IsEditing));

    /// <summary>
    /// Whether the editor is displayed without the cell editing (a display condition matched).
    /// Drives the <c>:editor-displayed</c> pseudo-class.
    /// </summary>
    public static readonly StyledProperty<bool> IsEditorDisplayedProperty =
        AvaloniaProperty.Register<CellContainer, bool>(nameof(IsEditorDisplayed));

    /// <summary>Whether the cell can be edited at all; a theme may dim it. Drives the <c>:readonly</c> pseudo-class.</summary>
    public static readonly StyledProperty<bool> IsReadOnlyProperty =
        AvaloniaProperty.Register<CellContainer, bool>(nameof(IsReadOnly));

    static CellContainer()
    {
        // Hit-testable but invisible: cell presses (selection) must land on the cell. The
        // selection backdrop and current frame are applied from the themeable brushes above,
        // and cleared (never assigned null) so styles on Background stay in effect.
        BackgroundProperty.OverrideDefaultValue<CellContainer>(Brushes.Transparent);
    }

    /// <summary>The column this cell currently displays; <see langword="null"/> while pooled.</summary>
    public Column? Column { get; internal set; }

    /// <summary>The row's item this cell currently displays; <see langword="null"/> while pooled. The editor template's data context.</summary>
    public object? Item { get; internal set; }

    /// <summary>
    /// The editor template the grid resolved for this cell's column, or <see langword="null"/>
    /// when the column has no editor. Managed by the grid together with the editing flags.
    /// </summary>
    internal IDataTemplate? EditorTemplate
    {
        get => _editorTemplate;
        set
        {
            _editorTemplate = value;
            if (IsEditing || IsEditorDisplayed)
            {
                ApplyPresentation();
            }
        }
    }

    private IDataTemplate? _editorTemplate;

    /// <summary>Set while <see cref="ApplyPresentation"/> writes <see cref="EditValue"/> so the write is not mistaken for the user's.</summary>
    private bool _presenting;

    /// <summary>
    /// Raised when the editor wrote <see cref="EditValue"/> while the cell edits or displays its
    /// editor — the grid stages the value (and, for a merely displayed editor, begins the edit).
    /// Presentation writes do not raise it.
    /// </summary>
    internal event EventHandler? EditValueChanged;

    /// <summary>The cell's position and width in its region's coordinates. Managed by the row.</summary>
    internal double RegionX { get; set; }

    internal double RegionWidth { get; set; }

    /// <summary>The selected-cell backdrop.</summary>
    public IBrush? SelectedBackground
    {
        get => GetValue(SelectedBackgroundProperty);
        set => SetValue(SelectedBackgroundProperty, value);
    }

    /// <summary>The current-cell frame brush; <see langword="null"/> for none.</summary>
    public IBrush? CurrentBorderBrush
    {
        get => GetValue(CurrentBorderBrushProperty);
        set => SetValue(CurrentBorderBrushProperty, value);
    }

    /// <summary>The frame a validation error paints.</summary>
    public IBrush? ValidationErrorBrush
    {
        get => GetValue(ValidationErrorBrushProperty);
        set => SetValue(ValidationErrorBrushProperty, value);
    }

    /// <summary>The search-match backdrop.</summary>
    public IBrush? MatchBackground
    {
        get => GetValue(MatchBackgroundProperty);
        set => SetValue(MatchBackgroundProperty, value);
    }

    /// <summary>The current match's backdrop.</summary>
    public IBrush? CurrentMatchBackground
    {
        get => GetValue(CurrentMatchBackgroundProperty);
        set => SetValue(CurrentMatchBackgroundProperty, value);
    }

    /// <summary>Whether the cell matches the active search. The grid drives it; a theme styles <c>:match</c>.</summary>
    public bool IsMatch
    {
        get => GetValue(IsMatchProperty);
        set => SetValue(IsMatchProperty, value);
    }

    /// <summary>Whether the cell is the search's current match. The grid drives it.</summary>
    public bool IsCurrentMatch
    {
        get => GetValue(IsCurrentMatchProperty);
        set => SetValue(IsCurrentMatchProperty, value);
    }

    /// <summary>Whether the cell shows a validation error. The grid drives it; a theme styles <c>:error</c>.</summary>
    public bool HasValidationError
    {
        get => GetValue(HasValidationErrorProperty);
        set => SetValue(HasValidationErrorProperty, value);
    }

    /// <summary>Whether the cell's error blocks its row's commit. The grid drives it.</summary>
    public bool IsValidationErrorRestrictive
    {
        get => GetValue(IsValidationErrorRestrictiveProperty);
        set => SetValue(IsValidationErrorRestrictiveProperty, value);
    }

    /// <summary>The cell's validation error, or <see langword="null"/>. The grid drives it.</summary>
    public Validation.CellValidationError? ValidationError
    {
        get => GetValue(ValidationErrorProperty);
        set => SetValue(ValidationErrorProperty, value);
    }

    /// <summary>The style invalid cells carry; inherited from the grid.</summary>
    public Style? CellErrorStyle
    {
        get => GetValue(CellErrorStyleProperty);
        set => SetValue(CellErrorStyleProperty, value);
    }

    /// <summary>The error style this container added to <see cref="Styles"/> — removed again when the error or the style goes.</summary>
    private Style? _appliedErrorStyle;

    /// <summary>The cell's edit buffer — see <see cref="EditValueProperty"/>.</summary>
    public object? EditValue
    {
        get => GetValue(EditValueProperty);
        set => SetValue(EditValueProperty, value);
    }

    /// <summary>Whether the cell is being edited. The grid drives it; a theme styles <c>:editing</c>.</summary>
    public bool IsEditing
    {
        get => GetValue(IsEditingProperty);
        set => SetValue(IsEditingProperty, value);
    }

    /// <summary>Whether the editor is displayed without the cell editing. The grid drives it.</summary>
    public bool IsEditorDisplayed
    {
        get => GetValue(IsEditorDisplayedProperty);
        set => SetValue(IsEditorDisplayedProperty, value);
    }

    /// <summary>Whether the cell can be edited. The grid drives it; a theme styles <c>:readonly</c>.</summary>
    public bool IsReadOnly
    {
        get => GetValue(IsReadOnlyProperty);
        set => SetValue(IsReadOnlyProperty, value);
    }

    /// <summary>Whether the cell is part of the grid's selection (cell unit); the presenter drives it.</summary>
    public bool IsSelected
    {
        get;
        internal set
        {
            if (field == value)
            {
                return;
            }

            field = value;
            UpdateChrome();
        }
    }

    /// <summary>Whether the cell is the grid's current cell; drawn as a one-pixel frame.</summary>
    public bool IsCurrent
    {
        get;
        internal set
        {
            if (field == value)
            {
                return;
            }

            field = value;
            UpdateChrome();
        }
    }

    /// <summary>
    /// Applies the selection backdrop and the frame — the current search match frames over a
    /// validation error, which frames over the current marker — from the themeable brushes;
    /// clears them otherwise. A search match paints its backdrop under a selection.
    /// </summary>
    private void UpdateChrome()
    {
        if (IsCurrentMatch && CurrentMatchBackground is { } currentMatch)
        {
            Background = currentMatch;
        }
        else if (IsSelected && SelectedBackground is { } selected)
        {
            Background = selected;
        }
        else if (IsMatch && MatchBackground is { } match)
        {
            Background = match;
        }
        else
        {
            ClearValue(BackgroundProperty);
        }

        if (HasValidationError && ValidationErrorBrush is { } error)
        {
            BorderBrush = error;
            BorderThickness = new Thickness(1);
        }
        else if (IsCurrent && CurrentBorderBrush is { } frame)
        {
            BorderBrush = frame;
            BorderThickness = new Thickness(1);
        }
        else
        {
            ClearValue(BorderBrushProperty);
            ClearValue(BorderThicknessProperty);
        }
    }

    /// <summary>The inherited error style follows the error: carried while the cell shows one, gone when it clears or the style is unset.</summary>
    private void UpdateErrorStyle()
    {
        if (HasValidationError && CellErrorStyle is { } style)
        {
            if (ReferenceEquals(_appliedErrorStyle, style))
            {
                return;
            }

            if (_appliedErrorStyle is not null)
            {
                Styles.Remove(_appliedErrorStyle);
            }

            _appliedErrorStyle = style;
            Styles.Add(style);
        }
        else if (_appliedErrorStyle is not null)
        {
            Styles.Remove(_appliedErrorStyle);
            _appliedErrorStyle = null;
        }
    }

    /// <summary>
    /// Rebinds the cell to <paramref name="item"/>: refreshes the viewer content through the
    /// column's item property. A cell that edits keeps its editor and buffer — the item's value
    /// is not the editor's business until the edit ends.
    /// </summary>
    public void UpdateContent(object? item)
    {
        Item = item;
        if (IsEditing)
        {
            return;
        }

        ApplyPresentation();
    }

    /// <summary>
    /// Applies the cell's presentation: the editor (data context the item, when the cell edits or
    /// displays its editor and has an editor template), else the viewer showing the display value.
    /// The buffer is the grid's business: it seeds <see cref="EditValue"/> when it turns the
    /// editor on, and a displayed editor keeps whatever buffer it has. Assigning the values
    /// already in place raises no change, so a displayed editor survives becoming the editing
    /// one — the control the user is in keeps its focus.
    /// </summary>
    internal void ApplyPresentation()
    {
        if ((IsEditing || IsEditorDisplayed) && EditorTemplate is { } editor)
        {
            Content = Item ?? this;
            ContentTemplate = editor;
            return;
        }

        Present(() => EditValue = null);
        Content = ProjectDisplay(Item);
        ContentTemplate = Column?.EffectiveCellTemplate;
    }

    /// <summary>The display value the viewer shows: the display-text projection, else the foreign-key display value, else the raw value.</summary>
    private object? ProjectDisplay(object? item)
    {
        var property = Column?.ItemProperty;
        if (property is null)
        {
            return null;
        }

        var value = property.GetValue(item);
        if (property.DisplayTextConverter is not null)
        {
            return property.DisplayTextConverter(value);
        }

        if (property.ForeignKeyConfiguration is { } fk)
        {
            // A known key shows its display value; an unknown one falls back to the raw key —
            // the same text the group headers and the distinct-values list show for it.
            return fk.GetDisplayValue(value) ?? value;
        }

        return value;
    }

    /// <summary>Runs a buffer write as the presentation's own: <see cref="EditValueChanged"/> is not raised for it.</summary>
    private void Present(Action write)
    {
        _presenting = true;
        try
        {
            write();
        }
        finally
        {
            _presenting = false;
        }
    }

    internal void Reset()
    {
        // Identity first: the presentation pass the flag changes trigger then has nothing to show.
        Column = null;
        Item = null;
        EditorTemplate = null;
        IsEditing = false;
        IsEditorDisplayed = false;
        IsReadOnly = false;
        EditValue = null;
        Content = null;
        ContentTemplate = null;
        IsSelected = false;
        IsCurrent = false;
        HasValidationError = false;
        IsValidationErrorRestrictive = false;
        ValidationError = null;
        IsMatch = false;
        IsCurrentMatch = false;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == SelectedBackgroundProperty || change.Property == CurrentBorderBrushProperty
            || change.Property == ValidationErrorBrushProperty || change.Property == MatchBackgroundProperty
            || change.Property == CurrentMatchBackgroundProperty)
        {
            UpdateChrome();
        }
        else if (change.Property == IsMatchProperty)
        {
            PseudoClasses.Set(":match", change.GetNewValue<bool>());
            UpdateChrome();
        }
        else if (change.Property == IsCurrentMatchProperty)
        {
            PseudoClasses.Set(":current-match", change.GetNewValue<bool>());
            UpdateChrome();
        }
        else if (change.Property == HasValidationErrorProperty)
        {
            PseudoClasses.Set(":error", change.GetNewValue<bool>());
            UpdateChrome();
            UpdateErrorStyle();
        }
        else if (change.Property == CellErrorStyleProperty)
        {
            UpdateErrorStyle();
        }
        else if (change.Property == ValidationErrorProperty)
        {
            // The error is the one source of truth: the flags follow it.
            var error = change.GetNewValue<Validation.CellValidationError?>();
            HasValidationError = error is not null;
            IsValidationErrorRestrictive = error is { IsRestrictive: true };
        }
        else if (change.Property == IsEditingProperty)
        {
            PseudoClasses.Set(":editing", change.GetNewValue<bool>());
            ApplyPresentation();
        }
        else if (change.Property == IsEditorDisplayedProperty)
        {
            PseudoClasses.Set(":editor-displayed", change.GetNewValue<bool>());
            ApplyPresentation();
        }
        else if (change.Property == IsReadOnlyProperty)
        {
            PseudoClasses.Set(":readonly", change.GetNewValue<bool>());
        }
        else if (change.Property == EditValueProperty && !_presenting && (IsEditing || IsEditorDisplayed))
        {
            EditValueChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new CellContainerAutomationPeer(this);
}
