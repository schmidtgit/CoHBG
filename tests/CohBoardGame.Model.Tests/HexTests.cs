using static CohBoardGame.Model.Tests.TestData;

namespace CohBoardGame.Model.Tests;

public class HexCoordTests
{
    [Fact]
    public void Distance_counts_hex_steps()
    {
        Assert.Equal(0, H(2, -1).DistanceTo(H(2, -1)));
        Assert.Equal(3, H(0, 0).DistanceTo(H(3, -1)));
        Assert.Equal(4, H(-2, 1).DistanceTo(H(2, -1)));
    }

    [Fact]
    public void Neighbors_are_the_six_adjacent_hexes()
    {
        var center = H(3, -2);
        var neighbors = center.Neighbors().ToList();
        Assert.Equal(6, neighbors.Distinct().Count());
        Assert.All(neighbors, n => Assert.Equal(1, center.DistanceTo(n)));
        foreach (var d in HexDirections.All)
            Assert.Equal(d, center.DirectionTo(center.Neighbor(d)));
        Assert.Null(center.DirectionTo(center + H(2, 0)));
    }

    [Fact]
    public void Rotation_is_counter_clockwise_for_positive_ticks()
    {
        Assert.Equal(HexDirection.NorthEast, HexDirection.East.Rotate(1));
        Assert.Equal(HexDirection.SouthEast, HexDirection.East.Rotate(-1));
        Assert.Equal(HexDirection.West, HexDirection.East.Opposite());
        Assert.Equal(HexDirection.East, HexDirection.SouthEast.Rotate(1));
    }

    [Fact]
    public void Adjacent_directions_sum_to_the_one_between_them()
    {
        foreach (var d in HexDirections.All)
            Assert.Equal(d.Offset(), d.Rotate(1).Offset() + d.Rotate(-1).Offset());
    }

    [Fact]
    public void Offset_coordinates_round_trip_and_rows_are_horizontal()
    {
        for (var row = -5; row <= 5; row++)
            for (var col = -5; col <= 5; col++)
                Assert.Equal((col, row), HexCoord.FromOffset(col, row).ToOffset());

        // Same row, next column = East neighbour.
        Assert.Equal(HexCoord.FromOffset(3, 1).Neighbor(HexDirection.East), HexCoord.FromOffset(4, 1));
        // Odd rows are shifted right: (0,0)'s SouthEast neighbour is column 0 of row 1.
        Assert.Equal(HexCoord.FromOffset(0, 1), HexCoord.FromOffset(0, 0).Neighbor(HexDirection.SouthEast));
    }
}

public class HexGeometryTests
{
    [Fact]
    public void Straight_line_passes_through_every_hex_on_the_row()
    {
        Assert.Equal([H(0, 0), H(1, 0), H(2, 0), H(3, 0)], HexGeometry.InteriorPath(H(0, 0), H(3, 0)));
    }

    [Fact]
    public void Line_running_along_an_edge_does_not_enter_either_hex_beside_it()
    {
        // (0,0) -> (1,1) runs along the edge between (1,0) and (0,1).
        Assert.Equal([H(0, 0), H(1, 1)], HexGeometry.InteriorPath(H(0, 0), H(1, 1)));
        Assert.Equal([H(0, 0), H(1, 1), H(2, 2)], HexGeometry.InteriorPath(H(0, 0), H(2, 2)));
    }

    [Fact]
    public void Trace_reports_stretches_that_run_along_an_edge()
    {
        Assert.Equal(
            [new LineSection(H(0, 0)), new LineSection(H(0, 1), H(1, 0)), new LineSection(H(1, 1))],
            HexGeometry.Trace(H(0, 0), H(1, 1)));
    }

    [Fact]
    public void Line_through_corners_zigzags_and_skips_hexes_it_only_touches()
    {
        // Passes exactly through two hex corners; (1,1) and (3,0) are only touched at a corner.
        Assert.Equal(
            [H(0, 0), H(1, 0), H(2, 0), H(2, 1), H(3, 1), H(4, 1)],
            HexGeometry.InteriorPath(H(0, 0), H(4, 1)));
    }

    [Fact]
    public void Sides_facing_another_hex()
    {
        Assert.Equal(HexDirectionSet.East, HexGeometry.SidesFacing(H(0, 0), H(3, 0)));
        Assert.Equal(HexDirectionSet.West, HexGeometry.SidesFacing(H(3, 0), H(0, 0)));
        // Leaves through the lower-right corner: touches both sides meeting there.
        Assert.Equal(HexDirectionSet.East | HexDirectionSet.SouthEast, HexGeometry.SidesFacing(H(0, 0), H(1, 1)));
        Assert.Equal(HexDirectionSet.None, HexGeometry.SidesFacing(H(2, 2), H(2, 2)));
    }

    [Fact]
    public void Interior_path_agrees_with_dense_sampling_and_is_reversible()
    {
        var rng = new Random(20261207);
        for (var n = 0; n < 400; n++)
        {
            var a = H(rng.Next(-7, 8), rng.Next(-7, 8));
            var b = H(rng.Next(-7, 8), rng.Next(-7, 8));
            var path = HexGeometry.InteriorPath(a, b);

            Assert.Equal(a, path[0]);
            Assert.Equal(b, path[^1]);
            Assert.Equal(path.Reverse(), HexGeometry.InteriorPath(b, a));
            for (var i = 1; i < path.Count; i++)
                Assert.InRange(path[i - 1].DistanceTo(path[i]), 1, 2); // 2 only when running along an edge

            AssertSubsequence(Sample(a, b), path);
        }
    }

    /// <summary>Hexes found by sampling the line in floating point, skipping points close to an edge.</summary>
    private static List<HexCoord> Sample(HexCoord a, HexCoord b)
    {
        const int steps = 5000;
        var result = new List<HexCoord>();
        for (var i = 0; i <= steps; i++)
        {
            var t = (double)i / steps;
            double x = a.Q + (b.Q - a.Q) * t, z = a.R + (b.R - a.R) * t, y = -x - z;
            var hex = Nearest(x, z);
            double dx = x - hex.Q, dy = y - hex.S, dz = z - hex.R;
            var margin = 1 - Math.Max(Math.Abs(dx - dy), Math.Max(Math.Abs(dy - dz), Math.Abs(dz - dx)));
            if (margin > 1e-9 && (result.Count == 0 || result[^1] != hex))
                result.Add(hex);
        }
        return result;
    }

    private static HexCoord Nearest(double q, double r)
    {
        var s = -q - r;
        double rq = Math.Round(q), rr = Math.Round(r), rs = Math.Round(s);
        double dq = Math.Abs(rq - q), dr = Math.Abs(rr - r), ds = Math.Abs(rs - s);
        if (dq > dr && dq > ds) rq = -rr - rs;
        else if (dr > ds) rr = -rq - rs;
        return H((int)rq, (int)rr);
    }

    private static void AssertSubsequence(IReadOnlyList<HexCoord> sub, IReadOnlyList<HexCoord> full)
    {
        var j = 0;
        foreach (var h in sub)
        {
            while (j < full.Count && full[j] != h) j++;
            Assert.True(j < full.Count, $"Sampled hex {h} missing or out of order in [{string.Join(", ", full)}]");
        }
    }
}
