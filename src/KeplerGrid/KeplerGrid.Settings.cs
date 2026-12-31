using System.Globalization;
using System.Xml.Serialization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using KeplerGrid.Data;
using KeplerGrid.Settings;

namespace KeplerGrid;

/// <summary>
/// Settings persistence: <see cref="SaveUserSettings"/> gathers the grid's state into an XML
/// object graph and hands it to the host-provided <see cref="SettingsRepository"/> under
/// <see cref="SettingsKey"/>; <see cref="LoadUserSettings"/> reads it back and applies it. The
/// scope flags select what is touched — widths (+unit), positions, visibility, titles, the
/// fixed-column count, the multi-sort, the grouping, filter criteria and auto-filter values
/// (criteria travel as their expression text, the same text the filter row shows, and foreign
/// keys ride as display values), and the stat cells. Unknown column or property names are
/// skipped on load, so a layout survives column set changes.
/// </summary>
public partial class KeplerGrid
{
    /// <summary>The repository the settings persist through. <see langword="null"/> (the default): persistence is off.</summary>
    public static readonly StyledProperty<ISettingsRepository?> SettingsRepositoryProperty =
        AvaloniaProperty.Register<KeplerGrid, ISettingsRepository?>(nameof(SettingsRepository));

    /// <summary>Identifies this grid's settings inside the repository.</summary>
    public static readonly StyledProperty<string?> SettingsKeyProperty =
        AvaloniaProperty.Register<KeplerGrid, string?>(nameof(SettingsKey));

    /// <summary>Which parts of the state save and load touch. Default <see cref="UserSettingsScope.All"/>.</summary>
    public static readonly StyledProperty<UserSettingsScope> UserSettingsScopeProperty =
        AvaloniaProperty.Register<KeplerGrid, UserSettingsScope>(nameof(UserSettingsScope),
            defaultValue: UserSettingsScope.All);

    public ISettingsRepository? SettingsRepository
    {
        get => GetValue(SettingsRepositoryProperty);
        set => SetValue(SettingsRepositoryProperty, value);
    }

    public string? SettingsKey
    {
        get => GetValue(SettingsKeyProperty);
        set => SetValue(SettingsKeyProperty, value);
    }

    public UserSettingsScope UserSettingsScope
    {
        get => GetValue(UserSettingsScopeProperty);
        set => SetValue(UserSettingsScopeProperty, value);
    }

    /// <summary>The stat functions the persisted cells can name, by name.</summary>
    private static readonly Dictionary<string, Func<ItemProperty, StatFunction>> StatFunctionFactories = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Count"] = p => Stats.Count(),
        ["Sum"] = Stats.Sum,
        ["Average"] = Stats.Average,
        ["Minimum"] = Stats.Minimum,
        ["Maximum"] = Stats.Maximum,
        ["Median"] = Stats.Median,
        ["Mode"] = Stats.Mode,
        ["StandardDeviation"] = p => Stats.StandardDeviation(p),
        ["Variance"] = p => Stats.Variance(p),
        ["RootMeanSquare"] = Stats.RootMeanSquare,
        ["GeometricMean"] = Stats.GeometricMean,
        ["HarmonicMean"] = Stats.HarmonicMean,
    };

    /// <summary>The culture filter expressions persist and parse back in — one round trip, one culture.</summary>
    private static CultureInfo FilterCulture => CultureInfo.CurrentCulture;

    /// <summary>
    /// Gathers the scoped state into the XML graph and stores it. Returns
    /// <see langword="false"/> when there is no repository, key, or scope to persist.
    /// </summary>
    public bool SaveUserSettings()
    {
        var repository = SettingsRepository;
        var key = SettingsKey;
        if (repository is null || string.IsNullOrEmpty(key) || UserSettingsScope == UserSettingsScope.None)
        {
            return false;
        }

        var settings = GatherSettings();
        var serializer = new XmlSerializer(typeof(GridSettings));
        using var writer = new StringWriter();
        serializer.Serialize(writer, settings);
        repository.Save(key, writer.ToString());
        return true;
    }

    /// <summary>
    /// Reads the stored graph and applies the scoped state. Returns <see langword="false"/>
    /// when there is nothing to load (no repository, key, or payload).
    /// </summary>
    public bool LoadUserSettings()
    {
        var repository = SettingsRepository;
        var key = SettingsKey;
        if (repository is null || string.IsNullOrEmpty(key))
        {
            return false;
        }

        var payload = repository.Load(key);
        if (string.IsNullOrEmpty(payload))
        {
            return false;
        }

        GridSettings settings;
        var serializer = new XmlSerializer(typeof(GridSettings));
        using var reader = new StringReader(payload);
        try
        {
            settings = serializer.Deserialize(reader) as GridSettings ?? new GridSettings();
        }
        catch (InvalidOperationException)
        {
            return false;   // a payload this version cannot read: keep the current state
        }

        if (settings is null)
        {
            return false;
        }

        ApplySettings(settings);
        return true;
    }

    // ---- Gather --------------------------------------------------------------------------------

    internal GridSettings GatherSettings()
    {
        var scope = UserSettingsScope;
        var settings = new GridSettings();

        foreach (var column in Columns)
        {
            if (string.IsNullOrEmpty(column.FieldName))
            {
                continue;
            }

            var columnSetting = new ColumnSetting { FieldName = column.FieldName };
            if ((scope & UserSettingsScope.ColumnWidths) != 0)
            {
                columnSetting.WidthValue = column.Width.Value;
                columnSetting.WidthUnit = column.Width.GridUnitType.ToString();
            }

            if ((scope & UserSettingsScope.ColumnPositions) != 0)
            {
                columnSetting.Position = column.VisiblePosition;
            }

            if ((scope & UserSettingsScope.ColumnVisibility) != 0)
            {
                columnSetting.Visible = column.Visible;
            }

            if ((scope & UserSettingsScope.ColumnTitles) != 0)
            {
                columnSetting.Title = column.Title;
            }

            settings.Columns.Add(columnSetting);
        }

        if ((scope & UserSettingsScope.FixedColumns) != 0)
        {
            settings.FixedColumnCount = FixedColumnCount;
        }

        if ((scope & UserSettingsScope.Sorting) != 0)
        {
            settings.Sorts = _view.SortDescriptions
                .Select(s => new SortSetting { PropertyName = s.PropertyName, Direction = s.Direction.ToString() })
                .ToList();
        }

        if ((scope & UserSettingsScope.Grouping) != 0)
        {
            settings.Groups = GroupDescriptions
                .Select(g => new GroupSetting
                {
                    PropertyName = g.PropertyName,
                    Direction = g.SortDirection.ToString(),
                    InitiallyExpanded = g.InitiallyExpanded,
                })
                .ToList();
        }

        if ((scope & UserSettingsScope.Filters) != 0)
        {
            settings.FilterCriteriaMode = _view.FilterCriteriaMode.ToString();
            settings.AutoFilterMode = _view.AutoFilterMode.ToString();
            foreach (var property in _view.ItemProperties)
            {
                if (property.FilterCriterion is null && property.AutoFilterValues.Count == 0)
                {
                    continue;
                }

                settings.Filters.Add(new FilterSetting
                {
                    PropertyName = property.Name,
                    Expression = property.FilterCriterion?.ToExpression(FilterCulture, property.GetDisplayText),
                    AutoFilterValues = property.AutoFilterValues
                        .Select(v => v?.ToString() ?? string.Empty)
                        .ToList(),
                });
            }
        }

        if ((scope & UserSettingsScope.StatCells) != 0)
        {
            settings.StatCells = _statCells.Select(c => new StatCellSetting
            {
                PropertyName = c.Property.Name,
                Function = c.Function.Name,
                Format = c.Format,
                Culture = c.Culture?.Name,
                Label = c.Label,
                LabelPlacement = c.LabelPlacement.ToString(),
            }).ToList();
        }

        return settings;
    }

    // ---- Apply ---------------------------------------------------------------------------------

    private void ApplySettings(GridSettings settings)
    {
        var scope = UserSettingsScope;
        var columnsByName = Columns.Where(c => !string.IsNullOrEmpty(c.FieldName))
            .GroupBy(c => c.FieldName!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First());

        if ((scope & (UserSettingsScope.ColumnWidths | UserSettingsScope.ColumnPositions
            | UserSettingsScope.ColumnVisibility | UserSettingsScope.ColumnTitles)) != 0)
        {
            foreach (var columnSetting in settings.Columns)
            {
                if (!columnsByName.TryGetValue(columnSetting.FieldName, out var column))
                {
                    continue;   // the layout outlived a removed column
                }

                if ((scope & UserSettingsScope.ColumnWidths) != 0
                    && Enum.TryParse<GridUnitType>(columnSetting.WidthUnit, out var unit))
                {
                    column.Width = new GridLength(columnSetting.WidthValue, unit);
                }

                if ((scope & UserSettingsScope.ColumnPositions) != 0
                    && columnSetting.Position >= 0
                    && column.VisiblePosition >= 0)
                {
                    column.VisiblePosition = columnSetting.Position;   // the setter clamps and moves
                }

                if ((scope & UserSettingsScope.ColumnVisibility) != 0)
                {
                    column.Visible = columnSetting.Visible;
                }

                if ((scope & UserSettingsScope.ColumnTitles) != 0)
                {
                    column.Title = columnSetting.Title;
                }
            }
        }

        if ((scope & UserSettingsScope.FixedColumns) != 0)
        {
            FixedColumnCount = Math.Clamp(settings.FixedColumnCount, 0, Math.Max(0, Columns.Count - 1));
        }

        if ((scope & UserSettingsScope.Sorting) != 0)
        {
            _view.SortDescriptions.Clear();
            foreach (var sort in settings.Sorts)
            {
                if (Enum.TryParse<SortDirection>(sort.Direction, out var direction))
                {
                    _view.SortDescriptions.Add(new SortDescription(sort.PropertyName, direction));
                }
            }
        }

        if ((scope & UserSettingsScope.Grouping) != 0)
        {
            GroupDescriptions.Clear();
            foreach (var group in settings.Groups)
            {
                if (Enum.TryParse<SortDirection>(group.Direction, out var direction))
                {
                    GroupDescriptions.Add(new GroupDescription(group.PropertyName, direction)
                    {
                        InitiallyExpanded = group.InitiallyExpanded,
                    });
                }
            }
        }

        if ((scope & UserSettingsScope.Filters) != 0)
        {
            if (Enum.TryParse<FilterCriteriaMode>(settings.FilterCriteriaMode, out var criteriaMode))
            {
                _view.FilterCriteriaMode = criteriaMode;
            }

            if (Enum.TryParse<AutoFilterMode>(settings.AutoFilterMode, out var autoFilterMode))
            {
                _view.AutoFilterMode = autoFilterMode;
            }

            foreach (var filter in settings.Filters)
            {
                var property = _view.ItemProperties[filter.PropertyName];
                if (property is null)
                {
                    continue;
                }

                if (filter.Expression is { } expression
                    && FilterParser.TryParse(expression, property.DataType, out var criterion, out _,
                        operandResolver: property.ResolveFilterOperand))
                {
                    _view.SetFilterCriterion(filter.PropertyName, criterion);
                }
                else
                {
                    _view.SetFilterCriterion(filter.PropertyName, null);
                }

                property.AutoFilterValues.Clear();
                foreach (var text in filter.AutoFilterValues)
                {
                    if (FilterParser.TryConvert(text, property.DataType, out var value))
                    {
                        property.AutoFilterValues.Add(value);
                    }
                }
            }
        }

        if ((scope & UserSettingsScope.StatCells) != 0)
        {
            _statCells.Clear();
            foreach (var stat in settings.StatCells)
            {
                var property = _view.ItemProperties[stat.PropertyName];
                if (property is null
                    || !StatFunctionFactories.TryGetValue(stat.Function, out var factory))
                {
                    continue;
                }

                // A settings file may carry duplicates for one property and function (an
                // earlier writer appended instead of replacing): keep the first.
                if (_statCells.Any(c => ReferenceEquals(c.Property, property) && c.Function.Name == stat.Function))
                {
                    continue;
                }

                _statCells.Add(new StatCellConfiguration(property, factory(property))
                {
                    Format = stat.Format,
                    Culture = stat.Culture is null ? null : CultureInfo.GetCultureInfo(stat.Culture),
                    Label = stat.Label,
                    LabelPlacement = Enum.TryParse<StatLabelPlacement>(stat.LabelPlacement, out var placement)
                        ? placement
                        : StatLabelPlacement.LabelAboveValue,
                });
            }
        }

        RefreshColumns(allowAutoGenerate: true);
        _view.Refresh();
        RecomputeStats();
        UpdateStatRowVisibility();
    }
}
