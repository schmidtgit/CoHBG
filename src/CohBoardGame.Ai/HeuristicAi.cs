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

    /// <summary>The final retreat step at the end of the Maneuver Phase: Infantry to pull back (nobody moves after this).</summary>
    IReadOnlyList<GameAction> FinalRetreats(Game game, TeamId team);

    /// <summary>Damage step 1: targets for set-up machine guns.</summary>
    IReadOnlyList<Assignment> MachineGunTargets(Game game, TeamId team);

    /// <summary>Damage step 2: targets for everything else (<paramref name="pinned"/> units cannot attack).</summary>
    IReadOnlyList<Assignment> Targets(Game game, TeamId team, IReadOnlySet<UnitId> pinned);

    /// <summary>The next purchase, or null to stop buying this round.</summary>
    GameAction? NextPurchase(Game game, TeamId team);

    /// <summary>
    /// Where a unit whose Assault failed retreats: one of <paramref name="options"/> (the nearest empty hex towards a
    /// Retreat Point, the player's choice which).
    /// </summary>
    HexCoord RetreatAfterFailedAssault(Game game, TeamId team, UnitId unit, IReadOnlySet<HexCoord> options);
}

/// <summary>The heuristic AI: <see cref="ManeuverPlanner"/>, <see cref="Targeting"/> and <see cref="PurchasePlanner"/> with one set of weights.</summary>
public sealed class HeuristicAi : IGameAi
{
    private readonly AiWeights _weights;
    private readonly ManeuverPlanner _maneuver;
    private readonly PurchasePlanner _purchases;
    private EvalContext? _context;

    /// <summary>
    /// The factions the AI is built and trained for. OKW (Tier Buildings from converted supply trucks) and DAK are not
    /// among them yet.
    /// </summary>
    public static IReadOnlyList<Faction> Factions { get; } =
        [Model.Content.Factions.Us, Model.Content.Factions.Wehrmacht, Model.Content.Factions.Soviet, Model.Content.Factions.British];

    public static bool Plays(Faction faction) => Factions.Contains(faction);

    public HeuristicAi(AiWeights weights, int seed, string name = "heuristic")
    {
        _weights = weights;
        var random = new Random(seed);
        _maneuver = new ManeuverPlanner(weights, random);
        _purchases = new PurchasePlanner(weights, random);
        Name = name;
    }

    public string Name { get; }

    public GameAction StartingUnit(Game game, TeamId team) =>
        _purchases.Next(game, team, freeOnly: true) ?? throw new InvalidOperationException("No starting unit can be placed.");

    public OperationSide PickOperation(Game game, TeamId team) => _maneuver.PickOperation(game, team);

    public void BeginTurn(Game game, TeamId team, TurnContext turn) => _context = new EvalContext(game, team, turn, _weights);

    public IReadOnlyList<GameAction>? NextManeuver(Game game, TeamId team, int cpLeft) =>
        _maneuver.Next(game, team, cpLeft, _context ?? new EvalContext(game, team, TurnContext.Known(game, team, 1), _weights));

    public IReadOnlyList<GameAction> FinalRetreats(Game game, TeamId team) => _maneuver.FinalRetreats(game, team);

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

    /// <summary>The nearest hex that is closer to home (the Spawn Area), preferring the safest of equally near ones.</summary>
    public HexCoord RetreatAfterFailedAssault(Game game, TeamId team, UnitId unit, IReadOnlySet<HexCoord> options)
    {
        var knowledge = MapKnowledge.For(game.State.Map);
        var from = game.State.LocationOf(game.State[unit]);
        var homeward = options.Where(h => knowledge.DistanceToSpawn(team, h) < knowledge.DistanceToSpawn(team, from)).ToList();
        var threat = ThreatMap.Against(game.State, team, enemyTurnsLeft: 4, moversPerTurn: _weights.ThreatMovers);
        var moved = game.State[unit];
        return (homeward.Count > 0 ? homeward : options.ToList())
            .OrderBy(h => h.DistanceTo(from))
            .ThenBy(h => threat.DangerTo(game.State, moved with { Hex = h }))
            .ThenBy(h => knowledge.DistanceToSpawn(team, h))
            .First();
    }
}
