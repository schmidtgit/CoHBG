using static CohBoardGame.Model.Tests.TestData;

namespace CohBoardGame.Model.Tests;

public class MovementTests
{
    private static bool Can(GameState s, UnitType t, HexCoord from, HexDirection d) => Movement.CanStep(s, t, from, d);

    [Fact]
    public void Open_ground_is_passable_for_every_mobile_type_but_emplacements_never_move()
    {
        var s = new GameState(Hexagon(2).Build());
        Assert.True(Can(s, UnitType.Infantry, H(0, 0), HexDirection.East));
        Assert.True(Can(s, UnitType.LightVehicle, H(0, 0), HexDirection.East));
        Assert.True(Can(s, UnitType.HeavyVehicle, H(0, 0), HexDirection.East));
        Assert.False(Can(s, UnitType.Emplacement, H(0, 0), HexDirection.East));
    }

    [Fact]
    public void Cannot_leave_the_map_or_enter_water()
    {
        var s = new GameState(Hexagon(2).SetWater(H(1, 0)).Build());
        Assert.False(Can(s, UnitType.Infantry, H(2, 0), HexDirection.East));
        Assert.False(Can(s, UnitType.Infantry, H(0, 0), HexDirection.East));
    }

    [Fact]
    public void Red_line_blocks_crossing_from_both_sides_and_nothing_else()
    {
        var s = new GameState(Hexagon(2).SetImpassable(H(0, 0), HexDirection.East).Build());
        Assert.False(Can(s, UnitType.Infantry, H(0, 0), HexDirection.East));
        Assert.False(Can(s, UnitType.HeavyVehicle, H(1, 0), HexDirection.West));
        Assert.True(Can(s, UnitType.Infantry, H(0, 0), HexDirection.NorthEast));
    }

    [Fact]
    public void Cover_lines_do_not_block_movement()
    {
        var s = new GameState(Hexagon(2).SetCover(H(0, 0), CoverLevel.Heavy, HexDirection.East).Build());
        Assert.True(Can(s, UnitType.HeavyVehicle, H(0, 0), HexDirection.East));
    }

    [Fact]
    public void Barbed_wire_stops_infantry_only()
    {
        var s = new GameState(Hexagon(2).Build());
        s.UpdateHex(H(1, 0), h => h with { BarbedWire = true });
        Assert.False(Can(s, UnitType.Infantry, H(0, 0), HexDirection.East));
        Assert.True(Can(s, UnitType.LightVehicle, H(0, 0), HexDirection.East));
        Assert.True(Can(s, UnitType.HeavyVehicle, H(0, 0), HexDirection.East));
    }

    [Fact]
    public void Tank_traps_built_or_printed_stop_all_vehicles_but_not_infantry()
    {
        var s = new GameState(Hexagon(2).SetPermanentTankTrap(H(1, 0)).Build());
        s.UpdateHex(H(0, 1), h => h with { TankTrap = true });
        foreach (var d in new[] { HexDirection.East, HexDirection.SouthEast })
        {
            Assert.True(Can(s, UnitType.Infantry, H(0, 0), d));
            Assert.False(Can(s, UnitType.LightVehicle, H(0, 0), d));
            Assert.False(Can(s, UnitType.HeavyVehicle, H(0, 0), d));
        }
    }

    [Fact]
    public void Only_infantry_enter_buildings_including_destroyed_ones()
    {
        var s = new GameState(Hexagon(2)
            .AddBuilding(StructureKind.Building, H(1, 0))
            .AddBuilding(StructureKind.DestroyedBuilding, H(0, 1))
            .Build());
        foreach (var d in new[] { HexDirection.East, HexDirection.SouthEast })
        {
            Assert.True(Can(s, UnitType.Infantry, H(0, 0), d));
            Assert.False(Can(s, UnitType.LightVehicle, H(0, 0), d));
            Assert.False(Can(s, UnitType.HeavyVehicle, H(0, 0), d));
        }
    }

    [Fact]
    public void Set_up_weapon_team_must_pack_up_before_moving()
    {
        var s = new GameState(Hexagon(2).Build());
        var mortar = s.AddUnit(MortarTeam, P1, Team1, H(0, 0));
        Assert.True(mortar.Has(UnitStatus.NoFire));
        Assert.True(Movement.CanStep(s, mortar, H(0, 0), HexDirection.East));

        var setUp = mortar.With(UnitStatus.NoFire, false) with { Facing = HexDirection.East };
        Assert.True(setUp.IsSetUp);
        Assert.False(Movement.CanStep(s, setUp, H(0, 0), HexDirection.East));
    }

    [Fact]
    public void Heavy_vehicle_has_twelve_one_cp_steps_reaching_every_neighbour()
    {
        var start = new Pose(H(0, 0), HexDirection.West);
        var steps = Movement.HeavyVehicleSteps(start).ToList();

        Assert.Equal(12, steps.Select(s => s.Result).Distinct().Count());
        Assert.Equal(6, steps.Where(s => s.Moved is not null).Select(s => s.Result.Hex).Distinct().Count());

        // Rulebook 4.1.7 example: forward, then rotate one tick left.
        Assert.Contains(new HeavyVehicleStep(new Pose(H(-1, 0), HexDirection.SouthWest), HexDirection.West), steps);
        // Rotate in place.
        Assert.Contains(new HeavyVehicleStep(new Pose(H(0, 0), HexDirection.NorthWest), null), steps);
        // Going "sideways" requires rotating first, so it ends facing that way.
        Assert.Contains(new HeavyVehicleStep(new Pose(H(0, -1), HexDirection.NorthWest), HexDirection.NorthWest), steps);
        Assert.DoesNotContain(steps, s => s.Result == new Pose(H(0, -1), HexDirection.West));
        // Every move is straight along the facing it ends with, or that facing rotated one tick.
        Assert.All(steps.Where(s => s.Moved is not null), s =>
        {
            var axis = new[] { s.Result.Facing, s.Result.Facing.Opposite() };
            var turnedAxis = new[] { start.Facing, start.Facing.Opposite() };
            Assert.True(axis.Contains(s.Moved!.Value) || turnedAxis.Contains(s.Moved!.Value));
        });
    }
}
