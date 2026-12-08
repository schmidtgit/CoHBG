namespace CohBoardGame.Model.Hexes;

/// <summary>
/// Axial coordinate of a pointy-top hex (flat sides face East/West). The implicit third cube
/// coordinate is <see cref="S"/> = -Q - R. R grows "down" the board, Q grows "right".
/// </summary>
public readonly record struct HexCoord(int Q, int R)
{
    public int S => -Q - R;

    public static HexCoord operator +(HexCoord a, HexCoord b) => new(a.Q + b.Q, a.R + b.R);
    public static HexCoord operator -(HexCoord a, HexCoord b) => new(a.Q - b.Q, a.R - b.R);
    public static HexCoord operator *(HexCoord a, int k) => new(a.Q * k, a.R * k);

    /// <summary>Distance from the origin in hex steps.</summary>
    public int Length => (Math.Abs(Q) + Math.Abs(R) + Math.Abs(S)) / 2;

    /// <summary>Range in the rulebook sense: adjacent hexes are 1 apart.</summary>
    public int DistanceTo(HexCoord other) => (this - other).Length;

    public HexCoord Neighbor(HexDirection direction) => this + direction.Offset();

    public IEnumerable<HexCoord> Neighbors()
    {
        foreach (var d in HexDirections.All)
            yield return Neighbor(d);
    }

    /// <summary>Every hex within <paramref name="radius"/> steps of this one, including itself.</summary>
    public IEnumerable<HexCoord> Within(int radius)
    {
        for (var dq = -radius; dq <= radius; dq++)
            for (var dr = Math.Max(-radius, -dq - radius); dr <= Math.Min(radius, -dq + radius); dr++)
                yield return new HexCoord(Q + dq, R + dr);
    }

    /// <summary>The direction to <paramref name="neighbor"/>, or null if it is not adjacent.</summary>
    public HexDirection? DirectionTo(HexCoord neighbor) =>
        HexDirections.TryFromOffset(neighbor - this, out var d) ? d : null;

    /// <summary>
    /// From "odd-r" offset coordinates (rectangular column/row layout, odd rows shifted right half a hex),
    /// which is how a rectangular map panel is naturally addressed.
    /// </summary>
    public static HexCoord FromOffset(int column, int row) => new(column - (row - (row & 1)) / 2, row);

    public (int Column, int Row) ToOffset() => (Q + (R - (R & 1)) / 2, R);

    public override string ToString() => $"({Q},{R})";
}
