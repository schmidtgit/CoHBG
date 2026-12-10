using CohBoardGame.Model.Hexes;
using CohBoardGame.Model.Map;
using CohBoardGame.Model.State;
using CohBoardGame.Model.Units;

namespace CohBoardGame.Model.Rules;

/// <summary>Where a unit stands and which way it faces.</summary>
public readonly record struct Pose(HexCoord Hex, HexDirection Facing);

/// <summary>One thing a heavy vehicle can do for 1 CP: the pose it ends in, and the direction it moved (null = rotated in place).</summary>
public readonly record struct HeavyVehicleStep(Pose Result, HexDirection? Moved);

/// <summary>Movement legality (rulebook 4.1, 4.1.7) and Assault entry (6.0).</summary>
public static class Movement
{
    private static readonly int[] Turns = [-1, 1];

    /// <summary>
    /// Can a unit of this type make a normal move from <paramref name="from"/> into the neighbour in
    /// <paramref name="direction"/>? Checks the map edge, water, red lines, structures,
    /// barbed wire and tank traps. Does not check CP or other units (move through, don't end on).
    /// </summary>
    public static bool CanStep(GameState state, UnitType type, HexCoord from, HexDirection direction) =>
        TerrainAllows(state, type, from, direction, ignoreBuiltDefenses: false);

    /// <summary>As <see cref="CanStep(GameState, UnitType, HexCoord, HexDirection)"/>, also refusing set-up Weapon Teams.</summary>
    public static bool CanStep(GameState state, Unit unit, HexCoord from, HexDirection direction) =>
        !unit.IsSetUp && CanStep(state, unit.Type, from, direction);

    /// <summary>
    /// Can the unit Assault the neighbouring hex: move onto a hex held by an enemy unit, or onto built barbed wire /
    /// a built tank trap that stops its type (only on an empty hex that is not a control point its team holds)?
    /// The move must otherwise be a normal move, and only one unit may assault a hex.
    /// </summary>
    public static bool CanAssault(GameState state, Unit unit, HexCoord from, HexDirection direction)
    {
        if (unit.IsSetUp || !TerrainAllows(state, unit.Type, from, direction, ignoreBuiltDefenses: true))
            return false;

        var to = from.Neighbor(direction);
        if (state.AssaulterAt(to) is not null)
            return false;
        if (state.HolderAt(to) is { } holder)
            return holder.Team != unit.Team;
        return Defenses.Restricts(state.HexAt(to), unit.Type) && state.FlagAt(to) != unit.Team;
    }

    /// <summary>
    /// A step a retreating unit may take: like a normal move, but it may pass through battlefield defenses that
    /// would stop it (rulebook 4.2). It still may not end there.
    /// </summary>
    public static bool CanRetreatThrough(GameState state, UnitType type, HexCoord from, HexDirection direction) =>
        TerrainAllows(state, type, from, direction, ignoreBuiltDefenses: true);

    /// <summary>An Assault is won once the hex holds no other unit and no defense that stops the assaulter.</summary>
    public static bool AssaultWon(GameState state, Unit assaulter) =>
        assaulter.Has(UnitStatus.Assaulting) && assaulter.Hex is { } hex
        && state.HolderAt(hex) is null && !Defenses.Restricts(state.HexAt(hex), assaulter.Type);

    /// <summary>
    /// Resolves an Assault (rulebook 6.0, Damage Phase step 5). Won: the assaulter holds the hex (a heavy vehicle now
    /// crushes defenses there). Failed: it retreats one hex, to <paramref name="retreatTo"/>, one of
    /// <see cref="Retreat.AfterFailedAssault"/>, and is Retreating for the rest of the round (ASL-5).
    /// </summary>
    public static Unit ResolveAssault(GameState state, UnitId id, HexCoord? retreatTo = null)
    {
        var unit = state[id];
        if (!unit.Has(UnitStatus.Assaulting) || unit.Hex is not { } hex)
            throw new InvalidOperationException($"{id} is not assaulting.");

        if (!AssaultWon(state, unit))
        {
            if (retreatTo is not { } to || !Retreat.AfterFailedAssault(state, unit).Contains(to))
                throw new InvalidOperationException($"The assault failed: choose where the {unit.Profile.Name} retreats to (one hex back).");
            return Retreat.MoveTo(state, unit, to);
        }

        state.UpdateHex(hex, h => Defenses.AfterEntry(h, unit.Type));
        var resolved = unit.With(UnitStatus.Assaulting, false);
        state.Put(resolved);
        return resolved;
    }

    private static bool TerrainAllows(GameState state, UnitType type, HexCoord from, HexDirection direction, bool ignoreBuiltDefenses)
    {
        if (!type.CanMove())
            return false;

        var to = from.Neighbor(direction);
        if (!state.Map.TryGetTile(to, out var tile))
            return false;
        if (tile.Terrain == Terrain.Water)
            return false;
        if (state.Map.IsImpassable(from, direction))
            return false;
        if (state.StructureAt(to) != StructureKind.None && !type.CanEnterStructures())
            return false;
        if (type.BlockedByTankTraps() && tile.PermanentTankTrap)
            return false;
        return ignoreBuiltDefenses || !Defenses.Restricts(state.HexAt(to), type);
    }

    /// <summary>
    /// The 12 poses a heavy vehicle can reach for 1 CP (rulebook 4.1.7): rotate one tick in place;
    /// move forward/backward; move then rotate one tick; rotate one tick then move.
    /// Terrain is not checked: test <see cref="HeavyVehicleStep.Moved"/> with <see cref="CanStep(GameState, UnitType, HexCoord, HexDirection)"/>.
    /// </summary>
    public static IEnumerable<HeavyVehicleStep> HeavyVehicleSteps(Pose pose)
    {
        var (hex, facing) = pose;
        foreach (var turn in Turns)
            yield return new(new Pose(hex, facing.Rotate(turn)), null);

        foreach (var move in new[] { facing, facing.Opposite() })
        {
            var moved = hex.Neighbor(move);
            yield return new(new Pose(moved, facing), move);
            foreach (var turn in Turns)
                yield return new(new Pose(moved, facing.Rotate(turn)), move);
        }

        foreach (var turn in Turns)
        {
            var turned = facing.Rotate(turn);
            foreach (var move in new[] { turned, turned.Opposite() })
                yield return new(new Pose(hex.Neighbor(move), turned), move);
        }
    }

    /// <summary>A heavy vehicle turning one hex tick in place (left = +1, right = -1) for 1 CP.</summary>
    public static Unit Rotate(GameState state, Unit unit, int ticks)
    {
        if (!unit.Type.HasPermanentFacing() || unit.Facing is not { } facing || Math.Abs(ticks) != 1)
            throw new InvalidOperationException($"{unit.Id} cannot rotate one tick.");
        var turned = CommandPoints.Spend(unit, 1) with { Facing = facing.Rotate(ticks) };
        state.Put(turned);
        return turned;
    }

    /// <summary>
    /// Everywhere the unit can still go this round with its remaining CP (plus an unused Speed Die).
    /// Each hex moved costs 1; a heavy vehicle's rotation counts as part of a step (4.1.7).
    /// Units may move through other units but not end on them.
    /// </summary>
    public static MovementRange RangeOf(GameState state, Unit unit)
    {
        var budget = CommandPoints.Available(unit);
        var start = new Pose(state.LocationOf(unit), unit.Facing ?? HexDirection.East);
        var cost = new Dictionary<Pose, int> { [start] = 0 };
        var parent = new Dictionary<Pose, Pose>();
        var assaults = new Dictionary<HexCoord, EndMove>();
        var embarks = new Dictionary<HexCoord, EndMove>();

        var mobile = unit.Type.CanMove() && !unit.IsSetUp
            && !unit.Has(UnitStatus.Retreating) && !unit.Has(UnitStatus.Assaulting);
        var queue = new Queue<Pose>();
        if (mobile)
            queue.Enqueue(start);

        while (queue.Count > 0)
        {
            var pose = queue.Dequeue();
            var c = cost[pose];
            if (c >= budget)
                continue;

            foreach (var (next, moved) in Steps(unit.Type, pose))
            {
                if (moved is { } direction)
                {
                    if (CanAssault(state, unit, pose.Hex, direction))
                        Keep(assaults, next.Hex, new EndMove(c + 1, pose, next.Facing, null));
                    if (!CanStep(state, unit.Type, pose.Hex, direction))
                        continue;
                    if (Transport.EnterableAt(state, unit, next.Hex) is { } transport)
                        Keep(embarks, next.Hex, new EndMove(c + 1, pose, next.Facing, transport.Id));
                }
                if (cost.TryAdd(next, c + 1))
                {
                    parent[next] = pose;
                    queue.Enqueue(next);
                }
            }
        }

        // Staying put is always possible (for a passenger: staying in the transport).
        var destinations = new Dictionary<HexCoord, Pose> { [start.Hex] = start };
        foreach (var (pose, c) in cost)
        {
            var blocked = state.UnitsOn(pose.Hex).Any(u => u.Id != unit.Id);
            if (!blocked && (!destinations.TryGetValue(pose.Hex, out var best) || cost[best] > c))
                destinations[pose.Hex] = pose;
        }
        return new MovementRange(unit, budget, cost, parent, destinations, assaults, embarks);
    }

    private static void Keep(Dictionary<HexCoord, EndMove> best, HexCoord hex, EndMove move)
    {
        if (!best.TryGetValue(hex, out var known) || known.Cost > move.Cost)
            best[hex] = move;
    }

    /// <summary>
    /// Moves the unit along its cheapest path to <paramref name="to"/>, which is a destination, an assault
    /// target or a transport to get into (see <paramref name="range"/>). A passenger leaves its transport by
    /// moving. Speed Dice are spent first, then CP; heavy vehicles crush barbed wire and sandbags on every hex
    /// they enter (on an assaulted hex only once the Assault resolves).
    /// </summary>
    /// <param name="facing">
    /// For a heavy vehicle moving to a destination hex: the facing it ends with (MOV-5 lets it turn before or after the
    /// step), by its cheapest way to that pose. Null: the facing of its cheapest way to the hex.
    /// </param>
    public static Unit Move(GameState state, MovementRange range, HexCoord to, HexDirection? facing = null)
    {
        var unit = state[range.Unit.Id];
        var cost = facing is { } end ? range.CostTo(to, end) : range.CostTo(to);
        if (cost == 0)
            return unit;

        var path = facing is { } ending ? range.PathTo(to, ending) : range.PathTo(to);
        var assault = range.Assaults.ContainsKey(to) && !range.Destinations.ContainsKey(to);
        var entered = assault ? path.Take(path.Count - 1) : path;
        foreach (var hex in entered)
            state.UpdateHex(hex, h => Defenses.AfterEntry(h, unit.Type));

        var moved = CommandPoints.Spend(unit, cost).With(UnitStatus.Assaulting, assault) with
        {
            Hex = to,
            CarriedBy = null,
            Facing = unit.Type.HasPermanentFacing() ? facing ?? range.FacingAt(to) : unit.Facing,
        };
        if (range.TransportAt(to) is { } transport && !range.Destinations.ContainsKey(to))
            moved = moved with { Hex = null, CarriedBy = transport };
        state.Put(moved);
        return moved;
    }

    private static IEnumerable<(Pose Next, HexDirection? Moved)> Steps(UnitType type, Pose pose)
    {
        if (type.HasPermanentFacing())
        {
            foreach (var step in HeavyVehicleSteps(pose))
                yield return (step.Result, step.Moved);
            yield break;
        }
        foreach (var d in HexDirections.All)
            yield return (new Pose(pose.Hex.Neighbor(d), pose.Facing), d);
    }
}

/// <summary>A move that ends by stepping onto a hex from <see cref="From"/>: an Assault or getting into a transport.</summary>
internal readonly record struct EndMove(int Cost, Pose From, HexDirection Facing, UnitId? Transport);

/// <summary>The result of <see cref="Movement.RangeOf"/>: destinations, assault targets, transports to enter and cheapest paths.</summary>
public sealed class MovementRange
{
    private readonly IReadOnlyDictionary<Pose, int> _cost;
    private readonly IReadOnlyDictionary<Pose, Pose> _parent;
    private readonly IReadOnlyDictionary<HexCoord, Pose> _destinations;
    private readonly IReadOnlyDictionary<HexCoord, EndMove> _assaults;
    private readonly IReadOnlyDictionary<HexCoord, EndMove> _embarks;

    internal MovementRange(
        Unit unit,
        int budget,
        IReadOnlyDictionary<Pose, int> cost,
        IReadOnlyDictionary<Pose, Pose> parent,
        IReadOnlyDictionary<HexCoord, Pose> destinations,
        IReadOnlyDictionary<HexCoord, EndMove> assaults,
        IReadOnlyDictionary<HexCoord, EndMove> embarks)
    {
        Unit = unit;
        Budget = budget;
        _cost = cost;
        _parent = parent;
        _destinations = destinations;
        _assaults = assaults;
        _embarks = embarks;
        Destinations = destinations.ToDictionary(kv => kv.Key, kv => cost[kv.Value]);
        Assaults = assaults.ToDictionary(kv => kv.Key, kv => kv.Value.Cost);
        Embarks = embarks.ToDictionary(kv => kv.Key, kv => kv.Value.Cost);
    }

    public Unit Unit { get; }

    /// <summary>Movement points available: remaining CP plus an unused Speed Die.</summary>
    public int Budget { get; }

    /// <summary>Hexes the unit can end a normal move on, with the cheapest cost. Its own hex costs 0.</summary>
    public IReadOnlyDictionary<HexCoord, int> Destinations { get; }

    /// <summary>Every position and facing reachable (including passing through other units), with its cheapest cost.</summary>
    public IReadOnlyDictionary<Pose, int> Poses => _cost;

    /// <summary>Hexes the unit can Assault (its move ends there), with the cheapest cost.</summary>
    public IReadOnlyDictionary<HexCoord, int> Assaults { get; }

    /// <summary>Hexes with one of the unit's own transports it can get into (its move ends inside), with the cheapest cost.</summary>
    public IReadOnlyDictionary<HexCoord, int> Embarks { get; }

    /// <summary>The transport the unit would get into on <paramref name="hex"/>, if that is an embark target.</summary>
    public UnitId? TransportAt(HexCoord hex) => _embarks.TryGetValue(hex, out var e) ? e.Transport : null;

    public bool CanReach(HexCoord hex) => Destinations.ContainsKey(hex) || Assaults.ContainsKey(hex) || Embarks.ContainsKey(hex);

    public int CostTo(HexCoord hex) =>
        Destinations.TryGetValue(hex, out var c) ? c
        : Assaults.TryGetValue(hex, out c) ? c
        : Embarks.TryGetValue(hex, out c) ? c
        : throw new ArgumentException($"{Unit.Id} cannot reach {hex}.", nameof(hex));

    /// <summary>
    /// The facings a heavy vehicle can end with on the destination <paramref name="hex"/> for the cheapest cost there:
    /// each step turns at most one tick, before or after it moves (MOV-5), so these are its way of travel and a tick
    /// either side, never any direction. Turning further is a rotation in place, an action of its own. Empty for a hex
    /// it cannot end on.
    /// </summary>
    public IReadOnlyDictionary<HexDirection, int> FacingsAt(HexCoord hex)
    {
        if (!_destinations.ContainsKey(hex))
            return new Dictionary<HexDirection, int>();
        var cheapest = Destinations[hex];
        return _cost.Where(kv => kv.Key.Hex == hex && kv.Value == cheapest).ToDictionary(kv => kv.Key.Facing, kv => kv.Value);
    }

    /// <summary>The cost to end on the destination <paramref name="hex"/> facing <paramref name="facing"/>, one of <see cref="FacingsAt"/>.</summary>
    public int CostTo(HexCoord hex, HexDirection facing) =>
        FacingsAt(hex).TryGetValue(facing, out var c) ? c
        : throw new ArgumentException($"{Unit.Id} cannot end its move on {hex} facing {facing}.", nameof(hex));

    /// <summary>The hexes entered, in order, on the cheapest way to end on <paramref name="hex"/> facing <paramref name="facing"/>.</summary>
    public IReadOnlyList<HexCoord> PathTo(HexCoord hex, HexDirection facing)
    {
        CostTo(hex, facing);
        return Path([], new Pose(hex, facing));
    }

    /// <summary>The hexes entered, in order, on the cheapest way to <paramref name="hex"/> (empty for its own hex).</summary>
    public IReadOnlyList<HexCoord> PathTo(HexCoord hex)
    {
        var path = new List<HexCoord>();
        Pose end;
        if (_destinations.TryGetValue(hex, out var destination))
        {
            end = destination;
        }
        else if (_assaults.TryGetValue(hex, out var endMove) || _embarks.TryGetValue(hex, out endMove))
        {
            path.Add(hex);
            end = endMove.From;
        }
        else
        {
            throw new ArgumentException($"{Unit.Id} cannot reach {hex}.", nameof(hex));
        }
        return Path(path, end);
    }

    /// <summary>The hexes entered on the way to <paramref name="end"/>, after <paramref name="tail"/> (which is in reverse order).</summary>
    private List<HexCoord> Path(List<HexCoord> tail, Pose end)
    {
        for (var pose = end; _parent.TryGetValue(pose, out var previous); pose = previous)
        {
            if (previous.Hex != pose.Hex)
                tail.Add(pose.Hex);
        }
        tail.Reverse();
        return tail;
    }

    /// <summary>The facing the unit ends with at <paramref name="hex"/> on its cheapest path.</summary>
    public HexDirection FacingAt(HexCoord hex) =>
        _destinations.TryGetValue(hex, out var pose) ? pose.Facing
        : _assaults.TryGetValue(hex, out var endMove) || _embarks.TryGetValue(hex, out endMove) ? endMove.Facing
        : throw new ArgumentException($"{Unit.Id} cannot reach {hex}.", nameof(hex));
}
