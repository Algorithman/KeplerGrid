using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace KeplerGrid.Controls;

/// <summary>
/// One detail band: the pooled container that hosts a nested <c>KeplerGrid</c> below an
/// expanded master row. The band shell is owned and recycled by the rows presenter; the nested
/// grid it hosts is cached by the grid itself, so a band scrolled out of view detaches the shell
/// while the grid — with its scroll position and selection — survives for the next realize.
/// </summary>
public class DetailBandContainer : Panel
{
    private readonly Border _chrome = new()
    {
        Background = Brushes.Transparent,
        BorderBrush = Brushes.Transparent,
        BorderThickness = new Thickness(0, 1, 0, 0),
    };

    public DetailBandContainer()
    {
        Children.Add(_chrome);
    }

    /// <summary>The visual row index of the band.</summary>
    public int Index { get; internal set; } = -1;

    /// <summary>The master item whose detail this band renders.</summary>
    public object? ParentItem { get; internal set; }

    /// <summary>The detail configuration the band presents.</summary>
    public DetailConfiguration? Configuration { get; internal set; }

    /// <summary>The nested grid currently hosted in the band, or <see langword="null"/>.</summary>
    internal KeplerGrid? ChildGrid { get; private set; }

    protected override Size MeasureOverride(Size availableSize)
    {
        _chrome.Measure(new Size(double.IsFinite(availableSize.Width) ? availableSize.Width : 0, double.IsFinite(availableSize.Height) ? availableSize.Height : 0));
        return _chrome.DesiredSize;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        _chrome.Arrange(new Rect(finalSize));
        return finalSize;
    }

    /// <summary>Hosts the nested grid (or an empty state when the parent has no detail data).</summary>
    internal void Bind(DetailConfiguration configuration, object? parentItem, KeplerGrid? childGrid)
    {
        Configuration = configuration;
        ParentItem = parentItem;

        if (!ReferenceEquals(ChildGrid, childGrid))
        {
            _chrome.Child = null;
            ChildGrid = childGrid;
            if (childGrid is not null)
            {
                childGrid.HorizontalAlignment = HorizontalAlignment.Stretch;
                _chrome.Child = childGrid;
            }
        }

        InvalidateMeasure();
    }

    /// <summary>Detaches the hosted grid (the grid itself is cached by the grid) and clears identity.</summary>
    internal void Reset()
    {
        _chrome.Child = null;
        ChildGrid = null;
        Configuration = null;
        ParentItem = null;
        Index = -1;
    }
}
