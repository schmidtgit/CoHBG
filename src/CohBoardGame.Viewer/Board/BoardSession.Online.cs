using CohBoardGame.Ai;
using CohBoardGame.Model;
using CohBoardGame.Model.Log;
using CohBoardGame.Model.Rules;
using CohBoardGame.Model.State;

namespace CohBoardGame.Viewer.Board;

/// <summary>This browser's part in a game over the internet: the team it plays, and the team of the player who created it.</summary>
public sealed record OnlineSeat(TeamId Team, TeamId Host);

/// <summary>
/// A game over the internet (docs/MULTIPLAYER.md): each browser plays one team, and the log is shared through the relay,
/// one entry at a time. The board is the same as against the computer, with the other team's moves arriving from the
/// relay instead of from the AI.
/// <list type="bullet">
/// <item>Whose move it is follows from the match (<see cref="Writer"/>): the team whose step it is, or either team in the
/// steps both play at once (the Damage Phase, repairs). Only that browser changes the log, and it plays the match's own
/// steps after its move (beginning the next turn, the Supply Phase, ...) and sends them with it.</item>
/// <item>What is sent is what changed since the relay last had the log (<see cref="Outgoing"/>): new actions, or fewer
/// (an Undo of the browser's own moves, back to the other player's last entry).</item>
/// <item>In the Damage Phase and the repairs each team commits its choices (<see cref="SyncCommit"/>, not shown to the
/// other player until both are in); the browser whose commit completes the step rolls the dice (or ends the round) and
/// sends that with its commit, so it happens once.</item>
/// </list>
/// </summary>
public sealed partial class BoardSession
{
    /// <summary>This browser's part in a game over the internet (null: not one).</summary>
    public OnlineSeat? Online { get; private set; }

    public bool IsOnline => Online is not null;

    /// <summary>The team the other player plays, over the internet (null: not online).</summary>
    public TeamId? Remote => Online is { } seat ? Game.Other(seat.Team) : null;

    public bool IsRemote(TeamId team) => Remote == team;

    /// <summary>The relay's seat of a team: the host's team is seat 1.</summary>
    public int SeatOf(TeamId team) => Online is { } seat && team != seat.Host ? 2 : 1;

    /// <summary>The log as the relay has it (so what changed since is what to send).</summary>
    private List<LoggedAction> _confirmed = [];

    /// <summary>How many of the relay's entries this board has (the next entry's number).</summary>
    public int SyncedEntries { get; private set; }

    /// <summary>The log's length after the other player's last entry: Undo stops there.</summary>
    private int _opponentFloor;

    private readonly Dictionary<(TeamId Team, int At, CommitStep Step), SyncCommit> _commits = [];
    private SyncCommit? _myCommit;
    private bool _myCommitSent;

    /// <summary>Why the game cannot go on here (an entry that does not replay); null while it can.</summary>
    public string? OnlineProblem { get; set; }

    /// <summary>
    /// The team that may change the log now (the relay's lock): the team whose step it is; null in the steps both teams
    /// play at once and once the game is over. The match's own steps between them are played by the browser whose move
    /// led to them (<see cref="MayPlayMatchSteps"/>), so none is left waiting; should one be, the host plays it. Read at
    /// the end of the log.
    /// </summary>
    public TeamId? Writer
    {
        get
        {
            if (Online is not { } seat || Flow is not { } flow)
                return null;
            var position = History.Position;
            History.Seek(History.Log.Count);
            var p = flow.Position;
            History.Seek(position);
            return p.Step switch
            {
                MatchStep.Damage or MatchStep.Repairs or MatchStep.Over => null,
                _ when !IsDecision(p) => seat.Host,
                _ => p.Team ?? seat.Host,
            };
        }
    }

    /// <summary>Whether this browser may change the log now (always, when not online).</summary>
    public bool MyMove => Online is not { } seat || OnlineProblem is null && (Writer is not { } writer || writer == seat.Team);

    /// <summary>
    /// Whether this browser plays the match's own steps that are due (beginning a turn, the Supply Phase, ...): always
    /// on one device; over the internet when its move led to them (it has changed the log since the relay last had it),
    /// or, with nothing of its own to send, when it is the host and one was left waiting.
    /// </summary>
    private bool MayPlayMatchSteps => Online is not { } seat || OnlineProblem is null && (HasOutgoing || Writer == seat.Team);

    /// <summary>Who the other side is, for messages: "the computer", "your opponent" or the team's name at the table.</summary>
    public string OpponentName => VersusAi ? "the computer" : Remote is { } remote ? TeamName(remote) : "the other team";

    /// <summary>Why a person's action cannot be taken now in a game over the internet (null: it can, or not online).</summary>
    private string? WhyNotOnline(GameAction action)
    {
        if (Online is null)
            return null;
        if (OnlineProblem is { } problem)
            return problem;
        if (action is RestartGame)
            return "A game over the internet cannot be wiped.";
        if (!History.AtEnd)
            return "Go to the end of the log to play on (the game is shared: the past cannot be changed).";
        if (CurrentCommitStep is { } step)
            return step.Step == CommitStep.Repairs ? "Pick your repairs, then Next." : "Assign your damage, then Next.";
        return MyMove ? null : $"It is {OpponentName}'s move: wait for it.";
    }

    // ------------------------------------------------------------------ the steps both teams play at once

    /// <summary>The step both teams are committing their choices for, at the end of the log (null: none now).</summary>
    private (CommitStep Step, int At)? CurrentCommitStep =>
        Online is null || !History.AtEnd || Flow?.Position is not { } p ? null
        : p.Step == MatchStep.Damage ? (MachineGunStep ? CommitStep.MachineGuns : CommitStep.Targets, History.Log.Count)
        : p.Step == MatchStep.Repairs ? (CommitStep.Repairs, History.Log.Count)
        : null;

    /// <summary>Whether this browser's team has locked in its choices for the current step (and waits for the other's).</summary>
    public bool Committed => Online is { } seat && CurrentCommitStep is { } s && _commits.ContainsKey((seat.Team, s.At, s.Step));

    /// <summary>Whether the board waits for the other player's choices in a step both play at once.</summary>
    public bool WaitingForOpponent => Committed;

    /// <summary>The teams that commit in a step: both in the Damage Phase, those with a choice of repairs.</summary>
    private IEnumerable<TeamId> Committers(CommitStep step) =>
        step == CommitStep.Repairs ? Setup.Teams.Select(t => t.Team).Where(t => Supply.HasRepairChoice(State, t)) : Setup.Teams.Select(t => t.Team);

    /// <summary>This browser's team locks in its choices for the current step; the step completes if the other's are in.</summary>
    private void Commit(IReadOnlyList<Assignment>? shots, IReadOnlyList<RepairOrder>? repairs)
    {
        if (Online is not { } seat || CurrentCommitStep is not { } s || Committed)
            return;
        var commit = new SyncCommit(seat.Team, s.At, s.Step, shots, repairs);
        _commits[(seat.Team, s.At, s.Step)] = commit;
        (_myCommit, _myCommitSent) = (commit, false);
        Aiming = null;
        AimTargets = new HashSet<Model.Hexes.HexCoord>();
        if (!CompleteCommits())
        {
            Message = s.Step switch
            {
                CommitStep.MachineGuns => $"Your machine guns' targets are locked in: waiting for {OpponentName}'s.",
                CommitStep.Targets => $"Your targets are locked in: the dice are rolled once {OpponentName} has locked in theirs.",
                _ => $"Your repairs are in: the round ends once {OpponentName} has picked theirs.",
            };
        }
    }

    /// <summary>
    /// When every team that commits in the current step has: the machine guns fire (on both boards, nothing to send), or,
    /// if this browser's commit came last (not yet sent), it rolls the dice or ends the round. Returns whether it did.
    /// </summary>
    private bool CompleteCommits()
    {
        var done = false;
        while (Flow is { } flow && CurrentCommitStep is { } s)
        {
            var commits = Committers(s.Step).Select(t => _commits.GetValueOrDefault((t, s.At, s.Step))).ToList();
            if (commits.Any(c => c is null))
                break;
            var ordered = commits.OrderBy(c => c!.Team.Value).ToList();
            var last = _myCommit is { } mine && !_myCommitSent && mine.At == s.At && mine.Step == s.Step;
            if (s.Step == CommitStep.MachineGuns)
            {
                var pinned = flow.CommitMachineGuns([.. ordered.SelectMany(c => c!.Shots ?? [])]);
                Plan.Clear();
                var names = pinned.Where(id => State.TryGetUnit(id, out _)).Select(id => Describe(State[id])).ToList();
                var shots = flow.CommittedMachineGuns!.Select(a => $"{State[a.Attacker].Profile.Name} → {ShotText(a)}").ToList();
                Message = $"Machine guns: {(shots.Count == 0 ? "none fired" : string.Join("; ", shots))}. " +
                          $"{(names.Count == 0 ? "Nobody is pinned." : $"Pinned (cannot fire or capture): {string.Join(", ", names)}.")} Now the other units' targets.";
                done = true;
                continue;
            }
            if (!last)
                break; // the other browser completes it, and sends what happened
            var before = Game;
            PersonActed();
            if (s.Step == CommitStep.Targets)
                flow.RollDamage([.. ordered.SelectMany(c => c!.Shots ?? [])]);
            else
                flow.CloseRepairs([.. ordered.SelectMany(c => c!.Repairs ?? [])]);
            Plan.Clear();
            _repairs.Clear();
            Message = History.Log[^1].Text;
            Recent = Changed(before, []);
            RunMatchSteps();
            done = true;
        }
        return done;
    }

    /// <summary>
    /// A failed assault with nowhere to retreat is left where it is (to sort out by hand), on both boards alike: the
    /// match notes it without a log entry, so each browser does it itself.
    /// </summary>
    private void SkipStuckAssaultsOnline()
    {
        if (Online is null || Flow is not { } flow || !History.AtEnd)
            return;
        var skipped = false;
        for (var i = 0; i < 20 && flow.Position is { Step: MatchStep.FailedAssault, Unit: { } id } && State.TryGetUnit(id, out var unit)
                        && Retreat.AfterFailedAssault(State, unit).Count == 0; i++)
        {
            flow.CannotRetreat(id);
            skipped = true;
        }
        if (skipped)
            RunMatchSteps();
    }

    // ------------------------------------------------------------------ the relay's entries

    /// <summary>
    /// What to send the relay now (null: nothing): the actions since the log it has (from the first that differs, so an
    /// Undo is a shorter log) and this browser's commit if it is not sent yet, with the lock for after it (the seat whose
    /// move it is then, 0: either) and the log it leaves.
    /// </summary>
    public (SyncEntry Entry, IReadOnlyList<LoggedAction> Log, int Lock)? Outgoing()
    {
        if (Online is null || OnlineProblem is not null)
            return null;
        var log = History.Log;
        var same = 0;
        while (same < log.Count && same < _confirmed.Count && ReferenceEquals(log[same], _confirmed[same]))
            same++;
        var commit = _myCommit is { } mine && !_myCommitSent ? mine : null;
        if (same == log.Count && same == _confirmed.Count && commit is null)
            return null;
        var writer = Writer;
        return (new SyncEntry(same, [.. log.Skip(same).Select(l => l.Action)], commit), [.. log], writer is { } team ? SeatOf(team) : 0);
    }

    /// <summary>Whether there is something to send the relay (<see cref="Outgoing"/>, without building it).</summary>
    public bool HasOutgoing
    {
        get
        {
            if (Online is null || OnlineProblem is not null)
                return false;
            if (_myCommit is not null && !_myCommitSent)
                return true;
            var log = History.Log;
            if (log.Count != _confirmed.Count)
                return true;
            for (var i = log.Count - 1; i >= 0; i--)
            {
                if (!ReferenceEquals(log[i], _confirmed[i]))
                    return true;
            }
            return false;
        }
    }

    /// <summary>Takes back what this browser did that the relay would not take, saying why.</summary>
    public void DiscardUnsent(string why)
    {
        var discarded = ResetToConfirmed();
        if (_myCommit is { } mine && !_myCommitSent)
        {
            _commits.Remove((mine.Team, mine.At, mine.Step));
            _myCommit = null;
            discarded = true;
        }
        if (discarded)
            Message = why;
        Refresh();
    }

    /// <summary>The relay took <paramref name="entry"/> as entry number <paramref name="seq"/>.</summary>
    public void Sent(SyncEntry entry, IReadOnlyList<LoggedAction> log, int seq)
    {
        if (seq != SyncedEntries)
            return; // already read back from the relay
        _confirmed = [.. log];
        SyncedEntries = seq + 1;
        if (entry.Commit is { } commit && commit == _myCommit)
            _myCommitSent = true;
    }

    /// <summary>
    /// Applies entries read from the relay, in order (those already here are skipped): the log is cut back to each one's
    /// start and its actions done, and its commit noted. A move of this browser's the relay did not take (the other
    /// player's came first) is taken back. The other player's moves are highlighted, as the computer's are.
    /// </summary>
    public void Receive(IEnumerable<(int Seq, int Seat, SyncEntry Entry)> entries)
    {
        if (Online is not { } seat)
            return;
        var before = Game;
        var news = new List<string>();
        var applied = false;
        foreach (var (seq, entrySeat, entry) in entries.OrderBy(e => e.Seq))
        {
            if (seq < SyncedEntries)
                continue;
            if (seq > SyncedEntries)
            {
                OnlineProblem = $"Entry {SyncedEntries + 1} of the game is missing. Reload the page.";
                break;
            }
            if (ResetToConfirmed())
                news.Add($"Your last move did not reach the game server before {OpponentName}'s: it was taken back.");
            var count = History.Log.Count;
            if (!Apply(History, entry, out var problem))
            {
                OnlineProblem = $"{OpponentName}'s move does not replay here ({problem}). Reload the page; if it stays, the two of you play different versions.";
                break;
            }
            if (entry.Commit is { } commit)
            {
                _commits[(commit.Team, commit.At, commit.Step)] = commit;
                if (commit == _myCommit)
                    _myCommitSent = true;
            }
            _confirmed = [.. History.Log];
            SyncedEntries = seq + 1;
            applied = true;
            if (entrySeat != SeatOf(seat.Team))
            {
                _opponentFloor = History.Log.Count;
                news.AddRange(History.Log.Skip(Math.Min(count, entry.From)).Select(l => l.Text));
            }
        }
        if (!applied)
            return;
        if (_myCommit is { } mine && !_myCommitSent && mine.At != History.Log.Count)
            _myCommit = null; // the step it was for has passed
        if (news.Count > 0)
        {
            Recent = Changed(before, []);
            Message = string.Join(" ", news);
        }
        Unloading = null;
        CompleteCommits();
        Refresh();
    }

    /// <summary>Applies one entry to a log: cut back to its start, then its actions. False (and why) if it does not replay.</summary>
    private static bool Apply(GameHistory history, SyncEntry entry, out string? problem)
    {
        problem = null;
        if (entry.From > history.Log.Count)
        {
            problem = $"it continues a log of {entry.From} actions, this one has {history.Log.Count}";
            return false;
        }
        history.Seek(entry.From);
        history.Truncate();
        foreach (var action in entry.Actions)
        {
            try
            {
                history.Do(action);
            }
            catch (InvalidOperationException e)
            {
                problem = $"{action.GetType().Name}: {e.Message}";
                return false;
            }
        }
        return true;
    }

    /// <summary>Takes back what this browser did that the relay does not have. Returns whether there was anything.</summary>
    private bool ResetToConfirmed()
    {
        History.Seek(History.Log.Count);
        var log = History.Log;
        var same = 0;
        while (same < log.Count && same < _confirmed.Count && ReferenceEquals(log[same], _confirmed[same]))
            same++;
        if (same == log.Count && same == _confirmed.Count)
            return false;
        var redo = _confirmed.Skip(same).Select(l => l.Action).ToList();
        History.Seek(same);
        History.Truncate();
        foreach (var action in redo)
            History.Do(action);
        _confirmed = [.. History.Log];
        Plan.Clear();
        return true;
    }

    /// <summary>
    /// A game over the internet read from the relay: <paramref name="header"/> sets it up, its entries replay it, and
    /// this browser plays <paramref name="team"/>. If an entry does not replay, the board stops there and says so.
    /// </summary>
    public static BoardSession Join(OnlineHeader header, TeamId team, IReadOnlyList<(int Seq, int Seat, SyncEntry Entry)> entries, string? message = null)
    {
        var setup = header.ToSetup();
        var history = new GameHistory(setup);
        var commits = new List<SyncCommit>();
        var floor = 0;
        string? problem = null;
        var seat = new OnlineSeat(team, header.Host);
        var mySeat = team == header.Host ? 1 : 2;
        var count = 0;
        foreach (var (_, entrySeat, entry) in entries.OrderBy(e => e.Seq))
        {
            if (!Apply(history, entry, out var why))
            {
                problem = $"The game stops at entry {count + 1} of {entries.Count}: {why}. The two of you may play different versions: reload the page.";
                break;
            }
            if (entry.Commit is { } commit)
                commits.Add(commit);
            if (entrySeat != mySeat)
                floor = history.Log.Count;
            count++;
        }
        // A game the host made but whose first entry never reached the relay starts here as a new one.
        var session = new BoardSession(history, problem ?? message, table: true, operationsDeck: header.OperationsDeck,
            coreCommanders: header.CoreCommanders, dealHands: team == header.Host, online: seat);
        session._confirmed = [.. history.Log];
        session.SyncedEntries = count;
        session._opponentFloor = floor;
        session.OnlineProblem = problem;
        foreach (var commit in commits)
            session._commits[(commit.Team, commit.At, commit.Step)] = commit;
        session.CompleteCommits();
        session.Refresh();
        return session;
    }
}
