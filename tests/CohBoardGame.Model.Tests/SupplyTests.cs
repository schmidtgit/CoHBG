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
    public void A_unit_that_retreated_this_round_heals_2_from_each_reinforce_unit_next_to_it()
    {
        var game = NewGame();
        var rifles = Wounded(game, T1, UsForces.Riflemen, MapLibrary.At(4, 5), damage: 3);
        game.State.Put(game.State[rifles.Id].With(UnitStatus.Retreating, true));
        game.State.AddUnit(UsForces.Major, game.Setup[T1].Player, T1, MapLibrary.At(5, 5)); // Reinforce, adjacent
        var other = Wounded(game, T1, UsForces.Riflemen, MapLibrary.At(4, 6), damage: 3);  // next to the Major too, not retreating

        game.EndRound();

        Assert.Equal(3, game.State[rifles.Id].Health); // owner: +2
        Assert.False(game.State[rifles.Id].Has(UnitStatus.Retreating));
        Assert.Equal(2, game.State[other.Id].Health);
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

    [Fact]
    public void Two_wrenches_repair_one_unit_by_two_or_two_units_by_one_as_the_player_chooses()
    {
        var game = NewGame();
        var pios = game.State.AddUnit(Okw.Sturmpioneers, game.Setup[T2].Player, T2, MapLibrary.At(9, 6)); // 2 wrenches
        var truck = Wounded(game, T2, Wehrmacht.SdKfz222, MapLibrary.At(10, 6), damage: 2);
        var kubel = Wounded(game, T2, Wehrmacht.Kubelwagen, MapLibrary.At(9, 5), damage: 1);
        Assert.True(Supply.HasRepairChoice(game.State, T2));

        var both = game.Clone();
        both.FinishRound([new RepairOrder(pios.Id, truck.Id), new RepairOrder(pios.Id, truck.Id)]);
        Assert.Equal(truck.Stats.MaxHealth, both.State[truck.Id].Health);
        Assert.Equal(kubel.Health, both.State[kubel.Id].Health);

        var split = game.Clone();
        split.FinishRound([new RepairOrder(pios.Id, truck.Id), new RepairOrder(pios.Id, kubel.Id)]);
        Assert.Equal(truck.Health + 1, split.State[truck.Id].Health);
        Assert.Equal(kubel.Stats.MaxHealth, split.State[kubel.Id].Health);

        var none = game.Clone();
        none.FinishRound([]); // a Wrench left out is not used
        Assert.Equal(truck.Health, none.State[truck.Id].Health);
    }

    [Fact]
    public void A_repair_the_rules_do_not_allow_is_refused()
    {
        var game = NewGame();
        var rifles = game.State.AddUnit(UsForces.Riflemen, game.Setup[T1].Player, T1, MapLibrary.At(4, 8)); // 1 wrench
        var sherman = Wounded(game, T1, UsForces.Sherman, MapLibrary.At(4, 7), damage: 1, HexDirection.East);
        var far = Wounded(game, T1, UsForces.Sherman, MapLibrary.At(8, 2), damage: 1, HexDirection.East);
        var enemy = Wounded(game, T2, Wehrmacht.Kubelwagen, MapLibrary.At(5, 8), damage: 1);
        var hurt = Wounded(game, T1, UsForces.Riflemen, MapLibrary.At(3, 8), damage: 1); // infantry: reinforced, not repaired

        void Refused(params RepairOrder[] orders) =>
            Assert.Throws<InvalidOperationException>(() => Supply.ReinforceAndRepair(game.State.Clone(), orders));
        Refused(new RepairOrder(rifles.Id, sherman.Id), new RepairOrder(rifles.Id, sherman.Id)); // one Wrench
        Refused(new RepairOrder(rifles.Id, far.Id));
        Refused(new RepairOrder(rifles.Id, enemy.Id));
        Refused(new RepairOrder(rifles.Id, hurt.Id));
        Refused(new RepairOrder(sherman.Id, sherman.Id)); // no Wrench

        var pios = game.State.AddUnit(Okw.Sturmpioneers, game.Setup[T2].Player, T2, MapLibrary.At(6, 8));
        Refused(new RepairOrder(pios.Id, enemy.Id), new RepairOrder(pios.Id, enemy.Id)); // past its maximum health
    }

    [Fact]
    public void A_unit_repairs_from_inside_a_transport_but_not_the_transport_itself()
    {
        var game = NewGame();
        var jeep = Wounded(game, T1, UsForces.WillysJeep, MapLibrary.At(4, 8), damage: 1);
        var rifles = game.State.AddPassenger(UsForces.Riflemen, game.Setup[T1].Player, T1, jeep.Id);
        var sherman = Wounded(game, T1, UsForces.Sherman, MapLibrary.At(4, 7), damage: 2, HexDirection.East);

        Assert.Equal([sherman.Id], Supply.RepairTargets(game.State, rifles).Select(u => u.Id));
        Assert.False(Supply.HasRepairChoice(game.State, T1)); // one Wrench, one target
        Assert.Throws<InvalidOperationException>(() => Supply.ReinforceAndRepair(game.State.Clone(), [new RepairOrder(rifles.Id, jeep.Id)]));
        game.FinishRound([new RepairOrder(rifles.Id, sherman.Id)]);
        Assert.Equal(sherman.Health + 1, game.State[sherman.Id].Health);
        Assert.Equal(jeep.Health, game.State[jeep.Id].Health);
    }

    [Fact]
    public void Only_a_real_alternative_is_a_repair_choice()
    {
        var game = NewGame();
        var pios = game.State.AddUnit(Okw.Sturmpioneers, game.Setup[T2].Player, T2, MapLibrary.At(9, 6));
        Assert.False(Supply.HasRepairChoice(game.State, T2)); // nothing to repair
        var car = Wounded(game, T2, Wehrmacht.SdKfz222, MapLibrary.At(10, 6), damage: 1);
        Wounded(game, T2, Wehrmacht.Kubelwagen, MapLibrary.At(9, 5), damage: 1);
        Assert.False(Supply.HasRepairChoice(game.State, T2)); // two Wrenches fully heal both either way
        game.State.Put(game.State[car.Id] with { Health = 1 });
        Assert.True(Supply.HasRepairChoice(game.State, T2));
        Assert.Equal(2, Supply.AutoRepairs(game.State, T2).Count);
        Assert.Equal(pios.Id, Supply.AutoRepairs(game.State, T2)[0].Mechanic);
    }
}
