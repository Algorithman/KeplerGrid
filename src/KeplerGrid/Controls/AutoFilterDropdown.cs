using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using KeplerGrid.Data;

namespace KeplerGrid.Controls;

/// <summary>
/// The auto-filter dropdown's content: a select-all/clear-all header over a checklist of the
/// property's distinct values, checked against the property's <see cref="ItemProperty.AutoFilterValues"/>.
/// Every change syncs into the values immediately — the view re-filters live, no apply button.
/// Values show through their display-text projection (a foreign key shows its display value
/// while the checked value stays the key), null gets an explicit "(empty)" row, and the
/// column's <see cref="Column.AutoFilterItemTemplate"/> renders each row's content. Built for
/// one open at a time by the header strip; a reopen rebuilds against the current values.
/// </summary>
public class AutoFilterDropdown : Panel
{
    /// <summary>The text shown for a null value.</summary>
    public const string NullItemText = "(empty)";

    private readonly StackPanel _rows = new();
    private readonly List<(CheckBox Row, object? Value, System.EventHandler<Avalonia.Interactivity.RoutedEventArgs> Handler)> _entries = new();
    private readonly ItemProperty _property;
    private readonly DataGridCollectionView _view;
    private IEqualityComparer<object?> _equality = EqualityComparer<object?>.Default;

    /// <summary>The checklist rows, one per distinct value in display order.</summary>
    public IReadOnlyList<CheckBox> Rows => _entries.Select(e => e.Row).ToList();

    public AutoFilterDropdown(DataGridCollectionView view, ItemProperty property, Column? column)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(property);

        _view = view;
        _property = property;

        var selectAll = CreateCommandButton("Select all");
        var clearAll = CreateCommandButton("Clear all");
        selectAll.Click += (_, _) => SetAllChecked(true);
        clearAll.Click += (_, _) => SetAllChecked(false);

        var commands = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4, 2) };
        commands.Children.Add(selectAll);
        commands.Children.Add(clearAll);

        var scroll = new ScrollViewer
        {
            MaxHeight = 320,
            Margin = new Thickness(4, 0, 4, 4),
            Content = _rows,
        };

        var layout = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(commands, Dock.Top);
        layout.Children.Add(commands);
        layout.Children.Add(scroll);
        Children.Add(layout);

        BuildRows(column);
    }

    private static Button CreateCommandButton(string text) => new()
    {
        Content = text,
        MinHeight = 0,
        Padding = new Thickness(6, 2),
        Margin = new Thickness(0, 0, 6, 0),
        Classes = { "kg-dropdown-command" },
    };

    /// <summary>Builds the checklist rows: the property's distinct values in display order, plus null.</summary>
    private void BuildRows(Column? column)
    {
        var values = _view.GetDistinctValues(_property.Name) ?? [];
        var checkedValues = _property.AutoFilterValues;
        var template = column?.AutoFilterItemTemplate;

        // Same notion of "the same value" as the view's distinct list: a column with an
        // ignore-case comparer has one "Berlin" row, and its checkbox must find that entry.
        _equality = EqualityAdapter.For(_property.DistinctValuesEqualityComparer ?? EqualityComparer<object?>.Default);

        foreach (var value in values)
        {
            var display = value is null ? NullItemText : _property.GetDisplayText(value) ?? string.Empty;
            var checkBox = new CheckBox
            {
                Content = display,
                ContentTemplate = template,
                IsChecked = Contains(checkedValues, value),
                Margin = new Thickness(2, 0),
                MinHeight = 0,
                Classes = { "kg-dropdown-row" },
            };
            System.EventHandler<Avalonia.Interactivity.RoutedEventArgs> handler =
                (_, _) => SyncValue(value, checkBox.IsChecked == true);
            checkBox.IsCheckedChanged += handler;
            _entries.Add((checkBox, value, handler));
            _rows.Children.Add(checkBox);
        }
    }

    /// <summary>Whether <paramref name="value"/> is among the checked values.</summary>
    private bool Contains(IList<object?> values, object? value)
    {
        foreach (var candidate in values)
        {
            if (EqualsValue(candidate, value))
            {
                return true;
            }
        }

        return false;
    }

    private bool EqualsValue(object? a, object? b) =>
        a is null || b is null ? ReferenceEquals(a, b) : _equality.Equals(a, b);

    /// <summary>Syncs one row's state into the property's auto-filter values; the view re-filters live.</summary>
    private void SyncValue(object? value, bool isChecked)
    {
        var values = _property.AutoFilterValues;
        var contains = Contains(values, value);
        if (isChecked && !contains)
        {
            values.Add(value);
        }
        else if (!isChecked && contains)
        {
            // Remove the entry the comparer matched; the list's own Remove would use plain Equals.
            for (var i = 0; i < values.Count; i++)
            {
                if (EqualsValue(values[i], value))
                {
                    values.RemoveAt(i);
                    break;
                }
            }
        }
    }

    /// <summary>Select-all checks every listed value, clear-all empties the checked values.</summary>
    private void SetAllChecked(bool isChecked)
    {
        var values = _property.AutoFilterValues;
        values.Clear();
        if (isChecked)
        {
            var distinct = _view.GetDistinctValues(_property.Name) ?? [];
            foreach (var value in distinct)
            {
                values.Add(value);
            }
        }

        // Reset the rows' visual state with their handlers detached, or already-checked rows
        // would not fire and the handlers would re-sync against the list mid-rebuild.
        foreach (var (row, _, handler) in _entries)
        {
            row.IsCheckedChanged -= handler;
            row.IsChecked = isChecked;
            row.IsCheckedChanged += handler;
        }
    }
}
