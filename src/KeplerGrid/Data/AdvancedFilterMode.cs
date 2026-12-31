namespace KeplerGrid.Data;

/// <summary>How the advanced filter relates to the column's auto-filter values.</summary>
public enum AdvancedFilterMode
{
    /// <summary>No advanced filter: the entry point is unavailable.</summary>
    None,

    /// <summary>Advanced criteria apply in addition to the column's auto-filter values. Default.</summary>
    WithAutoFilter,

    /// <summary>The advanced criterion is the column's whole filter: applying it clears the column's auto-filter values.</summary>
    Always,
}
