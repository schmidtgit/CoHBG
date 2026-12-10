namespace CohBoardGame.Ai.Tests;

/// <summary>
/// Sure kills, caution by score, and buying what the enemy cannot answer. The trained weights had all but stopped
/// counting kills (Soviet: the exchange at 0.12 and a kill's VP at 0.37 of it), so a kill the enemy could no longer
/// avoid was worth next to nothing; a sure kill now counts as the VP it is.
/// </summary>
public class RiskTests
{
    private static readonly TeamId Us = TestBoard.Us;
    private static readonly TeamId Ger = TestBoard.Ger;

    /// <summary>US Riflemen next to Grenadiers on 1 health, which have already retreated this round or not.</summary>
    private static Game Cornered(bool retreated)
    {
        var game = TestBoard.New();
        TestBoard.Add(game, Us, UsForces.Riflemen, TestBoard.H(-3, 3));
        TestBoard.Add(game, Us, UsForces.Riflemen, TestBoard.H(-3, 4));
        var grens = TestBoard.Add(game, Ger, Wehrmacht.Grenadiers, TestBoard.H(-2, 3));
        game.State.Put((grens with { Health = 1 }).With(UnitStatus.Retreating, retreated));
        return game;
    }

    private static double Term(Game game, TeamId team, string term, AiWeights w, EvalContext? context = null)
    {
        var breakdown = new Dictionary<string, double>();
        Evaluator.Score(game, team, w, context, breakdown);
        return breakdown.GetValueOrDefault(term);
    }

    [Fact]
    public void A_kill_the_enemy_cannot_escape_counts_as_its_vp_and_one_it_may_escape_for_much_less()
    {
        var w = AiWeights.Default with { Noise = 0 };
        var midRound = new EvalContext(Cornered(retreated: false), Us, TurnContext.For(2, 4, weGoFirst: true));

        var sure = Term(Cornered(retreated: true), Us, "sure kills", w);
        var avoidable = Term(Cornered(retreated: false), Us, "sure kills", w, midRound);

        Assert.True(sure > w.SureKill * w.VictoryPoint, $"{sure}");
        Assert.True(avoidable < 0.4 * sure, $"{avoidable} vs {sure}");
        Assert.Equal(-sure, Term(Cornered(retreated: true), Ger, "sure kills", w), 6);
    }

    [Fact]
    public void Ahead_the_ai_worries_more_about_its_losses_and_behind_less()
    {
        var w = AiWeights.Default with { Noise = 0 };
        Game Scored(int us, int ger)
        {
            var game = Cornered(retreated: false);
            game.UpdateEconomy(Us, e => e with { Stockpile = e.Stockpile with { Victory = us } });
            game.UpdateEconomy(Ger, e => e with { Stockpile = e.Stockpile with { Victory = ger } });
            return game;
        }

        Assert.Equal(0, Evaluator.Lead(Scored(0, 0), Ger));
        Assert.Equal(0.5, Evaluator.Lead(Scored(6, 11), Ger), 6); // 5 ahead, the leader 10 short of 21
        Assert.Equal(-1, Evaluator.Lead(Scored(20, 12), Ger));

        var even = Term(Scored(5, 5), Ger, "fired at", w);
        var ahead = Term(Scored(6, 11), Ger, "fired at", w);
        var behind = Term(Scored(11, 6), Ger, "fired at", w);
        Assert.True(even < 0);
        Assert.Equal(even * Math.Exp(0.5 * w.LeadCaution), ahead, 6);
        Assert.Equal(even * Math.Exp(-0.5 * w.LeadCaution), behind, 6);
        Assert.Equal(even, Term(Scored(6, 11), Ger, "fired at", w with { LeadCaution = 0 }), 6);
    }

    [Fact]
    public void Every_vp_counts_the_same_and_a_victory_flag_is_worth_the_vp_it_will_still_score()
    {
        var w = AiWeights.Default with { Noise = 0 };
        double FlagIn(double rounds) => w.AtPhase(GamePhase.Early with { RoundsLeft = rounds }).VictoryIncome / w.VictoryPoint;

        Assert.Equal(1, FlagIn(1), 9); // the last Supply Phase: the 1 VP it scores
        Assert.Equal(1 + w.FlagHold, FlagIn(2), 9); // and the next one's, if still ours
        Assert.Equal(1 / (1 - w.FlagHold), FlagIn(double.PositiveInfinity), 9);
        Assert.True(FlagIn(3) < FlagIn(6));

        // A kill's VP counts in full, however little the trained exchange weighs the damage.
        var game = Cornered(retreated: true);
        var kill = Term(game, Us, "kill vp", w);
        Assert.True(kill > 0.9 * w.VictoryPoint, $"{kill}");
        Assert.Equal(kill, Term(game, Us, "kill vp", w with { ExpectedExchange = 0.12 }), 9);
    }

    [Fact]
    public void Weights_saved_with_a_separate_victory_flag_value_keep_what_their_flags_were_worth()
    {
        // The trained British: a scored VP at 0.8, a Victory flag at 40.
        var british = AiWeights.FromJson("""{ "VictoryPoint": 0.81, "VictoryIncome": 40.23, "KillBonus": 0.06 }""");

        Assert.Equal(40.23 * (1 - british.FlagHold), british.VictoryPoint, 9);
        Assert.Equal(40.23, british.VictoryIncome, 9); // early in the game, as it was trained
        Assert.Equal(british.VictoryPoint, AiWeights.FromJson(british.ToJson()).VictoryPoint, 9); // saved in the new form
        Assert.DoesNotContain("VictoryIncome", british.ToJson());
    }

    /// <summary>Soviets with Tier 2 and the Fuel for a T-70, against US infantry that cannot hurt tanks.</summary>
    private static Game TankRush(bool usCanBuyAtGun)
    {
        var game = new Game(GameSetup.Create(Maps.AcrossTheDon, Factions.Us, Factions.Soviet));
        var sov = MapLibrary.Team2;
        var us = MapLibrary.Team1;
        game.State.AddUnit(Soviet.Conscripts, new PlayerId(2), sov, MapLibrary.At(9, 9));
        game.State.AddUnit(Soviet.Conscripts, new PlayerId(2), sov, MapLibrary.At(9, 3));
        game.State.AddUnit(UsForces.Riflemen, new PlayerId(1), us, MapLibrary.At(4, 5));
        game.State.AddUnit(UsForces.Riflemen, new PlayerId(1), us, MapLibrary.At(5, 3));
        foreach (var team in game.Setup.Teams)
            game.UpdateEconomy(team.Team, e => e with { FreeSpawns = 0 });
        game.UpdateEconomy(sov, e => e with { Tier = 2, Stockpile = new ResourceAmounts(Manpower: 4, Fuel: 6, Munitions: 2, Victory: 0) });
        game.UpdateEconomy(us, e => usCanBuyAtGun
            ? e with { Tier = 2, Stockpile = new ResourceAmounts(Manpower: 5, Fuel: 0, Munitions: 0, Victory: 0) }
            : e with { Tier = 1, Stockpile = new ResourceAmounts(Manpower: 0, Fuel: 0, Munitions: 0, Victory: 0) });
        return game;
    }

    /// <summary>What the Unanswered weight adds to the unit's purchase score.</summary>
    private static double Gain(Game game, string unit)
    {
        double Score(AiWeights w) => new PurchasePlanner(w, new Random(1)).Scores(game, MapLibrary.Team2)
            .Single(s => s.Action is BuyUnit buy && buy.Unit == unit).Score;
        return Score(AiWeights.Default) - Score(AiWeights.Default with { Unanswered = 0 });
    }

    [Fact]
    public void A_tank_is_worth_more_while_the_enemy_can_neither_hurt_it_nor_afford_an_answer()
    {
        var open = Gain(TankRush(usCanBuyAtGun: false), Soviet.T70.Name);
        var answered = Gain(TankRush(usCanBuyAtGun: true), Soviet.T70.Name);

        Assert.True(open > 0.5, $"{open}");
        Assert.True(answered < 0.6 * open, $"{answered} vs {open}");
        Assert.Equal(0, Gain(TankRush(usCanBuyAtGun: false), Soviet.Conscripts.Name), 6); // Infantry is always answered
    }
}
