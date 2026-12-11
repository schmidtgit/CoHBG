using CohBoardGame.Model.Content;

namespace CohBoardGame.Ai;

/// <summary>A player the <see cref="Match"/> runner can ask for decisions. It only reads the game; the runner applies.</summary>
public interface IGameAi
{
    string Name { get; }

    /// <summary>A free Tier 1 Infantry for the start of the game.</summary>
    GameAction StartingUnit(Game game, TeamId team);

    /// <summary>
    /// Maneuver Phase step 1 with the Operations Deck: the team drew <see cref="Game.Operation"/> and picks its top
    /// (2–4 turns) or bottom (3–5 turns) option.
    /// </summary>
    OperationSide PickOperation(Game game, TeamId team);

    /// <summary>Called when the team's Maneuver turn starts: which turn, and how many turns each side still has after it.</summary>
    void BeginTurn(Game game, TeamId team, TurnContext turn);

    /// <summary>The next step of the turn (one or more actions), or null to end the turn.</summary>
    IReadOnlyList<GameAction>? NextManeuver(Game game, TeamId team, int cpLeft);

    /// <summary>
    /// Thinks about the next Maneuver step ahead of <see cref="NextManeuver"/> without blocking, calling
    /// <paramref name="pause"/> now and then (where the viewer lets the page update); NextManeuver then answers at once.
    /// </summary>
    Task ThinkAsync(Game game, TeamId team, int cpLeft, Func<Task> pause, CancellationToken cancel = default) => Task.CompletedTask;

    /// <summary>The final retreat step at the end of the Maneuver Phase: Infantry to pull back (nobody moves after this).</summary>
    IReadOnlyList<GameAction> FinalRetreats(Game game, TeamId team);

    /// <summary>The beginning of the Damage Phase: the commander smoke to deploy (UseCommanderAbility actions), if any.</summary>
    IReadOnlyList<GameAction> Smoke(Game game, TeamId team) => [];

    /// <summary>Damage step 1: targets for set-up machine guns.</summary>
    IReadOnlyList<Assignment> MachineGunTargets(Game game, TeamId team);

    /// <summary>Damage step 2: targets for everything else (<paramref name="pinned"/> units cannot attack).</summary>
    IReadOnlyList<Assignment> Targets(Game game, TeamId team, IReadOnlySet<UnitId> pinned);

    /// <summary>The next purchase, or null to stop buying this round.</summary>
    GameAction? NextPurchase(Game game, TeamId team);

    /// <summary>
    /// Where a unit whose Assault failed retreats: one of <paramref name="options"/> (one hex back, the player's choice
    /// which; see <see cref="Retreat.AfterFailedAssault"/>).
    /// </summary>
    HexCoord RetreatAfterFailedAssault(Game game, TeamId team, UnitId unit, IReadOnlySet<HexCoord> options);

    /// <summary>
    /// Where a unit whose building fell retreats: one of <paramref name="options"/> (one hex out of the building, the
    /// player's choice which; see <see cref="Retreat.OutOfBuilding"/>). By default as after a failed Assault.
    /// </summary>
    HexCoord RetreatFromBuilding(Game game, TeamId team, UnitId unit, IReadOnlySet<HexCoord> options) =>
        RetreatAfterFailedAssault(game, team, unit, options);

    /// <summary>
    /// Supply Phase step 5: the team's repairs, one order per Wrench used (SUP-12). By default each Wrench goes to the most
    /// damaged target it can reach.
    /// </summary>
    IReadOnlyList<RepairOrder> Repairs(Game game, TeamId team) => Supply.AutoRepairs(game.State, team);
}

/// <summary>The heuristic AI: <see cref="ManeuverPlanner"/>, <see cref="Targeting"/> and <see cref="PurchasePlanner"/> with one set of weights.</summary>
public sealed class HeuristicAi : IGameAi
{
    private readonly AiWeights _weights;
    private readonly ManeuverPlanner _maneuver;
    private readonly PurchasePlanner _purchases;
    private EvalContext? _context;

    /// <summary>The factions the AI is built and trained for: all six.</summary>
    public static IReadOnlyList<Faction> Factions { get; } =
    [
        Model.Content.Factions.Us, Model.Content.Factions.Wehrmacht, Model.Content.Factions.Soviet, Model.Content.Factions.British,
        Model.Content.Factions.Okw, Model.Content.Factions.Dak,
    ];

    public static bool Plays(Faction faction) => Factions.Contains(faction);

    /// <param name="search">How hard to think about a Maneuver turn (default: <see cref="SearchLimits.Greedy"/>).</param>
    /// <param name="opponent">The weights the other side plays with, if an AI (for the replies a turn search tries;
    /// default: that faction's trained weights).</param>
    public HeuristicAi(AiWeights weights, int seed, string name = "heuristic", SearchLimits? search = null, AiWeights? opponent = null)
    {
        _weights = weights;
        var random = new Random(seed);
        _maneuver = new ManeuverPlanner(weights, random) { Search = search ?? SearchLimits.Greedy, ReplyWeights = opponent };
        _purchases = new PurchasePlanner(weights, random);
        Name = name;
    }

    public string Name { get; }

    public GameAction StartingUnit(Game game, TeamId team) =>
        _purchases.Next(game, team, freeOnly: true) ?? throw new InvalidOperationException("No starting unit can be placed.");

    public OperationSide PickOperation(Game game, TeamId team) => _maneuver.PickOperation(game, team);

    public void BeginTurn(Game game, TeamId team, TurnContext turn)
    {
        _context = new EvalContext(game, team, turn, _weights);
        _maneuver.Forget();
    }

    public IReadOnlyList<GameAction>? NextManeuver(Game game, TeamId team, int cpLeft) =>
        _maneuver.Next(game, team, cpLeft, Context(game, team));

    public Task ThinkAsync(Game game, TeamId team, int cpLeft, Func<Task> pause, CancellationToken cancel = default) =>
        _maneuver.ThinkAsync(game, team, cpLeft, Context(game, team), pause, cancel);

    private EvalContext Context(Game game, TeamId team) =>
        _context ??= new EvalContext(game, team, TurnContext.Known(game, team, 1), _weights);

    public IReadOnlyList<GameAction> FinalRetreats(Game game, TeamId team) => _maneuver.FinalRetreats(game, team);

    public IReadOnlyList<GameAction> Smoke(Game game, TeamId team) => SmokePlanner.Plan(game, team, _weights.ForGame(game));

    public IReadOnlyList<Assignment> MachineGunTargets(Game game, TeamId team) =>
        Targeting.Plan(game.State, team, _weights.ForGame(game), Visibility.SeenByTeam(game.State, team),
            attackers: DamagePhase.IsPinningMachineGun, machineGunsPin: true).Assignments;

    public IReadOnlyList<Assignment> Targets(Game game, TeamId team, IReadOnlySet<UnitId> pinned)
    {
        // Plan on a copy where the pins already happened (pinned units can't attack; pinned targets matter for cover).
        var state = game.State.Clone();
        foreach (var id in pinned)
        {
            if (state.TryGetUnit(id, out var unit))
                state.Put(unit.With(UnitStatus.Pinned, true));
        }
        return Targeting.Plan(state, team, _weights.ForGame(game), Visibility.SeenByTeam(state, team),
            attackers: u => !DamagePhase.IsPinningMachineGun(game.State[u.Id]), attackDefenses: true).Assignments;
    }

    public GameAction? NextPurchase(Game game, TeamId team) => _purchases.Next(game, team);

    /// <summary>The safest of the hexes towards a Retreat Point (or, if none is, of them all).</summary>
    public HexCoord RetreatAfterFailedAssault(Game game, TeamId team, UnitId unit, IReadOnlySet<HexCoord> options)
    {
        var threat = ThreatMap.Against(game.State, team, enemyTurnsLeft: 4, moversPerTurn: _weights.ThreatMovers);
        var retreating = game.State[unit];
        return ManeuverPlanner.SafestTowardsHome(game.State, retreating, options, threat)
            ?? options.OrderBy(h => threat.DangerTo(game.State, retreating with { Hex = h })).ThenBy(h => h.R).ThenBy(h => h.Q).First();
    }

    /// <summary>Each Wrench where 1 health is worth the most, more on units the enemy can reach (<see cref="RepairPlanner"/>).</summary>
    public IReadOnlyList<RepairOrder> Repairs(Game game, TeamId team) =>
        RepairPlanner.Plan(game.State, team, _weights.ForGame(game),
            ThreatMap.Against(game.State, team, enemyTurnsLeft: 4, moversPerTurn: _weights.ThreatMovers));
}
