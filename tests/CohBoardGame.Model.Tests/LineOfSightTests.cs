using static CohBoardGame.Model.Tests.TestData;

namespace CohBoardGame.Model.Tests;

public class LineOfSightTests
{
    private static GameState State(Func<MapBuilder, MapBuilder> setup) => new(setup(Hexagon(8)).Build());

    [Fact]
    public void Open_ground_never_blocks()
    {
        var s = State(b => b);
        Assert.Equal(0, LineOfSight.BuildingLinesCrossed(s, H(0, 0), H(5, -2)));
    }

    [Fact]
    public void Can_see_into_a_building_but_not_past_it()
    {
        var s = State(b => b.AddBuilding(StructureKind.Building, H(2, 0)));
        Assert.Equal(1, LineOfSight.BuildingLinesCrossed(s, H(0, 0), H(2, 0)));
        Assert.False(LineOfSight.IsBlockedByBuildings(s, H(0, 0), H(2, 0)));
        Assert.Equal(2, LineOfSight.BuildingLinesCrossed(s, H(0, 0), H(4, 0)));
        Assert.True(LineOfSight.IsBlockedByBuildings(s, H(0, 0), H(4, 0)));
    }

    [Fact]
    public void Firing_out_of_a_building_ignores_its_own_first_line()
    {
        var s = State(b => b
            .AddBuilding(StructureKind.Building, H(0, 0))
            .AddBuilding(StructureKind.Building, H(3, 0))
            .AddBuilding(StructureKind.Building, H(0, 3)));

        Assert.False(LineOfSight.IsBlockedByBuildings(s, H(0, 0), H(3, 0)));  // building to building
        Assert.True(LineOfSight.IsBlockedByBuildings(s, H(0, 0), H(5, 0)));   // past another building
        Assert.False(LineOfSight.IsBlockedByBuildings(s, H(0, 0), H(0, 2)));  // out into the open
    }

    [Fact]
    public void Multi_hex_building_has_no_inner_lines()
    {
        var s = State(b => b.AddBuilding(StructureKind.Building, H(2, 0), H(3, 0)));
        Assert.Equal(1, LineOfSight.BuildingLinesCrossed(s, H(0, 0), H(3, 0))); // far hex is visible
        Assert.True(LineOfSight.IsBlockedByBuildings(s, H(0, 0), H(4, 0)));
        Assert.Equal(0, LineOfSight.BuildingLinesCrossed(s, H(2, 0), H(3, 0))); // same building
    }

    [Fact]
    public void Destroying_a_hex_splits_it_off_the_multi_hex_building()
    {
        var s = State(b => b.AddBuilding(StructureKind.Building, H(2, 0), H(3, 0)));
        s.UpdateHex(H(2, 0), h => h with { StructureDestroyed = true });
        Assert.Equal(StructureKind.DestroyedBuilding, s.StructureAt(H(2, 0)));
        Assert.Equal(3, LineOfSight.BuildingLinesCrossed(s, H(0, 0), H(3, 0)));
    }

    [Fact]
    public void Destroyed_buildings_still_block_sight()
    {
        var s = State(b => b.AddBuilding(StructureKind.DestroyedBuilding, H(2, 0)));
        Assert.True(LineOfSight.IsBlockedByBuildings(s, H(0, 0), H(4, 0)));
    }

    [Fact]
    public void Line_running_along_the_outside_of_a_building_is_not_blocked()
    {
        // (0,0) -> (2,2) runs along the edges of (1,0)/(0,1) and (2,1)/(1,2).
        var s = State(b => b
            .AddBuilding(StructureKind.Building, H(1, 0))
            .AddBuilding(StructureKind.Building, H(1, 2)));
        Assert.Equal(0, LineOfSight.BuildingLinesCrossed(s, H(0, 0), H(2, 2)));
    }

    [Fact]
    public void Line_running_between_two_separate_buildings_is_not_blocked()
    {
        var s = State(b => b
            .AddBuilding(StructureKind.Building, H(1, 0))
            .AddBuilding(StructureKind.Building, H(0, 1)));
        Assert.Equal(0, LineOfSight.BuildingLinesCrossed(s, H(0, 0), H(1, 1)));
    }

    [Fact]
    public void Line_running_along_the_inner_edge_of_a_multi_hex_building_is_inside_it()
    {
        // (1,0) and (0,1) are one building: the edge between them has no line, it is the building's middle.
        var s = State(b => b.AddBuilding(StructureKind.Building, H(1, 0), H(0, 1)));
        Assert.True(LineOfSight.IsBlockedByBuildings(s, H(0, 0), H(1, 1)));

        var withTarget = State(b => b.AddBuilding(StructureKind.Building, H(1, 0), H(0, 1), H(1, 1)));
        Assert.Equal(1, LineOfSight.BuildingLinesCrossed(withTarget, H(0, 0), H(1, 1)));
    }

    [Fact]
    public void Line_entering_a_building_through_a_corner_and_leaving_the_far_side_is_blocked()
    {
        // Straight through the middle, corner to corner.
        var s = State(b => b.AddBuilding(StructureKind.Building, H(0, 0)));
        Assert.True(LineOfSight.IsBlockedByBuildings(s, H(-1, -1), H(1, 1)));

        // (0,0) -> (4,1) enters (2,0) through a corner and leaves through its SouthEast side.
        var t = State(b => b.AddBuilding(StructureKind.Building, H(2, 0)));
        Assert.True(LineOfSight.IsBlockedByBuildings(t, H(0, 0), H(4, 1)));
    }

    [Fact]
    public void Line_touching_only_a_building_corner_is_not_blocked()
    {
        // (0,0) -> (4,1) touches (1,1) and (3,0) only at a corner.
        var s = State(b => b
            .AddBuilding(StructureKind.Building, H(1, 1))
            .AddBuilding(StructureKind.Building, H(3, 0)));
        Assert.Equal(0, LineOfSight.BuildingLinesCrossed(s, H(0, 0), H(4, 1)));
    }

    [Fact]
    public void Cover_line_protects_only_the_hex_it_is_drawn_in_and_only_from_its_side()
    {
        var s = State(b => b
            .SetCover(H(0, 0), CoverLevel.Heavy, HexDirection.East)
            .SetCover(H(-1, 0), CoverLevel.Light, HexDirection.East)); // drawn in the neighbour, facing (0,0)

        Assert.Equal(CoverLevel.Heavy, LineOfSight.LineCover(s, H(0, 0), H(3, 0)));
        Assert.Equal(CoverLevel.None, LineOfSight.LineCover(s, H(0, 0), H(-3, 0)));
        Assert.Equal(CoverLevel.Light, LineOfSight.LineCover(s, H(-1, 0), H(2, 0)));
        Assert.Equal(CoverLevel.None, LineOfSight.LineCover(s, H(0, 0), H(0, 0))); // assault: same hex
    }

    [Fact]
    public void Barely_touching_a_cover_line_at_a_corner_counts()
    {
        // From (0,0) towards (-1,-1) the line leaves through the corner between the NorthWest and West sides.
        var s = State(b => b.SetCover(H(0, 0), CoverLevel.Light, HexDirection.NorthWest));
        Assert.Equal(CoverLevel.Light, LineOfSight.LineCover(s, H(0, 0), H(-1, -1)));
        Assert.Equal(CoverLevel.Light, LineOfSight.LineCover(s, H(0, 0), H(-3, -3)));
    }

    [Fact]
    public void Sandbags_give_heavy_cover_and_do_not_stack_with_printed_cover()
    {
        var s = State(b => b.SetCover(H(0, 0), CoverLevel.Light, HexDirection.East));
        s.UpdateHex(H(0, 0), h => h with { Sandbags = HexDirectionSet.East | HexDirectionSet.NorthEast });

        Assert.Equal(CoverLevel.Heavy, s.CoverOn(H(0, 0), HexDirection.East));
        Assert.Equal(CoverLevel.Heavy, LineOfSight.LineCover(s, H(0, 0), H(2, -2)));
        Assert.Equal(CoverLevel.None, LineOfSight.LineCover(s, H(0, 0), H(0, 3)));
    }
}
