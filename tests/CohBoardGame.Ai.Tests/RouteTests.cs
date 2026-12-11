namespace CohBoardGame.Ai.Tests;

/// <summary>
/// Built wire and tank traps in the AI's way: its distances to flags count them, and spare dice shoot away one that
/// blocks the road to a flag it wants (a played game: Soviet scout cars sat behind Wehrmacht tank traps for rounds).
/// </summary>
public class RouteTests
{
    private static readonly TeamId Ger = MapLibrary.Team1;
    private static readonly TeamId Sov = MapLibrary.Team2;
    private static readonly HexCoord Flag = MapLibrary.At(5, 10);
    private static readonly HexCoord Trap = MapLibrary.At(6, 10);
    private static readonly HexCoord Car = MapLibrary.At(7, 10);

    private static Game NewGame() => new(GameSetup.Create(Maps.AcrossTheDon, Factions.Wehrmacht, Factions.Soviet));

    [Fact]
    public void A_built_tank_trap_slows_vehicles_routes_but_not_infantry_s()
    {
        var state = NewGame().State;
        var w = AiWeights.Default;
        Assert.Equal(2, Routes.For(state, w).DistanceToFlag(Flag, Car, UnitType.LightVehicle));

        state.UpdateHex(Trap, h => h with { TankTrap = true });
        state.UpdateHex(MapLibrary.At(6, 9), h => h with { TankTrap = true });
        var routes = Routes.For(state, w);

        var detoured = routes.DistanceToFlag(Flag, Car, UnitType.LightVehicle);
        Assert.InRange(detoured, 3, 2 + (int)w.DefenseDetour);
        Assert.Equal(2, routes.DistanceToFlag(Flag, Car, UnitType.Infantry));
        Assert.Equal(2, Routes.For(state, w, cleared: Trap).DistanceToFlag(Flag, Car, UnitType.LightVehicle));
    }

    [Fact]
    public void Vehicles_route_round_printed_tank_traps_and_buildings()
    {
        var state = NewGame().State;
        var routes = Routes.For(state, AiWeights.Default);
        var longer = 0;
        foreach (var flag in routes.Flags)
        {
            foreach (var tile in state.Map.Tiles)
            {
                var infantry = routes.DistanceToFlag(flag, tile.Coord, UnitType.Infantry);
                var vehicle = routes.DistanceToFlag(flag, tile.Coord, UnitType.HeavyVehicle);
                Assert.True(vehicle >= infantry, $"{tile.Coord} to {flag}: vehicle {vehicle}, infantry {infantry}");
                if (vehicle > infantry)
                    longer++;
            }
        }
        Assert.True(longer > 0);
    }

    [Fact]
    public void A_unit_with_nothing_to_shoot_clears_a_tank_trap_on_its_way_to_a_flag()
    {
        var game = NewGame();
        var state = game.State;
        var car = state.AddUnit(Soviet.ScoutCar, new PlayerId(2), Sov, Car);
        state.AddUnit(Wehrmacht.Grenadiers, new PlayerId(1), Ger, MapLibrary.At(1, 1));
        state.UpdateHex(Flag, h => h with { Controller = Ger });
        state.UpdateHex(Trap, h => h with { TankTrap = true });
        state.UpdateHex(MapLibrary.At(6, 9), h => h with { TankTrap = true });

        var targets = new HeuristicAi(TestWeights.Soviet, 1).Targets(game, Sov, new HashSet<UnitId>());

        Assert.Contains(targets, a => a.Attacker == car.Id && a.Hex is { } hex && (hex == Trap || hex == MapLibrary.At(6, 9)));
    }

    [Fact]
    public void A_tank_trap_on_a_flag_the_team_holds_is_left_standing()
    {
        var game = NewGame();
        var state = game.State;
        var car = state.AddUnit(Soviet.ScoutCar, new PlayerId(2), Sov, MapLibrary.At(8, 7));
        state.AddUnit(Wehrmacht.Grenadiers, new PlayerId(1), Ger, MapLibrary.At(1, 1));
        var own = MapLibrary.At(7, 7);
        state.UpdateHex(own, h => h with { Controller = Sov, TankTrap = true });

        var targets = new HeuristicAi(TestWeights.Soviet, 1).Targets(game, Sov, new HashSet<UnitId>());

        Assert.DoesNotContain(targets, a => a.Attacker == car.Id && a.Hex == own);
    }

    [Fact]
    public void Defenses_on_a_flag_the_team_holds_are_not_shot_even_when_they_stop_its_own_assault()
    {
        // A suggestion once shot away the person's own tank trap on their own flag, to win an assault there.
        var game = NewGame();
        var state = game.State;
        var own = MapLibrary.At(7, 7);
        state.UpdateHex(own, h => h with { Controller = Sov, TankTrap = true });
        state.AddUnit(Wehrmacht.Grenadiers, new PlayerId(1), Ger, own);
        var car = state.AddUnit(Soviet.ScoutCar, new PlayerId(2), Sov, MapLibrary.At(8, 7));
        state.Put(car.With(UnitStatus.Assaulting, true) with { Hex = own });
        state.AddUnit(Soviet.Conscripts, new PlayerId(2), Sov, MapLibrary.At(8, 6));

        var seen = Visibility.SeenByTeam(state, Sov);
        var plan = Targeting.Plan(state, Sov, AiWeights.Default, seen, attackDefenses: true, thorough: true);

        Assert.DoesNotContain(plan.Assignments, a => a.Hex == own);
    }
}
