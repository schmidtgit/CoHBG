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

    /// <summary>
    /// The board edge a team's Spawn Area is on, as the printed map is drawn. A map without Spawn Areas has Team 1 on
    /// the left and the other team on the right.
    /// </summary>
    public BoardSide SpawnSide(TeamId team)
    {
        if (Middle(SpawnArea(team)) is not { } own || Middle(_tiles.Keys) is not { } middle)
            return team.Value == 1 ? BoardSide.Left : BoardSide.Right;
        var (x, y) = own;
        var (mx, my) = middle;
        return Math.Abs(x - mx) >= Math.Abs(y - my)
            ? x < mx ? BoardSide.Left : BoardSide.Right
            : y < my ? BoardSide.Top : BoardSide.Bottom;
    }

    /// <summary>
    /// The hex side that points most nearly from a team's Spawn Area towards the other team's, e.g. East for the team
    /// on the left. A map without Spawn Areas has Team 1 facing East and the other team West.
    /// </summary>
    public HexDirection TowardsEnemySpawn(TeamId team)
    {
        if (Middle(SpawnArea(team)) is not { } own
            || Middle(_tiles.Values.Where(t => t.SpawnArea is { } other && other != team).Select(t => t.Coord)) is not { } enemy)
        {
            return team.Value == 1 ? HexDirection.East : HexDirection.West;
        }
        var angle = Math.Atan2(own.Y - enemy.Y, enemy.X - own.X); // counter-clockwise from East, like HexDirection (y grows down the board)
        return (HexDirection)(((int)Math.Round(angle / (Math.PI / 3)) % 6 + 6) % 6);
    }

    /// <summary>The average position of the hexes' centres, in hex widths across and down the board; null if none.</summary>
    private static (double X, double Y)? Middle(IEnumerable<HexCoord> hexes)
    {
        double x = 0, y = 0;
        var count = 0;
        foreach (var hex in hexes)
        {
            x += hex.Q + hex.R / 2.0;
            y += hex.R * Math.Sqrt(3) / 2;
            count++;
        }
        return count == 0 ? null : (x / count, y / count);
    }
}

/// <summary>An edge of the board as the printed map is drawn.</summary>
public enum BoardSide : byte
{
    Left,
    Right,
    Top,
    Bottom,
}
