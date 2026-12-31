using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace KeplerGrid.Controls;

/// <summary>
/// The column chooser's model and surface. Built from a snapshot of the grid's columns; every
/// change the user makes (show/hide, move up/down) is <b>staged</b> and only reaches the grid
/// through <see cref="Apply"/> — <see cref="Cancel"/> throws the staging away with the chooser.
/// <para>
/// The staging keeps one flat order of the chooser-managed columns. Toggling visibility never
/// moves anything: a hidden column keeps its slot and re-enters at it. Moves swap with the
/// nearest managed neighbor <i>of the same section</i> in that flat order, and <see cref="Apply"/>
/// weaves the flat order back over the collection's original slots — columns excluded through
/// <see cref="Column.ShowInColumnChooser"/> keep both their slot and their visibility.
/// </para>
/// </summary>
public class ColumnChooser : Panel
{
    private readonly ColumnCollection _columns;
    private readonly List<Column> _originalOrder;
    private readonly List<Column> _stagedOrder;
    private readonly HashSet<Column> _stagedVisible;

    /// <summary>Raised after <see cref="Apply"/> wrote the staged state into the columns.</summary>
    public event EventHandler? Applied;

    /// <summary>Raised when the chooser's OK command is asked for; the hosting window closes on it.</summary>
    public event EventHandler? OkRequested;

    /// <summary>Raised when the chooser's Cancel command is asked for; the hosting window closes on it.</summary>
    public event EventHandler? CancelRequested;

    /// <summary>The chooser's OK command: apply, then let the host close.</summary>
    public ICommand OkCommand { get; }

    /// <summary>The chooser's Cancel command: leave the columns alone, let the host close.</summary>
    public ICommand CancelCommand { get; }

    public ColumnChooser(ColumnCollection columns)
    {
        _columns = columns ?? throw new ArgumentNullException(nameof(columns));
        _originalOrder = columns.ToList();
        // The chooser manages only the columns that opt in; everything else is untouched.
        _stagedOrder = _originalOrder.Where(c => c.ShowInColumnChooser).ToList();
        _stagedVisible = new HashSet<Column>(_stagedOrder.Where(c => c.Visible));
        OkCommand = new RelayCommand(_ => { Apply(); OkRequested?.Invoke(this, EventArgs.Empty); });
        CancelCommand = new RelayCommand(_ => CancelRequested?.Invoke(this, EventArgs.Empty));
        // The section panel is the chooser's content: attach it before anything measures, or
        // the chooser renders an empty window.
        Children.Add(_sections);
        BuildSurface();
    }

    /// <summary>The columns the chooser stages, in their staged order.</summary>
    public IReadOnlyList<Column> StagedColumns => _stagedOrder;

    /// <summary>The columns the staged state shows, in staged order — the visible section.</summary>
    public IReadOnlyList<Column> StagedVisibleColumns => _stagedOrder.Where(_stagedVisible.Contains).ToList();

    /// <summary>The columns the staged state hides, in staged order — the hidden section.</summary>
    public IReadOnlyList<Column> StagedHiddenColumns => _stagedOrder.Where(c => !_stagedVisible.Contains(c)).ToList();

    /// <summary>Stages the column's visibility. Unmanaged columns are refused.</summary>
    public void SetVisible(Column column, bool visible)
    {
        if (!_stagedOrder.Contains(column))
        {
            return;
        }

        if (visible)
        {
            _stagedVisible.Add(column);
        }
        else
        {
            _stagedVisible.Remove(column);
        }

        RefreshSurface();
    }

    /// <summary>Moves the column one slot up within its staged section; <see langword="false"/> when it is already first there (or unmanaged).</summary>
    public bool MoveUp(Column column) => MoveWithinSection(column, direction: -1);

    /// <summary>Moves the column one slot down within its staged section; <see langword="false"/> when it is already last there (or unmanaged).</summary>
    public bool MoveDown(Column column) => MoveWithinSection(column, direction: 1);

    /// <summary>Writes the staged visibility and order into the columns. Visibility writes first, then the weave into the original slot structure.</summary>
    public void Apply()
    {
        foreach (var column in _stagedOrder)
        {
            column.Visible = _stagedVisible.Contains(column);
        }

        // The managed slots of the original arrangement receive the staged order; the
        // unmanaged columns keep their slots.
        var staged = new Queue<Column>(_stagedOrder);
        var target = new List<Column>(_originalOrder.Count);
        foreach (var column in _originalOrder)
        {
            target.Add(_stagedOrder.Contains(column) ? staged.Dequeue() : column);
        }

        for (var i = 0; i < target.Count; i++)
        {
            var current = _columns.IndexOf(target[i]);
            if (current != i)
            {
                _columns.RemoveAt(current);
                _columns.Insert(i, target[i]);
            }
        }

        Applied?.Invoke(this, EventArgs.Empty);
    }

    private bool MoveWithinSection(Column column, int direction)
    {
        var index = _stagedOrder.IndexOf(column);
        if (index < 0)
        {
            return false;
        }

        var visible = _stagedVisible.Contains(column);
        var neighbor = index + direction;
        while (neighbor >= 0 && neighbor < _stagedOrder.Count && _stagedVisible.Contains(_stagedOrder[neighbor]) != visible)
        {
            neighbor += direction;   // skip the other section's columns
        }

        if (neighbor < 0 || neighbor >= _stagedOrder.Count)
        {
            return false;
        }

        _stagedOrder.RemoveAt(index);
        _stagedOrder.Insert(neighbor, column);
        RefreshSurface();
        return true;
    }

    // ---- Surface -------------------------------------------------------------------------------

    /// <summary>Section titles, settable for hosting surfaces that localize them.</summary>
    public static readonly StyledProperty<string> VisibleSectionTitleProperty =
        AvaloniaProperty.Register<ColumnChooser, string>(nameof(VisibleSectionTitle), defaultValue: "Visible columns");

    public static readonly StyledProperty<string> HiddenSectionTitleProperty =
        AvaloniaProperty.Register<ColumnChooser, string>(nameof(HiddenSectionTitle), defaultValue: "Hidden columns");

    public static readonly StyledProperty<string> OkButtonTitleProperty =
        AvaloniaProperty.Register<ColumnChooser, string>(nameof(OkButtonTitle), defaultValue: "OK");

    public static readonly StyledProperty<string> CancelButtonTitleProperty =
        AvaloniaProperty.Register<ColumnChooser, string>(nameof(CancelButtonTitle), defaultValue: "Cancel");

    public string VisibleSectionTitle
    {
        get => GetValue(VisibleSectionTitleProperty);
        set => SetValue(VisibleSectionTitleProperty, value);
    }

    public string HiddenSectionTitle
    {
        get => GetValue(HiddenSectionTitleProperty);
        set => SetValue(HiddenSectionTitleProperty, value);
    }

    public string OkButtonTitle
    {
        get => GetValue(OkButtonTitleProperty);
        set => SetValue(OkButtonTitleProperty, value);
    }

    public string CancelButtonTitle
    {
        get => GetValue(CancelButtonTitleProperty);
        set => SetValue(CancelButtonTitleProperty, value);
    }

    private readonly StackPanel _sections = new() { Margin = new Thickness(8) };

    private sealed class RelayCommand(Action<object?> execute) : ICommand
    {
        public event EventHandler? CanExecuteChanged
        {
            add { }
            remove { }
        }

        public bool CanExecute(object? parameter) => true;

        public void Execute(object? parameter) => execute(parameter);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == VisibleSectionTitleProperty
            || change.Property == HiddenSectionTitleProperty
            || change.Property == OkButtonTitleProperty
            || change.Property == CancelButtonTitleProperty)
        {
            BuildSurface();
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        _sections.Measure(availableSize);
        return _sections.DesiredSize;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        _sections.Arrange(new Rect(finalSize));
        return finalSize;
    }

    /// <summary>Builds the chooser rows from the staged state; every stage change rebuilds.</summary>
    private void BuildSurface()
    {
        _sections.Children.Clear();

        _sections.Children.Add(SectionTitle(VisibleSectionTitle));
        foreach (var column in StagedVisibleColumns)
        {
            _sections.Children.Add(Row(column, visible: true));
        }

        _sections.Children.Add(SectionTitle(HiddenSectionTitle));
        foreach (var column in StagedHiddenColumns)
        {
            _sections.Children.Add(Row(column, visible: false));
        }
    }

    private void RefreshSurface() => BuildSurface();

    private static Control SectionTitle(string title) => new TextBlock
    {
        Text = title,
        FontWeight = FontWeight.Bold,
        Margin = new Thickness(0, 8, 0, 4),
    };

    private Control Row(Column column, bool visible)
    {
        var up = new Button { Content = "▲", Tag = "MoveUp", MinWidth = 26 };
        var down = new Button { Content = "▼", Tag = "MoveDown", MinWidth = 26 };
        up.Click += (_, _) => MoveUp(column);
        down.Click += (_, _) => MoveDown(column);

        var check = new CheckBox { Content = column.EffectiveTitle, IsChecked = visible, MinWidth = 140 };
        check.IsCheckedChanged += (_, _) => SetVisible(column, check.IsChecked == true);

        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        panel.Children.Add(check);
        panel.Children.Add(up);
        panel.Children.Add(down);
        return panel;
    }
}
