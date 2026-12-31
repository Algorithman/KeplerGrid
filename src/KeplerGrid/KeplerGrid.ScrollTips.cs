using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Automation;
using Avalonia.Controls.Templates;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using KeplerGrid.Controls;

namespace KeplerGrid;

/// <summary>
/// Scroll tips: while the vertical scrollbar's thumb drags, a small preview floats beside the
/// pointer showing the row under the thumb's position — the first visible column's display
/// text by default (foreign keys ride along), or the <see cref="ScrollTipTemplate"/>'s content
/// with the row's item as its data context.
/// </summary>
public partial class KeplerGrid
{
    /// <summary>Whether dragging the vertical scrollbar's thumb shows the row preview. Default <see langword="false"/>.</summary>
    public static readonly StyledProperty<bool> ShowScrollTipsProperty =
        AvaloniaProperty.Register<KeplerGrid, bool>(nameof(ShowScrollTips));

    /// <summary>Builds the tip's content; the data context is the row's item. <see langword="null"/> uses the first visible column's display text.</summary>
    public static readonly StyledProperty<IDataTemplate?> ScrollTipTemplateProperty =
        AvaloniaProperty.Register<KeplerGrid, IDataTemplate?>(nameof(ScrollTipTemplate));

    public bool ShowScrollTips
    {
        get => GetValue(ShowScrollTipsProperty);
        set => SetValue(ShowScrollTipsProperty, value);
    }

    public IDataTemplate? ScrollTipTemplate
    {
        get => GetValue(ScrollTipTemplateProperty);
        set => SetValue(ScrollTipTemplateProperty, value);
    }

    private Popup? _scrollTipPopup;

    /// <summary>The scroll-tip popup while it is open; for tests and hosting surfaces.</summary>
    internal Popup? ScrollTipPopup => _scrollTipPopup;
    private Control? _scrollTipContent;
    private bool _scrollTipVisible;

    /// <summary>Subscribes the rows surface's scrollbar gestures; called once the template applied.</summary>
    private void HookScrollTips(ScrollViewer rowsScroll)
    {
        rowsScroll.AddHandler(Thumb.DragStartedEvent, OnScrollThumbDragStarted, RoutingStrategies.Bubble);
        rowsScroll.AddHandler(Thumb.DragCompletedEvent, OnScrollThumbDragCompleted, RoutingStrategies.Bubble);
        rowsScroll.AddHandler(Thumb.DragDeltaEvent, OnScrollThumbDragDelta, RoutingStrategies.Bubble);
    }

    private void OnScrollThumbDragStarted(object? sender, VectorEventArgs e)
    {
        if (!ShowScrollTips || !IsVerticalScrollBar(e.Source))
        {
            return;
        }

        _scrollTipContent ??= new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xF2, 0x2B, 0x2B, 0x2B)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0xFF, 0x55, 0x55, 0x55)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(3),
            Padding = new Thickness(8, 4),
            Child = new TextBlock { Foreground = Brushes.White },
        };

        _scrollTipPopup ??= new Popup
        {
            Placement = PlacementMode.Pointer,
            HorizontalOffset = -150,
            VerticalOffset = -14,
            IsLightDismissEnabled = false,
            Child = _scrollTipContent,
        };

        AutomationProperties.SetName(this, "Row preview");
        _scrollTipVisible = true;
        UpdateScrollTip();
        _scrollTipPopup.IsOpen = true;
        e.Handled = true;
    }

    private void OnScrollThumbDragDelta(object? sender, VectorEventArgs e)
    {
        if (_scrollTipVisible)
        {
            UpdateScrollTip();
        }
    }

    private void OnScrollThumbDragCompleted(object? sender, VectorEventArgs e)
    {
        if (_scrollTipVisible)
        {
            _scrollTipVisible = false;
            _scrollTipPopup!.IsOpen = false;
        }
    }

    private static bool IsVerticalScrollBar(object? source) =>
        source is ScrollBar bar && bar.Orientation == Orientation.Vertical;

    /// <summary>The row under the thumb: the scroll offset's visual row, resolved to its item and displayed per the template.</summary>
    private void UpdateScrollTip()
    {
        if (_scrollTipContent is null || _rowsPresenter is null)
        {
            return;
        }

        var rowHeight = _rowsPresenter.RowHeight;
        var visualRow = Math.Clamp((int)(_rowsPresenter.Offset.Y / Math.Max(1, rowHeight)), 0, Math.Max(0, _view.Count - 1));
        var viewIndex = _provider?.GetItemIndex(visualRow) ?? -1;
        object? item = viewIndex >= 0 ? _view[viewIndex] : null;

        Control content;
        if (ScrollTipTemplate is { } template && item is not null)
        {
            content = template.Build(item) ?? new TextBlock { Text = item.ToString() ?? string.Empty, Foreground = Brushes.White };
            _scrollTipContent.DataContext = item;   // a template's content binds against the item
        }
        else
        {
            // The default: the first visible column's display text — foreign keys ride along.
            var column = Columns.FirstOrDefault(c => c.Visible && c.ItemProperty is not null);
            var text = column?.ItemProperty is { } property
                ? property.GetDisplayText(property.GetValue(item)) ?? string.Empty
                : string.Empty;
            content = new TextBlock { Text = text, Foreground = Brushes.White };
        }

        if (_scrollTipContent is Border border)
        {
            border.Child = content;
        }
    }
}
