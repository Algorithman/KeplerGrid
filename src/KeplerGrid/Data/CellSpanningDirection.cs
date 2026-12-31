namespace KeplerGrid.Data;

/// <summary>The directions a column's cells may span across in the flattened-tree layout (the spanning engine arrives with cell spanning).</summary>
public enum CellSpanningDirection
{
    /// <summary>The cell never spans. Default.</summary>
    None,
    /// <summary>The cell spans across rows of the same context.</summary>
    Row,
    /// <summary>The cell spans across columns at its row's position.</summary>
    Column,
    /// <summary>The cell spans across rows and columns.</summary>
    Both
}
