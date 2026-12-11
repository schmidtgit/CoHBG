using CohBoardGame.Model.Content;
using CohBoardGame.Model.Log;
using static CohBoardGame.Model.Tests.TestData;

namespace CohBoardGame.Model.Tests;

/// <summary>Smoke: docs/RULES.md DMG-5 and SMK-1 to SMK-5.</summary>
public class SmokeTests
{
    private static readonly UnitProfile Howitzer = new()
    {
        Name = "Howitzer",
        Type = UnitType.Infantry,
        BaseStats = new UnitStats { MaxHealth = 3, Range = 5, Attacks = [new(DamageType.HighExplosive, Indirect: true)] },
    };

    private static GameState Board() => new(Hexagon(5).Build());

    private static IReadOnlyList<AttackDie> Dice(GameState s, Unit attacker, Unit target) =>
        Combat.DiceAgainst(s, attacker, target, Visibility.SeenByTeam(s, attacker.Team));

    private static void Smoke(GameState s, HexCoord hex) => s.UpdateHex(hex, h => h with { Smoke = true });

    [Fact]
    public void A_unit_in_smoke_attacks_and_is_attacked_only_from_next_to_it()
    {
        var s = Board();
        var rifles = s.AddUnit(Riflemen, P1, Team1, H(0, 0));
        var far = s.AddUnit(Riflemen, P2, Team2, H(2, 0));
        var near = s.AddUnit(Riflemen, P2, Team2, H(0, 1));
        Assert.NotEmpty(Dice(s, rifles, far));

        Smoke(s, H(0, 0));
        Assert.Empty(Dice(s, rifles, far));
        Assert.Empty(Dice(s, far, rifles));
        Assert.NotEmpty(Dice(s, rifles, near));
        Assert.NotEmpty(Dice(s, near, rifles)); // adjacent: no spotting needed
        Assert.Empty(Visibility.SeenBy(s, rifles)); // it spots nothing
        Assert.DoesNotContain(H(0, 0), Visibility.SeenByTeam(s, Team2)); // nor is it spotted for others
    }

    [Fact]
    public void Smoke_on_the_way_blocks_sight_and_direct_fire_but_indirect_fire_goes_over_it()
    {
        var s = Board();
        var rifles = s.AddUnit(Riflemen, P1, Team1, H(0, 0));
        var gun = s.AddUnit(Howitzer, P1, Team1, H(-1, 0));
        s.AddUnit(Riflemen, P1, Team1, H(3, -1)); // a spotter next to the target
        var target = s.AddUnit(Riflemen, P2, Team2, H(2, 0));
        Smoke(s, H(1, 0));

        Assert.DoesNotContain(H(2, 0), Visibility.SeenBy(s, rifles));
        Assert.Empty(Dice(s, rifles, target));
        Assert.NotEmpty(Dice(s, gun, target));

        // Indirect fire still cannot reach a unit inside the smoke.
        Smoke(s, H(2, 0));
        Assert.Empty(Dice(s, gun, target));
    }

    [Fact]
    public void Smoke_on_the_way_blocks_like_a_building_a_line_that_only_touches_it_does_not()
    {
        // (0,0) to (1,1) runs along the edge between (1,0) and (0,1): it touches both, enters neither.
        Assert.DoesNotContain(H(1, 0), HexGeometry.InteriorPath(H(0, 0), H(1, 1)));
        var s = Board();
        Smoke(s, H(1, 0));
        Assert.False(Model.Rules.Smoke.InTheWay(s, H(0, 0), H(1, 1)));
        Assert.True(Model.Rules.Smoke.InTheWay(s, H(0, 0), H(2, 0))); // straight through it

        // Between two smoked hexes the line is inside the smoke.
        Smoke(s, H(0, 1));
        Assert.True(Model.Rules.Smoke.InTheWay(s, H(0, 0), H(1, 1)));
    }

    private static readonly TeamId Us = MapLibrary.Team1;
    private static readonly TeamId Ger = MapLibrary.Team2;

    private static Game NewGame(Commander commander, int tiers)
    {
        var setup = commander.Faction == British.Faction
            ? GameSetup.Create(Maps.AcrossTheDon, Factions.British, Factions.Wehrmacht)
            : GameSetup.Create(Maps.AcrossTheDon, Factions.Us, Factions.Wehrmacht);
        var game = new Game(setup);
        CommanderRules.Choose(game, Us, commander);
        game.UpdateEconomy(Us, e => e with { Tier = 4, Experience = 30, Stockpile = e.Stockpile + new ResourceAmounts(Munitions: 10) });
        for (var tier = 1; tier <= tiers; tier++)
            CommanderRules.Unlock(game, Us, tier);
        return game;
    }

    [Fact]
    public void Defensive_smoke_pays_munitions_smokes_the_vehicle_s_hex_and_clears_when_the_round_ends()
    {
        var game = NewGame(UsCommanders.Armor, 2);
        var jeep = game.State.AddUnit(UsForces.WillysJeep, game.Setup[Us].Player, Us, MapLibrary.At(5, 5));
        var rifles = game.State.AddUnit(UsForces.Riflemen, game.Setup[Us].Player, Us, MapLibrary.At(5, 7));
        var munitions = game.EconomyOf(Us).Stockpile.Munitions;

        Assert.Equal([jeep.Id], CommanderRules.SmokeChoices(game, Us).Select(c => c.Unit.Id));
        Assert.NotNull(CommanderRules.WhyCannotUse(game, Us, 2, rifles.Id)); // vehicles only
        new UseCommanderAbility(Us, 2, jeep.Id).Apply(game);

        Assert.True(game.State.IsSmoked(jeep.Hex!.Value));
        Assert.Equal(munitions - 2, game.EconomyOf(Us).Stockpile.Munitions);
        Assert.NotNull(CommanderRules.WhyCannotUse(game, Us, 2, jeep.Id)); // once a round
        Assert.Empty(CommanderRules.SmokeChoices(game, Us));

        game.FinishRound();
        Assert.False(game.State.HasSmoke);
    }

    [Fact]
    public void Vehicle_crew_repairs_smoke_then_repair_1_at_the_end_of_the_round()
    {
        var game = NewGame(BritishCommanders.RoyalEngineer, 2);
        var carrier = game.State.AddUnit(British.UniversalCarrier, game.Setup[Us].Player, Us, MapLibrary.At(5, 5));
        game.State.Put(carrier with { Health = carrier.Health - 1 });

        new UseCommanderAbility(Us, 2, carrier.Id).Apply(game);
        var healed = game.FinishRound();

        Assert.Equal(carrier.Stats.MaxHealth, game.State[carrier.Id].Health);
        Assert.Contains(healed, h => h.Unit == carrier.Id && h.Amount == 1);
        Assert.False(game.State[carrier.Id].Has(UnitStatus.SmokeRepair));
    }

    [Fact]
    public void Smoke_placed_by_hand_is_logged_and_replays()
    {
        var history = new GameHistory(GameSetup.Create(Maps.AcrossTheDon, Factions.Us, Factions.Wehrmacht));
        history.Do(new SetSmoke(MapLibrary.At(4, 4), true));
        Assert.True(history.Game.State.IsSmoked(MapLibrary.At(4, 4)));
        var replayed = GameHistory.FromJson(history.ToJson(), out var problem);
        Assert.Null(problem);
        Assert.True(replayed.Game.State.IsSmoked(MapLibrary.At(4, 4)));
    }
}
