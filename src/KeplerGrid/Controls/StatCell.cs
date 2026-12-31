using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using KeplerGrid.Data;

namespace KeplerGrid.Controls;

/// <summary>
/// One stat cell of the stat row: the label and the computed value, arranged per the
/// configuration's label placement. The stat row realizes one per visible column that has a
/// configuration (or an auto-created one).
/// </summary>
public class StatCell : Panel
{
    public static readonly StyledProperty<string?> LabelProperty =
        AvaloniaProperty.Register<StatCell, string?>(nameof(Label));

    public static readonly StyledProperty<string?> ValueProperty =
        AvaloniaProperty.Register<StatCell, string?>(nameof(Value));

    public static readonly StyledProperty<StatLabelPlacement> LabelPlacementProperty =
        AvaloniaProperty.Register<StatCell, StatLabelPlacement>(nameof(LabelPlacement),
            defaultValue: StatLabelPlacement.LabelAboveValue);

    private readonly TextBlock _label = new() { Classes = { "kg-stat-label" }, Opacity = 0.7 };
    private readonly TextBlock _value = new() { Classes = { "kg-stat-value" }, FontWeight = FontWeight.Medium };

    public StatCell()
    {
        Children.Add(_label);
        Children.Add(_value);
        UpdateContent();
    }

    /// <summary>The label text (the function's name, usually).</summary>
    public string? Label
    {
        get => GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    /// <summary>The computed value, already formatted.</summary>
    public string? Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    /// <summary>Where the label sits.</summary>
    public StatLabelPlacement LabelPlacement
    {
        get => GetValue(LabelPlacementProperty);
        set => SetValue(LabelPlacementProperty, value);
    }

    /// <summary>The column the cell reports (its configuration's column); for tests and tooling.</summary>
    public Column? Column { get; internal set; }

    /// <summary>The text the value block actually renders (label-prefixed under LabelBesideValue); for tests and tooling.</summary>
    public string? RenderedValue => _value.Text;

    /// <summary>The text the label block actually renders; <see langword="null"/> when the placement hides it.</summary>
    public string? RenderedLabel => _label.IsVisible ? _label.Text : null;

    protected override AutomationPeer OnCreateAutomationPeer() => new ControlAutomationPeer(this);

    /// <summary>The position in the strip, aligned with the column's slot.</summary>
    internal double RegionX { get; set; }

    internal double RegionWidth { get; set; }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == LabelProperty || change.Property == ValueProperty || change.Property == LabelPlacementProperty)
        {
            UpdateContent();
            InvalidateMeasure();
        }
    }

    private void UpdateContent()
    {
        AutomationProperties.SetName(this, string.Join(": ", new[] { Label, Value }.Where(part => !string.IsNullOrEmpty(part))));
        var placement = LabelPlacement;
        _label.IsVisible = placement != StatLabelPlacement.ValueOnly && !string.IsNullOrEmpty(Label);
        _value.IsVisible = placement != StatLabelPlacement.ValueOnly || true;   // the value always shows

        if (placement == StatLabelPlacement.LabelBesideValue)
        {
            _value.Text = string.IsNullOrEmpty(Label) ? Value : $"{Label}: {Value}";
            _label.Text = string.Empty;
            _label.IsVisible = false;
        }
        else
        {
            _value.Text = Value;
            _label.Text = Label;
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsFinite(availableSize.Width) ? availableSize.Width : double.PositiveInfinity;

        if (LabelPlacement == StatLabelPlacement.LabelBesideValue)
        {
            _value.Measure(new Size(width, availableSize.Height));
            return new Size(_value.DesiredSize.Width, _value.DesiredSize.Height);
        }

        _label.Measure(new Size(width, availableSize.Height));
        _value.Measure(new Size(width, availableSize.Height));
        return new Size(Math.Max(_label.DesiredSize.Width, _value.DesiredSize.Width),
            _label.DesiredSize.Height + _value.DesiredSize.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (LabelPlacement == StatLabelPlacement.LabelBesideValue)
        {
            _value.Arrange(new Rect(finalSize));
        }
        else
        {
            _label.Arrange(new Rect(0, 0, finalSize.Width, _label.DesiredSize.Height));
            _value.Arrange(new Rect(0, _label.DesiredSize.Height, finalSize.Width, Math.Max(0, finalSize.Height - _label.DesiredSize.Height)));
        }

        return finalSize;
    }
}
