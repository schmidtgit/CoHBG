namespace CohBoardGame.Ai;

/// <summary>
/// Chooses the team's repairs in the Supply Phase (SUP-12): each Wrench, one at a time, to the damaged vehicle or
/// emplacement next to it where 1 health brings back the most value, more where the enemy can reach the unit (the health
/// may keep it alive). An engineer with two Wrenches puts both on one target, or one on each, as that comes out.
/// </summary>
public static class RepairPlanner
{
    /// <param name="threat">What the enemy can reach next round (null: every target counts for its value alone).</param>
    public static IReadOnlyList<RepairOrder> Plan(GameState state, TeamId team, AiWeights w, ThreatMap? threat = null) =>
        Choose(state, team, w, threat).Orders;

    /// <summary>
    /// The unit value the team's Wrenches would bring back if the round ended now (the Evaluator's "repair" term): the
    /// planned repairs' health, by what it is worth to each unit.
    /// </summary>
    public static double Value(GameState state, TeamId team, AiWeights w) => Choose(state, team, w, null).Value;

    private static (List<RepairOrder> Orders, double Value) Choose(GameState state, TeamId team, AiWeights w, ThreatMap? threat)
    {
        var orders = new List<RepairOrder>();
        var mechanics = Supply.Mechanics(state, team)
            .Select(m => (Mechanic: m, Targets: Supply.RepairTargets(state, m)))
            .Where(m => m.Targets.Count > 0)
            .ToList();
        if (mechanics.Count == 0)
            return (orders, 0);

        var left = mechanics.ToDictionary(m => m.Mechanic.Id, m => m.Mechanic.Stats.Wrenches);
        // A target few Wrenches can reach comes first among equals: the others still have somewhere to go.
        var reach = mechanics.SelectMany(m => m.Targets).GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.Count());
        var danger = new Dictionary<UnitId, double>();
        var gain = new Dictionary<UnitId, int>();
        var total = 0.0;
        while (true)
        {
            (Unit Mechanic, Unit Target, double Worth)? best = null;
            foreach (var (mechanic, targets) in mechanics)
            {
                if (left[mechanic.Id] == 0)
                    continue;
                foreach (var target in targets)
                {
                    var health = target.Health + gain.GetValueOrDefault(target.Id);
                    if (health >= target.Stats.MaxHealth)
                        continue;
                    var worth = Worth(target, health, w);
                    if (threat is not null)
                    {
                        if (!danger.TryGetValue(target.Id, out var reaching))
                            danger[target.Id] = reaching = threat.DangerTo(state, target);
                        worth *= 1 + w.RepairThreat * Math.Min(1, reaching / Math.Max(1, health));
                    }
                    if (best is not { } b || worth > b.Worth + 1e-9
                        || (Math.Abs(worth - b.Worth) <= 1e-9 && (reach[target.Id], target.Id.Value) is var key
                            && key.CompareTo((reach[b.Target.Id], b.Target.Id.Value)) < 0))
                    {
                        best = (mechanic, target, worth);
                    }
                }
            }
            if (best is not { } pick)
                break;
            left[pick.Mechanic.Id]--;
            total += Worth(pick.Target, pick.Target.Health + gain.GetValueOrDefault(pick.Target.Id), w);
            gain[pick.Target.Id] = gain.GetValueOrDefault(pick.Target.Id) + 1;
            orders.Add(new RepairOrder(pick.Mechanic.Id, pick.Target.Id));
        }
        return (orders, total);
    }

    /// <summary>The value 1 more health brings back to the unit at <paramref name="health"/>.</summary>
    private static double Worth(Unit unit, int health, AiWeights w)
    {
        var value = UnitValues.Of(unit);
        return UnitValues.Alive(value, health + 1, unit.Stats.MaxHealth, w.HealthShare) - UnitValues.Alive(value, health, unit.Stats.MaxHealth, w.HealthShare);
    }
}
