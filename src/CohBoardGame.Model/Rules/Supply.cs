using CohBoardGame.Model.Hexes;
using CohBoardGame.Model.State;
using CohBoardGame.Model.Units;

namespace CohBoardGame.Model.Rules;

/// <summary>One unit healed in the Supply Phase.</summary>
public readonly record struct Healing(UnitId Unit, int Amount);

/// <summary>One Wrench's repair in the Supply Phase: the mechanic restores 1 health to the target (SUP-12).</summary>
public readonly record struct RepairOrder(UnitId Mechanic, UnitId Target);

/// <summary>Supply Phase step 5 (rulebook 7.6): Reinforce and Repair, after pins and retreats are removed.</summary>
public static class Supply
{
    /// <summary>What each adjacent Reinforce unit heals a unit that retreated this round (owner: "+2 heal").</summary>
    public const int RetreatedReinforce = 2;

    /// <summary>
    /// Heals units and returns what was healed. Nothing heals past its maximum health or across a red line.
    /// <list type="bullet">
    /// <item>Reinforce: damaged Infantry gain 1 health for each source: standing in its team's Spawn Area, each adjacent
    /// allied unit with Reinforce, and a transport with Reinforce it rides in. Sources stack. A unit never reinforces
    /// itself. A unit that retreated this round (<paramref name="retreated"/>, or still Retreating) gains 2 from each
    /// adjacent Reinforce unit (owner).</item>
    /// <item>Repair (SUP-12): each Wrench repairs one adjacent allied vehicle or emplacement by 1, as
    /// <paramref name="repairs"/> say (one order per Wrench used; two Wrenches may go to two targets or both to one).
    /// Null: each Wrench goes to the most damaged target it can reach (<see cref="AutoRepairs"/>).</item>
    /// </list>
    /// </summary>
    /// <exception cref="InvalidOperationException">A repair the rules do not allow.</exception>
    public static IReadOnlyList<Healing> ReinforceAndRepair(GameState state, IReadOnlyList<RepairOrder>? repairs = null,
        IReadOnlySet<UnitId>? retreated = null)
    {
        var gain = new Dictionary<UnitId, int>();
        int Missing(Unit u) => u.Stats.MaxHealth - u.Health - gain.GetValueOrDefault(u.Id);

        foreach (var unit in state.Units.Where(u => u.Type == UnitType.Infantry).ToList())
        {
            var at = state.LocationOf(unit);
            var sources = state.Map[at].SpawnArea == unit.Team ? 1 : 0;
            if (unit.CarriedBy is { } carrier && state[carrier].Stats.Has(UnitTraits.Reinforce))
                sources++;
            var perNeighbour = unit.Has(UnitStatus.Retreating) || retreated?.Contains(unit.Id) == true ? RetreatedReinforce : 1;
            sources += perNeighbour * state.Units.Count(r => r.Id != unit.Id && r.Id != unit.CarriedBy && r.Team == unit.Team
                && r.Stats.Has(UnitTraits.Reinforce) && !r.Has(UnitStatus.Retreating)
                && Adjacent(state, state.LocationOf(r), at));
            Add(gain, unit.Id, Math.Min(sources, Missing(unit)));
        }

        var used = new Dictionary<UnitId, int>();
        foreach (var order in repairs ?? AutoRepairs(state))
        {
            if (!state.TryGetUnit(order.Mechanic, out var mechanic) || !state.TryGetUnit(order.Target, out var target))
                throw new InvalidOperationException("A repair names a unit that is not in play.");
            if (used.GetValueOrDefault(mechanic.Id) >= mechanic.Stats.Wrenches)
                throw new InvalidOperationException($"The {mechanic.Profile.Name} has only {mechanic.Stats.Wrenches} Wrench(es) to repair with (SUP-12).");
            if (!CanRepair(state, mechanic, target))
                throw new InvalidOperationException($"The {mechanic.Profile.Name} cannot repair the {target.Profile.Name}: only an adjacent allied vehicle or emplacement, not the transport it rides in (SUP-12).");
            if (Missing(target) <= 0)
                throw new InvalidOperationException($"The {target.Profile.Name} is already at full health.");
            used[mechanic.Id] = used.GetValueOrDefault(mechanic.Id) + 1;
            Add(gain, target.Id, 1);
        }

        var healed = new List<Healing>();
        foreach (var (id, amount) in gain.Where(kv => kv.Value > 0))
        {
            state.Put(state[id] with { Health = state[id].Health + amount });
            healed.Add(new Healing(id, amount));
        }
        return healed;
    }

    /// <summary>
    /// The team's units that repair in the Supply Phase: those with Wrenches, on the board, in a building or riding in a
    /// transport. (Retreats are over by then, SUP-10; building an emplacement that phase does not stop a unit repairing.)
    /// </summary>
    public static IEnumerable<Unit> Mechanics(GameState state, TeamId? team = null) =>
        state.Units.Where(u => u.Stats.Wrenches > 0 && (team is null || u.Team == team) && (u.Hex is not null || u.CarriedBy is not null));

    /// <summary>
    /// Whether the mechanic may spend a Wrench on the target, whatever its health: an allied vehicle or emplacement on an
    /// adjacent hex (not across a red line), not itself and not the transport it rides in.
    /// </summary>
    public static bool CanRepair(GameState state, Unit mechanic, Unit target) =>
        mechanic.Stats.Wrenches > 0 && target.Team == mechanic.Team && target.Id != mechanic.Id && target.Id != mechanic.CarriedBy
        && (target.Type.IsVehicle() || target.Type == UnitType.Emplacement) && target.Hex is { } hex
        && (mechanic.Hex is not null || mechanic.CarriedBy is not null) && Adjacent(state, state.LocationOf(mechanic), hex);

    /// <summary>The damaged units the mechanic can repair now (<see cref="CanRepair"/>), most damaged first.</summary>
    public static IReadOnlyList<Unit> RepairTargets(GameState state, Unit mechanic) =>
        [.. state.Units.Where(t => t.Health < t.Stats.MaxHealth && CanRepair(state, mechanic, t))
            .OrderByDescending(t => t.Stats.MaxHealth - t.Health).ThenBy(t => t.Id.Value)];

    /// <summary>
    /// The tool's default repairs, for a free board and games logged before repairs were chosen: each Wrench, mechanic by
    /// mechanic, to the most damaged target it can still repair.
    /// </summary>
    public static IReadOnlyList<RepairOrder> AutoRepairs(GameState state, TeamId? team = null)
    {
        var orders = new List<RepairOrder>();
        var gain = new Dictionary<UnitId, int>();
        foreach (var mechanic in Mechanics(state, team).ToList())
        {
            for (var wrench = 0; wrench < mechanic.Stats.Wrenches; wrench++)
            {
                var target = RepairTargets(state, mechanic)
                    .Where(t => t.Stats.MaxHealth - t.Health - gain.GetValueOrDefault(t.Id) > 0)
                    .OrderByDescending(t => t.Stats.MaxHealth - t.Health - gain.GetValueOrDefault(t.Id))
                    .FirstOrDefault();
                if (target is null)
                    break;
                Add(gain, target.Id, 1);
                orders.Add(new RepairOrder(mechanic.Id, target.Id));
            }
        }
        return orders;
    }

    /// <summary>
    /// Whether the team's repairs are a choice: its Wrenches can heal its units in more than one way (one engineer next
    /// to two damaged tanks, two Wrenches for one target or two). When every way that uses them fully heals the same,
    /// there is nothing to decide.
    /// </summary>
    public static bool HasRepairChoice(GameState state, TeamId team)
    {
        var mechanics = Mechanics(state, team)
            .Select(m => (Wrenches: m.Stats.Wrenches, Targets: RepairTargets(state, m)))
            .Where(m => m.Targets.Count > 0)
            .ToList();
        if (mechanics.Count == 0)
            return false;
        var missing = mechanics.SelectMany(m => m.Targets).DistinctBy(t => t.Id).ToDictionary(t => t.Id, t => t.Stats.MaxHealth - t.Health);

        // Every way to share each mechanic's Wrenches among its targets: the healing each target ends with, kept for the
        // most healing in all. More than one such outcome is a choice. (Too many ways to count is a choice too.)
        var best = -1;
        var outcomes = new HashSet<string>();
        var tried = 0;
        var gain = new Dictionary<UnitId, int>();
        bool Walk(int m)
        {
            if (++tried > 20_000)
                return false;
            if (m == mechanics.Count)
            {
                var total = gain.Sum(g => Math.Min(g.Value, missing[g.Key]));
                if (total < best)
                    return true;
                if (total > best)
                {
                    best = total;
                    outcomes.Clear();
                }
                outcomes.Add(string.Join(",", missing.Keys.OrderBy(k => k.Value).Select(k => Math.Min(gain.GetValueOrDefault(k), missing[k]))));
                return true;
            }
            var (wrenches, targets) = mechanics[m];
            return Share(m, wrenches, targets, 0);
        }
        bool Share(int m, int left, IReadOnlyList<Unit> targets, int from)
        {
            if (left == 0 || from == targets.Count)
                return Walk(m + 1);
            for (var i = from; i < targets.Count; i++)
            {
                Add(gain, targets[i].Id, 1);
                var go = Share(m, left - 1, targets, i);
                Add(gain, targets[i].Id, -1);
                if (!go)
                    return false;
            }
            return true;
        }
        return !Walk(0) || outcomes.Count > 1;
    }

    private static bool Adjacent(GameState state, HexCoord from, HexCoord to) =>
        from.DirectionTo(to) is { } d && !state.Map.IsImpassable(from, d);

    private static void Add(Dictionary<UnitId, int> gain, UnitId id, int amount) =>
        gain[id] = gain.GetValueOrDefault(id) + amount;
}
