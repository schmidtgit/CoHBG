using CohBoardGame.Model.Content;
using static CohBoardGame.Model.Tests.TestData;

namespace CohBoardGame.Model.Tests;

public class DefensesTests
{
    [Fact]
    public void Barbed_wire_stops_infantry_moving_in_but_they_may_assault_it()
    {
        var s = new GameState(Hexagon(3).Build());
        s.UpdateHex(H(1, 0), h => h with { BarbedWire = true });
        var rifles = s.AddUnit(Riflemen, P1, Team1, H(0, 0));

        Assert.False(Movement.CanStep(s, rifles, H(0, 0), HexDirection.East));
        Assert.True(Movement.CanAssault(s, rifles, H(0, 0), HexDirection.East));

        var range = Movement.RangeOf(s, rifles);
        Assert.False(range.Destinations.ContainsKey(H(1, 0)));
        Assert.Equal(1, range.Assaults[H(1, 0)]);
        Assert.Equal(3, range.Destinations[H(2, 0)]); // must go around the wire
    }

    [Fact]
    public void Barbed_wire_does_not_stop_light_vehicles_and_heavy_vehicles_destroy_it()
    {
        var s = new GameState(Hexagon(3).Build());
        s.UpdateHex(H(1, 0), h => h with { BarbedWire = true, Sandbags = Defenses.SandbagSides(HexDirection.East) });
        var jeep = s.AddUnit(Jeep, P1, Team1, H(0, 1));
        var tank = s.AddUnit(Sherman, P1, Team1, H(0, 0), HexDirection.East);

        Assert.True(Movement.CanStep(s, jeep, H(0, 1), HexDirection.NorthEast));
        Movement.Move(s, Movement.RangeOf(s, tank), H(2, 0));

        Assert.False(s.HasBarbedWire(H(1, 0)));
        Assert.Equal(HexDirectionSet.None, s.HexAt(H(1, 0)).Sandbags);
        Assert.Equal(H(2, 0), s[tank.Id].Hex);
    }

    [Fact]
    public void Tank_traps_stop_vehicles_but_infantry_ignore_them()
    {
        var s = new GameState(Hexagon(3).Build());
        s.UpdateHex(H(1, 0), h => h with { TankTrap = true });
        var rifles = s.AddUnit(Riflemen, P1, Team1, H(0, 0));
        var jeep = s.AddUnit(Jeep, P1, Team1, H(0, 1));

        Assert.True(Movement.CanStep(s, rifles, H(0, 0), HexDirection.East));
        Assert.False(Movement.CanStep(s, jeep, H(0, 1), HexDirection.NorthEast));
        Assert.True(Movement.CanAssault(s, jeep, H(0, 1), HexDirection.NorthEast)); // built traps can be assaulted
    }

    [Fact]
    public void Sandbags_cover_two_adjacent_sides_with_heavy_cover()
    {
        var sides = Defenses.SandbagSides(HexDirection.East);
        Assert.Equal(HexDirectionSet.East | HexDirectionSet.NorthEast, sides);

        var s = new GameState(Hexagon(3).Build());
        s.UpdateHex(H(0, 0), h => h with { Sandbags = sides });
        Assert.Equal(CoverLevel.Heavy, LineOfSight.LineCover(s, H(0, 0), H(3, 0)));
        Assert.Equal(CoverLevel.Heavy, LineOfSight.LineCover(s, H(0, 0), H(2, -2)));
        Assert.Equal(CoverLevel.None, LineOfSight.LineCover(s, H(0, 0), H(-3, 0)));
    }

    [Fact]
    public void Footbridges_carry_infantry_only_through_their_permanent_tank_trap()
    {
        var s = new GameState(Maps.AcrossTheDon.Create());
        foreach (var bridge in new[] { MapLibrary.At(5, 4), MapLibrary.At(6, 6) })
        {
            Assert.True(s.Map[bridge].PermanentTankTrap);
            var from = s.Map.Neighbors(bridge).First(n => s.Map[n].Terrain == Terrain.Open && s.StructureAt(n) == StructureKind.None);
            var into = from.DirectionTo(bridge)!.Value;
            Assert.Equal(!s.Map.IsImpassable(from, into), Movement.CanStep(s, UnitType.Infantry, from, into));
            Assert.False(Movement.CanStep(s, UnitType.LightVehicle, from, into));
        }
    }
}

public class MovementRangeTests
{
    [Fact]
    public void Infantry_moves_three_hexes_on_open_ground()
    {
        var s = new GameState(Hexagon(5).Build());
        var u = s.AddUnit(UsForces.Riflemen, P1, Team1, H(0, 0));
        var range = Movement.RangeOf(s, u);

        Assert.Equal(3, range.Budget);
        Assert.Equal(37, range.Destinations.Count); // 1 + 6 + 12 + 18
        Assert.All(range.Destinations, kv => Assert.Equal(kv.Key.Length, kv.Value));
        Assert.Equal([H(1, 0), H(2, 0), H(3, 0)], range.PathTo(H(3, 0)));
    }

    [Fact]
    public void Spent_cp_shrinks_the_range()
    {
        var s = new GameState(Hexagon(5).Build());
        var u = s.AddUnit(UsForces.Riflemen, P1, Team1, H(0, 0));
        var moved = Movement.Move(s, Movement.RangeOf(s, u), H(2, 0));

        Assert.Equal(2, moved.CpSpent);
        Assert.Equal(7, Movement.RangeOf(s, moved).Destinations.Count);
    }

    [Fact]
    public void Units_move_through_others_but_do_not_end_on_them_and_assault_enemies()
    {
        var s = new GameState(Hexagon(5).Build());
        var u = s.AddUnit(UsForces.Riflemen, P1, Team1, H(0, 0));
        s.AddUnit(UsForces.Riflemen, P1, Team1, H(1, 0));
        s.AddUnit(UsForces.Riflemen, P2, Team2, H(2, 0));
        var range = Movement.RangeOf(s, u);

        Assert.False(range.Destinations.ContainsKey(H(1, 0)));
        Assert.False(range.Destinations.ContainsKey(H(2, 0)));
        Assert.Equal(3, range.Destinations[H(3, 0)]); // straight through both
        Assert.Equal(2, range.Assaults[H(2, 0)]);
        Assert.False(range.Assaults.ContainsKey(H(1, 0)));

        var assaulting = Movement.Move(s, range, H(2, 0));
        Assert.True(assaulting.Has(UnitStatus.Assaulting));
        Assert.Equal(assaulting.Id, s.AssaulterAt(H(2, 0))!.Id);
    }

    [Fact]
    public void Red_lines_and_water_force_detours()
    {
        var s = new GameState(Hexagon(4)
            .SetImpassable(H(0, 0), HexDirection.East, HexDirection.NorthEast, HexDirection.SouthEast)
            .Build());
        var u = s.AddUnit(UsForces.Riflemen, P1, Team1, H(0, 0));
        Assert.Equal(3, Movement.RangeOf(s, u).Destinations[H(1, 0)]); // around: NorthWest, East, SouthEast
    }

    [Fact]
    public void Heavy_vehicle_range_follows_its_facing_rules()
    {
        var s = new GameState(Hexagon(4).Build());
        var tank = s.AddUnit(Sherman, P1, Team1, H(0, 0), HexDirection.East); // Slow: 2 CP
        var range = Movement.RangeOf(s, tank);

        Assert.Equal(2, range.Budget);
        Assert.Equal(1, range.Destinations[H(1, 0)]);
        Assert.Equal(1, range.Destinations[H(0, -1)]);  // rotate right to SouthEast, then reverse
        Assert.Equal(2, range.Destinations[H(2, 0)]);
        Assert.All(range.Destinations.Keys, h => Assert.InRange(h.Length, 0, 2));
    }

    [Fact]
    public void A_heavy_vehicle_can_end_its_step_facing_either_way_and_a_move_can_name_the_facing()
    {
        var s = new GameState(Hexagon(4).Build());
        var tank = s.AddUnit(Sherman, P1, Team1, H(0, 0), HexDirection.East); // Slow: 2 CP
        var range = Movement.RangeOf(s, tank);

        // Forward, then straight on or a tick either way: 1 CP (MOV-5). Never any direction: turning further is a
        // rotation of its own, not part of the move.
        Assert.Equal(new Dictionary<HexDirection, int> { [HexDirection.East] = 1, [HexDirection.NorthEast] = 1, [HexDirection.SouthEast] = 1 },
            range.FacingsAt(H(1, 0)));
        // Turned a tick first, then forward: it can't turn again after.
        Assert.Equal([HexDirection.NorthEast], range.FacingsAt(H(1, -1)).Keys);
        // Two steps: each may turn one tick, so it ends along its way of travel or a tick either side.
        Assert.Equal([HexDirection.East, HexDirection.NorthEast, HexDirection.SouthEast], range.FacingsAt(H(2, 0)).Keys.Order());
        Assert.Empty(range.FacingsAt(H(4, 0))); // out of reach
        Assert.Throws<ArgumentException>(() => range.CostTo(H(1, 0), HexDirection.West));

        var moved = Movement.Move(s, range, H(1, 0), HexDirection.SouthEast);
        Assert.Equal((H(1, 0), HexDirection.SouthEast, 1), (moved.Hex!.Value, moved.Facing!.Value, moved.CpSpent));
    }

    [Fact]
    public void Speed_die_gives_a_free_move_first()
    {
        var s = new GameState(Hexagon(5).Build());
        var jeep = s.AddUnit(Jeep, P1, Team1, H(0, 0));
        var range = Movement.RangeOf(s, jeep);
        Assert.Equal(4, range.Budget);

        var moved = Movement.Move(s, range, H(1, 0));
        Assert.Equal(1, moved.SpeedDiceUsed);
        Assert.Equal(0, moved.CpSpent);
        Assert.Equal(3, Movement.RangeOf(s, moved).Budget);
    }

    [Fact]
    public void Set_up_weapon_teams_and_emplacements_cannot_move()
    {
        var s = new GameState(Hexagon(3).Build());
        var mortar = s.AddUnit(MortarTeam, P1, Team1, H(0, 0));
        s.Put(mortar.With(UnitStatus.NoFire, false) with { Facing = HexDirection.East });
        var bunker = s.AddUnit(MgBunker, P1, Team1, H(2, 0));

        Assert.Equal([H(0, 0)], Movement.RangeOf(s, s[mortar.Id]).Destinations.Keys);
        Assert.Equal([H(2, 0)], Movement.RangeOf(s, bunker).Destinations.Keys);
    }
}

public class VisibilityAndAttackTests
{
    [Fact]
    public void Team_sees_two_hexes_around_each_unit_but_not_past_buildings()
    {
        var s = new GameState(Hexagon(6).AddBuilding(StructureKind.Building, H(1, 0)).Build());
        s.AddUnit(UsForces.Riflemen, P1, Team1, H(0, 0));
        var seen = Visibility.SeenByTeam(s, Team1);

        Assert.Contains(H(1, 0), seen);          // into the building
        Assert.DoesNotContain(H(2, 0), seen);    // not past it
        Assert.Contains(H(0, 2), seen);
        Assert.DoesNotContain(H(0, 3), seen);    // beyond sight 2
        Assert.Empty(Visibility.SeenByTeam(s, Team2));
    }

    [Fact]
    public void Allies_share_what_they_see()
    {
        var s = new GameState(Hexagon(6).Build());
        s.AddUnit(UsForces.Riflemen, P1, Team1, H(-3, 0));
        s.AddUnit(UsForces.Riflemen, P1, Team1, H(3, 0));
        var seen = Visibility.SeenByTeam(s, Team1);
        Assert.Equal(2 * 19, seen.Count); // two separate radius-2 areas
    }

    [Fact]
    public void Retreating_units_do_not_spot()
    {
        var s = new GameState(Hexagon(4).Build());
        var u = s.AddUnit(UsForces.Riflemen, P1, Team1, H(0, 0));
        s.Put(u.With(UnitStatus.Retreating, true));
        Assert.Empty(Visibility.SeenByTeam(s, Team1));
    }

    [Fact]
    public void Threat_range_is_movement_plus_attack_range()
    {
        var s = new GameState(Hexagon(8).Build());
        var u = s.AddUnit(UsForces.Riflemen, P1, Team1, H(0, 0));
        var threat = Attacks.ThreatRange(s, Movement.RangeOf(s, u));
        Assert.Equal(H(0, 0).Within(5).Count(), threat.Count);
    }

    [Fact]
    public void Attacks_stop_at_buildings_and_respect_minimum_range()
    {
        var s = new GameState(Hexagon(6).AddBuilding(StructureKind.Building, H(1, 0)).Build());
        var rifles = s.AddUnit(UsForces.Riflemen, P1, Team1, H(0, 0));
        var mortar = s.AddUnit(MortarTeam, P1, Team1, H(-1, 0));

        var rifleTargets = Attacks.InRangeFrom(s, rifles, H(0, 0)).ToHashSet();
        Assert.Contains(H(1, 0), rifleTargets);
        Assert.DoesNotContain(H(2, 0), rifleTargets);
        Assert.DoesNotContain(H(0, 0), rifleTargets);

        var mortarTargets = Attacks.InRangeFrom(s, mortar, H(-1, 0)).ToHashSet();
        Assert.DoesNotContain(H(0, 0), mortarTargets);  // minimum range 2
        Assert.Contains(H(3, 0), mortarTargets);        // indirect: straight over the building
    }
}

public class FlagTests
{
    [Fact]
    public void Flags_give_their_printed_resources_to_the_team_holding_them()
    {
        var s = new GameState(Hexagon(3)
            .SetControlPoint(H(0, 0), ResourceType.Fuel, ResourceType.Fuel)
            .SetControlPoint(H(1, 0), ResourceType.Manpower, ResourceType.Victory)
            .SetControlPoint(H(2, 0), ResourceType.Munitions)
            .Build());
        s.UpdateHex(H(0, 0), h => h with { Controller = Team1 });
        s.UpdateHex(H(1, 0), h => h with { Controller = Team1 });
        s.UpdateHex(H(2, 0), h => h with { Controller = Team2 });

        Assert.Equal(new ResourceAmounts(Manpower: 1, Fuel: 2, Victory: 1), s.FlagIncome(Team1));
        Assert.Equal(new ResourceAmounts(Munitions: 1), s.FlagIncome(Team2));
        Assert.Equal(Team1, s.FlagAt(H(0, 0)));
    }
}

public class AcrossTheDonTests
{
    private static readonly GameMap Map = Maps.AcrossTheDon.Create();

    /// <summary>180° rotation of the board: the flags and spawns are laid out symmetrically.</summary>
    private static HexCoord Rotate(HexCoord hex)
    {
        var (col, row) = MapLibrary.BoardPosition(hex);
        return MapLibrary.At((row % 2 == 0 ? 11 : 12) - col, 10 - row);
    }

    [Fact]
    public void Board_has_eleven_rows_of_twelve_and_thirteen_hexes()
    {
        Assert.Equal(6 * 12 + 5 * 13, Map.Tiles.Count);
        Assert.Equal(5, Map.SpawnArea(MapLibrary.Team1).Count());
        Assert.Equal(5, Map.SpawnArea(MapLibrary.Team2).Count());
        Assert.Equal(12, Map.ControlPoints.Count());
    }

    [Fact]
    public void Flags_and_spawns_are_point_symmetric()
    {
        foreach (var tile in Map.Tiles)
        {
            var mirror = Map[Rotate(tile.Coord)];
            Assert.Equal(tile.ControlPoint, mirror.ControlPoint);
            Assert.Equal(tile.SpawnArea is null, mirror.SpawnArea is null);
        }
        var total = Map.ControlPoints.Aggregate(default(ResourceAmounts), (sum, t) => sum + t.ControlPoint!.Income);
        Assert.Equal(new ResourceAmounts(Manpower: 6, Fuel: 6, Munitions: 6, Victory: 6), total);
    }

    [Fact]
    public void Barn_is_one_building_with_separate_health_per_hex()
    {
        var s = new GameState(Map);
        HexCoord west = MapLibrary.At(3, 4), east = MapLibrary.At(4, 5), outside = MapLibrary.At(2, 5);

        Assert.Equal(s.BuildingAt(west), s.BuildingAt(east));
        Assert.Equal(0, LineOfSight.BuildingCoverDice(s, east, west));     // attacked from inside the barn
        Assert.Equal(0, LineOfSight.BuildingCoverDice(s, east, east));     // assault
        Assert.Equal(3, LineOfSight.BuildingCoverDice(s, east, outside));

        s.UpdateHex(west, h => h with { StructureDamage = 2, StructureDestroyed = true });
        Assert.Equal(StructureKind.Building, s.StructureAt(east));         // the other hex is unharmed
        Assert.Equal(3, LineOfSight.BuildingCoverDice(s, east, west));     // the ruin is a building of its own
        Assert.Equal(1, LineOfSight.BuildingCoverDice(s, west, outside));
    }

    [Fact]
    public void Every_hex_infantry_can_stand_on_is_reachable_from_both_spawns()
    {
        var s = new GameState(Map);
        var standable = Map.Tiles.Where(t => t.Terrain != Terrain.Water).Select(t => t.Coord).ToHashSet();
        foreach (var team in new[] { MapLibrary.Team1, MapLibrary.Team2 })
        {
            var start = Map.SpawnArea(team).First();
            var seen = new HashSet<HexCoord> { start };
            var queue = new Queue<HexCoord>([start]);
            while (queue.Count > 0)
            {
                var hex = queue.Dequeue();
                foreach (var d in HexDirections.All)
                    if (Movement.CanStep(s, UnitType.Infantry, hex, d) && seen.Add(hex.Neighbor(d)))
                        queue.Enqueue(hex.Neighbor(d));
            }
            Assert.Equal(standable.Count, seen.Count);
        }
    }
}
