using CohBoardGame.Model.Hexes;

namespace CohBoardGame.Model.Map;

/// <summary>Mutable builder for an immutable <see cref="GameMap"/>.</summary>
public sealed class MapBuilder(string name)
{
    private readonly Dictionary<HexCoord, Tile> _tiles = [];
    private int _nextBuildingId;

    /// <summary>A rectangular board addressed in odd-r offset coordinates (see <see cref="HexCoord.FromOffset"/>).</summary>
    public static MapBuilder Rectangle(string name, int columns, int rows) => new MapBuilder(name).AddRectangle(columns, rows);

    public MapBuilder AddHex(HexCoord hex)
    {
        _tiles.TryAdd(hex, new Tile { Coord = hex });
        return this;
    }

    public MapBuilder AddRectangle(int columns, int rows, int firstColumn = 0, int firstRow = 0)
    {
        for (var row = firstRow; row < firstRow + rows; row++)
            for (var col = firstColumn; col < firstColumn + columns; col++)
                AddHex(HexCoord.FromOffset(col, row));
        return this;
    }

    public MapBuilder SetWater(params HexCoord[] hexes) => Update(hexes, t => t with { Terrain = Terrain.Water });

    public MapBuilder SetIce(params HexCoord[] hexes) => Update(hexes, t => t with { Ice = true });

    public MapBuilder SetPermanentTankTrap(params HexCoord[] hexes) => Update(hexes, t => t with { PermanentTankTrap = true });

    public MapBuilder SetSpawnArea(TeamId team, params HexCoord[] hexes) => Update(hexes, t => t with { SpawnArea = team });

    /// <summary>A flag hex worth one of each printed resource icon, e.g. (Fuel, Fuel) or (Manpower, Victory).</summary>
    public MapBuilder SetControlPoint(HexCoord hex, params ResourceType[] icons) =>
        Update([hex], t => t with { ControlPoint = ControlPoint.Of(icons) });

    /// <summary>
    /// Adds one building covering all <paramref name="hexes"/> (several hexes = one multi-hex building).
    /// A destroyed building is always single-hex, so each of its hexes gets its own id.
    /// </summary>
    public MapBuilder AddBuilding(StructureKind kind, params HexCoord[] hexes)
    {
        if (kind == StructureKind.None)
            throw new ArgumentException("Use a real structure kind.", nameof(kind));

        var sharedId = _nextBuildingId++;
        foreach (var hex in hexes)
        {
            var id = kind == StructureKind.DestroyedBuilding ? _nextBuildingId++ : sharedId;
            Update([hex], t => t with { Structure = kind, BuildingId = id });
        }
        return this;
    }

    /// <summary>Draws a cover line inside <paramref name="hex"/> on each of <paramref name="sides"/>. It protects only this hex.</summary>
    public MapBuilder SetCover(HexCoord hex, CoverLevel cover, params HexDirection[] sides)
    {
        foreach (var side in sides)
            Update([hex], t => t with { Edges = t.Edges.WithCover(side, cover) });
        return this;
    }

    /// <summary>Draws a red impassable line along each of these edges. It always applies to both hexes.</summary>
    public MapBuilder SetImpassable(HexCoord hex, params HexDirection[] sides) => SetImpassable(hex, true, sides);

    public MapBuilder RemoveImpassable(HexCoord hex, params HexDirection[] sides) => SetImpassable(hex, false, sides);

    public GameMap Build()
    {
        foreach (var t in _tiles.Values)
        {
            if (t.Terrain != Terrain.Open && t.Structure != StructureKind.None)
                throw new InvalidOperationException($"{t.Terrain} hex {t.Coord} cannot hold a structure.");
            if ((t.Structure == StructureKind.None) != (t.BuildingId is null))
                throw new InvalidOperationException($"Hex {t.Coord}: building id must be set exactly when there is a structure.");
            foreach (var side in HexDirections.All)
            {
                if (t.Edges.IsImpassable(side)
                    && _tiles.TryGetValue(t.Coord.Neighbor(side), out var other)
                    && !other.Edges.IsImpassable(side.Opposite()))
                {
                    throw new InvalidOperationException(
                        $"Red line on {t.Coord} {side} must also be on {other.Coord} {side.Opposite()} (add the hex before drawing the line).");
                }
            }
        }
        return new GameMap(name, _tiles.Values);
    }

    private MapBuilder SetImpassable(HexCoord hex, bool impassable, HexDirection[] sides)
    {
        foreach (var side in sides)
        {
            Update([hex], t => t with { Edges = t.Edges.WithImpassable(side, impassable) });
            var other = hex.Neighbor(side);
            if (_tiles.ContainsKey(other))
                Update([other], t => t with { Edges = t.Edges.WithImpassable(side.Opposite(), impassable) });
        }
        return this;
    }

    private MapBuilder Update(IEnumerable<HexCoord> hexes, Func<Tile, Tile> change)
    {
        foreach (var hex in hexes)
        {
            if (!_tiles.TryGetValue(hex, out var tile))
                throw new ArgumentException($"Hex {hex} has not been added to the map.");
            _tiles[hex] = change(tile);
        }
        return this;
    }
}
