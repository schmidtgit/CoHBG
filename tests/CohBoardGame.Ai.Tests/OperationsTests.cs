namespace CohBoardGame.Ai.Tests;

/// <summary>The Operations Deck: how many turns the AI picks, and what it assumes when the enemy picked.</summary>
public class OperationsTests
{
    private static readonly AiWeights Quiet = AiWeights.Default with { Noise = 0 };

    /// <summary>A match the US starts (it draws in round 1), with a Manpower flag three hexes in front of each squad.</summary>
    private static (Game Game, List<Unit> Squads) Squads(int count)
    {
        var rows = new[] { -1, 1, 3, 5 }.Take(count).ToList();
        var game = TestBoard.New(b =>
        {
            foreach (var r in rows)
                b.SetControlPoint(TestBoard.H(-2, r), ResourceType.Manpower);
        });
        game.StartMatch(TestBoard.Us, operationsDeck: true);
        var squads = rows.Select(r => TestBoard.Add(game, TestBoard.Us, UsForces.Riflemen, TestBoard.H(-5, r))).ToList();
        return (game, squads);
    }

    private static OperationSide Pick(Game game, OperationCard card)
    {
        var copy = game.Clone();
        copy.DrawOperation(TestBoard.Us, card);
        return new ManeuverPlanner(Quiet, new Random(1)).PickOperation(copy, TestBoard.Us);
    }

    [Fact]
    public void With_two_squads_to_move_it_picks_3_turns_over_4()
    {
        var (game, _) = Squads(2);

        var wanted = new ManeuverPlanner(Quiet, new Random(1)).WantedTurns(game, TestBoard.Us);

        Assert.Equal(2, wanted, 1);
        Assert.Equal(OperationSide.Bottom, Pick(game, new OperationCard(4, 3))); // 3 turns: the enemy does not get a 4th
        Assert.Equal(OperationSide.Top, Pick(game, new OperationCard(3, 4)));
        Assert.Equal(OperationSide.Top, Pick(game, new OperationCard(2, 5)));
    }

    [Fact]
    public void A_mortar_already_in_position_wants_no_turn()
    {
        var (game, _) = Squads(4);
        Assert.Equal(OperationSide.Top, Pick(game, new OperationCard(4, 3))); // four squads to move: 4 turns

        // The fourth squad is a mortar set up over the enemy instead: three units to move, so 3 turns.
        var (mortarGame, squads) = Squads(3);
        var enemy = TestBoard.Add(mortarGame, TestBoard.Ger, Wehrmacht.Grenadiers, TestBoard.H(1, -4));
        var mortar = TestBoard.Add(mortarGame, TestBoard.Us, UsForces.MortarTeam, TestBoard.H(-3, -2));
        new SetUpUnit(mortar.Id, MapKnowledge.Towards(mortar.Hex!.Value, enemy.Hex!.Value)).Apply(mortarGame);
        mortarGame.State.Put(CommandPoints.Refresh(mortarGame.State[mortar.Id]));
        Assert.True(mortarGame.State[mortar.Id].IsSetUp);

        Assert.Equal(3, new ManeuverPlanner(Quiet, new Random(1)).WantedTurns(mortarGame, TestBoard.Us), 1);
        Assert.Equal(OperationSide.Bottom, Pick(mortarGame, new OperationCard(4, 3)));
        _ = squads;
    }

    [Fact]
    public void The_team_that_did_not_pick_weighs_the_turns_it_may_still_get()
    {
        // Short side picked, full deck unseen: 2 turns on 4 cards, 3 on 5, 4 on 5.
        int[] shortSide = [.. Operations.Deck.Select(c => c.Top)];

        var second = TurnContext.Guess(2, shortSide, weGoFirst: false);
        Assert.Equal(10 / 14.0, second.OurMoreChance, 6); // a 3rd turn unless the card says 2
        Assert.Equal(second.OurMoreChance, second.EnemyMoreChance);
        Assert.Equal(2, second.OurTurnsLeft); // 1 or 2 more, as likely: rounded up

        var last = TurnContext.Guess(4, shortSide, weGoFirst: false);
        Assert.Equal(new TurnContext(4, 0, 0, 1, 1), last); // turn 4 of a short Operation is the last

        Assert.Equal(TurnContext.For(2, 3, weGoFirst: true), TurnContext.Guess(2, [3, 3], weGoFirst: true));
    }

    [Fact]
    public void It_only_knows_the_number_of_turns_when_it_picked()
    {
        var game = TestBoard.New();
        game.StartMatch(TestBoard.Us, operationsDeck: true);
        game.DrawOperation(TestBoard.Us, new OperationCard(2, 5));
        game.PickOperation(TestBoard.Us, OperationSide.Top);

        Assert.Equal(TurnContext.For(1, 2, weGoFirst: true), TurnContext.Known(game, TestBoard.Us, 1));
        var guess = TurnContext.Known(game, TestBoard.Ger, 1);
        Assert.True(guess.OurMoreChance == 1 && guess.OurTurnsLeft >= 1); // at least 2 turns on the short side
        Assert.True(TurnContext.Known(game, TestBoard.Ger, 2).OurMoreChance is > 0 and < 1);
    }

    [Fact]
    public void Saved_weights_without_a_knob_keep_its_default()
    {
        var read = AiWeights.FromJson("""{ "VictoryPoint": 7.5 }""");

        Assert.Equal(7.5, read.VictoryPoint);
        Assert.Equal(AiWeights.Default with { VictoryPoint = 7.5 }, read);
        Assert.Equal(1, read.OperationTurns);
    }

    [Fact]
    public void An_ai_match_plays_the_picked_number_of_turns_and_replays()
    {
        var setup = GameSetup.Create(Maps.AcrossTheDon, Factions.Soviet, Factions.British);
        var match = new Match(setup, new HeuristicAi(AiWeights.Default, 5), new HeuristicAi(AiWeights.Default, 6), diceSeed: 5) { MaxRounds = 3 };

        var result = match.Play();

        Assert.Empty(result.Problems);
        var log = match.History.Log;
        Assert.True(match.History.Game.UsesOperations);
        for (var round = 1; round <= 3; round++)
        {
            var picked = log.Where(l => l.Round == round && l.Action is DrawOperation).Select(l => (DrawOperation)l.Action).Single();
            var side = log.Where(l => l.Round == round && l.Action is PickOperation).Select(l => ((PickOperation)l.Action).Side).Single();
            var turns = picked.Card.Turns(side);
            foreach (var team in setup.Teams)
                Assert.Equal(turns, log.Count(l => l.Round == round && l.Action is BeginTurn b && b.Team == team.Team));
        }
        var replay = GameHistory.FromJson(match.History.ToJson(), out var problem);
        Assert.Null(problem);
        Assert.Equal(log.Select(l => l.Text), replay.Log.Select(l => l.Text));
    }
}
