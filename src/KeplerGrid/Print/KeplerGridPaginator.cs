using Avalonia.Media;
using KeplerGrid.Export;

namespace KeplerGrid.Print;

/// <summary>
/// The public print paginator: builds the export model from the grid and produces retained
/// page drawings (one <see cref="Drawing"/> per sheet, device-agnostic — the preview replays
/// them, the PDF writer rasterizes them, a future XPS writer consumes them). Create one per
/// print run; settings changes require a new instance.
/// </summary>
public sealed class KeplerGridPaginator
{
    private readonly KeplerGrid _grid;
    private readonly ExportModel _model;
    private readonly IPrintTextMetrics _metrics;
    private readonly PrintLayout _layout;
    private readonly PrintPageRenderer _renderer;

    /// <summary>Creates the paginator over the grid with the given settings.</summary>
    public KeplerGridPaginator(KeplerGrid grid, PrintSettings? settings = null)
    {
        _grid = grid;
        Settings = settings ?? new PrintSettings { FixedColumnCount = grid.FixedColumnCount };
        var builder = new ExportModelBuilder(grid.CreateExportInputs(new GridExporterOptions
        {
            DetailDepth = 1,
            IncludeColumnHeaders = false,
        }));
        try
        {
            _model = builder.Build();
        }
        finally
        {
            builder.Dispose();
        }

        _metrics = new FormattedTextMetrics(Settings.FontSize);
        var paginator = new PrintPaginator(_model, Settings, _metrics);
        _layout = paginator.Layout;
        _renderer = new PrintPageRenderer(Settings, _metrics, new PrintRenderOptions(grid.AlternatingRows));
    }

    /// <summary>The print settings this paginator was created with.</summary>
    public PrintSettings Settings { get; }

    /// <summary>The exact page count (no estimation — the pagination is computed upfront).</summary>
    public int PageCount => _layout.Pages.Count;

    /// <summary>Renders the page at the 1-based <paramref name="pageNumber"/>.</summary>
    public GridPage GetPage(int pageNumber)
    {
        var page = _layout.Pages[Math.Clamp(pageNumber, 1, _layout.Pages.Count) - 1];
        var context = new PrintPageContext(page.PageNumber, _layout.Pages.Count, page.IsFirst, page.IsLast, Settings.Title);
        return _renderer.Render(_layout, page, _model, context);
    }

    /// <summary>Renders every page in print order.</summary>
    public IReadOnlyList<GridPage> GetAllPages()
    {
        var pages = new List<GridPage>(_layout.Pages.Count);
        for (var i = 1; i <= _layout.Pages.Count; i++)
        {
            pages.Add(GetPage(i));
        }

        return pages;
    }
}
