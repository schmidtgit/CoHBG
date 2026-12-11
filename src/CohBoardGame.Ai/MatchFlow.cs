using CohBoardGame.Model.Content;

namespace CohBoardGame.Ai;

/// <summary>The parts of a round, in the order they happen.</summary>
public enum MatchStep
{
    /// <summary>Nobody has rolled for turn order yet.</summary>
    Start,

    /// <summary>Round 1: the teams place their free starting Infantry, the team going second first.</summary>
    Setup,

    /// <summary>
    /// Full Game Rules: the team going first draws an Operations card (not <see cref="MatchPosition.Begun"/>), then picks
    /// its top or bottom option, which sets the round's number of turns.
    /// </summary>
    Operation,

    /// <summary>A Maneuver turn: <see cref="MatchPosition.Turn"/> of <see cref="MatchPosition.Team"/>, begun or about to begin.</summary>
    Maneuver,

    /// <summary>The final retreat step after the last turn, team by team in turn order.</summary>
    FinalRetreats,

    /// <summary>
    /// The beginning of the Damage Phase: a team whose commander lets its units smoke their hex (and that can pay for it)
    /// deploys smoke, team by team in turn order (SMK-2). <see cref="EndSmoke"/> closes it.
    /// </summary>
    Smoke,

    /// <summary>Both teams commit their targets, machine guns first; then the dice are rolled.</summary>
    Damage,

    /// <summary>
    /// A building fell in the Damage Phase (BLD-6): the owner of <see cref="MatchPosition.Unit"/>, which stood in it, picks
    /// where it retreats out of it (<see cref="LeaveBuilding"/>). Before failed Assaults: one on that hex may then be won.
    /// </summary>
    LeaveBuilding,

    /// <summary>An Assault failed: its owner picks where <see cref="MatchPosition.Unit"/> retreats.</summary>
    FailedAssault,

    /// <summary>
    /// Supply steps 1–3, automatic: each flag that changes hands (<see cref="CaptureFlag"/>), each team's income
    /// (<see cref="CollectIncome"/>), then the check for the end of the game (<see cref="CheckVictory"/>), one log line each.
    /// </summary>
    Supply,

    /// <summary>Purchases, one at a time in turn order, until both teams are done.</summary>
    Purchases,

    /// <summary>
    /// Supply step 5, when people have a choice to make (<see cref="Supply.HasRepairChoice"/>): where their Wrenches go
    /// (SUP-12). They close it with <see cref="MatchFlow.CloseRepairs"/>, which ends the round.
    /// </summary>
    Repairs,

    /// <summary>Both teams are done buying: the round ends.</summary>
    EndOfRound,

    /// <summary>A team reached the VP target, or the round limit was hit.</summary>
    Over,
}

/// <summary>Where a match stands: the step, whose it is, and for a Maneuver turn which one and whether it has begun.</summary>
public readonly record struct MatchPosition(MatchStep Step, TeamId? Team = null, int Turn = 0, bool Begun = false, UnitId? Unit = null);

/// <summary>
/// Runs a game with the rulebook's structure, step by step, for any mix of AI and human teams. Where the match stands is
/// read off the log every time (<see cref="Position"/>), so stepping back in the log and playing on just works.
/// <list type="number">
/// <item>Turn order: each team rolls three dice, most green goes first (black breaks ties, then re-roll).</item>
/// <item>Setup: the team going second places its three free Infantry first.</item>
/// <item>Operation (Full Game Rules, <see cref="OperationsDeck"/>): the team going first draws an Operations card and picks
/// its top (2–4 turns) or bottom (3–5 turns) option; the other team learns only which.</item>
/// <item>Maneuver: that many turns per team (4 in the First Game Rules), alternating, 3 CP each, then a final retreat
/// step in turn order. <see cref="EndTurn"/> and <see cref="EndRetreats"/> markers in the log close each.</item>
/// <item>Damage: first a smoke step for each team that can deploy smoke (<see cref="EndSmoke"/> closes it); then machine
/// guns (pins), then everything else; the dice are rolled only after every team has committed, and stored in the log.</item>
/// <item>Supply: each flag that changes hands, each team's income, the check for the end of the game (one log line each),
/// then purchases one at a time in turn order until both teams pass, then the end of the round with every team's
/// repairs (people choose theirs first when they have a choice: <see cref="MatchStep.Repairs"/>).</item>
/// </list>
/// <see cref="Advance"/> does the next thing that is not up to a person: an AI decision (one Maneuver step, one purchase,
/// ...) or the bookkeeping between steps. People act through ordinary actions on the <see cref="History"/> (check them
/// with <see cref="WhyNot"/> first) and close their steps with <see cref="CloseTurn"/>, <see cref="CloseRetreats"/>,
/// <see cref="ClosePurchases"/>, <see cref="CommitTargets"/> and <see cref="RollDamage"/>; <see cref="Undo"/> takes back their last action. With no
/// AI at all, two people play every step (the viewer's table companion).
/// <para>
/// The AIs only ever get copies of the game: the one way they change it is through the actions the flow commits for
/// them. Dice are real (operating system randomness) unless a seed is given to reproduce a game.
/// </para>
/// </summary>
public sealed class MatchFlow
{
    /// <summary>Maneuver steps an AI may take in one turn (a safety net against loops).</summary>
    private const int MaxStepsPerTurn = 12;

    private readonly Dictionary<TeamId, IGameAi> _ais;
    private readonly Random? _seededDice;
    private readonly Random _deck;
    private readonly List<string> _problems = [];
    private readonly HashSet<TeamId> _cannotPlace = [];
    private readonly HashSet<UnitId> _cannotRetreat = [];
    private (int Round, TeamId Team, int Turn)? _aiTurn;
    private int _aiSteps;
    private List<Assignment>? _machineGuns;
    private int _machineGunsAt = -1;
    private List<Assignment>? _targets;
    private int _targetsAt = -1;

    public MatchFlow(GameHistory history, IReadOnlyDictionary<TeamId, IGameAi> ais, int? diceSeed = null)
    {
        History = history;
        _ais = history.Setup.Teams.Where(t => ais.ContainsKey(t.Team)).ToDictionary(t => t.Team, t => ais[t.Team]);
        _seededDice = diceSeed is { } seed ? new Random(seed) : null;
        _deck = diceSeed is { } s ? new Random(s ^ 0x5EC0DE) : Random.Shared;
        _hands = diceSeed is { } h ? new Random(h ^ 0xC0FFEE) : Random.Shared;
    }

    private readonly Random _hands;

    /// <summary>
    /// Commander hands to deal the computer players instead of drawing them (e.g. the arena's <c>--commander</c>), by
    /// team. A team with no entry is dealt <see cref="CommanderRules.HandSize"/> fully Modelled cards from its deck.
    /// </summary>
    public IReadOnlyDictionary<TeamId, IReadOnlyList<Commander>>? Hands { get; init; }

    /// <summary>Whether the computer players are dealt a commander hand when the match starts (CMD-1).</summary>
    public bool DealHands { get; init; } = true;

    public GameHistory History { get; }

    public int VictoryTarget { get; init; } = Game.DefaultVictoryTarget;

    /// <summary>A game still going after this many rounds stops without a winner.</summary>
    public int MaxRounds { get; init; } = int.MaxValue;

    /// <summary>Whether a new match draws each round's turns from the Operations Deck (Full Game Rules) rather than playing 4 (First Game Rules).</summary>
    public bool OperationsDeck { get; init; } = true;

    /// <summary>Whether a new match deals the factions' core commanders as well as the universal ones.</summary>
    public bool CoreCommanders { get; init; } = true;

    /// <summary>AI actions the rules refused (skipped), and other things that went wrong.</summary>
    public IReadOnlyList<string> Problems => _problems;

    public bool IsAi(TeamId team) => _ais.ContainsKey(team);

    private Game Game => History.Game;

    /// <summary>A copy of the game for an AI to look at and experiment on.</summary>
    private Game View => History.Game.Clone();

    // ------------------------------------------------------------------ where the match stands

    /// <summary>Where the match stands at the log's current position.</summary>
    public MatchPosition Position
    {
        get
        {
            var game = Game;
            if (game.IsOver)
                return new(MatchStep.Over, game.Winner);
            if (MatchStart() < 0)
                return new(MatchStep.Start);
            if (game.Round > MaxRounds)
                return new(MatchStep.Over);
            var round = RoundActions();
            var order = TurnOrder.ToArray();
            var first = order[0];

            // Setup: free starting Infantry, the team going second first.
            if (!round.Any(a => a is BeginTurn))
            {
                foreach (var team in new[] { order[1], order[0] })
                {
                    if (game.EconomyOf(team).FreeSpawns > 0 && !_cannotPlace.Contains(team))
                        return new(MatchStep.Setup, team);
                }
            }

            // The Operation, Maneuver turns, then the final retreats, then the Damage Phase.
            if (!round.Any(a => a is ResolveDamage))
            {
                if (game.UsesOperations && game.Operation is not { Side: not null })
                    return new(MatchStep.Operation, first, Begun: game.Operation is not null);
                BeginTurn? last = null;
                var ended = false;
                var retreated = new HashSet<TeamId>();
                var smoked = new HashSet<TeamId>();
                foreach (var action in round)
                {
                    switch (action)
                    {
                        case BeginTurn begin:
                            (last, ended) = (begin, false);
                            break;
                        case EndTurn close when last is not null && close.Team == last.Team && close.Turn == last.Turn:
                            ended = true;
                            break;
                        case EndRetreats finished:
                            retreated.Add(finished.Team);
                            break;
                        case EndSmoke cleared:
                            smoked.Add(cleared.Team);
                            break;
                    }
                }
                if (last is not null && !ended)
                    return new(MatchStep.Maneuver, last.Team, last.Turn, Begun: true);
                var (turn, index) = last is null ? (1, 0) : (last.Turn, Array.IndexOf(order, last.Team) + 1);
                if (index >= order.Length)
                    (turn, index) = (turn + 1, 0);
                if (turn <= (game.TurnsThisRound ?? Operations.FirstGameTurns))
                    return new(MatchStep.Maneuver, order[index], turn);
                foreach (var team in order)
                {
                    if (!retreated.Contains(team))
                        return new(MatchStep.FinalRetreats, team);
                }
                foreach (var team in order)
                {
                    if (!smoked.Contains(team) && CanSmoke(game, team))
                        return new(MatchStep.Smoke, team);
                }
                return new(MatchStep.Damage);
            }

            // After the Damage Phase: failed assaults retreat, then Supply (CollectSupply: older logs did steps 1–3 at once),
            // then purchases.
            var supply = round.FindIndex(a => a is CheckVictory or CollectSupply);
            if (supply < 0)
            {
                var leaving = game.State.Units.FirstOrDefault(u => u.Has(UnitStatus.MustLeaveBuilding));
                if (leaving is not null)
                    return new(MatchStep.LeaveBuilding, leaving.Team, Unit: leaving.Id);
                var assaulter = game.State.Units.FirstOrDefault(u => u.Has(UnitStatus.Assaulting) && !_cannotRetreat.Contains(u.Id));
                return assaulter is not null
                    ? new(MatchStep.FailedAssault, assaulter.Team, Unit: assaulter.Id)
                    : new(MatchStep.Supply);
            }
            var done = new HashSet<TeamId>();
            var picks = order.ToDictionary(t => t, _ => 0);
            foreach (var action in round.Skip(supply + 1))
            {
                if (action is EndPurchases pass)
                    done.Add(pass.Team);
                else if (Buyer(game, action) is { } buyer && picks.ContainsKey(buyer))
                    picks[buyer]++;
            }
            var open = order.Where(t => !done.Contains(t)).ToList();
            return open.Count switch
            {
                0 => History.Setup.Teams.Any(t => !IsAi(t.Team) && Supply.HasRepairChoice(game.State, t.Team))
                    ? new(MatchStep.Repairs)
                    : new(MatchStep.EndOfRound),
                1 => new(MatchStep.Purchases, open[0]),
                _ => new(MatchStep.Purchases, picks[open[0]] <= picks[open[1]] ? open[0] : open[1]),
            };
        }
    }

    private static int LastIndex(IReadOnlyList<LoggedAction> log, int end, int floor, Func<GameAction, bool> match)
    {
        for (var i = end - 1; i >= floor; i--)
        {
            if (match(log[i].Action))
                return i;
        }
        return -1;
    }

    /// <summary>
    /// Where in the log (up to the current position) the match was started, or -1: never, or the board was wiped since
    /// (<see cref="RestartGame"/>), when it starts again.
    /// </summary>
    private int MatchStart()
    {
        var log = History.Log;
        var start = LastIndex(log, History.Position, 0, a => a is StartMatch);
        return start >= 0 && LastIndex(log, History.Position, start, a => a is RestartGame) > start ? -1 : start;
    }

    /// <summary>The actions of the current round so far (since the match started or the last round ended).</summary>
    private List<GameAction> RoundActions()
    {
        var log = History.Log;
        var end = History.Position;
        var start = MatchStart();
        var roundStart = Math.Max(start, LastIndex(log, end, Math.Max(start, 0), a => a is FinishRound or EndRound));
        var round = new List<GameAction>();
        for (var i = roundStart + 1; i < end; i++)
            round.Add(log[i].Action);
        return round;
    }

    /// <summary>Whether the team has smoke it could deploy now and pay for (then it gets a smoke step).</summary>
    public static bool CanSmoke(Game game, TeamId team)
    {
        var stock = game.EconomyOf(team).Stockpile;
        return CommanderRules.SmokeChoices(game, team).Any(c => c.Cost.Resources.Manpower <= stock.Manpower
            && c.Cost.Resources.Fuel <= stock.Fuel && c.Cost.Resources.Munitions <= stock.Munitions);
    }

    /// <summary>This round's turn order: the team going first, then the other.</summary>
    public IReadOnlyList<TeamId> TurnOrder => [Game.FirstThisRound, Game.Other(Game.FirstThisRound)];

    /// <summary>The team a purchase action is for (null if it is not a purchase).</summary>
    private static TeamId? Buyer(Game game, GameAction action) => action switch
    {
        BuyUnit buy => buy.Team,
        BuildTier tier => tier.Team,
        BuyUpgrade upgrade => game.State.TryGetUnit(upgrade.Unit, out var unit) ? unit.Team : null,
        UnlockCommanderTier unlock => unlock.Team,
        UseCommanderAbility use when CommanderRules.AbilityOf(game.State, use.Team, use.Tier) is { When: AbilityTiming.Supply } => use.Team,
        MakeEliteVehicle elite => game.State.TryGetUnit(elite.Unit, out var vehicle) ? vehicle.Team : null,
        CommanderHeal heal => game.State.TryGetUnit(heal.Unit, out var healed) ? healed.Team : null,
        _ => null,
    };

    /// <summary>Whether <see cref="Advance"/> has something to do: an AI decision, or bookkeeping between steps.</summary>
    public bool CanAdvance
    {
        get
        {
            var p = Position;
            return p.Step switch
            {
                MatchStep.Start or MatchStep.Supply or MatchStep.EndOfRound => true,
                MatchStep.Maneuver or MatchStep.Operation => !p.Begun || IsAi(p.Team!.Value),
                MatchStep.Setup or MatchStep.FinalRetreats or MatchStep.Smoke or MatchStep.LeaveBuilding or MatchStep.FailedAssault or MatchStep.Purchases => IsAi(p.Team!.Value),
                MatchStep.Damage => History.Setup.Teams.All(t => IsAi(t.Team)),
                _ => false,
            };
        }
    }

    // ------------------------------------------------------------------ the computer's part

    /// <summary>
    /// Does the next thing that is not up to a person, and logs it: rolling for turn order, an AI's starting unit,
    /// drawing the Operations card, an AI's pick of its option, beginning a turn, one AI Maneuver step (or ending its turn), an AI's final retreats, the Damage Phase when only
    /// AIs play, an AI's retreat from a failed Assault, the Supply Phase, one AI purchase (or its pass), the end of the
    /// round. Returns false when it is a person's move (or the game is over).
    /// </summary>
    public bool Advance()
    {
        var p = Position;
        switch (p.Step)
        {
            case MatchStep.Start when DealHands && History.Setup.Teams.FirstOrDefault(t => IsAi(t.Team)
                && Game.State.HandOf(t.Team) is null && Game.State.CommanderOf(t.Team) is null) is { } dealt:
            {
                // Computer players are dealt their commander hand first: only fully Modelled commanders (CMD-3).
                var cards = Hands?.GetValueOrDefault(dealt.Team) ?? CommanderRules.Deal(dealt.Faction, _hands, modelledOnly: true, Game.CoreCommanders);
                Log(new DrawCommanderHand(dealt.Team, [.. cards.Select(c => c.Name)]));
                return true;
            }

            case MatchStep.Start:
            {
                // A wiped board starts again with the same settings.
                var before = History.Log.Take(History.Position).Select(l => l.Action).OfType<StartMatch>().LastOrDefault();
                Log(new StartMatch(RollForFirstTurn(), before?.VictoryPoints ?? VictoryTarget, before?.OperationsDeck ?? OperationsDeck,
                    before?.CoreCommanders ?? CoreCommanders));
                return true;
            }

            case MatchStep.Operation when !p.Begun:
            {
                var pile = Operations.DrawPile(Game);
                Log(new DrawOperation(p.Team!.Value, pile[_deck.Next(pile.Count)]));
                return true;
            }

            case MatchStep.Operation when IsAi(p.Team!.Value):
            {
                var team = p.Team.Value;
                var side = OperationSide.Top;
                try
                {
                    side = _ais[team].PickOperation(View, team);
                }
                catch (InvalidOperationException e)
                {
                    _problems.Add($"Round {Game.Round}: {Name(team)} could not pick an Operation ({e.Message}); took the top one.");
                }
                Log(new PickOperation(team, side));
                return true;
            }

            case MatchStep.Setup when IsAi(p.Team!.Value):
            {
                var team = p.Team.Value;
                GameAction? unit = null;
                try
                {
                    unit = _ais[team].StartingUnit(View, team);
                }
                catch (InvalidOperationException e)
                {
                    _problems.Add($"{Name(team)} could not place a starting unit: {e.Message}");
                }
                if (unit is null || !Try(team, unit))
                    _cannotPlace.Add(team);
                return true;
            }

            case MatchStep.Maneuver when !p.Begun:
                Log(new BeginTurn(p.Team!.Value, p.Turn));
                if (IsAi(p.Team.Value))
                    BeginAiTurn(p.Team.Value, p.Turn);
                return true;

            case MatchStep.Maneuver when IsAi(p.Team!.Value):
            {
                var team = p.Team.Value;
                if (_aiTurn != (Game.Round, team, p.Turn))
                    BeginAiTurn(team, p.Turn); // a game resumed mid-turn
                var cpLeft = ManeuverPlanner.CpPerTurn - CpSpentThisTurn(team);
                if (cpLeft < 0)
                    _problems.Add($"Round {Game.Round}: {Name(team)} spent more than {ManeuverPlanner.CpPerTurn} CP in a turn.");
                var step = cpLeft >= 0 && _aiSteps < MaxStepsPerTurn ? _ais[team].NextManeuver(View, team, cpLeft) : null;
                if (step is null)
                {
                    Log(new EndTurn(team, p.Turn));
                    return true;
                }
                _aiSteps++;
                TryStep(team, step);
                return true;
            }

            case MatchStep.FinalRetreats when IsAi(p.Team!.Value):
            {
                var team = p.Team.Value;
                foreach (var retreat in _ais[team].FinalRetreats(View, team))
                    Try(team, retreat);
                Log(new EndRetreats(team));
                return true;
            }

            case MatchStep.Smoke when IsAi(p.Team!.Value):
            {
                var team = p.Team.Value;
                IReadOnlyList<GameAction> smoke = [];
                try
                {
                    smoke = _ais[team].Smoke(View, team);
                }
                catch (InvalidOperationException e)
                {
                    _problems.Add($"Round {Game.Round}: {Name(team)} could not decide on smoke ({e.Message}).");
                }
                foreach (var use in smoke)
                    Try(team, use);
                Log(new EndSmoke(team));
                return true;
            }

            case MatchStep.Damage when CanAdvance:
                RollDamage([]);
                return true;

            case MatchStep.LeaveBuilding when IsAi(p.Team!.Value):
            {
                var unit = Game.State[p.Unit!.Value];
                var options = Retreat.OutOfBuilding(Game.State, unit);
                HexCoord? to = options.Count == 0 ? null : _ais[unit.Team].RetreatFromBuilding(View, unit.Team, unit.Id, options);
                if (!Try(unit.Team, new LeaveBuilding(unit.Id, to)))
                    Log(new LeaveBuilding(unit.Id, options.Count == 0 ? null : options.OrderBy(h => h.R).ThenBy(h => h.Q).First()));
                return true;
            }

            case MatchStep.FailedAssault when IsAi(p.Team!.Value):
            {
                var unit = Game.State[p.Unit!.Value];
                var options = Retreat.AfterFailedAssault(Game.State, unit);
                if (options.Count == 0)
                {
                    CannotRetreat(unit.Id);
                    return true;
                }
                var to = _ais[unit.Team].RetreatAfterFailedAssault(View, unit.Team, unit.Id, options);
                if (!Try(unit.Team, new ResolveAssault(unit.Id, to)))
                    CannotRetreat(unit.Id);
                return true;
            }

            case MatchStep.Supply:
            {
                // Step 1: each flag that changes hands; step 2: each team's income; step 3: the end of the game?
                var round = RoundActions();
                var collected = round.OfType<CollectIncome>().Select(c => c.Team).ToHashSet();
                if (collected.Count == 0)
                {
                    var captured = round.OfType<CaptureFlag>().Select(c => c.Hex).ToHashSet();
                    var next = Flags.PendingChanges(Game.State, Game.Round).Where(c => !captured.Contains(c.Hex)).Select(c => (HexCoord?)c.Hex).FirstOrDefault();
                    if (next is { } hex)
                    {
                        Log(new CaptureFlag(hex));
                        return true;
                    }
                }
                var uncollected = TurnOrder.Where(t => !collected.Contains(t)).ToList();
                if (uncollected.Count > 0)
                {
                    Log(new CollectIncome(uncollected[0]));
                    return true;
                }
                Log(new CheckVictory());
                return true;
            }

            case MatchStep.Purchases when IsAi(p.Team!.Value):
            {
                var team = p.Team.Value;
                var purchase = _ais[team].NextPurchase(View, team);
                if (purchase is null || !Try(team, purchase))
                    Log(new EndPurchases(team));
                return true;
            }

            case MatchStep.EndOfRound:
                Log(new FinishRound(RepairsWith([])));
                return true;

            default:
                return false;
        }
    }

    /// <summary>
    /// If <see cref="Advance"/> is to ask an AI for a Maneuver step, lets it think first without blocking (see
    /// <see cref="IGameAi.ThinkAsync"/>): the viewer calls this before Advance, so a long search keeps the page alive.
    /// </summary>
    public async Task ThinkAsync(Func<Task> pause, CancellationToken cancel = default)
    {
        var p = Position;
        if (p.Step != MatchStep.Maneuver || !p.Begun || p.Team is not { } team || !IsAi(team))
            return;
        if (_aiTurn != (Game.Round, team, p.Turn))
            BeginAiTurn(team, p.Turn);
        var cpLeft = ManeuverPlanner.CpPerTurn - CpSpentThisTurn(team);
        if (cpLeft >= 0 && _aiSteps < MaxStepsPerTurn)
            await _ais[team].ThinkAsync(View, team, cpLeft, pause, cancel);
    }

    private void BeginAiTurn(TeamId team, int turn)
    {
        _ais[team].BeginTurn(View, team, TurnContext.Known(Game, team, turn));
        _aiTurn = (Game.Round, team, turn);
        _aiSteps = 0;
    }

    /// <summary>
    /// CP the team has spent since its current turn began (Speed Dice are free), counted action by action: sandbox
    /// adjustments are not moves, and a unit destroyed on its way (Overwatch) still spent what the move cost.
    /// </summary>
    public int CpSpentThisTurn(TeamId team)
    {
        var begin = LastIndex(History.Log, History.Position, 0, a => a is BeginTurn b && b.Team == team);
        if (begin < 0)
            return 0;
        var spent = 0;
        for (var i = begin + 1; i < History.Position; i++)
        {
            var action = History.Log[i].Action;
            if (!IsSandbox(action))
                spent += CpSpentBy(action, History.GameAt(i), History.GameAt(i + 1), team);
        }
        return spent;
    }

    /// <summary>CP the team spent this round so far: its units' and its commander abilities' (the "very first CP").</summary>
    private int CpSpentThisRound(TeamId team) =>
        Game.State.Units.Where(u => u.Team == team).Sum(u => u.CpSpent) + (Game.State.CommanderOf(team)?.AbilityCp ?? 0);

    /// <summary>The CP the team's units spent in one action, from the game before and after it.</summary>
    private static int CpSpentBy(GameAction action, Game before, Game after, TeamId team)
    {
        var spent = Math.Max(0, (after.State.CommanderOf(team)?.AbilityCp ?? 0) - (before.State.CommanderOf(team)?.AbilityCp ?? 0));
        foreach (var unit in before.State.Units.Where(u => u.Team == team))
        {
            if (after.State.TryGetUnit(unit.Id, out var now))
                spent += Math.Max(0, now.CpSpent - unit.CpSpent);
            else if (action is MoveUnit move && move.Unit == unit.Id && Movement.RangeOf(before.State, unit) is var range && range.CanReach(move.To))
                spent += Math.Max(0, range.CostTo(move.To) - CommandPoints.SpeedDiceLeft(unit));
        }
        return spent;
    }

    /// <summary>A failed assaulter with nowhere to retreat: noted, and left for the player to sort out by hand.</summary>
    public void CannotRetreat(UnitId unit)
    {
        _cannotRetreat.Add(unit);
        _problems.Add($"Round {Game.Round}: the {Game.State[unit].Profile.Name} ({unit}) failed its Assault and has nowhere to retreat.");
    }

    // ------------------------------------------------------------------ the people's part

    /// <summary>
    /// Why a person playing <paramref name="team"/> may not do this action now (null: they may). Moves and other unit
    /// actions only in their own Maneuver turn, within its 3 CP (Speed Dice are free); retreats then and in their final
    /// retreat step; purchases only when it is their pick (starting units in Setup). Sandbox actions are always allowed.
    /// </summary>
    public string? WhyNot(GameAction action, TeamId team)
    {
        var p = Position;
        var mine = p.Team == team;
        var whose = p.Team is { } now ? Name(now) : "the other team";
        string? Unit(UnitId id) =>
            !Game.State.TryGetUnit(id, out var unit) ? "That unit is gone."
            : unit.Team != team ? $"That is not a {Name(team)} unit."
            : null;

        switch (action)
        {
            case MoveUnit or SetUpUnit or PackUpUnit or RotateUnit or BuildDefenses or ToggleCaptureMode or ToggleProduction or PantherAdvance:
            {
                if (p.Step != MatchStep.Maneuver || !p.Begun)
                    return $"Units act in their team's Maneuver turns (now: {StepName(p)}).";
                if (!mine)
                    return $"It is {whose}'s turn: {Name(team)} units wait for their own.";
                if (Unit(UnitOf(action)!.Value) is { } problem)
                    return problem;
                var trial = Game.Clone();
                try
                {
                    action.Apply(trial);
                }
                catch (Exception e) when (e is InvalidOperationException or ArgumentException or KeyNotFoundException)
                {
                    return e.Message;
                }
                var spentBefore = CpSpentThisTurn(team);
                var cost = CpSpentBy(action, Game, trial, team);
                return spentBefore + cost > ManeuverPlanner.CpPerTurn
                    ? $"That needs {cost} CP, but only {ManeuverPlanner.CpPerTurn - spentBefore} of this turn's {ManeuverPlanner.CpPerTurn} are left."
                    : null;
            }
            case RetreatUnit retreat:
                if (!(p.Step == MatchStep.Maneuver && p.Begun) && p.Step != MatchStep.FinalRetreats)
                    return $"Infantry retreats in its team's Maneuver turns or in the final retreat step (now: {StepName(p)}).";
                return mine ? Unit(retreat.Unit) : $"It is {whose}'s turn.";
            case ResolveAssault resolve:
                return p.Step == MatchStep.FailedAssault && mine && p.Unit == resolve.Unit ? null : "Assaults are resolved after the Damage Phase.";
            case LeaveBuilding leave:
                return p.Step == MatchStep.LeaveBuilding && mine && p.Unit == leave.Unit ? null : "Units leave a fallen building after the Damage Phase.";
            case PickOperation pick:
                return p.Step == MatchStep.Operation && p.Begun && mine && pick.Team == team
                    ? null
                    : "The team going first picks the Operation at the start of the Maneuver Phase.";
            case BuyUnit buy when p.Step == MatchStep.Setup:
                return !mine ? $"{whose} places its starting units now." : buy.Team == team ? null : "Place your own team's units.";
            case ChooseCommander choose:
                return choose.Team == team ? null : "Choose your own team's commander.";
            case SetCommanderHand or DrawCommanderHand:
                return (action is SetCommanderHand set ? set.Team : ((DrawCommanderHand)action).Team) == team ? null : "Enter your own team's hand.";
            case UseCommanderAbility use:
                return WhyNotAbility(use, team, p, mine, whose);
            case TradeExperience trade:
                return trade.Team == team ? null : "Trade your own team's XP.";
            case SpawnCommanderUnit spawn:
                if (spawn.Team != team)
                    return "Place your own team's free units.";
                return p.Step == MatchStep.Purchases ? null : "Free units are placed in the Supply Phase, after the Damage Phase.";
            case BuyUnit or BuyUpgrade or BuildTier or UnlockCommanderTier or MakeEliteVehicle or CommanderHeal:
                if (p.Step != MatchStep.Purchases)
                    return $"Purchases are made at the end of the Supply Phase, after the Damage Phase (now: {StepName(p)}).";
                if (!mine)
                    return $"It is {whose}'s pick.";
                return Buyer(Game, action) == team ? null : "Buy for your own team.";
            case BeginTurn or EndTurn or EndRetreats or EndSmoke or EndPurchases or ResolveDamage or CollectSupply or CaptureFlag or CollectIncome
                or CheckVictory or FinishRound or StartMatch or EndRound or RestartGame or DrawOperation:
                return "The match runs these steps itself.";
            default:
                return null; // sandbox adjustments
        }
    }

    /// <summary>
    /// When a person may use a commander ability in a match: Supply Phase ones as purchases; "at the start of your Maneuver
    /// Phase" ones in the team's own Maneuver turn before it spent any CP this round, within the turn's CP; unit ones in its
    /// Maneuver turn (a unit's "first CP" ones before that unit spent one).
    /// </summary>
    private string? WhyNotAbility(UseCommanderAbility use, TeamId team, MatchPosition p, bool mine, string whose)
    {
        if (use.Team != team)
            return "Use your own team's commander.";
        if (CommanderRules.AbilityOf(Game.State, team, use.Tier) is not { } ability)
            return CommanderRules.WhyCannotUse(Game, team, use.Tier, use.Unit, use.Hexes, use.Option);
        if (ability.When == AbilityTiming.Supply)
        {
            if (p.Step != MatchStep.Purchases)
                return $"{Game.State.CommanderOf(team)!.Commander.Tier(use.Tier).Name} is used at the end of the Supply Phase (now: {StepName(p)}).";
            return mine ? null : $"It is {whose}'s pick.";
        }
        if (ability.When == AbilityTiming.DamageStart)
        {
            if (p.Step != MatchStep.Smoke)
                return $"{Game.State.CommanderOf(team)!.Commander.Tier(use.Tier).Name} is used at the beginning of the Damage Phase, before targets are picked (now: {StepName(p)}).";
            return mine ? CommanderRules.WhyCannotUse(Game, team, use.Tier, use.Unit, use.Hexes, use.Option) : $"It is {whose}'s turn to deploy smoke.";
        }
        if (p.Step != MatchStep.Maneuver || !p.Begun)
            return $"Commander abilities are used in the team's Maneuver turns (now: {StepName(p)}).";
        if (!mine)
            return $"It is {whose}'s turn.";
        if (ability.When == AbilityTiming.ManeuverStart && CpSpentThisRound(team) > 0)
            return "This ability takes the team's very first CP of the Maneuver Phase.";
        var spentBefore = CpSpentThisTurn(team);
        return spentBefore + ability.Cost.Cp > ManeuverPlanner.CpPerTurn
            ? $"That needs {ability.Cost.Cp} CP, but only {ManeuverPlanner.CpPerTurn - spentBefore} of this turn's {ManeuverPlanner.CpPerTurn} are left."
            : CommanderRules.WhyCannotUse(Game, team, use.Tier, use.Unit, use.Hexes, use.Option);
    }

    /// <summary>The step in a few words, for messages: "US's turn 2", "the Damage Phase".</summary>
    public string StepName(MatchPosition p) => p.Step switch
    {
        MatchStep.Start => "the roll for turn order",
        MatchStep.Setup => $"{Name(p.Team!.Value)} placing its starting units",
        MatchStep.Operation => "the Operations card",
        MatchStep.Maneuver => $"{Name(p.Team!.Value)}'s turn {p.Turn}",
        MatchStep.FinalRetreats => "the final retreats",
        MatchStep.Smoke => $"{Name(p.Team!.Value)}'s smoke, at the beginning of the Damage Phase",
        MatchStep.Damage or MatchStep.LeaveBuilding or MatchStep.FailedAssault => "the Damage Phase",
        MatchStep.Supply => "the Supply Phase",
        MatchStep.Purchases => $"{Name(p.Team!.Value)}'s purchase",
        MatchStep.Repairs => "the repairs",
        MatchStep.EndOfRound => "the end of the round",
        _ => "the game is over",
    };

    /// <summary>The unit a unit action is for (null: not a unit action).</summary>
    private static UnitId? UnitOf(GameAction action) => action switch
    {
        MoveUnit a => a.Unit,
        SetUpUnit a => a.Unit,
        PackUpUnit a => a.Unit,
        RotateUnit a => a.Unit,
        BuildDefenses a => a.Unit,
        ToggleCaptureMode a => a.Unit,
        RetreatUnit a => a.Unit,
        ResolveAssault a => a.Unit,
        BuyUpgrade a => a.Unit,
        ToggleProduction a => a.Unit,
        PantherAdvance a => a.Unit,
        MakeEliteVehicle a => a.Unit,
        CommanderHeal a => a.Unit,
        UseCommanderAbility a => a.Unit,
        _ => null,
    };

    /// <summary>
    /// The team a move, purchase or decision is taken for, in the game before it (null: a step the match runs itself,
    /// or a sandbox adjustment).
    /// </summary>
    public static TeamId? TeamOf(GameAction action, Game before) => action switch
    {
        BuyUnit a => a.Team,
        BuildTier a => a.Team,
        PickOperation a => a.Team,
        EndTurn a => a.Team,
        EndRetreats a => a.Team,
        EndSmoke a => a.Team,
        EndPurchases a => a.Team,
        ChooseCommander a => a.Team,
        UnlockCommanderTier a => a.Team,
        SpawnCommanderUnit a => a.Team,
        TradeExperience a => a.Team,
        SetCommanderHand a => a.Team,
        DrawCommanderHand a => a.Team,
        UseCommanderAbility a => a.Team,
        _ when !IsSandbox(action) && UnitOf(action) is { } id => before.State.TryGetUnit(id, out var unit) ? unit.Team : null,
        _ => null,
    };

    /// <summary>
    /// Whether an action is a sandbox adjustment (placing, repositioning, adjusting by hand) rather than a move, a
    /// purchase or a step of the match.
    /// </summary>
    public static bool IsSandbox(GameAction action) => action is not (MoveUnit or SetUpUnit or PackUpUnit or RotateUnit
        or BuildDefenses or ToggleCaptureMode or RetreatUnit or ResolveAssault or BuyUnit or BuyUpgrade or BuildTier
        or BeginTurn or EndTurn or EndRetreats or EndSmoke or EndPurchases or ResolveDamage or CollectSupply or CaptureFlag or CollectIncome
        or CheckVictory or FinishRound or StartMatch or EndRound or RestartGame or DrawOperation or PickOperation
        or ChooseCommander or UnlockCommanderTier or SpawnCommanderUnit or ToggleProduction or MakeEliteVehicle
        or CommanderHeal or PantherAdvance or TradeExperience or SetCommanderHand or DrawCommanderHand or UseCommanderAbility);

    // ------------------------------------------------------------------ undo

    /// <summary>
    /// How many actions at the end of the log <see cref="Undo"/> would take back (0: none): the last thing a person did
    /// (a move, a purchase, a sandbox change, ending a step), with the next turn's start if it began by itself, and the
    /// AIs' purchase picks that followed it (an AI picks right after the person, so a purchase could not be taken back
    /// otherwise; it picks again). Dice rolls, the computer's moves and the steps the match runs itself (supply, the end
    /// of a round, drawing an Operations card) are not undone this way; stepping back in the log still shows any earlier
    /// point.
    /// </summary>
    public int UndoCount
    {
        get
        {
            if (!History.AtEnd)
                return 0;
            var log = History.Log;
            var start = MatchStart();
            var i = log.Count - 1;
            while (i > start && (log[i].Action is BeginTurn || IsAisPick(log[i].Action, History.GameAt(i))))
                i--;
            return i > start && i >= 0 && IsPersons(log[i].Action, History.GameAt(i)) ? log.Count - i : 0;
        }
    }

    /// <summary>The last thing a person did, which <see cref="Undo"/> takes back (null: nothing).</summary>
    public LoggedAction? Undoable => UndoCount is var n and > 0 ? History.Log[^n] : null;

    /// <summary>Takes back the last thing a person did (<see cref="UndoCount"/>), for good.</summary>
    public void Undo()
    {
        var count = UndoCount;
        if (count == 0)
            throw new InvalidOperationException("There is nothing of yours to undo.");
        History.Seek(History.Position - count);
        History.Truncate();
        // A commitment belongs to the log position it was made at; the log may grow back to it with another board.
        _machineGuns = null;
        _machineGunsAt = -1;
        _targets = null;
        _targetsAt = -1;
    }

    /// <summary>Whether an AI took this action in its purchase picks (a purchase, or ending its purchases).</summary>
    private bool IsAisPick(GameAction action, Game before) =>
        (action is EndPurchases end ? end.Team : Buyer(before, action)) is { } team && IsAi(team);

    /// <summary>Whether a person (not the computer, not the match itself) took this action.</summary>
    private bool IsPersons(GameAction action, Game before) => action switch
    {
        ResolveDamage or BeginTurn or DrawOperation or StartMatch or CollectSupply or CaptureFlag or CollectIncome or CheckVictory
            or FinishRound or EndRound or RestartGame => false,
        _ when IsSandbox(action) => true,
        _ => TeamOf(action, before) is { } team && !IsAi(team),
    };

    /// <summary>The person playing <paramref name="team"/> ends their Maneuver turn.</summary>
    public void CloseTurn(TeamId team)
    {
        var p = Position;
        if (p.Step != MatchStep.Maneuver || p.Team != team || !p.Begun)
            throw new InvalidOperationException("It is not your Maneuver turn.");
        Log(new EndTurn(team, p.Turn));
    }

    /// <summary>The person playing <paramref name="team"/> is done with the final retreat step.</summary>
    public void CloseRetreats(TeamId team)
    {
        var p = Position;
        if (p.Step != MatchStep.FinalRetreats || p.Team != team)
            throw new InvalidOperationException("It is not your final retreat step.");
        Log(new EndRetreats(team));
    }

    /// <summary>The person playing <paramref name="team"/> is done deploying smoke.</summary>
    public void CloseSmoke(TeamId team)
    {
        var p = Position;
        if (p.Step != MatchStep.Smoke || p.Team != team)
            throw new InvalidOperationException("It is not your smoke step.");
        Log(new EndSmoke(team));
    }

    /// <summary>The person playing <paramref name="team"/> is done buying this round.</summary>
    public void ClosePurchases(TeamId team)
    {
        var p = Position;
        if (p.Step != MatchStep.Purchases || p.Team != team)
            throw new InvalidOperationException("It is not your pick.");
        Log(new EndPurchases(team));
    }

    /// <summary>
    /// People are done choosing their repairs (<see cref="MatchStep.Repairs"/>): the AIs choose theirs, and the round ends
    /// with all of them (<see cref="FinishRound"/>). <paramref name="people"/>: one order per Wrench used, for every
    /// mechanic of the people's teams (a mechanic left out does not repair).
    /// </summary>
    public void CloseRepairs(IReadOnlyList<RepairOrder> people)
    {
        if (Position.Step != MatchStep.Repairs)
            throw new InvalidOperationException("It is not the time for repairs.");
        if (people.Any(r => !Game.State.TryGetUnit(r.Mechanic, out var m) || IsAi(m.Team)))
            throw new InvalidOperationException("Choose repairs for your own units only.");
        var orders = RepairsWith(people);
        Supply.ReinforceAndRepair(Game.State.Clone(), orders); // throws if the rules refuse one
        Log(new FinishRound(orders));
    }

    /// <summary>
    /// Every team's repairs for the end of the round: each AI's own choice, and for people <paramref name="people"/> where
    /// they had a choice, else the only outcome there is (<see cref="Supply.AutoRepairs"/>).
    /// </summary>
    private List<RepairOrder> RepairsWith(IReadOnlyList<RepairOrder> people)
    {
        var orders = new List<RepairOrder>();
        foreach (var team in History.Setup.Teams.Select(t => t.Team))
        {
            if (IsAi(team))
                orders.AddRange(_ais[team].Repairs(View, team));
            else if (Position.Step == MatchStep.Repairs && Supply.HasRepairChoice(Game.State, team))
                orders.AddRange(people.Where(r => Game.State[r.Mechanic].Team == team));
            else
                orders.AddRange(Supply.AutoRepairs(Game.State, team));
        }
        return orders;
    }

    /// <summary>Whether any machine gun on the board is set up to fire (then Damage step 1 comes first).</summary>
    public bool MachineGunsReady => Game.State.Units.Any(DamagePhase.IsPinningMachineGun);

    /// <summary>The machine-gun fire committed in this Damage Phase (step 1), or null if it has not been yet.</summary>
    public IReadOnlyList<Assignment>? CommittedMachineGuns => _machineGunsAt == History.Position ? _machineGuns : null;

    /// <summary>
    /// Damage step 1: the people's machine-gun targets; the AIs commit theirs at the same time. Returns the units
    /// pinned (they will not fire in step 2).
    /// </summary>
    public IReadOnlySet<UnitId> CommitMachineGuns(IReadOnlyList<Assignment> people)
    {
        if (Position.Step != MatchStep.Damage)
            throw new InvalidOperationException("It is not the Damage Phase.");
        var state = Game.State;
        var ours = people.Where(a => state.TryGetUnit(a.Attacker, out var u) && DamagePhase.IsPinningMachineGun(u));
        var theirs = History.Setup.Teams.Where(t => IsAi(t.Team)).SelectMany(t => _ais[t.Team].MachineGunTargets(View, t.Team));
        _machineGuns = [.. ours, .. theirs];
        _machineGunsAt = History.Position;
        return DamagePhase.Pins(state, _machineGuns);
    }

    /// <summary>Damage step 2's targets once committed (people's and the AIs'; the machine guns not included), or null.</summary>
    public IReadOnlyList<Assignment>? CommittedTargets => _targetsAt == History.Position ? _targets : null;

    /// <summary>
    /// Damage step 2: the people's other targets (pinned units and machine guns left out); the AIs commit theirs at the
    /// same time, so people see every target before <see cref="RollDamage"/> rolls the dice. A plan of people's the
    /// rules refuse is reported here; an AI-only plan is checked when the dice are rolled.
    /// </summary>
    public IReadOnlyList<Assignment> CommitTargets(IReadOnlyList<Assignment> people)
    {
        if (Position.Step != MatchStep.Damage)
            throw new InvalidOperationException("It is not the Damage Phase.");
        var state = Game.State;
        if (CommittedMachineGuns is null)
            CommitMachineGuns([]);
        var pinned = DamagePhase.Pins(state, _machineGuns!);
        var ours = people.Where(a => state.TryGetUnit(a.Attacker, out var u) && !DamagePhase.IsPinningMachineGun(u) && !pinned.Contains(a.Attacker));
        var theirs = History.Setup.Teams.Where(t => IsAi(t.Team)).SelectMany(t => _ais[t.Team].Targets(View, t.Team, pinned));
        var targets = ours.Concat(theirs).ToList();
        if (History.Setup.Teams.Any(t => !IsAi(t.Team)))
            DamagePhase.Resolve(Game.Clone(), [.. _machineGuns!, .. targets], new RandomDice(new Random(0))); // throws if refused
        _targets = targets;
        _targetsAt = History.Position;
        return targets;
    }

    /// <summary>
    /// Damage steps 3-4: rolls the dice for every committed target (committing step 2 first, with
    /// <paramref name="people"/>'s targets, if <see cref="CommitTargets"/> was not called), and logs the phase. A plan the
    /// rules refuse is reported (people); with AIs only, the attacks the rules refuse are dropped and the rest fire.
    /// </summary>
    public ResolveDamage RollDamage(IReadOnlyList<Assignment> people)
    {
        if (Position.Step != MatchStep.Damage)
            throw new InvalidOperationException("It is not the Damage Phase.");
        var targets = CommittedTargets ?? CommitTargets(people);
        var attacks = _machineGuns!.Concat(targets).ToList();

        // Resolve on a copy to roll exactly the dice needed, then log the phase with them.
        var dice = new RandomDice(_seededDice);
        try
        {
            DamagePhase.Resolve(Game.Clone(), attacks, dice);
        }
        catch (InvalidOperationException e)
        {
            if (History.Setup.Teams.Any(t => !IsAi(t.Team)))
                throw;
            // AIs only: keep the attacks the rules take (in order) and drop the others, so one bad assignment does not
            // cancel everyone's fire.
            var kept = new List<Assignment>();
            foreach (var attack in attacks)
            {
                try
                {
                    DamagePhase.Resolve(Game.Clone(), [.. kept, attack], new RandomDice(new Random(0)));
                    kept.Add(attack);
                }
                catch (InvalidOperationException)
                {
                }
            }
            dice = new RandomDice(_seededDice);
            try
            {
                DamagePhase.Resolve(Game.Clone(), kept, dice);
            }
            catch (InvalidOperationException)
            {
                kept = []; // refused with these dice after all
                dice = new RandomDice(_seededDice);
            }
            _problems.Add($"Round {Game.Round}: damage plan refused ({e.Message}); {attacks.Count - kept.Count} of {attacks.Count} attacks dropped.");
            attacks = kept;
        }
        var resolve = new ResolveDamage(attacks, dice.Rolled);
        Log(resolve);
        _machineGuns = null;
        _machineGunsAt = -1;
        _targets = null;
        _targetsAt = -1;
        return resolve;
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>Turn order (FLOW-2): three dice each; most green symbols goes first, black breaks ties, else re-roll.</summary>
    private TeamId RollForFirstTurn()
    {
        var dice = new RandomDice(_seededDice);
        var setup = History.Setup;
        while (true)
        {
            var a = Enumerable.Range(0, 3).Select(_ => dice.Roll()).ToList();
            var b = Enumerable.Range(0, 3).Select(_ => dice.Roll()).ToList();
            var green = a.Count(DamageDie.IsGreen) - b.Count(DamageDie.IsGreen);
            var black = a.Count(IsBlack) - b.Count(IsBlack);
            if (green != 0 || black != 0)
                return green > 0 || (green == 0 && black > 0) ? setup.Team1.Team : setup.Team2.Team;
        }

        static bool IsBlack(DieFace face) => !DamageDie.IsRed(face) && !DamageDie.IsGreen(face);
    }

    private string Name(TeamId team) => History.Setup[team].Faction.Name;

    private void Log(GameAction action) => History.Do(action);

    /// <summary>
    /// Logs an AI's action if the table-play checks (<see cref="WhyNot"/>: whose step it is, the turn's CP) and the
    /// rules allow it, as for a person; otherwise records the refusal.
    /// </summary>
    private bool Try(TeamId team, GameAction action)
    {
        if (WhyNot(action, team) is { } why)
        {
            _problems.Add($"Round {Game.Round}: {Name(team)} {action.GetType().Name} refused: {why}");
            return false;
        }
        try
        {
            History.Do(action);
            return true;
        }
        catch (InvalidOperationException e)
        {
            _problems.Add($"Round {Game.Round}: {Name(team)} {action.GetType().Name} refused: {e.Message}");
            return false;
        }
    }

    /// <summary>
    /// Logs an AI's Maneuver step (a move with what goes with it, such as a Panther Advance and its move) all or
    /// nothing: if any action is refused, the ones already logged are taken back.
    /// </summary>
    private bool TryStep(TeamId team, IReadOnlyList<GameAction> step)
    {
        var start = History.Position;
        foreach (var action in step)
        {
            if (Try(team, action))
                continue;
            if (History.Position != start)
            {
                History.Seek(start);
                History.Truncate();
            }
            return false;
        }
        return true;
    }
}
