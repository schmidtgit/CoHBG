using static CohBoardGame.Model.Tests.TestData;

namespace CohBoardGame.Model.Tests;

public class FiringArcTests
{
    private static IEnumerable<HexCoord> Ring(HexCoord center, int radius)
    {
        for (var q = -radius; q <= radius; q++)
            for (var r = -radius; r <= radius; r++)
                if (H(q, r).Length == radius)
                    yield return center + H(q, r);
    }

    [Fact]
    public void Arc_is_own_hex_plus_front_hex_but_not_the_side_neighbours()
    {
        Assert.True(FiringArc.Contains(H(0, 0), HexDirection.East, H(0, 0)));
        Assert.True(FiringArc.Contains(H(0, 0), HexDirection.East, H(1, 0)));
        Assert.False(FiringArc.Contains(H(0, 0), HexDirection.East, H(1, -1)));
        Assert.False(FiringArc.Contains(H(0, 0), HexDirection.East, H(0, 1)));
        Assert.False(FiringArc.Contains(H(0, 0), HexDirection.East, H(-1, 0)));
    }

    [Fact]
    public void Arc_widens_by_two_hexes_per_range_in_every_facing()
    {
        var origin = H(2, -1);
        foreach (var facing in HexDirections.All)
            for (var k = 1; k <= 6; k++)
                Assert.Equal(2 * k - 1, Ring(origin, k).Count(h => FiringArc.Contains(origin, facing, h)));
    }

    [Fact]
    public void Overwatch_figure_has_nine_arc_hexes_within_range_three()
    {
        // Rulebook 4.1.4 figure: 1 + 3 + 5 highlighted hexes in front of the MG.
        var inArc = Enumerable.Range(1, 3).SelectMany(k => Ring(H(0, 0), k))
            .Where(h => FiringArc.Contains(H(0, 0), HexDirection.NorthWest, h))
            .ToList();
        Assert.Equal(9, inArc.Count);
        Assert.Contains(H(0, -3), inArc);   // straight ahead at range 3
        Assert.Contains(H(-2, -1), inArc);  // left edge of the cone at range 3
        Assert.Contains(H(2, -3), inArc);   // right edge of the cone at range 3
        Assert.DoesNotContain(H(-3, 0), inArc);
        Assert.DoesNotContain(H(-1, 0), inArc); // side neighbours are outside
        Assert.DoesNotContain(H(1, -1), inArc);
    }

    [Fact]
    public void Frontal_armor_needs_the_attacker_in_the_arc_and_not_on_the_same_hex()
    {
        Assert.True(FiringArc.FrontalArmorApplies(H(0, 0), HexDirection.West, H(-3, 1)));
        Assert.False(FiringArc.FrontalArmorApplies(H(0, 0), HexDirection.West, H(3, 0)));
        Assert.False(FiringArc.FrontalArmorApplies(H(0, 0), HexDirection.West, H(0, 0)));
    }
}
