using System.Collections;
using System.Collections.Specialized;

namespace KeplerGrid.Data;

/// <summary>
/// A lookup table for a key property: maps key values to display objects so a column can show
/// <c>"John Smith"</c> while storing, filtering and grouping on <c>17</c>.
/// </summary>
/// <remarks>
/// <para>
/// Attach to <see cref="ItemProperty.ForeignKeyConfiguration"/>. The grid uses it everywhere a
/// value is shown as text: cells, group headers, the distinct-values checklist, filter editors
/// and search — all through <see cref="ItemProperty.GetDisplayText"/>. Typed comparisons,
/// sorting and grouping keep operating on the raw key. The reverse direction,
/// <see cref="TryGetKey"/>, lets a filter operand typed as a display value resolve to its key
/// (see <see cref="ItemProperty.ResolveFilterOperand"/>).
/// </para>
/// <para>
/// The index is built once on first use and rebuilt when <see cref="ItemsSource"/> changes or,
/// for an <see cref="INotifyCollectionChanged"/> source, when it raises a change.
/// </para>
/// </remarks>
public sealed class ForeignKeyConfiguration
{
    private IEnumerable? _itemsSource;
    private string _valuePath = ".";
    private string _displayMemberPath = ".";
    private Dictionary<object, object>? _index;
    private Dictionary<string, object>? _byDisplay;
    private PropertyAccessor? _valueAccessor;
    private PropertyAccessor? _displayAccessor;
    private Type? _itemType;
    private INotifyCollectionChanged? _notifyingSource;

    /// <summary>The lookup items (e.g. the customers table for an order's <c>CustomerId</c>).</summary>
    public IEnumerable? ItemsSource
    {
        get => _itemsSource;
        set
        {
            if (ReferenceEquals(_itemsSource, value)) return;
            DetachSource();
            _itemsSource = value;
            Invalidate();
            AttachSource();
        }
    }

    /// <summary>Path on a lookup item that yields the key. Default <c>"."</c> (the item itself).</summary>
    public string ValuePath
    {
        get => _valuePath;
        set
        {
            if (_valuePath == value) return;
            _valuePath = value ?? ".";
            Invalidate();
        }
    }

    /// <summary>Path on a lookup item that yields the text to display. Default <c>"."</c> (the item itself).</summary>
    public string DisplayMemberPath
    {
        get => _displayMemberPath;
        set
        {
            if (_displayMemberPath == value) return;
            _displayMemberPath = value ?? ".";
            Invalidate();
        }
    }

    /// <summary>How many times the index has been built. Exposed for diagnostics and tests.</summary>
    public int BuildCount { get; private set; }

    /// <summary>The lookup item for <paramref name="key"/>, or <see langword="null"/> when absent.</summary>
    public object? GetItem(object? key)
    {
        if (key is null) return null;
        return Index.GetValueOrDefault(NormalizeKey(key));
    }

    /// <summary>The display value for <paramref name="key"/>, or <see langword="null"/> when the key is unknown.</summary>
    public object? GetDisplayValue(object? key)
    {
        var item = GetItem(key);
        if (item is null) return null;

        return _displayAccessor is null ? item : _displayAccessor.GetValue(item);
    }

    /// <summary>
    /// Resolves a display text back to its key — the inverse of <see cref="GetDisplayValue"/>, so a
    /// user can type what a cell shows and the grid filters on the key. The match ignores case; when
    /// several lookup items share a display text, the first in source order wins. Keys as they are
    /// stored on the lookup items (e.g. a <see cref="long"/> for an <see cref="int"/> property).
    /// </summary>
    public bool TryGetKey(string? displayText, out object? key)
    {
        key = null;
        if (string.IsNullOrEmpty(displayText) || ByDisplay.Count == 0) return false;

        return ByDisplay.TryGetValue(displayText, out key);
    }

    private Dictionary<object, object> Index => _index ??= Build();

    private Dictionary<string, object> ByDisplay
    {
        get
        {
            // The reverse index is built alongside the forward one.
            _ = Index;
            return _byDisplay!;
        }
    }

    private void Invalidate()
    {
        _index = null;
        _byDisplay = null;
        _valueAccessor = null;
        _displayAccessor = null;
    }

    private Dictionary<object, object> Build()
    {
        BuildCount++;
        var index = new Dictionary<object, object>();
        var byDisplay = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);

        if (_itemsSource is null)
        {
            _byDisplay = byDisplay;
            return index;
        }

        foreach (var item in _itemsSource)
        {
            if (item is null) continue;

            if (_valueAccessor is null)
            {
                var type = item.GetType();
                _itemType = type;
                _valueAccessor = PropertyAccessor.Create(type, PropertyPath.Parse(_valuePath));
                _displayAccessor = PropertyAccessor.Create(type, PropertyPath.Parse(_displayMemberPath));
            }

            var key = _valueAccessor.GetValue(item);
            if (key is null) continue;   // items without a key cannot be looked up

            index[NormalizeKey(key)] = item;

            var display = _displayAccessor is null ? item : _displayAccessor.GetValue(item);
            if (display is not null) byDisplay.TryAdd(display.ToString() ?? string.Empty, key);
        }

        _byDisplay = byDisplay;
        return index;
    }

    /// <summary>
    /// Normalizes numeric keys so an <see cref="int"/> on the item finds a <see cref="long"/> in the
    /// lookup (and vice versa). Everything else is kept as-is.
    /// </summary>
    private static object NormalizeKey(object key) =>
        key is byte or sbyte or short or ushort or int or uint or long or ulong
            ? System.Convert.ToDecimal(key, System.Globalization.CultureInfo.InvariantCulture)
            : key;

    private void AttachSource()
    {
        if (_itemsSource is INotifyCollectionChanged notifying)
        {
            _notifyingSource = notifying;
            notifying.CollectionChanged += (_, _) => Invalidate();
        }
    }

    private void DetachSource()
    {
        _notifyingSource = null;
    }
}

/// <summary>Compares keys by their foreign-key display value; attach to <see cref="ItemProperty.SortComparer"/> to sort a column by what it shows.</summary>
public sealed class ForeignKeyDisplayComparer : IComparer
{
    private readonly ForeignKeyConfiguration _configuration;

    public ForeignKeyDisplayComparer(ForeignKeyConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        _configuration = configuration;
    }

    public int Compare(object? x, object? y)
    {
        if (ReferenceEquals(x, y)) return 0;
        if (x is null) return -1;
        if (y is null) return 1;

        // Unknown keys sort by the raw key after all known keys.
        var dx = _configuration.GetDisplayValue(x);
        var dy = _configuration.GetDisplayValue(y);
        if (dx is null || dy is null)
        {
            if (dx is not null) return -1;
            if (dy is not null) return 1;
            return DefaultValueComparer.Instance.Compare(x, y);
        }

        return DefaultValueComparer.Instance.Compare(dx, dy);
    }
}
