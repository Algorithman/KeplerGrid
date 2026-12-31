using System.Linq;

namespace KeplerGrid.Data;

/// <summary>
/// The advanced filter's operator palette, by the property's data shape: null tests always;
/// comparisons for comparable types; the string operations for text; equal/different for
/// foreign-key columns (their operands resolve through the lookup, so comparisons make little
/// sense). Non-comparable, non-text types get equal/different and the null tests.
/// </summary>
public static class AdvancedFilterOperators
{
    public static IReadOnlyList<FilterOperator> For(ItemProperty property)
    {
        var operators = new List<FilterOperator> { FilterOperator.IsNull, FilterOperator.IsEmpty };

        if (property.ForeignKeyConfiguration is not null)
        {
            operators.Add(FilterOperator.EqualTo);
            operators.Add(FilterOperator.DifferentThan);
            return operators;
        }

        var dataType = Nullable.GetUnderlyingType(property.DataType) ?? property.DataType;
        if (dataType == typeof(string))
        {
            operators.Add(FilterOperator.Contains);
            operators.Add(FilterOperator.StartsWith);
            operators.Add(FilterOperator.EndsWith);
            operators.Add(FilterOperator.EqualTo);
            operators.Add(FilterOperator.DifferentThan);
            return operators;
        }

        if (IsComparable(dataType))
        {
            operators.Add(FilterOperator.EqualTo);
            operators.Add(FilterOperator.DifferentThan);
            operators.Add(FilterOperator.LessThan);
            operators.Add(FilterOperator.LessThanOrEqual);
            operators.Add(FilterOperator.GreaterThan);
            operators.Add(FilterOperator.GreaterThanOrEqual);
            return operators;
        }

        operators.Add(FilterOperator.EqualTo);
        operators.Add(FilterOperator.DifferentThan);
        return operators;
    }

    private static bool IsComparable(Type type) =>
        type == typeof(bool)
        || type == typeof(DateTime) || type == typeof(DateTimeOffset) || type == typeof(TimeSpan)
        || type == typeof(DateOnly) || type == typeof(TimeOnly)
        || type == typeof(int) || type == typeof(long) || type == typeof(short) || type == typeof(byte)
        || type == typeof(uint) || type == typeof(ulong) || type == typeof(ushort) || type == typeof(sbyte)
        || type == typeof(double) || type == typeof(float) || type == typeof(decimal);
}
