using Avalonia;
using Avalonia.Media;

namespace KeplerGrid.Print;

/// <summary>The order pages are emitted in when the content is wider and taller than one page.</summary>
public enum PrintPageOrder
{
    /// <summary>All horizontal slices of the first row band, then the next band (spreadsheet-style). Default.</summary>
    Horizontal,
    /// <summary>The full height first, then the next horizontal slice.</summary>
    Vertical
}

/// <summary>Paper orientation. Default portrait.</summary>
public enum PrintPageOrientation
{
    Portrait,
    Landscape
}

/// <summary>The page margins, in DIPs (1/96").</summary>
public sealed record PrintMargins(double Left, double Top, double Right, double Bottom)
{
    public static PrintMargins Default => new(36, 36, 36, 36);
}

/// <summary>
/// The print settings shared by the paginator, the preview and the PDF writer. Page size
/// defaults to US Letter at 96 dpi (816×1056); orientation swaps width and height.
/// </summary>
public sealed record PrintSettings
{
    /// <summary>The paper size at 96 dpi. Default US Letter (816×1056).</summary>
    public Size PageSize { get; init; } = new(816, 1056);

    /// <summary>Paper orientation; swaps the page width and height. Default portrait.</summary>
    public PrintPageOrientation Orientation { get; init; } = PrintPageOrientation.Portrait;

    /// <summary>The page margins. Default 36 DIPs (half an inch) on every side.</summary>
    public PrintMargins Margins { get; init; } = PrintMargins.Default;

    /// <summary>The page emission order for multi-slice content. Default horizontal-first.</summary>
    public PrintPageOrder PageOrder { get; init; } = PrintPageOrder.Horizontal;

    /// <summary>How many leading columns repeat on every horizontal slice. Default 0.</summary>
    public int FixedColumnCount { get; init; }

    /// <summary>Whether the column-header band repeats on every page. Default true.</summary>
    public bool RepeatColumnHeaders { get; init; } = true;

    /// <summary>Whether the export's stat row renders (on the last page). Default true.</summary>
    public bool IncludeStatRow { get; init; } = true;

    /// <summary>The 1-based first page of a restricted export; null prints from the first page.</summary>
    public int? PageRangeFrom { get; init; }

    /// <summary>The 1-based last page of a restricted export; null prints to the last page.</summary>
    public int? PageRangeTo { get; init; }

    /// <summary>The document title: the preview window title, the print job name, and the header band's left text. Default "KeplerGrid".</summary>
    public string? Title { get; init; } = "KeplerGrid";

    /// <summary>The print font size in DIPs. Default 12.</summary>
    public double FontSize { get; init; } = 12;

    /// <summary>The oriented page size: <see cref="PageSize"/> with width and height swapped for landscape.</summary>
    public Size OrientedPageSize => Orientation == PrintPageOrientation.Landscape
        ? new Size(PageSize.Height, PageSize.Width)
        : PageSize;

    /// <summary>The drawable area inside the margins, on the oriented page.</summary>
    public Rect ImageableArea
    {
        get
        {
            var page = OrientedPageSize;
            return new Rect(
                Margins.Left,
                Margins.Top,
                Math.Max(0, page.Width - Margins.Left - Margins.Right),
                Math.Max(0, page.Height - Margins.Top - Margins.Bottom));
        }
    }
}

/// <summary>The per-page context the header and footer bands render from.</summary>
public sealed record PrintPageContext(int PageNumber, int PageCount, bool IsFirst, bool IsLast, string? Title);

/// <summary>One printed page: its oriented paper size and the drawing that fills it.</summary>
public sealed record GridPage(Size PageSize, Drawing Page);

/// <summary>The shared text-measurement seam: the paginator plans page breaks with it, the renderer draws with it. Production wraps <c>FormattedText</c>; tests inject fixed metrics.</summary>
public interface IPrintTextMetrics
{
    /// <summary>The line height of the print font at its configured size.</summary>
    double LineHeight { get; }

    /// <summary>The rendered width of a text run.</summary>
    double MeasureWidth(string text);

    /// <summary>Trims a text run to fit <paramref name="maxWidth"/> (ellipsis when trimmed).</summary>
    string Trim(string text, double maxWidth);
}
