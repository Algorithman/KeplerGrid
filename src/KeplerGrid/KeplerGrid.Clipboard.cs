using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using KeplerGrid.Clipboard;
using KeplerGrid.Controls;

namespace KeplerGrid;

/// <summary>
/// A clipboard format an exporter writes into: a string format carried as text, or a bytes
/// format carried as UTF-8 (the HTML clipboard format on Windows expects raw CF_HTML bytes —
/// a string format would be written as UTF-16 and Excel's reader would refuse it). Equal
/// formats share one dictionary slot.
/// </summary>
public readonly struct ClipboardFormat
{
    private ClipboardFormat(DataFormat<string>? stringFormat, DataFormat<byte[]>? bytesFormat)
    {
        StringFormat = stringFormat;
        BytesFormat = bytesFormat;
    }

    public DataFormat<string>? StringFormat { get; }

    public DataFormat<byte[]>? BytesFormat { get; }

    public string Identifier => StringFormat?.Identifier ?? BytesFormat!.Identifier;

    public static implicit operator ClipboardFormat(DataFormat<string> format) => new(format, null);

    public static implicit operator ClipboardFormat(DataFormat<byte[]> format) => new(null, format);

    public bool Equals(ClipboardFormat other) => Identifier == other.Identifier && (BytesFormat is null) == (other.BytesFormat is null);

    public override bool Equals(object? obj) => obj is ClipboardFormat other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(Identifier, BytesFormat is null);
}

/// <summary>
/// The clipboard half of the grid: Ctrl+C copies the selection to the clipboard in every
/// seeded format at once — tab-separated text, CSV, and an HTML table — with a replaceable
/// exporter per format (<see cref="ClipboardExporters"/>; Avalonia's universal Text format is
/// Unicode text, so Xceed's separate ANSI flavor has no counterpart here). The copied cells
/// carry the display text the cells show, so foreign-key columns copy their display values.
/// With <see cref="AllowDragOut"/> on, dragging already-selected content out of the grid starts
/// a copy-drag carrying the same multi-format transfer.
/// </summary>
public partial class KeplerGrid
{
    /// <summary>The CSV clipboard format: comma-separated with a text qualifier.</summary>
    public static readonly DataFormat<string> CsvClipboardFormat = DataFormat.CreateStringPlatformFormat("CSV");

    /// <summary>The HTML clipboard format: UTF-8 CF_HTML bytes (Excel's reader refuses a UTF-16 string payload).</summary>
    public static readonly DataFormat<byte[]> HtmlClipboardFormat = DataFormat.CreateBytesPlatformFormat("HTML Format");

    /// <summary>Whether dragging selected content out of the grid starts a copy-drag. Off by default — the gesture otherwise belongs to rubber-band selection.</summary>
    public static readonly StyledProperty<bool> AllowDragOutProperty =
        AvaloniaProperty.Register<KeplerGrid, bool>(nameof(AllowDragOut));

    private readonly Dictionary<ClipboardFormat, ClipboardExporter> _clipboardExporters = new()
    {
        [DataFormat.Text] = new CsvClipboardExporter { Separator = '\t' },
        [CsvClipboardFormat] = new CsvClipboardExporter { Separator = ',' },
        [HtmlClipboardFormat] = new HtmlClipboardExporter(),
    };

    /// <summary>How far the pointer must travel before a drag out of the grid begins.</summary>
    private const double DragOutThreshold = 6;

    private PointerPressedEventArgs? _dragOutTrigger;
    private Point _dragOutOrigin;

    /// <summary>The transfer the last drag-out carried; for tests and hosting surfaces.</summary>
    internal DataTransfer? LastDragTransfer { get; private set; }

    /// <summary>The clipboard exporters by format. Seeded with text, CSV and HTML; replace an entry to change what that format carries, remove it to drop the format.</summary>
    public IDictionary<ClipboardFormat, ClipboardExporter> ClipboardExporters => _clipboardExporters;

    /// <summary>Whether dragging selected content out of the grid starts a copy-drag. Default <see langword="false"/>.</summary>
    public bool AllowDragOut
    {
        get => GetValue(AllowDragOutProperty);
        set => SetValue(AllowDragOutProperty, value);
    }

    // ---- Copy -----------------------------------------------------------------------------------

    /// <summary>Whether a copy can happen: at least one exporter and a non-empty selection.</summary>
    public bool CanCopyToClipboard => _clipboardExporters.Count > 0 && HasCopySelection();

    private bool HasCopySelection() =>
        SelectionUnit == SelectionUnit.Cell
            ? _selection.Cells.Count > 0
            : _selection.CoveredRows.Count > 0;

    /// <summary>
    /// Copies the current selection to the clipboard in every seeded format. Returns
    /// <see langword="false"/> when there is nothing to copy or no clipboard.
    /// </summary>
    public bool CopyToClipboard()
    {
        var transfer = CreateClipboardDataTransfer();
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (transfer is null || clipboard is null)
        {
            return false;
        }

        _ = clipboard.SetDataAsync(transfer);
        return true;
    }

    /// <summary>
    /// The selection as a multi-format data transfer: one item carrying every seeded
    /// exporter's payload. <see langword="null"/> without a selection or exporters.
    /// </summary>
    public DataTransfer? CreateClipboardDataTransfer()
    {
        var selection = BuildClipboardSelection();
        if (selection is null || _clipboardExporters.Count == 0)
        {
            return null;
        }

        var item = new DataTransferItem();
        foreach (var (format, exporter) in _clipboardExporters)
        {
            var payload = exporter.Export(selection);
            if (format.BytesFormat is { } bytesFormat)
            {
                item.Set(bytesFormat, Encoding.UTF8.GetBytes(payload));
            }
            else
            {
                item.Set(format.StringFormat!, payload);
            }
        }

        var transfer = new DataTransfer();
        transfer.Add(item);
        return transfer;
    }

    /// <summary>The selected cells as display text: rows for the row selection, the bounding rectangle of the cell ranges for the cell selection; <see langword="null"/> when nothing is selected.</summary>
    private ClipboardExportSelection? BuildClipboardSelection()
    {
        if (Columns.Count == 0)
        {
            return null;
        }

        List<Column> columns;
        List<int> rows;

        if (SelectionUnit == SelectionUnit.Cell && SelectedCellRanges.Count > 0)
        {
            // The bounding rectangle of the selected ranges, by columns-collection position —
            // holes between ranges copy as empty cells.
            var rowMin = int.MaxValue;
            var rowMax = int.MinValue;
            var colMin = int.MaxValue;
            var colMax = int.MinValue;
            foreach (var range in SelectedCellRanges)
            {
                rowMin = Math.Min(rowMin, Math.Min(range.Rows.From, range.Rows.To));
                rowMax = Math.Max(rowMax, Math.Max(range.Rows.From, range.Rows.To));
                colMin = Math.Min(colMin, Math.Min(range.Columns.From, range.Columns.To));
                colMax = Math.Max(colMax, Math.Max(range.Columns.From, range.Columns.To));
            }

            columns = Enumerable.Range(colMin, colMax - colMin + 1).Select(i => Columns[i]).ToList();
            rows = Enumerable.Range(rowMin, rowMax - rowMin + 1).ToList();
        }
        else if (SelectionUnit == SelectionUnit.Row)
        {
            columns = Columns.Where(c => c.Visible).ToList();
            rows = SelectedItemRanges
                .SelectMany(r => Enumerable.Range(Math.Min(r.From, r.To), r.Count))
                .OrderBy(i => i)
                .ToList();
        }
        else
        {
            return null;
        }

        if (rows.Count == 0 || columns.Count == 0)
        {
            return null;
        }

        string? Cell(int viewRow, Column column)
        {
            var property = column.ItemProperty;
            if (property is null)
            {
                return string.Empty;
            }

            return property.GetDisplayText(property.GetValue(_view[viewRow])) ?? string.Empty;
        }

        var titles = columns.Select(c => c.EffectiveTitle ?? c.FieldName ?? string.Empty).ToList();
        var matrix = rows
            .Select(row => (IReadOnlyList<string?>)columns.Select(c => Cell(row, c)).ToList())
            .ToList();

        // The laid-out widths travel with the selection: Excel sizes pasted HTML columns from
        // the markup and applies wrap-text without a hint.
        var widths = columns
            .Select(c => _headersPresenter?.RealizedHeaders.FirstOrDefault(h => ReferenceEquals(h.Column, c))?.Bounds.Width
                ?? (c.Width.IsAbsolute ? c.Width.Value : 80))
            .ToList();
        return new ClipboardExportSelection(titles, matrix, widths);
    }

    // ---- Drag out ---------------------------------------------------------------------------------

    /// <summary>A press landed on selected content and drag-out is on: remember the gesture until it crosses the threshold.</summary>
    private void OnRowsPointerPressedForDragOut(PointerPressedEventArgs e)
    {
        _dragOutTrigger = null;
        if (!AllowDragOut || _clipboardExporters.Count == 0 || !e.GetCurrentPoint(null).Properties.IsLeftButtonPressed)
        {
            return;
        }

        var point = e.GetPosition(_rowsPresenter);
        var hit = _rowsPresenter?.RealizedRows.FirstOrDefault(r => r.Item is not null && r.Bounds.Contains(point));
        if (hit is null || !SelectedAt(hit))
        {
            return;
        }

        _dragOutTrigger = e;
        _dragOutOrigin = e.GetPosition(this);
        return;

        bool SelectedAt(RowContainer row) =>
            SelectionUnit == SelectionUnit.Cell
                ? row.Cells.Any(c => c.Column is { } column && _selection.Cells.Any(range => range.Contains(row.ItemIndex, Columns.IndexOf(column))))
                : _selection.CoveredRows.Any(range => range.Contains(row.ItemIndex));
    }

    private void OnDragOutPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_dragOutTrigger is null)
        {
            return;
        }

        var delta = e.GetPosition(this) - _dragOutOrigin;
        if (Math.Abs(delta.X) < DragOutThreshold && Math.Abs(delta.Y) < DragOutThreshold)
        {
            return;
        }

        var trigger = _dragOutTrigger;
        _dragOutTrigger = null;
        var transfer = CreateClipboardDataTransfer();
        if (transfer is not null)
        {
            LastDragTransfer = transfer;
            _ = DragDrop.DoDragDropAsync(trigger, transfer, DragDropEffects.Copy);
        }
    }

    private void OnDragOutPointerReleased(object? sender, PointerReleasedEventArgs e) => _dragOutTrigger = null;
}
