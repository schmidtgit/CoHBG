using System.Diagnostics.CodeAnalysis;
using CohBoardGame.Model.Hexes;

namespace CohBoardGame.Model.Map;

/// <summary>
/// The static board: every hex and what is printed on it. Immutable, so one instance is shared by
/// every <see cref="State.GameState"/> (and every clone an AI makes). Build one with <see cref="MapBuilder"/>.
/// </summary>
public sealed class GameMap
{
    private readonly Dictionary<HexCoord, Tile> _tiles;

    internal GameMap(string name, IEnumerable<Tile> tiles)
    {
        Name = name;
        _tiles = tiles.ToDictionary(t => t.Coord);
    }

    public string Name { get; }

    public IReadOnlyCollection<Tile> Tiles => _tiles.Values;

    public bool Contains(HexCoord hex) => _tiles.ContainsKey(hex);

    public Tile this[HexCoord hex] =>
        _tiles.TryGetValue(hex, out var tile) ? tile : throw new KeyNotFoundException($"Hex {hex} is not on map '{Name}'.");

    public bool TryGetTile(HexCoord hex, [MaybeNullWhen(false)] out Tile tile) => _tiles.TryGetValue(hex, out tile);

    /// <summary>Neighbouring hexes that are on the map.</summary>
    public IEnumerable<HexCoord> Neighbors(HexCoord hex) => hex.Neighbors().Where(Contains);

    /// <summary>The cover line printed inside <paramref name="hex"/> on <paramref name="side"/>.</summary>
    public CoverLevel CoverOn(HexCoord hex, HexDirection side) => this[hex].Edges.Cover(side);

    /// <summary>
    /// True if a red line runs along this edge. Red lines are always on both hexes sharing the edge
    /// (<see cref="MapBuilder"/> guarantees it), so crossing is blocked in both directions.
    /// </summary>
    public bool IsImpassable(HexCoord hex, HexDirection side) => this[hex].Edges.IsImpassable(side);

    public IEnumerable<HexCoord> SpawnArea(TeamId team) =>
        _tiles.Values.Where(t => t.SpawnArea == team).Select(t => t.Coord);

    public IEnumerable<Tile> ControlPoints => _tiles.Values.Where(t => t.ControlPoint is not null);
}
