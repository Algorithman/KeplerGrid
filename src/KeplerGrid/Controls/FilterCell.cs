using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace KeplerGrid.Controls;

/// <summary>
/// One recycled filter cell of the <see cref="FilterRowPresenter"/>: hosts the column's filter
/// editor (its <see cref="Column.FilterEditorTemplate"/>, or a default text box bound to
/// <see cref="Text"/>) and a per-cell clear button. The cell is the editor's binding source —
/// custom editor templates bind to <see cref="Text"/> two-way, so any template drives the same
/// state. Enter applies immediately; a parsed expression carries the criterion to the view
/// (the row owns the timing and the parsing). Cells are pooled and rebound — never assume an
/// instance keeps the column it was created for.
/// </summary>
public class FilterCell : Border
{
    public static readonly StyledProperty<string> TextProperty =
        AvaloniaProperty.Register<FilterCell, string>(nameof(Text));

    /// <summary>The frame around an editor whose text failed to parse. Themeable.</summary>
    public static readonly StyledProperty<IBrush?> ParseErrorBorderBrushProperty =
        AvaloniaProperty.Register<FilterCell, IBrush?>(nameof(ParseErrorBorderBrush), defaultValue: Brushes.IndianRed);

    /// <summary>The failed-parse frame's thickness. Themeable.</summary>
    public static readonly StyledProperty<Thickness> ParseErrorBorderThicknessProperty =
        AvaloniaProperty.Register<FilterCell, Thickness>(nameof(ParseErrorBorderThickness), defaultValue: new Thickness(1));

    static FilterCell()
    {
        // Hit-testable but invisible: presses on the editor must reach it.
        BackgroundProperty.OverrideDefaultValue<FilterCell>(Brushes.Transparent);
    }

    private readonly Grid _host = new();
    private readonly ContentPresenter _editorHost = new();
    private readonly Button _clear = new()
    {
        Content = "✕",
        // The Fluent button chrome (min height, padding) is taller than the row and clips the
        // glyph to a sliver; collapse it to a bare small glyph button.
        MinWidth = 0,
        MinHeight = 0,
        Padding = new Thickness(0),
        HorizontalContentAlignment = HorizontalAlignment.Center,
        VerticalContentAlignment = VerticalAlignment.Center,
        BorderThickness = new Thickness(0),
        Background = Brushes.Transparent,
        Focusable = false,
        IsVisible = false,
        Classes = { "kg-clear", "kg-filter-clear" },
    };

    /// <summary>The column this cell filters; <see langword="null"/> while pooled.</summary>
    public Column? Column { get; internal set; }

    /// <summary>The cell's position and width in its region's coordinates. Managed by the row.</summary>
    internal double RegionX { get; set; }

    internal double RegionWidth { get; set; }

    /// <summary>The filter expression text the editor holds.</summary>
    public string Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    /// <summary>The frame around an editor whose text failed to parse.</summary>
    public IBrush? ParseErrorBorderBrush
    {
        get => GetValue(ParseErrorBorderBrushProperty);
        set => SetValue(ParseErrorBorderBrushProperty, value);
    }

    /// <summary>The failed-parse frame's thickness.</summary>
    public Thickness ParseErrorBorderThickness
    {
        get => GetValue(ParseErrorBorderThicknessProperty);
        set => SetValue(ParseErrorBorderThicknessProperty, value);
    }

    /// <summary>Whether the current text failed to parse; the previously applied criterion stays active.</summary>
    public bool HasParseError
    {
        get;
        internal set
        {
            if (field == value)
            {
                return;
            }

            field = value;
            ApplyChrome();
        }
    }

    /// <summary>Shows the failed-parse frame while flagged; clears the values otherwise so styles stay in effect.</summary>
    private void ApplyChrome()
    {
        if (HasParseError && ParseErrorBorderBrush is { } error)
        {
            BorderBrush = error;
            BorderThickness = ParseErrorBorderThickness;
        }
        else
        {
            ClearValue(BorderBrushProperty);
            ClearValue(BorderThicknessProperty);
        }
    }

    /// <summary>The cell's text box editor, or <see langword="null"/> when the column's custom template has none.</summary>
    public TextBox? Editor => this.GetVisualDescendants().OfType<TextBox>().FirstOrDefault();

    /// <summary>Raised when <see cref="Text"/> changes while bound to a column — the row schedules its apply.</summary>
    internal event EventHandler? TextChanged;

    /// <summary>Raised when the editor loses focus — the on-focus-loss apply mode waits for it.</summary>
    internal event EventHandler? EditorFocusLost;

    /// <summary>Raised on Enter in the editor — applies immediately regardless of the delay.</summary>
    internal event EventHandler? ApplyRequested;

    /// <summary>Raised when the per-cell clear button is clicked.</summary>
    internal event EventHandler? ClearRequested;

    public FilterCell()
    {
        _host.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        _host.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(18)));
        Grid.SetColumn(_editorHost, 0);
        Grid.SetColumn(_clear, 1);
        _host.Children.Add(_editorHost);
        _host.Children.Add(_clear);
        Child = _host;

        _clear.Click += (_, _) =>
        {
            Text = string.Empty;   // the change event notifies the row
            ClearRequested?.Invoke(this, EventArgs.Empty);   // an immediate apply, even on-focus-loss mode
        };
        LostFocus += (_, _) => EditorFocusLost?.Invoke(this, EventArgs.Empty);
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                ApplyRequested?.Invoke(this, EventArgs.Empty);
                e.Handled = true;
            }
        };
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == TextProperty)
        {
            _clear.IsVisible = Text.Length > 0;
            if (Column is not null)
            {
                TextChanged?.Invoke(this, EventArgs.Empty);
            }
        }
        else if (change.Property == ParseErrorBorderBrushProperty || change.Property == ParseErrorBorderThicknessProperty)
        {
            ApplyChrome();
        }
    }

    /// <summary>Rebinds the cell to <paramref name="column"/>'s filter editor template.</summary>
    internal void Bind(Column column)
    {
        Column = column;
        _editorHost.Content = this;   // the template binds against the cell (its Text)
        _editorHost.ContentTemplate = column.EffectiveFilterTemplate;
        HasParseError = false;
    }

    /// <summary>Returns the cell to the row's pool; clearing before unbinding keeps the text change silent.</summary>
    internal void Reset()
    {
        Column = null;
        _clear.IsVisible = false;
        SetCurrentValue(TextProperty, string.Empty);
        HasParseError = false;
        _editorHost.Content = null;
        _editorHost.ContentTemplate = null;
    }
}
