using KeplerGrid.Data;

namespace KeplerGrid.Export;

/// <summary>The exporter options shared by the CSV and Excel writers.</summary>
public sealed record GridExporterOptions
{
    /// <summary>How many detail levels below the masters render; 0 exports the masters alone. Default 0 (one detail level exists in v1).</summary>
    public int DetailDepth { get; init; }

    /// <summary>Whether the column-header row is emitted. Default true.</summary>
    public bool IncludeColumnHeaders { get; init; } = true;

    /// <summary>Whether detail rows re-emit their master's values in the master slots. Nested mode only. Default false.</summary>
    public bool RepeatParentData { get; init; }

    /// <summary>Whether the header row shows field names instead of column titles. Default false.</summary>
    public bool UseFieldNamesInHeader { get; init; }

    /// <summary>How many group levels emit their stat rows after the group (0 = none; the root stat row is governed by <see cref="IncludeRootStatRow"/>). Default 0.</summary>
    public int StatFunctionDepth { get; init; }

    /// <summary>Whether the root stat row (the grid's visible stat row, computed over the filtered view) is emitted. Default true.</summary>
    public bool IncludeRootStatRow { get; init; } = true;
}

/// <summary>Everything the builder reads from the grid, assembled once per export (pure inputs; the grid is never mutated). The factory delegates reach the grid's private detail machinery without exposing it.</summary>
internal sealed record ExportInputs(
    DataGridCollectionView View,
    ColumnCollection Columns,
    IReadOnlyList<StatCellConfiguration> StatCells,
    bool Flatten,
    IReadOnlyList<DetailConfiguration> DetailConfigurations,
    DetailConfigurationSelector? DetailConfigurationSelector,
    Func<DetailConfiguration, object, DataGridCollectionView> CreateDetailView,
    GridExporterOptions Options);

/// <summary>
/// Builds the export model: walks all view items — grouped structure included, expansion state
/// ignored, an export always contains everything — recurses into the detail relations gated
/// only by <see cref="GridExporterOptions.DetailDepth"/>, and tracks the model-row ranges each
/// stat computed over (the writers render them as sheet ranges). Pure over its inputs; both
/// file writers consume the model it returns.
/// </summary>
internal sealed class ExportModelBuilder(ExportInputs inputs)
{
    private readonly ExportModel _model = new();
    private readonly List<ExportColumn> _columns = new();
    private readonly List<DataGridCollectionView> _childViews = new();
    private readonly Dictionary<DetailConfiguration, List<ExportColumn>> _detailColumns = new();
    private readonly List<(int From, int To)> _rootRanges = new();
    private int _detailBaseSlot;

    /// <summary>Total slot count: the master slots, plus — in nested mode — the appended detail slots of the grid's visible configurations.</summary>
    private int _slotCount;

    public ExportModel Build()
    {
        var masterColumns = inputs.Columns.Where(c => c.Visible && c.Exportable).ToList();
        for (var slot = 0; slot < masterColumns.Count; slot++)
        {
            var column = masterColumns[slot];
            _columns.Add(new ExportColumn(column.FieldName ?? string.Empty, TitleOf(column), column.ItemProperty, column, slot, inputs.Columns.IndexOf(column)));
        }

        _slotCount = inputs.Flatten ? _columns.Count : _columns.Count + inputs.DetailConfigurations.Sum(c => c.Columns.Count);
        _detailBaseSlot = _columns.Count;

        if (inputs.Options.IncludeColumnHeaders)
        {
            _model.Rows.Add(new ExportHeaderRow(AllColumns()));
        }

        if (inputs.View.IsGrouped)
        {
            foreach (var group in inputs.View.RootGroup.Children)
            {
                ExportGroup(group, ranges: _rootRanges);
            }
        }
        else
        {
            foreach (var item in inputs.View)
            {
                ExportItem(item, group: null, _rootRanges);
            }
        }

        if (inputs.Options.IncludeRootStatRow)
        {
            AppendStatRow(inputs.StatCells, _rootRanges, inputs.View.ToList());
        }

        _model.Columns = AllColumns();
        return _model;
    }

    /// <summary>Dispose the child views created for the export; the adopted grouping/sort collections unhook with them.</summary>
    public void Dispose() => _childViews.ForEach(v => v.Dispose());

    /// <summary>Master slots first, then each visible configuration's detail columns in nested mode (flatten maps into the master slots, so the registry is the master's).</summary>
    private IReadOnlyList<ExportColumn> AllColumns()
    {
        if (inputs.Flatten)
        {
            return _columns;
        }

        var all = new List<ExportColumn>(_columns);
        var slot = _columns.Count;
        foreach (var configuration in inputs.DetailConfigurations)
        {
            for (var position = 0; position < configuration.Columns.Count; position++)
            {
                var column = configuration.Columns[position];
                if (column.Visible && column.Exportable)
                {
                    all.Add(new ExportColumn(column.FieldName ?? string.Empty, column.EffectiveTitle ?? string.Empty, null, column, slot, position));
                }

                slot++;
            }
        }

        return all;
    }

    private void ExportGroup(Group group, List<(int From, int To)> ranges)
    {
        if (group.Description is { } description)
        {
            var property = inputs.View.ItemProperties[description.PropertyName];
            _model.Rows.Add(new ExportGroupHeaderRow(group.Level, TitleOf(description.PropertyName, property), property?.GetDisplayText(group.Key), group.ItemCount));
        }

        // The group's own rows start here; a parent group's ranges continue accumulating — its
        // stat covers its descendants too.
        var entryCount = ranges.Count;

        foreach (var child in group.Children)
        {
            ExportGroup(child, ranges);
        }

        foreach (var item in group.LeafItems)
        {
            ExportItem(item, group, ranges);
        }

        if (inputs.Options.StatFunctionDepth > group.Level && inputs.StatCells.Count > 0 && ranges.Count > entryCount)
        {
            AppendStatRow(inputs.StatCells, ranges.GetRange(entryCount, ranges.Count - entryCount), group.Items.ToList());
        }
    }

    private void ExportItem(object item, Group? group, List<(int From, int To)> ranges)
    {
        var values = ProjectMasterRow(item);
        var rowIndex = _model.Rows.Count;
        _model.Rows.Add(new ExportDataRow(DetailLevel: 0, Item: item, Group: group, Values: values, ParentValues: null));
        ranges.Add((rowIndex, rowIndex));

        if (inputs.Options.DetailDepth < 1)
        {
            return;
        }

        foreach (var configuration in VisibleDetailConfigurations(item))
        {
            var columns = DetailColumns(configuration, item);
            if (columns.Count == 0)
            {
                continue;
            }

            var childView = CreateChildView(configuration, item);
            var children = inputs.Flatten
                ? KeplerGrid.OrderChildrenForFlatten(childView, inputs.View.SortDescriptions.ToList())
                : childView.ToList();

            foreach (var child in children)
            {
                var childValues = ProjectDetailRow(child, columns, configuration, values);
                _model.Rows.Add(new ExportDataRow(
                    DetailLevel: 1,
                    Item: child,
                    Group: group,
                    Values: childValues,
                    inputs.Options.RepeatParentData && !inputs.Flatten ? values : null));
            }
        }
    }

    /// <summary>Master values, typed: the raw item-property value, or the foreign key's display value (the sheet shows names like the screen does).</summary>
    private object?[] ProjectMasterRow(object item)
    {
        var values = new object?[_slotCount];
        foreach (var column in _columns)
        {
            values[column.Slot] = ProjectValue(item, column.ItemProperty);
        }

        return values;
    }

    private object? ProjectValue(object item, ItemProperty? property)
    {
        if (property is null)
        {
            return null;
        }

        var value = property.GetValue(item);
        return property.ForeignKeyConfiguration is { } fk ? fk.GetDisplayValue(value) : value;
    }

    /// <summary>
    /// A detail row's values. Nested mode: the detail columns' own appended slots — and, for
    /// <c>RepeatParentData</c>, the master slots re-emitting the parent's values. Flatten mode:
    /// the detail columns land in the master slots their field names map onto (the T3-3 cell
    /// mapping); unmapped detail columns are dropped.
    /// </summary>
    private object?[] ProjectDetailRow(object child, List<ExportColumn> columns, DetailConfiguration configuration, IReadOnlyList<object?> parentValues)
    {
        var values = new object?[_slotCount];
        if (inputs.Options.RepeatParentData && !inputs.Flatten)
        {
            for (var i = 0; i < parentValues.Count && i < values.Length; i++)
            {
                values[i] = parentValues[i];
            }
        }

        foreach (var column in columns)
        {
            var value = ProjectValue(child, column.ItemProperty);
            if (column.Slot >= 0)
            {
                values[column.Slot] = value;
            }
        }

        return values;
    }

    /// <summary>
    /// The detail section's export columns. Flatten mode: the master's own export columns with
    /// item properties re-resolved against the child schema (a child  field matching a master
    /// column shows under it; fields the child lacks stay blank, and configuration columns
    /// without a master counterpart don't export). Nested mode: the configuration's visible,
    /// exportable columns cloned (the export never mutates the user's configuration) with
    /// properties resolved against a sample child view — once per configuration, the same
    /// one-schema-per-relation limit the nested grids document; a configuration without
    /// declared columns exports no detail fields (declare columns).
    /// </summary>
    private List<ExportColumn> DetailColumns(DetailConfiguration configuration, object master)
    {
        if (_detailColumns.TryGetValue(configuration, out var cached))
        {
            return cached;
        }

        var childView = CreateChildView(configuration, master);
        List<ExportColumn> columns;
        if (inputs.Flatten)
        {
            columns = _columns
                .Select(masterColumn => masterColumn with
                {
                    ItemProperty = string.IsNullOrEmpty(masterColumn.FieldName)
                        ? null
                        : childView.ItemProperties[masterColumn.FieldName],
                })
                .ToList();
        }
        else
        {
            columns = new List<ExportColumn>();
            for (var position = 0; position < configuration.Columns.Count; position++)
            {
                var column = configuration.Columns[position];
                if (!column.Visible || !column.Exportable)
                {
                    continue;
                }

                var property = string.IsNullOrEmpty(column.FieldName) ? null : childView.ItemProperties[column.FieldName];
                var slot = _detailBaseSlot + AppendedOffsetOf(configuration) + position;
                columns.Add(new ExportColumn(column.FieldName ?? string.Empty, column.EffectiveTitle ?? string.Empty, property, column, Slot: slot, SourcePosition: position));
            }
        }

        _detailColumns[configuration] = columns;
        return columns;
    }

    /// <summary>The appended-slot offset of a configuration among the grid's visible ones (declaration order).</summary>
    private int AppendedOffsetOf(DetailConfiguration configuration)
    {
        var offset = 0;
        foreach (var candidate in inputs.DetailConfigurations)
        {
            if (ReferenceEquals(candidate, configuration))
            {
                return offset;
            }

            offset += candidate.Columns.Count;
        }

        return offset;
    }

    /// <summary>One child view per (configuration, master); registered for disposal with the build.</summary>
    private DataGridCollectionView CreateChildView(DetailConfiguration configuration, object master)
    {
        var view = inputs.CreateDetailView(configuration, master);
        _childViews.Add(view);
        return view;
    }

    private IEnumerable<DetailConfiguration> VisibleDetailConfigurations(object item)
    {
        foreach (var description in inputs.View.DetailDescriptions)
        {
            var configuration = inputs.DetailConfigurationSelector?.Invoke(item, description.RelationName)
                ?? inputs.DetailConfigurations.FirstOrDefault(c => string.Equals(c.RelationName, description.RelationName, StringComparison.OrdinalIgnoreCase));
            if (configuration is { Visible: true })
            {
                yield return configuration;
            }
        }
    }

    private int SlotOfFieldName(string fieldName)
    {
        foreach (var column in _columns)
        {
            if (string.Equals(column.FieldName, fieldName, StringComparison.OrdinalIgnoreCase))
            {
                return column.Slot;
            }
        }

        return -1;
    }

    private string TitleOf(Column column) =>
        inputs.Options.UseFieldNamesInHeader ? column.FieldName ?? string.Empty : column.EffectiveTitle ?? column.FieldName ?? string.Empty;

    private string TitleOf(string propertyName, ItemProperty? property)
    {
        var column = _columns.FirstOrDefault(c => string.Equals(c.FieldName, propertyName, StringComparison.OrdinalIgnoreCase));
        if (column is not null)
        {
            return inputs.Options.UseFieldNamesInHeader ? column.FieldName : column.Title ?? propertyName;
        }

        return propertyName;
    }

    /// <summary>The stat row for one scope: each configuration's function computed over the scope's items, placed under the column reading the same item property (else the function's first source property), with the scope's row ranges for the formula writers.</summary>
    private void AppendStatRow(IReadOnlyList<StatCellConfiguration> statCells, List<(int From, int To)> ranges, List<object> items)
    {
        var cells = new List<ExportStatCell>();
        foreach (var configuration in statCells)
        {
            var slot = StatSlotOf(configuration);
            if (slot < 0)
            {
                continue;
            }

            var instance = configuration.Function.CreateInstance();
            instance.Compute(items);
            cells.Add(new ExportStatCell(slot, configuration.Function, configuration.FormatValue(instance.Result), ranges));
        }

        if (cells.Count > 0)
        {
            _model.Rows.Add(new ExportStatRow(DetailLevel: 0, Cells: cells));
        }
    }

    /// <summary>The stat cell's slot: the column reading the configuration's item property (by reference, else by field name), else the function's first source property's column.</summary>
    private int StatSlotOf(StatCellConfiguration configuration)
    {
        if (FindStatSlot(configuration.Property) is { } slot)
        {
            return slot;
        }

        foreach (var source in configuration.Function.Properties)
        {
            if (FindStatSlot(source) is { } fallback)
            {
                return fallback;
            }
        }

        return -1;
    }

    private int? FindStatSlot(ItemProperty property)
    {
        foreach (var column in _columns)
        {
            if (ReferenceEquals(column.ItemProperty, property)
                || string.Equals(column.FieldName, property.Name, StringComparison.OrdinalIgnoreCase))
            {
                return column.Slot;
            }
        }

        return null;
    }
}
