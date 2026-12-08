using CohBoardGame.Model.Hexes;
using CohBoardGame.Model.Map;
using static CohBoardGame.Model.Hexes.HexDirection;
using static CohBoardGame.Model.Map.ResourceType;

namespace CohBoardGame.Model.Content;

/// <summary>Maps transcribed from the printed boards.</summary>
public static class MapLibrary
{
    public static readonly TeamId Team1 = new(1);
    public static readonly TeamId Team2 = new(2);

    /// <summary>
    /// "Across the Don": 11 rows of full hexes on the Moro River panels, alternating 12 hexes (even rows,
    /// starting half a hex in) and 13 hexes (odd rows). Team 1 spawns on the left edge, Team 2 on the right.
    /// Half hexes cut by the board edge are not part of the map.
    /// </summary>
    public static GameMap AcrossTheDon()
    {
        const int rows = 11;
        var b = new MapBuilder("Across the Don");
        for (var row = 0; row < rows; row++)
            for (var col = 0; col < (row % 2 == 0 ? 12 : 13); col++)
                b.AddHex(At(col, row));

        b.SetSpawnArea(Team1, At(0, 1), At(0, 3), At(0, 5), At(0, 7), At(0, 9));
        b.SetSpawnArea(Team2, At(12, 1), At(12, 3), At(12, 5), At(12, 7), At(12, 9));

        // Flags
        b.SetControlPoint(At(6, 0), Manpower, Victory);
        b.SetControlPoint(At(3, 1), Munitions, Munitions);
        b.SetControlPoint(At(9, 1), Manpower, Manpower);
        b.SetControlPoint(At(5, 3), Victory, Munitions);
        b.SetControlPoint(At(9, 3), Fuel, Fuel);
        b.SetControlPoint(At(4, 5), Fuel, Victory);
        b.SetControlPoint(At(8, 5), Fuel, Victory);
        b.SetControlPoint(At(3, 7), Fuel, Fuel);
        b.SetControlPoint(At(7, 7), Victory, Munitions);
        b.SetControlPoint(At(3, 9), Manpower, Manpower);
        b.SetControlPoint(At(9, 9), Munitions, Munitions);
        b.SetControlPoint(At(5, 10), Manpower, Victory);

        // The river. The footbridges at (5,4) and (6,6) are ordinary hexes with a permanent tank trap (below),
        // so only Infantry can cross there.
        b.SetWater(At(2, 0), At(4, 4), At(6, 5), At(7, 6), At(10, 10));

        // Buildings. The two barns are one building each over two hexes (separate health per hex).
        b.AddBuilding(StructureKind.Building, At(3, 4), At(4, 5));
        b.AddBuilding(StructureKind.Building, At(8, 5), At(8, 6));
        b.AddBuilding(StructureKind.Building, At(1, 5));
        b.AddBuilding(StructureKind.Building, At(11, 5));
        b.AddBuilding(StructureKind.DestroyedBuilding, At(6, 4), At(5, 6));

        // Printed tank traps (white star symbol): tank wrecks and footbridges.
        b.SetPermanentTankTrap(At(5, 1), At(5, 4), At(9, 4), At(2, 6), At(6, 6), At(7, 9));

        // Heavy cover (green lines), drawn inside the listed hex.
        var heavy = CoverLevel.Heavy;
        b.SetCover(At(1, 0), heavy, West, SouthWest, SouthEast, East, NorthEast);
        b.SetCover(At(5, 0), heavy, West, SouthWest);
        b.SetCover(At(8, 0), heavy, NorthEast);
        b.SetCover(At(9, 0), heavy, West, SouthWest);
        b.SetCover(At(4, 1), heavy, NorthWest, NorthEast);
        b.SetCover(At(5, 1), heavy, West, SouthWest);
        b.SetCover(At(10, 1), heavy, NorthEast, East);
        b.SetCover(At(5, 2), heavy, West);
        b.SetCover(At(7, 2), heavy, NorthWest, West, SouthWest);
        b.SetCover(At(10, 2), heavy, NorthEast, East, SouthEast, SouthWest);
        b.SetCover(At(4, 3), heavy, NorthWest, West, SouthWest, SouthEast);
        b.SetCover(At(5, 3), heavy, West, SouthWest);
        b.SetCover(At(8, 3), heavy, West, SouthWest, SouthEast);
        b.SetCover(At(9, 4), heavy, West, SouthWest, SouthEast);
        b.SetCover(At(2, 6), heavy, NorthWest, NorthEast, East);
        b.SetCover(At(6, 8), heavy, East);
        b.SetCover(At(4, 7), heavy, NorthWest, NorthEast, East);
        b.SetCover(At(7, 7), heavy, NorthEast, East);
        b.SetCover(At(8, 7), heavy, NorthWest, NorthEast, East, SouthEast);
        b.SetCover(At(0, 8), heavy, NorthWest, NorthEast, East, West);
        b.SetCover(At(5, 8), heavy, NorthWest, NorthEast, East);
        b.SetCover(At(7, 9), heavy, NorthEast, East);
        b.SetCover(At(4, 10), heavy, NorthWest, NorthEast, East);

        // Light cover (yellow lines).
        var light = CoverLevel.Light;
        b.SetCover(At(1, 1), light, NorthWest, NorthEast, East);
        b.SetCover(At(3, 2), light, NorthWest, West);
        b.SetCover(At(4, 2), light, West, SouthWest);
        b.SetCover(At(9, 2), light, West, SouthWest);
        b.SetCover(At(11, 4), light, East, SouthEast);
        b.SetCover(At(0, 6), light, West, SouthWest);
        b.SetCover(At(10, 8), light, West, SouthWest);
        b.SetCover(At(5, 9), light, NorthEast, East);
        b.SetCover(At(6, 9), light, NorthWest, NorthEast);
        b.SetCover(At(8, 9), light, NorthEast, East);
        b.SetCover(At(3, 10), light, NorthEast, East);
        b.SetCover(At(6, 10), light, NorthEast, East);

        // Red impassable lines between land hexes (water hexes are impassable anyway).
        b.SetImpassable(At(2, 1), NorthWest);
        b.SetImpassable(At(4, 1), East);
        b.SetImpassable(At(4, 2), NorthEast, East);
        b.SetImpassable(At(3, 3), NorthEast, East);
        b.SetImpassable(At(2, 6), NorthWest, NorthEast, East);
        b.SetImpassable(At(9, 4), West, SouthWest, SouthEast);
        b.SetImpassable(At(8, 7), NorthEast);
        b.SetImpassable(At(9, 7), West, SouthWest);
        b.SetImpassable(At(7, 8), West, SouthWest);
        b.SetImpassable(At(8, 9), West);

        return b.Build();
    }

    /// <summary>
    /// Board position on "Across the Don": column counted from the left edge of the row, row from the top.
    /// Even rows (12 hexes) start half a hex further right than odd rows (13 hexes).
    /// </summary>
    public static HexCoord At(int column, int row) => new(column - (row + (row & 1)) / 2, row);

    /// <summary>Inverse of <see cref="At"/>.</summary>
    public static (int Column, int Row) BoardPosition(HexCoord hex) => (hex.Q + (hex.R + (hex.R & 1)) / 2, hex.R);
}
