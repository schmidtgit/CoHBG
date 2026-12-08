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

    /// <summary>Both teams commit their targets, machine guns first; then the dice are rolled.</summary>
    Damage,

    /// <summary>An Assault failed: its owner picks where <see cref="MatchPosition.Unit"/> retreats.</summary>
    FailedAssault,

    /// <summary>Capture and income.</summary>
    Supply,

    /// <summary>Purchases, one at a time in turn order, until both teams are done.</summary>
    Purchases,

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
/// <item>Damage: machine guns first (pins), then everything else; the dice are rolled only after every team has
/// committed, and stored in the log.</item>
/// <item>Supply: capture and income (the game ends at the VP target), then purchases one at a time in turn order until
/// both teams pass, then the end of the round.</item>
/// </list>
/// <see cref="Advance"/> does the next thing that is not up to a person: an AI decision (one Maneuver step, one purchase,
/// ...) or the bookkeeping between steps. People act through ordinary actions on the <see cref="History"/> (check them
/// with <see cref="WhyNot"/> first) and close their steps with <see cref="CloseTurn"/>, <see cref="CloseRetreats"/>,
/// <see cref="ClosePurchases"/> and <see cref="RollDamage"/>.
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

    public MatchFlow(GameHistory history, IReadOnlyDictionary<TeamId, IGameAi> ais, int? diceSeed = null)
    {
        History = history;
        _ais = history.Setup.Teams.Where(t => ais.ContainsKey(t.Team)).ToDictionary(t => t.Team, t => ais[t.Team]);
        _seededDice = diceSeed is { } seed ? new Random(seed) : null;
        _deck = diceSeed is { } s ? new Random(s ^ 0x5EC0DE) : Random.Shared;
    }

    public GameHistory History { get; }

    public int VictoryTarget { get; init; } = Game.DefaultVictoryTarget;

    /// <summary>A game still going after this many rounds stops without a winner.</summary>
    public int MaxRounds { get; init; } = int.MaxValue;

    /// <summary>Whether a new match draws each round's turns from the Operations Deck (Full Game Rules) rather than playing 4 (First Game Rules).</summary>
    public bool OperationsDeck { get; init; } = true;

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
            var log = History.Log;
            var end = History.Position;
            var start = LastIndex(log, end, 0, a => a is StartMatch);
            if (start < 0)
                return new(MatchStep.Start);
            if (game.Round > MaxRounds)
                return new(MatchStep.Over);
            var roundStart = Math.Max(start, LastIndex(log, end, start, a => a is FinishRound));
            var round = new List<GameAction>();
            for (var i = roundStart + 1; i < end; i++)
                round.Add(log[i].Action);
            var first = game.FirstThisRound;
            TeamId[] order = [first, game.Other(first)];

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
                return new(MatchStep.Damage);
            }

            // After the Damage Phase: failed assaults retreat, then Supply, then purchases.
            var supply = round.FindIndex(a => a is CollectSupply);
            if (supply < 0)
            {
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
                0 => new(MatchStep.EndOfRound),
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

    /// <summary>The team a purchase action is for (null if it is not a purchase).</summary>
    private static TeamId? Buyer(Game game, GameAction action) => action switch
    {
        BuyUnit buy => buy.Team,
        BuildTier tier => tier.Team,
        BuyUpgrade upgrade => game.State.TryGetUnit(upgrade.Unit, out var unit) ? unit.Team : null,
        UnlockCommanderTier unlock => unlock.Team,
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
                MatchStep.Setup or MatchStep.FinalRetreats or MatchStep.FailedAssault or MatchStep.Purchases => IsAi(p.Team!.Value),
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
            case MatchStep.Start:
                Log(new StartMatch(RollForFirstTurn(), VictoryTarget, OperationsDeck));
                return true;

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
                foreach (var action in step)
                {
                    if (!Try(team, action))
                        break;
                }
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

            case MatchStep.Damage when CanAdvance:
                RollDamage([]);
                return true;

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
                Log(new CollectSupply());
                return true;

            case MatchStep.Purchases when IsAi(p.Team!.Value):
            {
                var team = p.Team.Value;
                var purchase = _ais[team].NextPurchase(View, team);
                if (purchase is null || !Try(team, purchase))
                    Log(new EndPurchases(team));
                return true;
            }

            case MatchStep.EndOfRound:
                Log(new FinishRound());
                return true;

            default:
                return false;
        }
    }

    private void BeginAiTurn(TeamId team, int turn)
    {
        _ais[team].BeginTurn(View, team, TurnContext.Known(Game, team, turn));
        _aiTurn = (Game.Round, team, turn);
        _aiSteps = 0;
    }

    /// <summary>CP the team has spent since its current turn began (Speed Dice are free).</summary>
    public int CpSpentThisTurn(TeamId team)
    {
        var begin = LastIndex(History.Log, History.Position, 0, a => a is BeginTurn b && b.Team == team);
        return begin < 0 ? 0 : ManeuverPlanner.CpSpent(Game, team) - ManeuverPlanner.CpSpent(History.GameAt(begin + 1), team);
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
        string? Unit(UnitId id) =>
            !Game.State.TryGetUnit(id, out var unit) ? "That unit is gone."
            : unit.Team != team ? "That is not your unit."
            : null;

        switch (action)
        {
            case MoveUnit or SetUpUnit or PackUpUnit or RotateUnit or BuildDefenses or ToggleCaptureMode or ToggleProduction or PantherAdvance:
            {
                if (p.Step != MatchStep.Maneuver || !mine || !p.Begun)
                    return "Units act in your Maneuver turns.";
                var id = action switch
                {
                    MoveUnit m => m.Unit,
                    SetUpUnit s => s.Unit,
                    PackUpUnit k => k.Unit,
                    RotateUnit r => r.Unit,
                    BuildDefenses d => d.Unit,
                    ToggleProduction t => t.Unit,
                    PantherAdvance a => a.Unit,
                    _ => ((ToggleCaptureMode)action).Unit,
                };
                if (Unit(id) is { } problem)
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
                var spent = CpSpentThisTurn(team) + ManeuverPlanner.CpSpent(trial, team) - ManeuverPlanner.CpSpent(Game, team);
                return spent > ManeuverPlanner.CpPerTurn
                    ? $"That needs {spent - CpSpentThisTurn(team)} CP, but only {ManeuverPlanner.CpPerTurn - CpSpentThisTurn(team)} of this turn's {ManeuverPlanner.CpPerTurn} are left."
                    : null;
            }
            case RetreatUnit retreat:
                return (p.Step is MatchStep.Maneuver or MatchStep.FinalRetreats) && mine && (p.Begun || p.Step == MatchStep.FinalRetreats)
                    ? Unit(retreat.Unit)
                    : "Infantry retreats in your Maneuver turns or in your final retreat step.";
            case ResolveAssault resolve:
                return p.Step == MatchStep.FailedAssault && mine && p.Unit == resolve.Unit ? null : "Assaults are resolved after the Damage Phase.";
            case PickOperation pick:
                return p.Step == MatchStep.Operation && p.Begun && mine && pick.Team == team
                    ? null
                    : "The team going first picks the Operation at the start of the Maneuver Phase.";
            case BuyUnit buy when p.Step == MatchStep.Setup:
                return mine && buy.Team == team ? null : "Wait for your turn to place starting units.";
            case ChooseCommander choose:
                return choose.Team == team ? null : "Choose your own team's commander.";
            case TradeExperience trade:
                return trade.Team == team ? null : "Trade your own team's XP.";
            case SpawnCommanderUnit spawn:
                if (spawn.Team != team)
                    return "Place your own team's free units.";
                return p.Step == MatchStep.Purchases ? null : "Free units are placed in the Supply Phase, after the Damage Phase.";
            case BuyUnit or BuyUpgrade or BuildTier or UnlockCommanderTier or MakeEliteVehicle or CommanderHeal:
                if (p.Step != MatchStep.Purchases)
                    return "Purchases are made in the Supply Phase, after the Damage Phase.";
                if (!mine)
                    return "It is the other team's pick.";
                return Buyer(Game, action) == team ? null : "Buy for your own team.";
            case BeginTurn or EndTurn or EndRetreats or EndPurchases or ResolveDamage or CollectSupply or FinishRound or StartMatch or EndRound or RestartGame
                or DrawOperation:
                return "The match runs these steps itself.";
            default:
                return null; // sandbox adjustments
        }
    }

    /// <summary>
    /// Whether an action is a sandbox adjustment (placing, repositioning, adjusting by hand) rather than a move, a
    /// purchase or a step of the match.
    /// </summary>
    public static bool IsSandbox(GameAction action) => action is not (MoveUnit or SetUpUnit or PackUpUnit or RotateUnit
        or BuildDefenses or ToggleCaptureMode or RetreatUnit or ResolveAssault or BuyUnit or BuyUpgrade or BuildTier
        or BeginTurn or EndTurn or EndRetreats or EndPurchases or ResolveDamage or CollectSupply or FinishRound
        or StartMatch or EndRound or RestartGame or DrawOperation or PickOperation
        or ChooseCommander or UnlockCommanderTier or SpawnCommanderUnit or ToggleProduction or MakeEliteVehicle
        or CommanderHeal or PantherAdvance or TradeExperience);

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

    /// <summary>The person playing <paramref name="team"/> is done buying this round.</summary>
    public void ClosePurchases(TeamId team)
    {
        var p = Position;
        if (p.Step != MatchStep.Purchases || p.Team != team)
            throw new InvalidOperationException("It is not your pick.");
        Log(new EndPurchases(team));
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

    /// <summary>
    /// Damage step 2: the people's other targets (pinned units and machine guns left out); the AIs commit theirs; then,
    /// and only then, the dice are rolled, and the phase is logged. A plan the rules refuse is reported (people) or
    /// dropped (AIs only).
    /// </summary>
    public ResolveDamage RollDamage(IReadOnlyList<Assignment> people)
    {
        if (Position.Step != MatchStep.Damage)
            throw new InvalidOperationException("It is not the Damage Phase.");
        var state = Game.State;
        if (CommittedMachineGuns is null)
            CommitMachineGuns([]);
        var machineGuns = _machineGuns!;
        var pinned = DamagePhase.Pins(state, machineGuns);
        var ours = people.Where(a => state.TryGetUnit(a.Attacker, out var u) && !DamagePhase.IsPinningMachineGun(u) && !pinned.Contains(a.Attacker));
        var theirs = History.Setup.Teams.Where(t => IsAi(t.Team)).SelectMany(t => _ais[t.Team].Targets(View, t.Team, pinned));
        var attacks = machineGuns.Concat(ours).Concat(theirs).ToList();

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
            _problems.Add($"Round {Game.Round}: damage plan refused ({e.Message}); no attacks this phase.");
            attacks = [];
            dice = new RandomDice(_seededDice);
        }
        var resolve = new ResolveDamage(attacks, dice.Rolled);
        Log(resolve);
        _machineGuns = null;
        _machineGunsAt = -1;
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

    private bool Try(TeamId team, GameAction action)
    {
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
}
