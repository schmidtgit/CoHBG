namespace CohBoardGame.Ai.Tests;

/// <summary>Planning whole Maneuver turns (SearchLimits): better turns than one step at a time, played as planned.</summary>
public class SearchTests
{
    private static readonly AiWeights Quiet = AiWeights.Default with { Noise = 0 };

    /// <summary>
    /// The weights the <see cref="LastTurn"/> tests were written for: a flag the squads cannot reach this round pulls in
    /// full (LaterPull 1). That pull is the greedy trap they rely on; with less of it the greedy step finds the kill too.
    /// </summary>
    private static readonly AiWeights LastTurnWeights = Quiet with { LaterPull = 1 };

    /// <summary>The last turn of a round: two Riflemen, Grenadiers on 2 health within reach.</summary>
    private static (Game Game, EvalContext Context) LastTurn(AiWeights? w = null)
    {
        var game = TestBoard.New();
        TestBoard.Add(game, TestBoard.Us, UsForces.Riflemen, TestBoard.H(-5, 2));
        TestBoard.Add(game, TestBoard.Us, UsForces.Riflemen, TestBoard.H(-5, 4));
        var grens = TestBoard.Add(game, TestBoard.Ger, Wehrmacht.Grenadiers, TestBoard.H(-2, 3));
        game.State.Put(grens with { Health = 2 });
        return (game, new EvalContext(game, TestBoard.Us, TurnContext.For(4, 4, weGoFirst: false), w ?? LastTurnWeights));
    }

    /// <summary>Plays the planner's turn on the game; the steps played.</summary>
    private static List<IReadOnlyList<GameAction>> PlayTurn(ManeuverPlanner planner, Game game, EvalContext context)
    {
        var steps = new List<IReadOnlyList<GameAction>>();
        var cp = ManeuverPlanner.CpPerTurn;
        while (steps.Count < 6 && planner.Next(game.Clone(), TestBoard.Us, cp, context) is { } step)
        {
            var before = ManeuverPlanner.CpSpent(game, TestBoard.Us);
            foreach (var action in step)
                action.Apply(game);
            cp -= ManeuverPlanner.CpSpent(game, TestBoard.Us) - before;
            steps.Add(step);
        }
        return steps;
    }

    [Fact]
    public void A_planned_turn_uses_several_units_and_ends_better_than_the_best_step_each_time()
    {
        var w = LastTurnWeights;
        var (greedyGame, context) = LastTurn(w);
        PlayTurn(new ManeuverPlanner(w, new Random(1)), greedyGame, context);
        var (plannedGame, _) = LastTurn(w);
        var planned = PlayTurn(new ManeuverPlanner(w, new Random(1)) { Search = SearchLimits.Turn }, plannedGame, context);

        Assert.True(planned.Select(s => s[0]).OfType<BuildDefenses>().Select(b => b.Unit).Distinct().Count() == 2
            || planned.Count >= 2, string.Join(" | ", planned.Select(s => string.Join(";", s))));
        var (plannedScore, greedyScore) = (Evaluator.Score(plannedGame, TestBoard.Us, w, context), Evaluator.Score(greedyGame, TestBoard.Us, w, context));
        Assert.True(plannedScore > greedyScore + 0.5, $"planned {plannedScore:F3}, greedy {greedyScore:F3}");
    }

    [Fact]
    public void A_planned_turn_weighs_every_defense_a_unit_could_build_not_just_the_first()
    {
        // Our Riflemen hold the flag and the enemy has only a tank: wire (the first option) stops nothing, a tank trap
        // stops it. Both leave the units alike, so the search must tell the positions apart by the hex.
        var game = TestBoard.New();
        TestBoard.Add(game, TestBoard.Us, UsForces.Riflemen, TestBoard.H(0, 0));
        game.State.UpdateHex(TestBoard.H(0, 0), h => h with { Controller = TestBoard.Us });
        TestBoard.Add(game, TestBoard.Ger, Wehrmacht.PanzerIV, TestBoard.H(5, -2));
        var context = new EvalContext(game, TestBoard.Us, TurnContext.For(1, 4, weGoFirst: true), Quiet);

        var steps = PlayTurn(new ManeuverPlanner(Quiet, new Random(1)) { Search = SearchLimits.Turn }, game, context);

        Assert.True(game.State.HasTankTrap(TestBoard.H(0, 0)), string.Join(" | ", steps.Select(s => string.Join(";", s))));
    }

    [Fact]
    public void The_plan_is_played_without_thinking_again_unless_the_board_changes()
    {
        var (game, context) = LastTurn();
        var planner = new ManeuverPlanner(LastTurnWeights, new Random(1)) { Search = SearchLimits.Turn };
        var first = planner.Next(game.Clone(), TestBoard.Us, 3, context)!;
        foreach (var action in first)
            action.Apply(game);

        var scored = Evaluator.Scored;
        var second = planner.Next(game.Clone(), TestBoard.Us, 2, context);
        Assert.NotNull(second);
        Assert.True(Evaluator.Scored - scored < 5); // from the plan (other tests may score a few meanwhile)

        // Someone moves a unit by hand: the plan no longer fits, so the AI thinks again.
        var grens = game.State.Units.Single(u => u.Team == TestBoard.Ger);
        game.State.Put(grens with { Hex = TestBoard.H(2, 2) });
        scored = Evaluator.Scored;
        planner.Next(game.Clone(), TestBoard.Us, 2, context);
        Assert.True(Evaluator.Scored - scored > 20);
    }

    [Fact]
    public void With_other_CP_left_than_the_plan_expects_the_ai_thinks_again()
    {
        // The match counts the move of a unit destroyed by Overwatch on its way; the plan cannot see that.
        var (game, context) = LastTurn();
        var planner = new ManeuverPlanner(LastTurnWeights, new Random(1)) { Search = SearchLimits.Turn };
        var first = planner.Next(game.Clone(), TestBoard.Us, 3, context)!;
        var before = ManeuverPlanner.CpSpent(game, TestBoard.Us);
        foreach (var action in first)
            action.Apply(game);
        var cpLeft = 3 - (ManeuverPlanner.CpSpent(game, TestBoard.Us) - before);

        var scored = Evaluator.Scored;
        planner.Next(game.Clone(), TestBoard.Us, cpLeft + 1, context);
        Assert.True(Evaluator.Scored - scored > 20);
    }

    [Fact]
    public async Task Thinking_in_the_background_leaves_the_plan_ready()
    {
        var (game, context) = LastTurn();
        var planner = new ManeuverPlanner(LastTurnWeights, new Random(1)) { Search = SearchLimits.Deep with { Replies = 0 } };
        var pauses = 0;
        await planner.ThinkAsync(game.Clone(), TestBoard.Us, 3, context, () => { pauses++; return Task.CompletedTask; });

        var scored = Evaluator.Scored;
        Assert.NotNull(planner.Next(game.Clone(), TestBoard.Us, 3, context));
        Assert.True(Evaluator.Scored - scored < 5);
    }

    [Fact]
    public async Task Out_of_time_for_the_turn_it_goes_on_one_step_at_a_time()
    {
        var (game, context) = LastTurn();
        var planner = new ManeuverPlanner(LastTurnWeights, new Random(1)) { Search = SearchLimits.Deep with { Seconds = 1e-6 } };
        var greedy = new ManeuverPlanner(LastTurnWeights, new Random(1));

        await planner.ThinkAsync(game.Clone(), TestBoard.Us, 3, context, () => Task.CompletedTask); // uses up the time
        await planner.ThinkAsync(game.Clone(), TestBoard.Us, 3, context, () => Task.CompletedTask);

        var scored = Evaluator.Scored;
        var step = planner.Next(game.Clone(), TestBoard.Us, 3, context);
        Assert.True(Evaluator.Scored - scored < 5); // thought out in the background
        Assert.Equal(greedy.Next(game.Clone(), TestBoard.Us, 3, context), step);

        planner.Forget(); // a new turn: time to think again
        await planner.ThinkAsync(game.Clone(), TestBoard.Us, 3, context, () => Task.CompletedTask);
        Assert.NotNull(planner.Next(game.Clone(), TestBoard.Us, 3, context));
    }

    [Fact]
    public void Against_the_enemys_reply_the_ai_still_plays_a_legal_turn()
    {
        var game = TestBoard.New();
        TestBoard.Add(game, TestBoard.Us, UsForces.Riflemen, TestBoard.H(-3, 0));
        TestBoard.Add(game, TestBoard.Us, UsForces.Riflemen, TestBoard.H(-3, 2));
        TestBoard.Add(game, TestBoard.Ger, Wehrmacht.Grenadiers, TestBoard.H(3, 0));
        TestBoard.Add(game, TestBoard.Ger, Wehrmacht.Grenadiers, TestBoard.H(3, -2));
        var context = new EvalContext(game, TestBoard.Us, TurnContext.For(1, 4, weGoFirst: true), Quiet);

        var steps = PlayTurn(new ManeuverPlanner(Quiet, new Random(1)) { Search = SearchLimits.Deep with { Seconds = 0 } }, game, context);

        Assert.NotEmpty(steps);
        Assert.True(ManeuverPlanner.CpSpent(game, TestBoard.Us) <= ManeuverPlanner.CpPerTurn);
    }
}
