namespace CohBoardGame.Ai.Tests;

/// <summary>The endgame: how near the end the AI thinks the game is, and what that changes.</summary>
public class EndgameTests
{
    private static readonly AiWeights Quiet = AiWeights.Default with { Noise = 0 };

    private static void GiveVp(Game game, TeamId team, int vp) =>
        game.UpdateEconomy(team, e => e with { Stockpile = e.Stockpile with { Victory = vp } });

    private static Dictionary<string, double> Breakdown(Game game, TeamId team, AiWeights? w = null)
    {
        var terms = new Dictionary<string, double>();
        Evaluator.Score(game, team, w ?? Quiet, new EvalContext(game, team, TurnContext.For(1, 4, weGoFirst: true)), terms);
        return terms;
    }

    [Fact]
    public void Resources_lose_their_value_and_VP_gain_it_as_the_end_nears()
    {
        var game = TestBoard.New();
        Assert.Equal(GamePhase.Early with { RoundsLeft = 21 / 1.5 }, GamePhase.Of(game, Quiet));

        // 3 VP to go at 1.5 VP a round: probably 2 more Supply Phases, resources still half useful.
        GiveVp(game, TestBoard.Us, 18);
        var late = GamePhase.Of(game, Quiet);
        Assert.Equal((2, 0, 0.5), (late.RoundsLeft, late.Endgame, late.ResourceShare));

        // 1 VP to go: this round's Supply Phase ends the game.
        GiveVp(game, TestBoard.Us, 20);
        var last = GamePhase.Of(game, Quiet);
        Assert.Equal((1, 1, 0), (last.RoundsLeft, last.Endgame, last.ResourceShare));

        var w = Quiet.ForGame(game);
        Assert.Equal((0, 0, 0, 0, 0), (w.ManpowerIncome, w.FuelIncome, w.MunitionsIncome, w.Stockpile, w.PurchaseThreshold));
        Assert.Equal(Quiet.VictoryPoint * Quiet.EndgameVictory, w.VictoryPoint);
        Assert.Equal(w.VictoryPoint, w.VictoryIncome, 9); // a Victory flag now is 1 VP, no more
        Assert.Equal(Quiet.EndgameMaterial, w.UnitWorth);
        Assert.Same(w, w.ForGame(game)); // adjusted once
    }

    [Fact]
    public void In_the_endgame_holding_more_Victory_flags_is_worth_the_bonus()
    {
        var game = TestBoard.New();
        TestBoard.Add(game, TestBoard.Ger, Wehrmacht.Grenadiers, TestBoard.H(0, 0)); // on the only Victory flag
        Assert.False(Breakdown(game, TestBoard.Ger).ContainsKey("majority"));

        GiveVp(game, TestBoard.Us, 20);
        var w = Quiet.ForGame(game);
        Assert.Equal(Game.VictoryFlagBonus * w.VictoryPoint, Breakdown(game, TestBoard.Ger)["majority"], 6);
    }

    [Fact]
    public void In_the_endgame_an_exposed_unit_risks_the_VP_it_gives_away()
    {
        var game = TestBoard.New();
        TestBoard.Add(game, TestBoard.Us, UsForces.Riflemen, TestBoard.H(0, 0));
        TestBoard.Add(game, TestBoard.Ger, Wehrmacht.Grenadiers, TestBoard.H(3, 0));
        var early = Breakdown(game, TestBoard.Us)["exposure"];

        GiveVp(game, TestBoard.Ger, 20);
        GiveVp(game, TestBoard.Us, 20); // level: neither ahead nor behind (AiWeights.LeadCaution)
        var late = Breakdown(game, TestBoard.Us)["exposure"];

        Assert.True(early < 0);
        Assert.True(late < early, $"{early} {late}"); // the unit counts half, but its VP double
    }

    [Fact]
    public void A_kill_in_the_endgame_is_worth_more_for_its_VP_and_less_for_the_unit()
    {
        var game = TestBoard.New();
        var rifles = TestBoard.Add(game, TestBoard.Us, UsForces.Riflemen, TestBoard.H(0, 0));
        var grens = TestBoard.Add(game, TestBoard.Ger, Wehrmacht.Grenadiers, TestBoard.H(1, 0));
        game.State.Put(rifles with { Health = 1 });
        var hit = new Hit(grens, Combat.DiceAgainst(game.State, grens, rifles, Visibility.SeenByTeam(game.State, TestBoard.Ger)));
        var early = Targeting.Value(game.State, game.State[rifles.Id], [hit], Quiet.ForGame(game));

        GiveVp(game, TestBoard.Us, 20);
        var w = Quiet.ForGame(game);
        var late = Targeting.Value(game.State, game.State[rifles.Id], [hit], w);

        var kill = Combat.KillChance(Combat.Odds(Combat.PoolAgainst(game.State, rifles, [hit])), 1);
        var alive = UnitValues.Alive(rifles with { Health = 1 }, Quiet.HealthShare);
        Assert.Equal(kill * (alive + Quiet.VictoryPoint), early, 6);
        Assert.Equal(kill * (Quiet.EndgameMaterial * alive + w.VictoryPoint), late, 6);
    }
}

/// <summary>Flags: fast capturers, passengers, what a flag is worth to whom.</summary>
public class FlagValueTests
{
    private static readonly AiWeights Quiet = AiWeights.Default with { Noise = 0 };

    private static double Term(Game game, TeamId team, string term)
    {
        var terms = new Dictionary<string, double>();
        Evaluator.Score(game, team, Quiet, new EvalContext(game, team, TurnContext.For(1, 4, weGoFirst: true)), terms);
        return terms.GetValueOrDefault(term);
    }

    [Fact]
    public void A_fast_capturer_is_closer_to_a_flag_than_Infantry_the_same_steps_away()
    {
        var game = TestBoard.New();
        var grens = TestBoard.Add(game, TestBoard.Ger, Wehrmacht.Grenadiers, TestBoard.H(4, 0));
        var walking = Term(game, TestBoard.Ger, "pressure");
        game.State.Remove(grens.Id);
        TestBoard.Add(game, TestBoard.Ger, Wehrmacht.Kubelwagen, TestBoard.H(4, 0));
        var driving = Term(game, TestBoard.Ger, "pressure");

        // 4 moves a round (3 CP and a Speed Die) against 3: 4 steps count as 3. And the car gets there this round, the
        // squad (3 CP) does not: its pull counts at LaterPull.
        Assert.Equal(1 / (1 + 3.0), driving / walking * (AiWeights.Default.LaterPull / (1 + 4.0)), 6);
    }

    [Fact]
    public void Infantry_riding_in_a_transport_count_towards_flags_with_the_transport_s_moves()
    {
        var game = TestBoard.New();
        var car = TestBoard.Add(game, TestBoard.Ger, Wehrmacht.Kubelwagen, TestBoard.H(4, 0));
        var alone = Term(game, TestBoard.Ger, "pressure");
        game.State.AddPassenger(Wehrmacht.Grenadiers, game.Setup[TestBoard.Ger].Player, TestBoard.Ger, car.Id);

        Assert.Equal(7, Evaluator.Pace(game.State, game.State.Units.Single(u => u.CarriedBy == car.Id)));
        Assert.True(Term(game, TestBoard.Ger, "pressure") > 1.3 * alone);
    }

    [Fact]
    public void Fighting_power_near_a_flag_counts_by_its_share_and_by_how_soon_it_gets_there()
    {
        var game = TestBoard.New();
        var grens = TestBoard.Add(game, TestBoard.Ger, Wehrmacht.Grenadiers, TestBoard.H(2, 0));
        var alone = Term(game, TestBoard.Ger, "presence");
        Assert.True(alone > 0);

        // The same squad on the other side, as close: no one has the upper hand.
        TestBoard.Add(game, TestBoard.Us, Wehrmacht.Grenadiers, TestBoard.H(-2, 0));
        Assert.Equal(0, Term(game, TestBoard.Ger, "presence"), 6);

        // Ours waits in the Spawn Area, 4 steps out of range at 3 a round: it must move first and counts ThreatMove × (3/4)².
        game.State.Put(game.State[grens.Id] with { Hex = TestBoard.H(6, 0) });
        var far = Quiet.ThreatMove * 9 / 16.0;
        var share = (far - 1) / (far + 1);
        Assert.Equal(share * alone, Term(game, TestBoard.Ger, "presence"), 6);
    }

    [Fact]
    public void Taking_an_enemy_flag_counts_twice_a_neutral_one()
    {
        var game = TestBoard.New();
        TestBoard.Add(game, TestBoard.Ger, Wehrmacht.Grenadiers, TestBoard.H(0, 0));
        var neutral = Term(game, TestBoard.Ger, "flags");
        game.State.UpdateHex(TestBoard.H(0, 0), h => h with { Controller = TestBoard.Us });
        var before = -neutral; // the enemy's flag, if we were not on it

        // Neutralized, then captured. (Not exactly: the enemy's Victory flag income brings the end, and so the flag's
        // worth, a little closer.)
        Assert.Equal(neutral, Term(game, TestBoard.Ger, "flags"), 1);
        Assert.Equal(2 * neutral, Term(game, TestBoard.Ger, "flags") - before, 1);
    }

    [Fact]
    public void A_team_short_of_a_resource_values_it_more()
    {
        var game = TestBoard.New();
        var w = Quiet with { ResourceNeed = 1 };
        game.UpdateEconomy(TestBoard.Ger, e => e with { Stockpile = new ResourceAmounts(10, 0, 5) });
        var short_ = ResourceNeeds.Of(game, TestBoard.Ger, w);
        game.UpdateEconomy(TestBoard.Ger, e => e with { Stockpile = new ResourceAmounts(10, 30, 5) });
        var plenty = ResourceNeeds.Of(game, TestBoard.Ger, w);

        Assert.True(short_.Fuel > 1 && plenty.Fuel < short_.Fuel, $"{short_} {plenty}");
        Assert.True(plenty.Manpower > short_.Manpower);
        Assert.Equal(ResourceNeeds.None, ResourceNeeds.Of(game, TestBoard.Ger, w with { ResourceNeed = 0 }));
    }
}

public class SpawnTests
{
    [Fact]
    public void The_starting_squads_each_start_in_reach_of_a_different_home_flag()
    {
        // Across the Don: each of Team 1's three home flags is 3 steps from just one spawn hex, so taking all three in
        // round 1 needs exactly those three hexes.
        var history = new GameHistory(GameSetup.Create(Maps.AcrossTheDon, Factions.Us, Factions.Wehrmacht));
        history.Do(new StartMatch(MapLibrary.Team1));
        var ai = new HeuristicAi(AiWeights.Default, 1);
        for (var i = 0; i < 3; i++)
            history.Do(ai.StartingUnit(history.Game.Clone(), MapLibrary.Team1));

        var hexes = history.Game.State.Units.Where(u => u.Team == MapLibrary.Team1).Select(u => u.Hex!.Value).ToHashSet();
        Assert.Equal(new HashSet<HexCoord> { new(-1, 1), new(-4, 7), new(-5, 9) }, hexes);
    }

    [Fact]
    public void A_jeep_spawns_where_it_reaches_the_Victory_flag_next_round_not_next_to_a_lesser_flag()
    {
        // Spawn Area (-6,0)..(-6,3). A Victory flag 4 steps from the top three hexes (5 from the bottom one) and a
        // Manpower flag 2 steps from the bottom one. The Jeep moves 4 a round.
        var game = TestBoard.New(b =>
        {
            b.SetControlPoint(TestBoard.H(-2, -2), ResourceType.Victory);
            b.SetControlPoint(TestBoard.H(-5, 4), ResourceType.Manpower);
        });
        game.UpdateEconomy(TestBoard.Us, e => e with { Stockpile = new ResourceAmounts(10, 10, 10) });
        TestBoard.Add(game, TestBoard.Ger, Wehrmacht.Grenadiers, TestBoard.H(4, 0));

        for (var seed = 0; seed < 5; seed++)
        {
            var jeep = new PurchasePlanner(AiWeights.Default, new Random(seed)).Scores(game, TestBoard.Us)
                .Select(s => s.Action).OfType<BuyUnit>().Single(b => b.Unit == UsForces.WillysJeep.Name);
            Assert.Equal(4, jeep.Hex.DistanceTo(TestBoard.H(-2, -2)));
        }
    }
}
