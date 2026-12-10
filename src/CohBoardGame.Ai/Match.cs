using System.Diagnostics;

namespace CohBoardGame.Ai;

/// <summary>How a match ended.</summary>
public sealed record MatchResult(
    TeamId? Winner,
    int Rounds,
    IReadOnlyDictionary<TeamId, int> VictoryPoints,
    IReadOnlyList<string> Problems,
    TimeSpan Duration)
{
    public bool Finished => Winner is not null;
}

/// <summary>
/// Runs a full game between two AIs with the rulebook's structure (<see cref="MatchFlow"/>), logging every action in a
/// <see cref="GameHistory"/> so the game can be replayed in the viewer. Actions an AI proposes that the rules refuse are
/// reported in <see cref="MatchResult.Problems"/> and skipped.
/// <para>
/// The AIs only ever get copies of the game: the one way they change it is by committing actions. Dice are real:
/// rolled from the operating system's randomness (<see cref="RandomDice"/>) only after both teams have committed
/// their targets, so an AI can weigh the odds (<see cref="Combat.Odds"/>) but never knows a roll in advance. Pass
/// <paramref name="diceSeed"/> only to reproduce a game while debugging. The rolls are stored in the log for replay.
/// </para>
/// </summary>
public sealed class Match(GameSetup setup, IGameAi team1, IGameAi team2, int? diceSeed = null)
{
    /// <summary>A game still going after this many rounds stops without a winner.</summary>
    public int MaxRounds { get; init; } = 40;

    public int VictoryTarget { get; init; } = Game.DefaultVictoryTarget;

    /// <summary>Whether each round's turns come from the Operations Deck (Full Game Rules) rather than 4 (First Game Rules).</summary>
    public bool OperationsDeck { get; init; } = true;

    /// <summary>Per-round progress messages (optional).</summary>
    public Action<string>? Progress { get; init; }

    /// <summary>The commander hands to deal each team (CMD-1); a team with none is dealt one by <see cref="MatchFlow"/>.</summary>
    public IReadOnlyDictionary<TeamId, IReadOnlyList<Model.Content.Commander>>? Hands { get; init; }

    /// <summary>Commanders the teams must play (the arena's <c>--commander</c>): picked before the match starts (sandbox).</summary>
    public IReadOnlyDictionary<TeamId, Model.Content.Commander>? Commanders { get; init; }

    public GameHistory History { get; } = new(setup);

    public MatchResult Play()
    {
        var clock = Stopwatch.StartNew();
        foreach (var (team, commander) in Commanders ?? new Dictionary<TeamId, Model.Content.Commander>())
        {
            if (History.Game.State.CommanderOf(team) is null)
                History.Do(new ChooseCommander(team, commander.Name, Sandbox: true));
        }
        var flow = new MatchFlow(History, new Dictionary<TeamId, IGameAi> { [setup.Team1.Team] = team1, [setup.Team2.Team] = team2 }, diceSeed)
        {
            VictoryTarget = VictoryTarget,
            MaxRounds = MaxRounds,
            OperationsDeck = OperationsDeck,
            Hands = Hands,
        };
        var round = History.Game.Round;
        while (flow.Advance())
        {
            if (History.Game.Round != round)
            {
                round = History.Game.Round;
                Progress?.Invoke($"round {round - 1}: VP {string.Join(" – ", setup.Teams.Select(t => $"{t.Faction.Name} {History.Game.VictoryPoints(t.Team)}"))}");
            }
        }

        var game = History.Game;
        return new MatchResult(game.Winner, game.IsOver ? game.Round : game.Round - 1,
            setup.Teams.ToDictionary(t => t.Team, t => game.VictoryPoints(t.Team)), flow.Problems, clock.Elapsed);
    }
}
