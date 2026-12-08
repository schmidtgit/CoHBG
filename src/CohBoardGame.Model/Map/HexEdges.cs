using CohBoardGame.Model.Hexes;

namespace CohBoardGame.Model.Map;

/// <summary>Cover a hex side gives Infantry. The value is the number of bonus Defense Dice.</summary>
public enum CoverLevel : byte
{
    None = 0,
    /// <summary>Yellow line (one dot).</summary>
    Light = 1,
    /// <summary>Green line (two dots).</summary>
    Heavy = 2,
}

/// <summary>
/// What is printed along the six sides of one hex:
/// <list type="bullet">
/// <item>a cover line drawn inside this hex, protecting only this hex;</item>
/// <item>a red impassable line along the edge. It blocks both hexes, so it is always stored on both
/// (<see cref="MapBuilder"/> guarantees this). A side can have both, e.g. heavy cover facing a river.</item>
/// </list>
/// Building lines are not stored here: they follow from the hex's structure.
/// </summary>
public readonly record struct HexEdges
{
    private const int BitsPerSide = 3; // 2 bits cover level + 1 bit impassable
    private readonly uint _bits;

    private HexEdges(uint bits) => _bits = bits;

    public CoverLevel Cover(HexDirection side) => (CoverLevel)((_bits >> Shift(side)) & 0b11);

    public bool IsImpassable(HexDirection side) => ((_bits >> (Shift(side) + 2)) & 1) != 0;

    public HexEdges WithCover(HexDirection side, CoverLevel cover) =>
        new((_bits & ~(0b11u << Shift(side))) | ((uint)cover << Shift(side)));

    public HexEdges WithImpassable(HexDirection side, bool impassable) =>
        new(impassable ? _bits | (1u << (Shift(side) + 2)) : _bits & ~(1u << (Shift(side) + 2)));

    private static int Shift(HexDirection side) => BitsPerSide * (int)side;

    public override string ToString()
    {
        var self = this;
        return string.Join(", ", HexDirections.All
            .Where(d => self.Cover(d) != CoverLevel.None || self.IsImpassable(d))
            .Select(d => $"{d}:{(self.Cover(d) != CoverLevel.None ? self.Cover(d) + " cover" : "")}{(self.IsImpassable(d) ? " impassable" : "")}"));
    }
}
