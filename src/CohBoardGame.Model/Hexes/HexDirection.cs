namespace CohBoardGame.Model.Hexes;

/// <summary>
/// The six sides of a pointy-top hex, which are also the six neighbour directions.
/// Values increase counter-clockwise, so rotating by +1 is one "hex tick" to the left.
/// A facing (heavy vehicles, set-up weapon teams/emplacements) always points at a flat side.
/// </summary>
public enum HexDirection : byte
{
    East = 0,
    NorthEast = 1,
    NorthWest = 2,
    West = 3,
    SouthWest = 4,
    SouthEast = 5,
}

/// <summary>A set of sides, e.g. the sides a sandbag token covers.</summary>
[Flags]
public enum HexDirectionSet : byte
{
    None = 0,
    East = 1,
    NorthEast = 2,
    NorthWest = 4,
    West = 8,
    SouthWest = 16,
    SouthEast = 32,
    All = East | NorthEast | NorthWest | West | SouthWest | SouthEast,
}

public static class HexDirections
{
    public static readonly IReadOnlyList<HexDirection> All =
    [
        HexDirection.East, HexDirection.NorthEast, HexDirection.NorthWest,
        HexDirection.West, HexDirection.SouthWest, HexDirection.SouthEast,
    ];

    private static readonly HexCoord[] Offsets =
    [
        new(1, 0), new(1, -1), new(0, -1), new(-1, 0), new(-1, 1), new(0, 1),
    ];

    public static HexCoord Offset(this HexDirection d) => Offsets[(int)d];

    public static HexDirection Opposite(this HexDirection d) => d.Rotate(3);

    /// <summary>Rotate by hex ticks: positive is counter-clockwise (left), negative is clockwise (right).</summary>
    public static HexDirection Rotate(this HexDirection d, int ticks) => (HexDirection)((((int)d + ticks) % 6 + 6) % 6);

    public static HexDirectionSet ToSet(this HexDirection d) => (HexDirectionSet)(1 << (int)d);

    public static bool Contains(this HexDirectionSet set, HexDirection d) => (set & d.ToSet()) != 0;

    public static IEnumerable<HexDirection> Directions(this HexDirectionSet set) => All.Where(d => set.Contains(d));

    public static bool TryFromOffset(HexCoord offset, out HexDirection direction)
    {
        for (var i = 0; i < Offsets.Length; i++)
        {
            if (Offsets[i] == offset)
            {
                direction = (HexDirection)i;
                return true;
            }
        }
        direction = default;
        return false;
    }
}
