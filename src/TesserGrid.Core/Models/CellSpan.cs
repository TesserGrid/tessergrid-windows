namespace TesserGrid.Core.Models;

public enum GridDirection
{
    Left,
    Right,
    Up,
    Down,
}

public readonly record struct CellSpan
{
    public int RowStart { get; }
    public int RowEnd { get; }
    public int ColStart { get; }
    public int ColEnd { get; }

    public CellSpan(int rowStart, int rowEnd, int colStart, int colEnd)
    {
        RowStart = Math.Max(0, Math.Min(rowStart, rowEnd));
        RowEnd = Math.Max(0, Math.Max(rowStart, rowEnd));
        ColStart = Math.Max(0, Math.Min(colStart, colEnd));
        ColEnd = Math.Max(0, Math.Max(colStart, colEnd));
    }

    public static CellSpan Single(int row, int col) => new(row, row, col, col);

    public int RowCount => RowEnd - RowStart + 1;
    public int ColumnCount => ColEnd - ColStart + 1;
    public int CellCount => RowCount * ColumnCount;
    public bool IsSingleCell => RowStart == RowEnd && ColStart == ColEnd;

    public bool Contains(int row, int col) =>
        row >= RowStart && row <= RowEnd && col >= ColStart && col <= ColEnd;

    public CellSpan Union(CellSpan other) => new(
        Math.Min(RowStart, other.RowStart),
        Math.Max(RowEnd, other.RowEnd),
        Math.Min(ColStart, other.ColStart),
        Math.Max(ColEnd, other.ColEnd));

    public CellSpan Clamp(int rowCount, int colCount)
    {
        var maxRow = Math.Max(0, rowCount - 1);
        var maxCol = Math.Max(0, colCount - 1);
        var rStart = Math.Clamp(RowStart, 0, maxRow);
        var rEnd = Math.Clamp(RowEnd, rStart, maxRow);
        var cStart = Math.Clamp(ColStart, 0, maxCol);
        var cEnd = Math.Clamp(ColEnd, cStart, maxCol);
        return new CellSpan(rStart, rEnd, cStart, cEnd);
    }

    public CellSpan Move(GridDirection direction, int rowCount, int colCount)
    {
        var clamped = Clamp(rowCount, colCount);
        var maxRow = Math.Max(0, rowCount - 1);
        var maxCol = Math.Max(0, colCount - 1);
        return direction switch
        {
            GridDirection.Left => clamped.ColStart > 0
                ? new CellSpan(clamped.RowStart, clamped.RowEnd, clamped.ColStart - 1, clamped.ColEnd - 1)
                : clamped,
            GridDirection.Right => clamped.ColEnd < maxCol
                ? new CellSpan(clamped.RowStart, clamped.RowEnd, clamped.ColStart + 1, clamped.ColEnd + 1)
                : clamped,
            GridDirection.Up => clamped.RowStart > 0
                ? new CellSpan(clamped.RowStart - 1, clamped.RowEnd - 1, clamped.ColStart, clamped.ColEnd)
                : clamped,
            GridDirection.Down => clamped.RowEnd < maxRow
                ? new CellSpan(clamped.RowStart + 1, clamped.RowEnd + 1, clamped.ColStart, clamped.ColEnd)
                : clamped,
            _ => clamped,
        };
    }

    public CellSpan Expand(GridDirection direction, int rowCount, int colCount)
    {
        var clamped = Clamp(rowCount, colCount);
        var maxRow = Math.Max(0, rowCount - 1);
        var maxCol = Math.Max(0, colCount - 1);
        return direction switch
        {
            GridDirection.Left => new CellSpan(clamped.RowStart, clamped.RowEnd, Math.Max(0, clamped.ColStart - 1), clamped.ColEnd),
            GridDirection.Right => new CellSpan(clamped.RowStart, clamped.RowEnd, clamped.ColStart, Math.Min(maxCol, clamped.ColEnd + 1)),
            GridDirection.Up => new CellSpan(Math.Max(0, clamped.RowStart - 1), clamped.RowEnd, clamped.ColStart, clamped.ColEnd),
            GridDirection.Down => new CellSpan(clamped.RowStart, Math.Min(maxRow, clamped.RowEnd + 1), clamped.ColStart, clamped.ColEnd),
            _ => clamped,
        };
    }

    public CellSpan Shrink(GridDirection direction, int rowCount, int colCount)
    {
        var clamped = Clamp(rowCount, colCount);
        return direction switch
        {
            GridDirection.Left => clamped.ColEnd > clamped.ColStart
                ? new CellSpan(clamped.RowStart, clamped.RowEnd, clamped.ColStart, clamped.ColEnd - 1)
                : clamped,
            GridDirection.Right => clamped.ColEnd > clamped.ColStart
                ? new CellSpan(clamped.RowStart, clamped.RowEnd, clamped.ColStart + 1, clamped.ColEnd)
                : clamped,
            GridDirection.Up => clamped.RowEnd > clamped.RowStart
                ? new CellSpan(clamped.RowStart, clamped.RowEnd - 1, clamped.ColStart, clamped.ColEnd)
                : clamped,
            GridDirection.Down => clamped.RowEnd > clamped.RowStart
                ? new CellSpan(clamped.RowStart + 1, clamped.RowEnd, clamped.ColStart, clamped.ColEnd)
                : clamped,
            _ => clamped,
        };
    }
}
