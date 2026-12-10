namespace CohBoardGame.Ai.Tests;

/// <summary>
/// From a played game (the AI as Soviet against a person): it bought 7 Conscripts, 4 Scout Cars and one SU-76, never a
/// Sniper or a Mortar, and lost. Its trained Variety had drifted to 11.6, so each Conscript it owned made the next one
/// 11.6 times more attractive instead of less. Shares are now held to 0..1, and units that outrange the enemy (snipers,
/// mortars) and units that spot for them count for it.
/// </summary>
public class PurchaseMixTests
{
    private static readonly TeamId Us = MapLibrary.Team1;
    private static readonly TeamId Sov = MapLibrary.Team2;

    [Fact]
    public void Trained_shares_stay_between_0_and_1_and_other_knobs_keep_their_value()
    {
        var loaded = AiWeights.FromJson("""{ "Variety": 11.6, "Evasion": 39.9, "Stockpile": 6.4, "PowerPerCost": 40.9 }""");

        Assert.Equal(1, loaded.Variety);
        Assert.Equal(1, loaded.Evasion);
        Assert.Equal(1, loaded.Stockpile);
        Assert.Equal(40.9, loaded.PowerPerCost);

        var random = new Random(3);
        var weights = AiWeights.Default with { Variety = 1 };
        for (var i = 0; i < 200; i++)
        {
            weights = weights.Mutate(random, spread: 1);
            Assert.InRange(weights.Variety, 0, 1);
            Assert.InRange(weights.HealthShare, 0, 1);
        }
    }

    [Fact]
    public void Every_default_and_shipped_weight_is_within_its_bounds()
    {
        foreach (var weights in Factions.All.Select(f => AiWeights.ForFaction(f.Name)).Prepend(AiWeights.Default))
        {
            foreach (var knob in AiWeights.Knobs)
            {
                var (min, max) = AiWeights.Bounds(knob);
                Assert.InRange((double)knob.GetValue(weights)!, min, max);
            }
        }
    }

    /// <summary>Round 2 of the played game: the Soviets have Tier 2 and 4 Manpower, facing Riflemen, a Jeep and a .50 Cal.</summary>
    private static Game RoundTwo(bool mortar = false)
    {
        var game = new Game(GameSetup.Create(Maps.AcrossTheDon, Factions.Us, Factions.Soviet));
        var state = game.State;
        foreach (var hex in new[] { MapLibrary.At(9, 9), MapLibrary.At(9, 1), MapLibrary.At(8, 5), MapLibrary.At(9, 3) })
            state.AddUnit(Soviet.Conscripts, new PlayerId(2), Sov, hex);
        state.AddUnit(Soviet.ScoutCar, new PlayerId(2), Sov, MapLibrary.At(10, 3));
        state.AddUnit(Soviet.ScoutCar, new PlayerId(2), Sov, MapLibrary.At(11, 7));
        if (mortar)
            state.AddUnit(Soviet.MortarTeam, new PlayerId(2), Sov, MapLibrary.At(10, 5));
        state.AddUnit(UsForces.Riflemen, new PlayerId(1), Us, MapLibrary.At(4, 5));
        state.AddUnit(UsForces.Riflemen, new PlayerId(1), Us, MapLibrary.At(5, 10));
        state.AddUnit(UsForces.Riflemen, new PlayerId(1), Us, MapLibrary.At(5, 3));
        state.AddUnit(UsForces.WillysJeep, new PlayerId(1), Us, MapLibrary.At(4, 9));
        state.AddUnit(UsForces.MachineGunTeam, new PlayerId(1), Us, MapLibrary.At(5, 9), HexDirection.East);
        foreach (var team in game.Setup.Teams)
            game.UpdateEconomy(team.Team, e => e with { FreeSpawns = 0 });
        game.UpdateEconomy(Sov, e => e with { Tier = 2, Stockpile = new ResourceAmounts(Manpower: 4, Fuel: 8, Munitions: 7, Victory: 4), Experience = 0 });
        return game;
    }

    private static double ScoreOf(AiWeights w, Game game, string unit) =>
        new PurchasePlanner(w, new Random(1)).Scores(game, Sov).Single(s => s.Action is BuyUnit buy && buy.Unit == unit).Score;

    [Fact]
    public void The_soviets_buy_a_sniper_rather_than_a_fifth_conscript()
    {
        var soviet = TestWeights.Soviet;

        var bought = new PurchasePlanner(soviet, new Random(1)).Next(RoundTwo(), Sov);
        var drifted = new PurchasePlanner(soviet with { Variety = 11.6 }, new Random(1)).Next(RoundTwo(), Sov);

        Assert.Equal(Soviet.Sniper.Name, Assert.IsType<BuyUnit>(bought).Unit);
        Assert.Equal(Soviet.Conscripts.Name, Assert.IsType<BuyUnit>(drifted).Unit);
    }

    [Fact]
    public void Outranging_the_enemy_makes_a_sniper_and_a_mortar_worth_more_but_not_infantry_of_range_2()
    {
        var game = RoundTwo();
        var without = AiWeights.Default with { Standoff = 0 };

        Assert.True(ScoreOf(AiWeights.Default, game, Soviet.Sniper.Name) > 1.2 * ScoreOf(without, game, Soviet.Sniper.Name));
        Assert.True(ScoreOf(AiWeights.Default, game, Soviet.MortarTeam.Name) > 1.2 * ScoreOf(without, game, Soviet.MortarTeam.Name));
        Assert.Equal(ScoreOf(without, game, Soviet.Conscripts.Name), ScoreOf(AiWeights.Default, game, Soviet.Conscripts.Name), 6);
    }

    [Fact]
    public void A_sniper_counts_as_a_spotter_only_with_a_mortar_to_spot_for()
    {
        var blind = AiWeights.Default with { SpotterValue = 0 };

        var noMortar = RoundTwo();
        var withMortar = RoundTwo(mortar: true);

        Assert.Equal(ScoreOf(blind, noMortar, Soviet.Sniper.Name), ScoreOf(AiWeights.Default, noMortar, Soviet.Sniper.Name), 6);
        Assert.True(ScoreOf(AiWeights.Default, withMortar, Soviet.Sniper.Name) > ScoreOf(blind, withMortar, Soviet.Sniper.Name) + 0.2);
    }
}
