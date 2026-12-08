using CohBoardGame.Model.State;

namespace CohBoardGame.Model.Log;

/// <summary>
/// A game and the log of every action taken in it. The board after any number of actions can be shown
/// (<see cref="Seek"/>), which also works as undo: doing a new action while looking at an earlier point discards the
/// later ones. Save with <see cref="ToRecord"/>; load with <see cref="FromRecord"/>, which replays the actions.
/// </summary>
public sealed class GameHistory
{
    private readonly List<LoggedAction> _log = [];
    private readonly List<Game> _games; // _games[i]: the game after the first i actions

    public GameHistory(GameSetup setup)
    {
        Setup = setup;
        _games = [new Game(setup)];
    }

    public GameSetup Setup { get; }

    /// <summary>Every action taken, oldest first (including any after <see cref="Position"/>).</summary>
    public IReadOnlyList<LoggedAction> Log => _log;

    /// <summary>How many actions of the log the current board includes.</summary>
    public int Position { get; private set; }

    public bool AtEnd => Position == _log.Count;

    /// <summary>The game at <see cref="Position"/>. Change it only through <see cref="Do"/>.</summary>
    public Game Game => _games[Position];

    /// <summary>Changes whenever the log does (to know when to save).</summary>
    public int Version { get; private set; }

    /// <summary>
    /// Applies the action to the current board and logs it, discarding any actions after <see cref="Position"/>.
    /// Throws <see cref="InvalidOperationException"/> (and logs nothing) if it is not possible.
    /// </summary>
    public ActionOutcome Do(GameAction action)
    {
        var game = Game.Clone();
        var round = game.Round;
        ActionOutcome outcome;
        try
        {
            outcome = action.Apply(game);
        }
        catch (Exception e) when (e is ArgumentException or KeyNotFoundException)
        {
            throw new InvalidOperationException(e.Message, e);
        }

        _log.RemoveRange(Position, _log.Count - Position);
        _games.RemoveRange(Position + 1, _games.Count - Position - 1);
        _log.Add(new LoggedAction(round, outcome.Text, action));
        _games.Add(game);
        Position++;
        Version++;
        return outcome;
    }

    /// <summary>The game after the first <paramref name="position"/> actions (0: the start). Read it, don't change it.</summary>
    public Game GameAt(int position) => _games[Math.Clamp(position, 0, _log.Count)];

    /// <summary>Shows the board after the first <paramref name="position"/> actions (0: the start).</summary>
    public void Seek(int position) => Position = Math.Clamp(position, 0, _log.Count);

    /// <summary>Discards the actions after <see cref="Position"/>, as a new action would: undoing them for good.</summary>
    public void Truncate()
    {
        if (AtEnd)
            return;
        _log.RemoveRange(Position, _log.Count - Position);
        _games.RemoveRange(Position + 1, _games.Count - Position - 1);
        Version++;
    }

    public GameRecord ToRecord() => GameRecord.For(Setup, _log.ToList());

    public string ToJson() => ToRecord().ToJson();

    /// <summary>
    /// Replays a saved game. If an action can no longer be replayed (e.g. the map or a rule changed since), the game
    /// stops there and <paramref name="problem"/> says which action failed and why.
    /// </summary>
    public static GameHistory FromRecord(GameRecord record, out string? problem)
    {
        var history = new GameHistory(record.ToSetup());
        problem = null;
        for (var i = 0; i < record.Actions.Count; i++)
        {
            try
            {
                history.Do(record.Actions[i].Action);
            }
            catch (InvalidOperationException e)
            {
                problem = $"Stopped at action {i + 1} of {record.Actions.Count} (\"{record.Actions[i].Text}\"): {e.Message}";
                break;
            }
        }
        return history;
    }

    /// <summary>Reads and replays a saved game file; see <see cref="FromRecord"/>.</summary>
    public static GameHistory FromJson(string json, out string? problem) => FromRecord(GameRecord.FromJson(json), out problem);
}
