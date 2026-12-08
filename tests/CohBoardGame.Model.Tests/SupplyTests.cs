using CohBoardGame.Model.Content;

namespace CohBoardGame.Model.Tests;

public class SupplyTests
{
    private static readonly TeamId T1 = MapLibrary.Team1;
    private static readonly TeamId T2 = MapLibrary.Team2;

    private static Game NewGame() => new(GameSetup.Create(Maps.AcrossTheDon, Factions.Us, Factions.Wehrmacht));

    private static Unit Wounded(Game game, TeamId team, UnitProfile profile, HexCoord hex, int damage, HexDirection? facing = null)
    {
        var unit = game.State.AddUnit(profile, game.Setup[team].Player, team, hex, facing);
        unit = unit with { Health = unit.Health - damage };
        game.State.Put(unit);
        return unit;
    }

    [Fact]
    public void Infantry_in_their_spawn_area_heal_one()
    {
        var game = NewGame();
        var rifles = Wounded(game, T1, UsForces.Riflemen, MapLibrary.At(0, 1), damage: 2);
        var away = Wounded(game, T1, UsForces.Riflemen, MapLibrary.At(3, 5), damage: 2);
        var enemySpawn = Wounded(game, T1, UsForces.Riflemen, MapLibrary.At(12, 1), damage: 2);
        game.EndRound();
        Assert.Equal(3, game.State[rifles.Id].Health);
        Assert.Equal(2, game.State[away.Id].Health);
        Assert.Equal(2, game.State[enemySpawn.Id].Health);
    }

    [Fact]
    public void Reinforce_sources_stack_but_never_past_full_health_and_not_on_itself()
    {
        var game = NewGame();
        var rifles = Wounded(game, T1, UsForces.Riflemen, MapLibrary.At(0, 1), damage: 3);
        game.State.AddUnit(UsForces.Major, game.Setup[T1].Player, T1, MapLibrary.At(1, 1)); // Reinforce, adjacent
        var major2 = Wounded(game, T1, UsForces.Major, MapLibrary.At(4, 6), damage: 1);   // alone: does not heal itself
        game.EndRound();
        Assert.Equal(3, game.State[rifles.Id].Health); // spawn area + Major
        Assert.Equal(2, game.State[major2.Id].Health);

        game.EndRound();
        Assert.Equal(4, game.State[rifles.Id].Health); // capped at full health
    }

    [Fact]
    public void A_reinforce_transport_heals_its_passenger_and_red_lines_block_healing()
    {
        var game = NewGame();
        var jeep = game.State.AddUnit(UsForces.WillysJeep, game.Setup[T1].Player, T1, MapLibrary.At(5, 7)).Purchase(0); // Reinforce
        game.State.Put(jeep);
        var rider = game.State.AddPassenger(UsForces.Riflemen, game.Setup[T1].Player, T1, jeep.Id);
        game.State.Put(rider with { Health = 2 });
        // A Major on the wreck at (2,6): red lines separate it from (2,5), but not from (1,6).
        game.State.AddUnit(UsForces.Major, game.Setup[T1].Player, T1, MapLibrary.At(2, 6));
        var across = Wounded(game, T1, UsForces.Riflemen, MapLibrary.At(2, 5), damage: 1);
        var open = Wounded(game, T1, UsForces.Riflemen, MapLibrary.At(1, 6), damage: 1);
        game.EndRound();
        Assert.Equal(3, game.State[rider.Id].Health);
        Assert.Equal(3, game.State[across.Id].Health);
        Assert.Equal(4, game.State[open.Id].Health);
    }

    [Fact]
    public void Wrenches_repair_adjacent_vehicles_and_emplacements_but_not_their_own_transport()
    {
        var game = NewGame();
        var sherman = Wounded(game, T1, UsForces.Sherman, MapLibrary.At(4, 7), damage: 2, HexDirection.East);
        Wounded(game, T1, UsForces.Riflemen, MapLibrary.At(4, 8), damage: 0); // 1 wrench, adjacent
        var jeep = Wounded(game, T1, UsForces.WillysJeep, MapLibrary.At(7, 3), damage: 1);
        game.State.AddPassenger(UsForces.Riflemen, game.Setup[T1].Player, T1, jeep.Id);
        game.EndRound();
        Assert.Equal(3, game.State[sherman.Id].Health);
        Assert.Equal(1, game.State[jeep.Id].Health);

        var pios = game.State.AddUnit(Okw.Sturmpioneers, game.Setup[T2].Player, T2, MapLibrary.At(9, 6)); // 2 wrenches
        var truck = Wounded(game, T2, Okw.SupplyTruck, MapLibrary.At(10, 6), damage: 1);
        var bunker = Wounded(game, T2, Wehrmacht.Kubelwagen, MapLibrary.At(9, 5), damage: 1);
        game.EndRound();
        Assert.Equal(2, game.State[truck.Id].Health);
        Assert.Equal(2, game.State[bunker.Id].Health);
        Assert.Equal(3, game.State[pios.Id].Health);
    }
}
