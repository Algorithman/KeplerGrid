using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;

namespace KeplerGrid.Print;

/// <summary>
/// The built-in print preview: the paginator's vector pages in a scrolling view with page
/// navigation, zoom (percent / fit-width / fit-page), one or two pages side by side,
/// orientation and a save-to-PDF action. Pages generate lazily — one per navigation step — so
/// a long document's first page shows immediately.
/// </summary>
public class PrintPreviewWindow : Window
{
    private readonly KeplerGrid _grid;
    private KeplerGridPaginator _paginator;
    private readonly Dictionary<int, GridPage> _pages = new();
    private readonly StackPanel _pagesPanel = new() { Orientation = Avalonia.Layout.Orientation.Horizontal, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center };
    private readonly TextBlock _pageLabel = new() { VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, MinWidth = 90 };
    private readonly TextBlock _zoomLabel = new() { VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, MinWidth = 50, TextAlignment = Avalonia.Media.TextAlignment.Center };
    private int _displayPage = 1;   // 1-based display position (a two-page spread position points at its left page)
    private double _zoom = 1;

    /// <summary>Creates the preview over the grid with the given settings.</summary>
    public PrintPreviewWindow(KeplerGrid grid, PrintSettings? settings = null)
    {
        _grid = grid;
        _paginator = new KeplerGridPaginator(grid, settings);
        Title = $"Print preview — {_paginator.Settings.Title}";
        Width = 860;
        Height = 720;
        CanResize = true;

        Content = new DockPanel
        {
            LastChildFill = true,
            Children =
            {
                BuildToolbar(),
                new ScrollViewer { Name = "PagesScroll", Content = _pagesPanel },
            },
        };

        RenderCurrent();
        Closed += (_, _) => _pages.Clear();
    }

    private Control BuildToolbar()
    {
        var panel = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center, Margin = new Thickness(6) };
        void AddButton(string content, Action click)
        {
            var button = new Button { Content = content, Padding = new Thickness(8, 2), Margin = new Thickness(2, 0) };
            button.Click += (_, _) => click();
            panel.Children.Add(button);
        }

        AddButton("⏮", () => GoTo(1));
        AddButton("◀", () => GoTo(_displayPage - 1));
        AddButton("▶", () => GoTo(_displayPage + 1));
        AddButton("⏭", () => GoTo(_paginator.PageCount));
        panel.Children.Add(_pageLabel);
        AddButton("−", () => SetZoom(_zoom / 1.25));
        panel.Children.Add(_zoomLabel);
        AddButton("+", () => SetZoom(_zoom * 1.25));
        AddButton("Fit width", () => SetZoom(1));   // fit-width refines with the window size in a later pass
        AddButton("1 ◫ 2", () =>
        {
            _twoPages = !_twoPages;
            RenderCurrent();
        });
        AddButton("⇄ Orientation", ToggleOrientation);
        AddButton("Save PDF…", SavePdf);
        AddButton("Save XPS…", SaveXps);
        return panel;
    }

    private bool _twoPages;

    private int DisplayedPageCount => _twoPages && _displayPage < _paginator.PageCount ? 2 : 1;

    private void GoTo(int page)
    {
        _displayPage = Math.Clamp(page, 1, _paginator.PageCount);
        RenderCurrent();
    }

    private void SetZoom(double zoom) => _zoom = Math.Clamp(zoom, 0.1, 4);

    private void ToggleOrientation()
    {
        _paginator = new KeplerGridPaginator(_grid, _paginator.Settings with
        {
            Orientation = _paginator.Settings.Orientation == PrintPageOrientation.Portrait
                ? PrintPageOrientation.Landscape
                : PrintPageOrientation.Portrait,
        });
        _pages.Clear();
        _displayPage = 1;
        RenderCurrent();
    }

    private async void SavePdf()
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save as PDF",
            SuggestedFileName = $"{_paginator.Settings.Title ?? "keplergrid"}.pdf",
            DefaultExtension = "pdf",
            FileTypeChoices = [new FilePickerFileType("PDF") { Patterns = ["*.pdf"] }],
        });
        if (file is not null)
        {
            _grid.PrintToPdf(file.Path.LocalPath, _paginator.Settings);
        }
    }

    private async void SaveXps()
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save as XPS",
            SuggestedFileName = $"{_paginator.Settings.Title ?? "keplergrid"}.xps",
            DefaultExtension = "xps",
            FileTypeChoices = [new FilePickerFileType("XPS") { Patterns = ["*.xps"] }],
        });
        if (file is not null)
        {
            _grid.ExportToXps(file.Path.LocalPath, _paginator.Settings);
        }
    }

    /// <summary>Re-renders the visible page(s) from the paginator's cached drawings.</summary>
    private void RenderCurrent()
    {
        _pagesPanel.Children.Clear();
        for (var i = 0; i < DisplayedPageCount; i++)
        {
            var pageNumber = _displayPage + i;
            if (pageNumber > _paginator.PageCount)
            {
                break;
            }

            if (!_pages.TryGetValue(pageNumber, out var page))
            {
                page = _paginator.GetPage(pageNumber);
                _pages[pageNumber] = page;
            }

            var image = new Image
            {
                Source = new Avalonia.Media.DrawingImage { Drawing = page.Page },
                Width = page.PageSize.Width * _zoom,
                Height = page.PageSize.Height * _zoom,
                Margin = new Thickness(6),
            };
            _pagesPanel.Children.Add(image);
        }

        var last = Math.Min(_displayPage + DisplayedPageCount - 1, _paginator.PageCount);
        _pageLabel.Text = _paginator.PageCount == 0 ? "Nothing to print" : $"Page {_displayPage}" + (DisplayedPageCount == 2 ? $"–{last}" : "") + $" of {_paginator.PageCount}";
        _zoomLabel.Text = $"{(int)Math.Round(_zoom * 100)}%";
    }
}
