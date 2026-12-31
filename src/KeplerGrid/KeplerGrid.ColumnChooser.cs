using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using KeplerGrid.Controls;

namespace KeplerGrid;

/// <summary>The arguments of the grid's context-menu surface: where the right-click landed, and whether the default action is wanted.</summary>
public sealed class GridContextMenuEventArgs(Column? column, int rowIndex, object? item)
{
    /// <summary>The column under a header right-click; <see langword="null"/> for a row right-click.</summary>
    public Column? Column { get; } = column;

    /// <summary>The row's view index; <c>-1</c> on a header, <c>-1</c> again when the press landed on no realized row.</summary>
    public int RowIndex { get; } = rowIndex;

    /// <summary>The row's item, when the press landed on one.</summary>
    public object? Item { get; } = item;

    /// <summary>
    /// Cancel to suppress the default action of the surface: on a header that is the column
    /// chooser, so an app can offer its own menu instead. Nothing is default on a row.
    /// </summary>
    public bool Cancel { get; set; }
}

/// <summary>
/// The column chooser and the grid's context-menu surface. A right-click on a header raises
/// <see cref="GridContextMenuOpening"/> (cancelable — an app that builds its own menu cancels)
/// and, uncancelled, opens the chooser: a tool window with the visible and hidden sections, per
/// column a check box and move commands, staged until OK applies and Cancel throws it away.
/// </summary>
public partial class KeplerGrid
{
    /// <summary>Raised on a right-click over a header or a data row: the app's context-menu surface. Cancel keeps the chooser closed.</summary>
    public event EventHandler<GridContextMenuEventArgs>? GridContextMenuOpening;

    private Window? _columnChooserWindow;

    /// <summary>The chooser window while it is open; for tests and hosting surfaces.</summary>
    internal Window? ColumnChooserWindow => _columnChooserWindow;

    /// <summary>The header context menu while it is open; for tests and hosting surfaces.</summary>
    internal ContextMenu? HeaderContextMenu { get; private set; }

    /// <summary>Opens the column chooser: visible and hidden sections over the grid's columns, staged until OK. Opening twice activates the open window.</summary>
    public void ShowColumnChooser()
    {
        if (_columnChooserWindow is { IsVisible: true })
        {
            _columnChooserWindow.Activate();
            return;
        }

        var chooser = new ColumnChooser(Columns);
        var ok = new Button { MinWidth = 64 };
        var cancel = new Button { MinWidth = 64 };
        ok.Bind(Button.ContentProperty, chooser.GetObservable(ColumnChooser.OkButtonTitleProperty));
        cancel.Bind(Button.ContentProperty, chooser.GetObservable(ColumnChooser.CancelButtonTitleProperty));
        ok.Click += (_, _) => chooser.OkCommand.Execute(null);
        cancel.Click += (_, _) => chooser.CancelCommand.Execute(null);
        chooser.OkRequested += (_, _) => _columnChooserWindow?.Close();
        chooser.CancelRequested += (_, _) => _columnChooserWindow?.Close();

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Margin = new Thickness(8),
            Children = { ok, cancel },
        };
        var root = new DockPanel();
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        root.Children.Add(new ScrollViewer { Content = chooser });

        var window = new Window
        {
            Title = "Column chooser",
            Width = 340,
            Height = 420,
            CanResize = false,
            ShowInTaskbar = false,
            Content = root,
        };
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(_columnChooserWindow, window))
            {
                _columnChooserWindow = null;
            }
        };

        _columnChooserWindow = window;
        window.Show();
    }

    /// <summary>The header right-click came up from the strip: surface the context menu unless the app's handler cancelled.</summary>
    private void OnHeaderContextMenu(Column? column, Control? anchor)
    {
        var args = new GridContextMenuEventArgs(column, -1, null);
        GridContextMenuOpening?.Invoke(this, args);
        if (args.Cancel || anchor is null)
        {
            return;
        }

        OpenHeaderContextMenu(anchor, column);
    }

    /// <summary>
    /// The built-in header context menu: "Clear sorting" first while a multi-sort is active,
    /// then a check entry per chooser-listed column — clicking toggles the visibility right
    /// away and keeps the menu open, so several columns flip in one pass — and the column
    /// chooser below for the staged show/hide/move pass.
    /// </summary>
    private void OpenHeaderContextMenu(Control anchor, Column? headerColumn)
    {
        var menu = new ContextMenu();

        if (_view.SortDescriptions.Count > 0)
        {
            menu.Items.Add(new MenuItem
            {
                Header = "Clear sorting",
                Command = new ContextMenuCommand(() => _view.SortDescriptions.Clear()),
            });
        }

        foreach (var column in Columns.Where(c => c.ShowInColumnChooser))
        {
            var target = column;
            var entry = new MenuItem
            {
                Header = target.EffectiveTitle,
                ToggleType = MenuItemToggleType.CheckBox,
                StaysOpenOnClick = true,   // several toggles in one go
                Command = new ContextMenuCommand(() => target.Visible = !target.Visible),
            };
            // The check tracks the column, not the click: the menu stays open while the
            // visibility flips under it.
            entry.Bind(MenuItem.IsCheckedProperty, target.GetObservable(Column.VisibleProperty));
            menu.Items.Add(entry);
        }

        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem
        {
            Header = "Column chooser…",
            Command = new ContextMenuCommand(ShowColumnChooser),
        });
        if (headerColumn is not null && OffersAdvancedFilter(headerColumn))
        {
            menu.Items.Add(new MenuItem
            {
                Header = "Advanced filter…",
                Command = new ContextMenuCommand(() => ShowAdvancedFilter(headerColumn)),
            });
        }
        menu.Items.Add(new MenuItem
        {
            Header = "Statistics…",
            Command = new ContextMenuCommand(OnStatsEditorRequested),
        });

        HeaderContextMenu = menu;
        menu.Closed += (_, _) => HeaderContextMenu = null;
        menu.Placement = PlacementMode.Pointer;   // at the right-click, anchored on the stable strip
        menu.Open(anchor);
    }

    /// <summary>A right-click landed on the rows: surface it with the row under the pointer. The default surface opens no menu.</summary>
    private void OnRowsContextMenu(PointerPressedEventArgs e)
    {
        var point = e.GetPosition(_rowsPresenter);
        var hit = _rowsPresenter?.RealizedRows.FirstOrDefault(r => r.Item is not null && r.Bounds.Contains(point));
        var rowIndex = hit is null ? -1 : _view.IndexOf(hit.Item);
        var args = new GridContextMenuEventArgs(null, rowIndex, hit?.Item);
        GridContextMenuOpening?.Invoke(this, args);
    }

    /// <summary>The context menu's commands: the menu does not outlive the click, so the command holds its work.</summary>
    private sealed class ContextMenuCommand(Action execute) : System.Windows.Input.ICommand
    {
        public event EventHandler? CanExecuteChanged
        {
            add { }
            remove { }
        }

        public bool CanExecute(object? parameter) => true;

        public void Execute(object? parameter) => execute();
    }
}
