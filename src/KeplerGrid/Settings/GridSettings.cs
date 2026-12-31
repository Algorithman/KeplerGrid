using System.Xml.Serialization;

namespace KeplerGrid.Settings;

/// <summary>
/// The persisted grid state, one XML object graph. Everything is keyed by field/property name,
/// so a layout survives column set changes: unknown names are skipped, missing columns keep
/// their defaults.
/// </summary>
public sealed class GridSettings
{
    public List<ColumnSetting> Columns { get; set; } = new();

    [XmlAttribute] public int FixedColumnCount { get; set; }

    public List<SortSetting> Sorts { get; set; } = new();

    public List<GroupSetting> Groups { get; set; } = new();

    /// <summary>How per-property criteria combine: "And", "Or" or "None".</summary>
    [XmlAttribute] public string? FilterCriteriaMode { get; set; }

    /// <summary>How per-column auto-filter values combine: "And" or "Or".</summary>
    [XmlAttribute] public string? AutoFilterMode { get; set; }

    public List<FilterSetting> Filters { get; set; } = new();

    public List<StatCellSetting> StatCells { get; set; } = new();
}

/// <summary>One column's persisted presentation state.</summary>
public sealed class ColumnSetting
{
    [XmlAttribute] public string FieldName { get; set; } = "";

    [XmlAttribute] public double WidthValue { get; set; }

    /// <summary>The width unit: "Pixel", "Star" or "Auto".</summary>
    [XmlAttribute] public string WidthUnit { get; set; } = "Star";

    [XmlAttribute] public int Position { get; set; }

    [XmlAttribute] public bool Visible { get; set; } = true;

    [XmlAttribute] public string? Title { get; set; }
}

/// <summary>One sort level, in multi-sort order.</summary>
public sealed class SortSetting
{
    [XmlAttribute] public string PropertyName { get; set; } = "";

    /// <summary>"Ascending", "Descending" or "None".</summary>
    [XmlAttribute] public string Direction { get; set; } = "Ascending";
}

/// <summary>One group level, in level order.</summary>
public sealed class GroupSetting
{
    [XmlAttribute] public string PropertyName { get; set; } = "";

    [XmlAttribute] public string Direction { get; set; } = "Ascending";

    [XmlAttribute] public bool InitiallyExpanded { get; set; }
}

/// <summary>One column's filter: the criterion as its expression text plus the auto-filter values as strings.</summary>
public sealed class FilterSetting
{
    [XmlAttribute] public string PropertyName { get; set; } = "";

    /// <summary>The criterion's expression (the same text the filter row shows); <see langword="null"/> when the column has no criterion.</summary>
    [XmlAttribute] public string? Expression { get; set; }

    public List<string> AutoFilterValues { get; set; } = new();
}

/// <summary>One stat cell: the function by name over a property, with its presentation.</summary>
public sealed class StatCellSetting
{
    [XmlAttribute] public string PropertyName { get; set; } = "";

    /// <summary>The function name ("Sum", "Average", …) — resolved back through the grid's factory map.</summary>
    [XmlAttribute] public string Function { get; set; } = "Count";

    [XmlAttribute] public string? Format { get; set; }

    /// <summary>The culture name; <see langword="null"/> uses the current culture.</summary>
    [XmlAttribute] public string? Culture { get; set; }

    [XmlAttribute] public string? Label { get; set; }

    [XmlAttribute] public string LabelPlacement { get; set; } = "LabelAboveValue";
}
