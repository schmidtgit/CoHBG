using System.Diagnostics;
using System.Globalization;

namespace CohBoardGame.Ai;

/// <summary>
/// How hard the AI thinks about a Maneuver turn. Not a weight: it changes how long a turn takes, not what the AI values.
/// </summary>
/// <param name="Beam">Whole-turn search: how many of the best partial turns are carried on to the next step (0 with
/// <paramref name="PerUnit"/> 0: no plan, the best single step each time).</param>
/// <param name="PerUnit">Besides those, each unit's best this many steps are carried on, so a step that only pays off
/// with a later one (a unit moving out of the way, or screening, so another can pass) gets its chance.</param>
/// <param name="Replies">How many of the best turns found are played against the enemy's likely reply (its next turn as
/// the AI plays that faction); 0: none.</param>
/// <param name="ReplyShare">How much the position after that reply counts, against the position after our turn (times
/// the chance the enemy gets another turn).</param>
/// <param name="Seconds">A time limit for a whole turn's thinking (0: none, the same answer every time: the arena and
/// training). Half of it goes to planning when replies are tried, the rest to the replies, best turn first.</param>
/// <param name="Depth">At most this many steps in a plan (planned again from where it ends).</param>
/// <param name="Counter">After the enemy's reply, also play our next turn (one step at a time) before scoring.</param>
public sealed record SearchLimits(int Beam, int PerUnit, int Replies, double ReplyShare = 0.5, double Seconds = 0, int Depth = 4, bool Counter = false)
{
    /// <summary>The best single step each time: the fastest, for long training runs.</summary>
    public static SearchLimits Greedy { get; } = new(0, 0, 0);

    /// <summary>Whole turns: the best sequence of steps, by any of the units.</summary>
    public static SearchLimits Turn { get; } = new(6, 1, 0);

    /// <summary>
    /// Whole turns, the best twelve played against the enemy's likely reply: for play against people. Twelve replies beat
    /// six 57% of the time (216 arena games, same weights); weighing the reply more (0.75) or adding our counter-turn did
    /// not do better.
    /// </summary>
    public static SearchLimits Deep { get; } = new(10, 2, 12);

    public bool PlansTurns => Beam > 0 || PerUnit > 0;

    /// <summary>greedy, turn, deep, or "beam,per-unit,replies[,reply-share[,counter (0 or 1)]]".</summary>
    public static SearchLimits Named(string name)
    {
        switch (name.ToLowerInvariant())
        {
            case "greedy":
                return Greedy;
            case "turn":
                return Turn;
            case "deep":
                return Deep;
        }
        var parts = name.Split(',');
        if (parts.Length is >= 3 and <= 5 && parts.Take(3).All(p => int.TryParse(p, CultureInfo.InvariantCulture, out _))
            && (parts.Length == 3 || double.TryParse(parts[3], CultureInfo.InvariantCulture, out _))
            && (parts.Length < 5 || parts[4] is "0" or "1"))
        {
            var share = parts.Length >= 4 ? double.Parse(parts[3], CultureInfo.InvariantCulture) : 0.5;
            return new(int.Parse(parts[0], CultureInfo.InvariantCulture), int.Parse(parts[1], CultureInfo.InvariantCulture),
                int.Parse(parts[2], CultureInfo.InvariantCulture), share, Counter: parts.Length == 5 && parts[4] == "1");
        }
        throw new ArgumentException($"Unknown search {name}: use greedy, turn, deep or beam,per-unit,replies[,reply-share[,counter]].");
    }

    public override string ToString() =>
        this == Greedy ? "greedy" : this == Turn ? "turn" : this == Deep ? "deep"
        : string.Create(CultureInfo.InvariantCulture, $"{Beam},{PerUnit},{Replies},{ReplyShare}{(Counter ? ",1" : "")}") + (Seconds > 0 ? $" ({Seconds}s)" : "");
}

/// <summary>
/// Planning a whole Maneuver turn (<see cref="SearchLimits"/>): a beam search over sequences of steps, each position
/// scored by the <see cref="Evaluator"/>, then, if asked, the best few turns played against the enemy's likely reply.
/// The plan is played step by step, and made again if the board is not what it expected (a person adjusting it) or
/// when it is played to its end.
/// </summary>
public sealed partial class ManeuverPlanner
{
    /// <summary>How hard to think about a turn (default: one step at a time).</summary>
    public SearchLimits Search { get; init; } = SearchLimits.Greedy;

    /// <summary>
    /// The weights the enemy's likely reply is played with (<see cref="SearchLimits.Replies"/>); null: its faction's
    /// trained weights (<see cref="AiWeights.ForFaction"/>), as against a person.
    /// </summary>
    public AiWeights? ReplyWeights { get; init; }

    private sealed class Plan(IReadOnlyList<IReadOnlyList<GameAction>> steps, IReadOnlyList<(ulong Board, int CpLeft)> expected)
    {
        public IReadOnlyList<IReadOnlyList<GameAction>> Steps { get; } = steps;

        /// <summary>
        /// The board and the CP left before each step, and after the last one. The match counts CP its own way (a unit
        /// destroyed by Overwatch on its way still spent the move), so a different count means planning again.
        /// </summary>
        public IReadOnlyList<(ulong Board, int CpLeft)> Expected { get; } = expected;

        public int Next { get; set; }
    }

    private Plan? _plan;

    /// <summary>Seconds spent thinking about this turn (against <see cref="SearchLimits.Seconds"/>).</summary>
    private double _thought;

    /// <summary>Drops the plan (a new turn begins).</summary>
    public void Forget()
    {
        _plan = null;
        _thought = 0;
    }

    /// <summary>
    /// Plans the turn ahead of <see cref="Next"/>, which then answers at once. Calls <paramref name="pause"/> every few
    /// hundredths of a second (the viewer lets the page update there).
    /// </summary>
    public async Task ThinkAsync(Game game, TeamId team, int cpLeft, EvalContext context, Func<Task> pause, CancellationToken cancel = default)
    {
        game = AsPlanned(game, team); // as Next sees it: units that mean to retreat already gone
        if (!Search.PlansTurns || Planned(game, cpLeft, take: false, out _))
            return;
        var plan = new List<IReadOnlyList<GameAction>>();
        var clock = Stopwatch.StartNew();
        var paused = 0L;
        try
        {
            foreach (var _ in MakePlan(game, team, cpLeft, context, plan))
            {
                if (cancel.IsCancellationRequested)
                    return;
                if (clock.ElapsedMilliseconds - paused > 30)
                {
                    await pause();
                    paused = clock.ElapsedMilliseconds;
                }
            }
        }
        finally
        {
            _thought += clock.Elapsed.TotalSeconds;
        }
        Adopt(game, team, cpLeft, plan);
    }

    private IReadOnlyList<GameAction>? NextPlanned(Game game, TeamId team, int cpLeft, EvalContext context)
    {
        if (Planned(game, cpLeft, take: true, out var step))
            return step;
        var plan = new List<IReadOnlyList<GameAction>>();
        var clock = Stopwatch.StartNew();
        foreach (var _ in MakePlan(game, team, cpLeft, context, plan))
        {
        }
        _thought += clock.Elapsed.TotalSeconds;
        Adopt(game, team, cpLeft, plan);
        return Planned(game, cpLeft, take: true, out step) ? step : null;
    }

    /// <summary>
    /// The plan (into <paramref name="plan"/>), a little at a time: the search's best turn; with the turn's time used
    /// up (or none of it left to find a plan), the best single step.
    /// </summary>
    private IEnumerable<bool> MakePlan(Game game, TeamId team, int cpLeft, EvalContext context, List<IReadOnlyList<GameAction>> plan)
    {
        if (!OutOfTurnTime)
        {
            var search = new TurnSearch(this, game, team, cpLeft, context, Budget());
            foreach (var item in search.Run())
                yield return item;
            if (search.Best.Steps.Count > 0 || !search.TimedOut)
            {
                plan.AddRange(search.Best.Steps);
                yield break;
            }
        }
        var choice = new StepChoice();
        foreach (var item in ChooseStep(game, team, cpLeft, context, choice))
            yield return item;
        if (choice.Best is { } step)
            plan.Add(step);
    }

    /// <summary>
    /// The time this search may take (0: no limit): the first plan of a turn 70% of the turn's, later ones (the plan was
    /// played to its end, or the board changed) what is left.
    /// </summary>
    private double Budget() => Search.Seconds <= 0 ? 0 : _thought == 0 ? 0.7 * Search.Seconds : Search.Seconds - _thought;

    /// <summary>Under a tenth of the turn's time left: one step at a time from here.</summary>
    private bool OutOfTurnTime => Search.Seconds > 0 && Search.Seconds - _thought < Search.Seconds / 10;

    /// <summary>
    /// Whether the plan fits the board as it is and has the answer: its next step, or null when the search found no
    /// step worth taking. A plan played to its end is not the answer: the turn is planned again from there (a plan has
    /// at most <see cref="SearchLimits.Depth"/> steps, and free ones, such as Speed Dice moves, may follow).
    /// </summary>
    private bool Planned(Game game, int cpLeft, bool take, out IReadOnlyList<GameAction>? step)
    {
        step = null;
        if (_plan is not { } plan || plan.Next >= plan.Expected.Count || plan.Expected[plan.Next] != (Fingerprint(game), cpLeft))
            return false;
        if (plan.Next == plan.Steps.Count)
            return plan.Steps.Count == 0;
        step = plan.Steps[plan.Next];
        if (take)
            plan.Next++;
        return true;
    }

    private void Adopt(Game game, TeamId team, int cpLeft, IReadOnlyList<IReadOnlyList<GameAction>> steps)
    {
        var trial = game.Clone();
        var expected = new List<(ulong, int)> { (Fingerprint(trial), cpLeft) };
        var kept = new List<IReadOnlyList<GameAction>>();
        foreach (var step in steps)
        {
            var before = CpSpent(trial, team);
            if (!TryApply(trial, step))
                break;
            cpLeft -= Math.Max(0, CpSpent(trial, team) - before);
            kept.Add(step);
            expected.Add((Fingerprint(trial), cpLeft));
        }
        _plan = new Plan(kept, expected);
    }

    /// <summary>
    /// What the turn's steps can change: units (place, health, CP, statuses), hexes (defenses built, structures damaged,
    /// flags) and stockpiles. 64 bits with a fixed seed, and the same whatever order the units or hexes are stored in,
    /// so a search finds the same positions in every run (a collision would drop a position as already reached).
    /// </summary>
    private static ulong Fingerprint(Game game)
    {
        ulong units = 0, hexes = 0;
        foreach (var unit in game.State.Units)
        {
            units += new StableHash()
                .Add(unit.Id.Value).Add(unit.Hex).Add(unit.CarriedBy?.Value ?? -1).Add(unit.Health).Add(unit.Facing is { } facing ? (long)facing : -1)
                .Add((long)unit.Status).Add(unit.CpSpent).Add(unit.SpeedDiceUsed).Add(unit.ConstructionsThisRound)
                .Add(unit.Production is { } made ? (long)made : -1).Value;
        }
        foreach (var (hex, state) in game.State.ChangedHexes)
        {
            hexes += new StableHash()
                .Add(hex).Add(state.BarbedWire ? 1 : 0).Add(state.TankTrap ? 1 : 0).Add((long)state.Sandbags)
                .Add(state.StructureDamage).Add(state.StructureDestroyed ? 1 : 0).Add(state.Controller?.Value ?? -1).Value;
        }
        var hash = new StableHash().Add((long)units).Add((long)hexes);
        foreach (var team in game.Setup.Teams)
        {
            var economy = game.EconomyOf(team.Team);
            var stock = economy.Stockpile;
            hash = hash.Add(stock.Manpower).Add(stock.Fuel).Add(stock.Munitions).Add(stock.Victory).Add(economy.Experience);
        }
        return hash.Value;
    }

    /// <summary>A 64-bit hash with a fixed seed (System.HashCode's changes with every process).</summary>
    private readonly record struct StableHash(ulong Value = 0x9E3779B97F4A7C15)
    {
        public StableHash Add(long value) => new(Mix(Value ^ (ulong)value));

        public StableHash Add(HexCoord? hex) => hex is { } h ? Add(h.Q).Add(h.R) : Add(long.MinValue);

        // SplitMix64's finalizer.
        private static ulong Mix(ulong z)
        {
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EB;
            return z ^ (z >> 31);
        }
    }

    /// <summary>A partial turn: the position after its steps, scored (Value: with the cost of each step and noise).</summary>
    private sealed record Node(Game Game, IReadOnlyList<IReadOnlyList<GameAction>> Steps, double Score, double Value, int CpLeft, UnitId? LastUnit);

    private sealed class TurnSearch(ManeuverPlanner planner, Game game, TeamId team, int cpLeft, EvalContext context, double seconds)
    {
        private readonly AiWeights _w = planner.W;
        private readonly SearchLimits _limits = planner.Search;
        private readonly List<Node> _top = []; // the best turns, for the replies
        private readonly Stopwatch _clock = Stopwatch.StartNew();

        public Node Best { get; private set; } = null!;

        /// <summary>Whether the time limit cut the search short.</summary>
        public bool TimedOut { get; private set; }

        private bool OutOfTime(double share) => TimedOut |= seconds > 0 && _clock.Elapsed.TotalSeconds > share * seconds;

        /// <summary>The search, a little at a time: each item is one position scored.</summary>
        public IEnumerable<bool> Run()
        {
            var replies = _limits.Replies > 0 && context.Turn is { EnemyTurnsLeft: > 0, EnemyMoreChance: > 0 };
            var planShare = replies ? 0.5 : 1;
            var rootScore = Score(game);
            var root = new Node(game, [], rootScore, rootScore, cpLeft, null);
            Best = root;
            Consider(root);
            var seen = new HashSet<ulong> { Fingerprint(game) };
            var frontier = new List<Node> { root };
            for (var depth = 0; depth < _limits.Depth && frontier.Count > 0 && !OutOfTime(planShare); depth++)
            {
                var children = new List<Node>();
                foreach (var node in frontier)
                {
                    foreach (var step in planner.Candidates(node.Game, team, node.CpLeft, context.Threat))
                    {
                        if (OutOfTime(planShare))
                            break;
                        var trial = node.Game.Clone();
                        var before = CpSpent(trial, team);
                        if (!TryApply(trial, step))
                            continue;
                        var spent = Math.Max(0, CpSpent(trial, team) - before);
                        if (spent > node.CpLeft || !seen.Add(Fingerprint(trial)))
                            continue; // too dear, or a position already reached (the same steps in another order)
                        var score = Score(trial);
                        var steps = node.Steps.Append(step).ToList();
                        var value = score - _w.MinimumGain * steps.Count + _w.Noise * (planner.Rng.NextDouble() - 0.5);
                        var child = new Node(trial, steps, score, value, node.CpLeft - spent, Actor(step[0]));
                        children.Add(child);
                        Consider(child);
                        yield return false;
                    }
                    if (children.Count > 8 * (_limits.Beam + 8 * _limits.PerUnit + 1))
                        children = Select(children);
                }
                frontier = Select(children);
            }
            if (!replies)
                yield break;

            // The best turns (doing nothing among them), best first, against the enemy's likely reply: its next turn as
            // the AI plays its faction, one step at a time. Its position after that, for us, counts by ReplyShare.
            var turn = context.Turn;
            var enemy = game.Other(team);
            var theirWeights = (planner.ReplyWeights ?? AiWeights.ForFaction(game.Setup[enemy].Faction.Name)) with { Noise = 0 };
            var theirTurn = new TurnContext(turn.Turn, turn.EnemyTurnsLeft - 1, turn.OurTurnsLeft, turn.EnemyMoreChance, turn.OurMoreChance);
            var ourNext = turn with { EnemyTurnsLeft = turn.EnemyTurnsLeft - 1 };
            var share = Math.Clamp(_limits.ReplyShare, 0, 1) * turn.EnemyMoreChance;
            var best = (Node: Best, Score: double.NegativeInfinity);
            var counter = _limits.Counter && turn.OurMore;
            var ourCounter = new TurnContext(turn.Turn + 1, turn.OurTurnsLeft - 1, turn.EnemyTurnsLeft - 1, turn.OurMoreChance, turn.EnemyMoreChance);
            var us = new ManeuverPlanner(_w with { Noise = 0 }, new Random(1));
            foreach (var node in _top.OrderByDescending(n => n.Value).Take(_limits.Replies).ToList())
            {
                var after = node.Game.Clone();
                var them = new ManeuverPlanner(theirWeights, new Random(1));
                var finished = true;
                foreach (var _ in PlayTurn(them, after, enemy, new EvalContext(after, enemy, theirTurn, theirWeights)))
                {
                    if (OutOfTime(1))
                    {
                        finished = false;
                        break;
                    }
                    yield return false;
                }
                // Counter: our next turn after theirs, as we would play it one step at a time.
                var scoredAt = ourNext;
                if (finished && counter)
                {
                    foreach (var _ in PlayTurn(us, after, team, new EvalContext(after, team, ourCounter, _w)))
                    {
                        if (OutOfTime(1))
                        {
                            finished = false;
                            break;
                        }
                        yield return false;
                    }
                    scoredAt = ourCounter;
                }
                if (!finished)
                    break; // out of time: the turns answered so far (or, if none, the best plan)
                var answered = Evaluator.Score(after, team, _w, new EvalContext(after, team, scoredAt, _w)) - _w.MinimumGain * node.Steps.Count;
                var combined = (1 - share) * node.Value + share * answered;
                if (combined > best.Score)
                    best = (node, combined);
                yield return false;
            }
            Best = best.Node;
        }

        private double Score(Game position) => Evaluator.Score(position, team, _w, context);

        /// <summary>A whole turn for <paramref name="side"/> on <paramref name="game"/>, the best single step each time (each item: one position scored).</summary>
        private static IEnumerable<bool> PlayTurn(ManeuverPlanner planner, Game game, TeamId side, EvalContext context)
        {
            var cp = CpPerTurn;
            for (var i = 0; i < 8; i++)
            {
                var choice = new StepChoice();
                foreach (var item in planner.ChooseStep(game, side, cp, context, choice))
                    yield return item;
                if (choice.Best is not { } step)
                    yield break;
                var before = CpSpent(game, side);
                if (!TryApply(game, step))
                    yield break;
                cp -= Math.Max(0, CpSpent(game, side) - before);
            }
        }

        private void Consider(Node node)
        {
            if (node.Value > Best.Value)
                Best = node;
            if (_limits.Replies <= 0)
                return;
            _top.Add(node);
            if (_top.Count > 2 * _limits.Replies)
            {
                _top.Sort((a, b) => b.Value.CompareTo(a.Value));
                _top.RemoveRange(_limits.Replies, _top.Count - _limits.Replies);
            }
        }

        /// <summary>The partial turns to carry on: the best overall, and each unit's best few.</summary>
        private List<Node> Select(List<Node> children)
        {
            var ranked = children.OrderByDescending(c => c.Value).ToList();
            var keep = ranked.Take(_limits.Beam).ToList();
            foreach (var group in ranked.GroupBy(c => c.LastUnit))
            {
                foreach (var child in group.Take(_limits.PerUnit))
                {
                    if (!keep.Contains(child))
                        keep.Add(child);
                }
            }
            return keep;
        }
    }
}
