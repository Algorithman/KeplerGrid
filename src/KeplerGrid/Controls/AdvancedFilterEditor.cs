using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using KeplerGrid.Data;
using KeplerGrid.Editing;

namespace KeplerGrid.Controls;

/// <summary>
/// The advanced filter editor: a nested AND/OR tree over one column's
/// <see cref="ItemProperty.FilterCriterion"/>. Groups switch between AND and OR, leaves pick an
/// operator from the type-aware palette and edit their operand through the column's own cell
/// editor (a foreign-key combo, a date picker — whatever the column edits with), and criteria
/// the editor cannot represent load as placeholders that pass through apply unchanged.
/// <see cref="Load"/> fills the tree, <see cref="Apply"/> builds the criterion back.
/// </summary>
public class AdvancedFilterEditor : Panel
{
    private static readonly Dictionary<FilterOperator, string> Labels = new()
    {
        [FilterOperator.Contains] = "contains",
        [FilterOperator.StartsWith] = "starts with",
        [FilterOperator.EndsWith] = "ends with",
        [FilterOperator.EqualTo] = "equals",
        [FilterOperator.DifferentThan] = "is not",
        [FilterOperator.LessThan] = "is less than",
        [FilterOperator.LessThanOrEqual] = "is at most",
        [FilterOperator.GreaterThan] = "is greater than",
        [FilterOperator.GreaterThanOrEqual] = "is at least",
        [FilterOperator.IsNull] = "is null",
        [FilterOperator.IsEmpty] = "is blank",
    };

    /// <summary>What the UI shows for an operator.</summary>
    public static string LabelOf(FilterOperator op) => Labels.TryGetValue(op, out var label) ? label : op.ToString();

    private readonly StackPanel _root = new() { Margin = new Thickness(8), Spacing = 4 };
    private readonly List<(FilterLeafNode Node, CellContainer Host)> _operands = new();

    /// <summary>The column whose criterion the editor edits; set before <see cref="Load"/>.</summary>
    public Column? Column { get; set; }

    /// <summary>Resolves the operand editor a leaf shows — the grid's own resolution, so the column's custom editors apply. <see langword="null"/> falls back to the type's default editor.</summary>
    public Func<Column, CellEditor?>? CellEditorResolver { get; set; }

    /// <summary>The palette the operator boxes offer; <see langword="null"/> follows the column's data shape.</summary>
    public IReadOnlyList<FilterOperator>? Operators { get; set; }

    private FilterNode _rootNode = new FilterGroupNode(isAnd: true);

    /// <summary>Raised after <see cref="Apply"/> built the criterion; the host writes it to the view and closes.</summary>
    public event EventHandler? Applied;

    /// <summary>Raised when the editor's Cancel command is asked for; the host closes without touching the view.</summary>
    public event EventHandler? CancelRequested;

    /// <summary>The editor's OK command: build and report.</summary>
    public System.Windows.Input.ICommand OkCommand { get; }

    /// <summary>The editor's Cancel command: leave everything as it is.</summary>
    public System.Windows.Input.ICommand CancelCommand { get; }

    public AdvancedFilterEditor()
    {
        OkCommand = new RelayCommand(_ => Apply());
        CancelCommand = new RelayCommand(_ => CancelRequested?.Invoke(this, EventArgs.Empty));
        Children.Add(_root);
    }

    private sealed class RelayCommand(Action<object?> execute) : System.Windows.Input.ICommand
    {
        public event EventHandler? CanExecuteChanged
        {
            add { }
            remove { }
        }

        public bool CanExecute(object? parameter) => true;

        public void Execute(object? parameter) => execute(parameter);
    }

    /// <summary>Loads a criterion into the tree; <see langword="null"/> starts with a single empty leaf.</summary>
    public void Load(FilterCriterion? criterion)
    {
        _rootNode = criterion is null
            ? new FilterLeafNode { Operator = FirstOperator() }
            : FilterNode.FromCriterion(criterion);
        Render();
    }

    /// <summary>The criterion the last <see cref="Apply"/> built; the host reads it there — re-entering Apply from Applied would recurse.</summary>
    public FilterCriterion BuiltCriterion { get; private set; } = Filter.MatchAll;

    /// <summary>Syncs the operand editors into the leaves, builds the criterion and raises <see cref="Applied"/>. Idempotent: handlers read <see cref="BuiltCriterion"/>, they do not call back.</summary>
    public FilterCriterion Apply()
    {
        foreach (var (node, host) in _operands)
        {
            node.Operand = host.EditValue;
        }

        var property = Column?.ItemProperty;
        BuiltCriterion = property is null ? Filter.MatchAll : _rootNode.BuildCriterion(property);
        Applied?.Invoke(this, EventArgs.Empty);
        return BuiltCriterion;
    }

    // ---- Rendering ----------------------------------------------------------------------------

    private IReadOnlyList<FilterOperator> Palette() =>
        Operators
        ?? (Column?.ItemProperty is { } property ? AdvancedFilterOperators.For(property) : new[] { FilterOperator.EqualTo });

    /// <summary>The default leaf operator: the first palette entry that actually takes an operand — starting on "is null" would read as a filter that is already set.</summary>
    private FilterOperator FirstOperator() =>
        Palette().FirstOrDefault(op => op is not (FilterOperator.IsNull or FilterOperator.IsEmpty));

    private void Render()
    {
        // Typed operands survive the rebuild: they live in the nodes, the hosts are transient.
        foreach (var (node, host) in _operands)
        {
            node.Operand = host.EditValue;
        }

        _root.Children.Clear();
        _operands.Clear();
        foreach (var child in RenderNode(_rootNode, indent: 0, removable: false))
        {
            _root.Children.Add(child);
        }
    }

    private IEnumerable<Control> RenderNode(FilterNode node, int indent, bool removable)
    {
        switch (node)
        {
            case FilterGroupNode group:
                yield return Row(node, indent, removable, b =>
                {
                    var kind = new ComboBox { MinWidth = 170 };
                    foreach (var (label, value) in new[] { ("all of the following (AND)", true), ("any of the following (OR)", false) })
                    {
                        var item = new ComboBoxItem { Content = label, Tag = value };
                        kind.Items.Add(item);
                        if (value == group.IsAnd)
                        {
                            kind.SelectedItem = item;
                        }
                    }

                    kind.SelectionChanged += (_, _) =>
                        group.IsAnd = kind.SelectedItem is ComboBoxItem { Tag: bool isAnd } && isAnd;
                    b.Children.Add(kind);
                    b.Children.Add(AddButton(group));
                });
                foreach (var child in group.Children)
                {
                    foreach (var control in RenderNode(child, indent + 1, removable: true))
                    {
                        yield return control;
                    }
                }

                break;

            case FilterNotNode not:
                yield return Row(not, indent, removable, b =>
                {
                    b.Children.Add(new TextBlock { Text = "NOT", FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center });
                });
                if (not.Child is { } negated)
                {
                    foreach (var control in RenderNode(negated, indent + 1, removable: true))
                    {
                        yield return control;
                    }
                }

                break;

            case FilterLeafNode leaf:
                yield return Row(node, indent, removable, b =>
                {
                    var operators = new ComboBox { MinWidth = 130 };
                    foreach (var op in Palette())
                    {
                        var item = new ComboBoxItem { Content = LabelOf(op), Tag = op };
                        operators.Items.Add(item);
                        if (op == leaf.Operator)
                        {
                            operators.SelectedItem = item;
                        }
                    }

                    operators.SelectionChanged += (_, _) =>
                    {
                        if (operators.SelectedItem is ComboBoxItem { Tag: FilterOperator op })
                        {
                            leaf.Operator = op;
                            Render();   // the operand editor follows the operator
                        }
                    };
                    b.Children.Add(operators);
                    if (leaf.Operator is not (FilterOperator.IsNull or FilterOperator.IsEmpty))
                    {
                        var host = OperandHost();
                        host.EditValue = leaf.Operand;   // a loaded criterion's operand shows in its editor
                        _operands.Add((leaf, host));
                        b.Children.Add(host);
                    }
                });
                break;

            case FilterPlaceholderNode placeholder:
                yield return Row(node, indent, removable, b =>
                {
                    b.Children.Add(new TextBlock
                    {
                        Text = "not displayable: " + placeholder.Description,
                        Opacity = 0.7,
                        VerticalAlignment = VerticalAlignment.Center,
                        TextWrapping = TextWrapping.Wrap,
                    });
                });
                break;
        }
    }

    private Border Row(FilterNode node, int indent, bool removable, Action<StackPanel> fill)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        fill(content);
        if (removable)
        {
            var remove = new Button { Content = "−", MinWidth = 24, Tag = "Remove" };
            remove.Click += (_, _) =>
            {
                RemoveFromRoot(node);
                Render();
            };
            content.Children.Add(remove);
        }

        return new Border
        {
            Margin = new Thickness(indent * 20, 0, 0, 0),
            Padding = new Thickness(4),
            CornerRadius = new CornerRadius(3),
            Background = Brushes.Transparent,
            Child = content,
        };
    }

    /// <summary>Removes a node from the tree; the root itself never goes.</summary>
    private bool RemoveFromRoot(FilterNode node)
    {
        if (ReferenceEquals(_rootNode, node))
        {
            return false;
        }

        return RemoveNode(_rootNode, node);
    }

    private static bool RemoveNode(FilterNode parent, FilterNode node)
    {
        switch (parent)
        {
            case FilterGroupNode group:
                if (group.Children.Remove(node))
                {
                    return true;
                }

                foreach (var child in group.Children)
                {
                    if (RemoveNode(child, node))
                    {
                        return true;
                    }
                }

                break;
            case FilterNotNode not when not.Child == node:
                not.Child = null;
                return true;
            case FilterNotNode { Child: { } child }:
                return RemoveNode(child, node);
        }

        return false;
    }

    private Button AddButton(FilterGroupNode group)
    {
        var add = new Button { Content = "+", MinWidth = 24, Tag = "Add" };
        add.Click += (_, _) =>
        {
            group.Children.Add(new FilterLeafNode { Operator = FirstOperator() });
            Render();
        };
        return add;
    }

    /// <summary>The operand edits through the column's own cell editor: a standalone cell container carries the editor template and its buffer.</summary>
    private CellContainer OperandHost()
    {
        var column = Column!;
        var editor = CellEditorResolver?.Invoke(column) ?? Editing.DefaultCellEditors.ForType(column.ItemProperty?.DataType, column);
        var host = new CellContainer
        {
            Column = column,
            Width = 160,
            MinHeight = 24,
            VerticalAlignment = VerticalAlignment.Center,
        };
        host.EditorTemplate = editor?.EditTemplate;
        host.IsEditing = true;   // the template applies and binds through CellEditorBinding to the buffer
        return host;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        _root.Measure(availableSize);
        return _root.DesiredSize;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        _root.Arrange(new Rect(finalSize));
        return finalSize;
    }
}
