using CohBoardGame.Model.Hexes;

namespace CohBoardGame.Model.Content;

/// <summary>
/// The teams of a map and the printed boards' hex positions. The maps themselves are files (<c>Content/Maps</c>,
/// <see cref="Maps"/>); the printed ones were transcribed here before.
/// </summary>
public static class MapLibrary
{
    public static readonly TeamId Team1 = new(1);
    public static readonly TeamId Team2 = new(2);

    /// <summary>
    /// Board position on the Moro River panels (Across the Don, Moro River): column counted from the left edge of the
    /// row, row from the top. Even rows (12 hexes) start half a hex further right than odd rows (13 hexes). Trois Ponts
    /// uses the same positions, so its odd rows, which start half a hex in, begin at column 1.
    /// </summary>
    public static HexCoord At(int column, int row) => new(column - (row + (row & 1)) / 2, row);

    /// <summary>Inverse of <see cref="At"/>.</summary>
    public static (int Column, int Row) BoardPosition(HexCoord hex) => (hex.Q + (hex.R + (hex.R & 1)) / 2, hex.R);
}
