using CohBoardGame.Model.Content;
using static CohBoardGame.Model.Tests.TestData;

namespace CohBoardGame.Model.Tests;

/// <summary>Regression tests for the code review findings.</summary>
public class ReviewFixTests
{
    private static readonly TeamId T1 = MapLibrary.Team1;
    private static readonly TeamId T2 = MapLibrary.Team2;

    private static Game NewGame(Faction a, Faction b) => new(GameSetup.Create(Maps.AcrossTheDon, a, b));

    [Fact]
    public void A_set_up_weapon_team_cannot_be_put_in_a_transport()
    {
        var s = new GameState(Hexagon(3).Build());
        var kubel = s.AddUnit(Wehrmacht.Kubelwagen, P2, Team2, H(0, 0));
        var mg = WeaponTeams.SetUp(s, s.AddUnit(Wehrmacht.Mg42Team, P2, Team2, H(1, 0)), HexDirection.West);
        Assert.Throws<InvalidOperationException>(() => s.Put(mg with { Hex = null, CarriedBy = kubel.Id }));
        s.Put(mg.With(UnitStatus.NoFire, true) with { Hex = null, CarriedBy = kubel.Id }); // packed: fine
    }

    [Fact]
    public void Converting_a_truck_that_is_assaulting_is_refused_without_changing_anything()
    {
        var game = NewGame(Factions.Us, Factions.Okw);
        var rifles = game.State.AddUnit(UsForces.Riflemen, game.Setup[T1].Player, T1, MapLibrary.At(2, 3));
        var truck = game.State.AddUnit(Okw.SupplyTruck, game.Setup[T2].Player, T2, MapLibrary.At(3, 3));
        game.State.Put(truck.With(UnitStatus.Assaulting, true) with { Hex = rifles.Hex });

        Assert.Throws<InvalidOperationException>(() => Purchasing.BuildNextTier(game, T2, truck.Id));
        Assert.True(game.State.TryGetUnit(truck.Id, out _));
        Assert.Equal(1, game.EconomyOf(T2).Tier);
    }

    [Fact]
    public void End_of_round_removes_pins_and_retreats()
    {
        var game = NewGame(Factions.Us, Factions.Wehrmacht);
        var rifles = game.State.AddUnit(UsForces.Riflemen, game.Setup[T1].Player, T1, MapLibrary.At(2, 3));
        game.State.Put(rifles.With(UnitStatus.Pinned, true).With(UnitStatus.Retreating, true));
        game.EndRound();
        Assert.Equal(UnitStatus.None, game.State[rifles.Id].Status);
    }

    [Fact]
    public void Barbed_wire_with_a_friendly_unit_on_it_cannot_be_assaulted()
    {
        var s = new GameState(Hexagon(3).Build());
        s.UpdateHex(H(1, 0), h => h with { BarbedWire = true });
        s.AddUnit(UsForces.WillysJeep, P1, Team1, H(1, 0));
        var rifles = s.AddUnit(UsForces.Riflemen, P1, Team1, H(0, 0));
        Assert.False(Movement.CanAssault(s, rifles, H(0, 0), HexDirection.East));
    }

    [Fact]
    public void Assaults_are_resolved_won_at_end_of_round_or_failed_with_a_chosen_retreat()
    {
        var game = NewGame(Factions.Us, Factions.Wehrmacht);
        var s = game.State;
        var gren = s.AddUnit(Wehrmacht.Grenadiers, game.Setup[T2].Player, T2, MapLibrary.At(3, 3));
        var rifles = s.AddUnit(UsForces.Riflemen, game.Setup[T1].Player, T1, MapLibrary.At(2, 3));
        var assaulting = Movement.Move(s, Movement.RangeOf(s, rifles), gren.Hex!.Value);
        Assert.True(assaulting.Has(UnitStatus.Assaulting));

        // Defender still there: the assault fails and needs a retreat hex, one hex back.
        Assert.False(Movement.AssaultWon(s, assaulting));
        Assert.Throws<InvalidOperationException>(() => Movement.ResolveAssault(s, rifles.Id));
        Assert.Throws<InvalidOperationException>(() => Movement.ResolveAssault(s, rifles.Id, MapLibrary.At(1, 3))); // two hexes
        var back = MapLibrary.At(2, 3);
        Assert.Contains(back, Retreat.AfterFailedAssault(s, assaulting));
        var retreated = Movement.ResolveAssault(s, rifles.Id, back);
        Assert.Equal(back, retreated.Hex);
        Assert.True(retreated.Has(UnitStatus.Retreating) && !retreated.Has(UnitStatus.Assaulting));

        // Defender gone: the assaulter takes the hex at the end of the round.
        game.EndRound();
        var again = Movement.Move(s, Movement.RangeOf(s, s[rifles.Id]), MapLibrary.At(2, 3));
        Movement.Move(s, Movement.RangeOf(s, again), gren.Hex!.Value);
        s.Remove(gren.Id);
        game.EndRound();
        Assert.Equal(rifles.Id, s.HolderAt(gren.Hex!.Value)!.Id);
        Assert.True(Movement.RangeOf(s, s[rifles.Id]).Destinations.Count > 1);
    }

    [Fact]
    public void Units_cannot_spawn_or_be_unloaded_onto_barbed_wire_or_across_red_lines()
    {
        var game = NewGame(Factions.Us, Factions.Wehrmacht);
        var spawn = MapLibrary.At(0, 1);
        game.State.UpdateHex(spawn, h => h with { BarbedWire = true });
        Assert.DoesNotContain(spawn, Purchasing.SpawnHexes(game, T1, UsForces.Riflemen));

        var walled = new GameState(Hexagon(3).SetImpassable(H(0, 0), HexDirections.All.ToArray()).Build());
        var jeep = walled.AddUnit(UsForces.WillysJeep, P1, Team1, H(0, 0));
        var rifles = walled.AddPassenger(UsForces.Riflemen, P1, Team1, jeep.Id);
        Assert.Empty(Purchasing.UnloadHexes(walled, rifles));
    }

    [Fact]
    public void Units_with_any_indirect_die_threaten_behind_buildings()
    {
        var s = new GameState(Hexagon(6).AddBuilding(StructureKind.Building, H(1, 0)).Build());
        var gren = s.AddUnit(Wehrmacht.Grenadiers, P2, Team2, H(0, 0)).Purchase(1); // + indirect HE rifle grenade
        s.Put(gren);
        Assert.Contains(H(2, 0), Attacks.InRangeFrom(s, gren, H(0, 0)));
    }

    [Fact]
    public void The_player_can_choose_which_unit_builds_an_emplacement()
    {
        var game = NewGame(Factions.British, Factions.Wehrmacht);
        game.UpdateEconomy(T1, e => e with { Tier = 2 });
        var a = game.State.AddUnit(British.InfantrySection, game.Setup[T1].Player, T1, MapLibrary.At(2, 3));
        var b = game.State.AddUnit(British.InfantrySection, game.Setup[T1].Player, T1, MapLibrary.At(2, 5));
        var between = MapLibrary.At(2, 4);
        Assert.Equal(2, Purchasing.BuildersFor(game, T1, British.MortarEmplacement, between).Count());

        Purchasing.Spawn(game, T1, British.MortarEmplacement, between, builder: b.Id);
        Assert.Equal((0, 1), (game.State[a.Id].ConstructionsThisRound, game.State[b.Id].ConstructionsThisRound));
    }
}
