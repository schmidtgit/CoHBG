using CohBoardGame.Model.Hexes;
using CohBoardGame.Model.State;
using CohBoardGame.Model.Units;

namespace CohBoardGame.Model.Rules;

/// <summary>One unit healed in the Supply Phase.</summary>
public readonly record struct Healing(UnitId Unit, int Amount);

/// <summary>Supply Phase step 5 (rulebook 7.6): Reinforce and Repair, after pins and retreats are removed.</summary>
public static class Supply
{
    /// <summary>
    /// Heals units and returns what was healed. Nothing heals past its maximum health or across a red line.
    /// <list type="bullet">
    /// <item>Reinforce: damaged Infantry gain 1 health for each source: standing in its team's Spawn Area, each adjacent
    /// allied unit with Reinforce, and a transport with Reinforce it rides in. Sources stack. A unit never reinforces
    /// itself, and Retreating units are not reinforced.</item>
    /// <item>Repair: each Wrench repairs one adjacent allied vehicle or emplacement by 1 (the most damaged first; not the
    /// transport the builder rides in). Retreating units do not repair.</item>
    /// </list>
    /// </summary>
    public static IReadOnlyList<Healing> ReinforceAndRepair(GameState state)
    {
        var gain = new Dictionary<UnitId, int>();
        int Missing(Unit u) => u.Stats.MaxHealth - u.Health - gain.GetValueOrDefault(u.Id);

        foreach (var unit in state.Units.Where(u => u.Type == UnitType.Infantry && !u.Has(UnitStatus.Retreating)).ToList())
        {
            var at = state.LocationOf(unit);
            var sources = state.Map[at].SpawnArea == unit.Team ? 1 : 0;
            if (unit.CarriedBy is { } carrier && state[carrier].Stats.Has(UnitTraits.Reinforce))
                sources++;
            sources += state.Units.Count(r => r.Id != unit.Id && r.Id != unit.CarriedBy && r.Team == unit.Team
                && r.Stats.Has(UnitTraits.Reinforce) && !r.Has(UnitStatus.Retreating)
                && Adjacent(state, state.LocationOf(r), at));
            Add(gain, unit.Id, Math.Min(sources, Missing(unit)));
        }

        foreach (var mechanic in state.Units.Where(u => u.Stats.Wrenches > 0 && !u.Has(UnitStatus.Retreating)).ToList())
        {
            var from = state.LocationOf(mechanic);
            for (var wrench = 0; wrench < mechanic.Stats.Wrenches; wrench++)
            {
                var target = state.Units
                    .Where(v => v.Team == mechanic.Team && v.Id != mechanic.Id && v.Id != mechanic.CarriedBy && v.Hex is { } hex
                        && (v.Type.IsVehicle() || v.Type == UnitType.Emplacement) && Adjacent(state, from, hex) && Missing(v) > 0)
                    .OrderByDescending(Missing)
                    .FirstOrDefault();
                if (target is null)
                    break;
                Add(gain, target.Id, 1);
            }
        }

        var healed = new List<Healing>();
        foreach (var (id, amount) in gain.Where(kv => kv.Value > 0))
        {
            state.Put(state[id] with { Health = state[id].Health + amount });
            healed.Add(new Healing(id, amount));
        }
        return healed;
    }

    private static bool Adjacent(GameState state, HexCoord from, HexCoord to) =>
        from.DirectionTo(to) is { } d && !state.Map.IsImpassable(from, d);

    private static void Add(Dictionary<UnitId, int> gain, UnitId id, int amount) =>
        gain[id] = gain.GetValueOrDefault(id) + amount;
}
