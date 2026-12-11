using CohBoardGame.Model.Hexes;
using CohBoardGame.Model.State;
using CohBoardGame.Model.Units;

namespace CohBoardGame.Model.Rules;

/// <summary>Attack reach (rulebook 5.1, 4.1.3): range, minimum range, buildings and Firing Arcs. Spotting is checked when attacking.</summary>
public static class Attacks
{
    /// <summary>
    /// Whether the unit may assign damage at all right now: not packed up / No Fire (a producing Infantry Doctrine unit
    /// has a No Fire die too), not Pinned, not Retreating.
    /// </summary>
    public static bool CanFire(Unit unit) =>
        !unit.Stats.Attacks.IsEmpty && unit.Production is null
        && !unit.Has(UnitStatus.NoFire) && !unit.Has(UnitStatus.Pinned) && !unit.Has(UnitStatus.Retreating);

    /// <summary>
    /// Units that only fire into their Firing Arc: set-up Weapon Teams and Emplacements, and heavy vehicles
    /// whose guns are all fixed.
    /// </summary>
    public static bool UsesFiringArc(Unit unit) =>
        unit.RequiresSetUp || (unit.Type == UnitType.HeavyVehicle && unit.Stats.Attacks.All(a => a.Fixed));

    /// <summary>
    /// Hexes the unit could attack from <paramref name="from"/> with at least one die: between its minimum and maximum
    /// range, not past a building or smoke unless it has an indirect attack, not into or out of smoke unless adjacent,
    /// and inside its Firing Arc when <paramref name="facing"/> is given and it uses one.
    /// </summary>
    public static IEnumerable<HexCoord> InRangeFrom(GameState state, Unit unit, HexCoord from, HexDirection? facing = null)
    {
        var stats = unit.Stats;
        var indirect = stats.Attacks.Any(a => a.Indirect);
        var arc = UsesFiringArc(unit) ? facing : null;
        foreach (var hex in from.Within(stats.Range))
        {
            if (from.DistanceTo(hex) < stats.MinRange || !state.Map.Contains(hex))
                continue;
            if (arc is { } f && !FiringArc.Contains(from, f, hex))
                continue;
            if (Smoke.EndsInSmoke(state, from, hex))
                continue;
            if (indirect || (!LineOfSight.IsBlockedByBuildings(state, from, hex) && !Smoke.InTheWay(state, from, hex)))
                yield return hex;
        }
    }

    /// <summary>
    /// Everything the unit could attack this round with the CP it has left (movement + attack range).
    /// <list type="bullet">
    /// <item>Most units: from any hex they can still move to.</item>
    /// <item>Set-up Weapon Teams: into their current arc, or anywhere after packing up, moving and setting up again (2 CP + moves).</item>
    /// <item>Packed-up Weapon Teams: anywhere after moving and setting up (1 CP + moves), on hexes where they may set up.</item>
    /// </list>
    /// </summary>
    public static IReadOnlySet<HexCoord> ThreatRange(GameState state, MovementRange range)
    {
        var unit = range.Unit;
        var threat = new HashSet<HexCoord>();
        if (unit.Stats.Attacks.IsEmpty || unit.Has(UnitStatus.Pinned) || unit.Has(UnitStatus.Retreating))
            return threat;

        if (!unit.RequiresSetUp)
        {
            if (!CanFire(unit))
                return threat;
            if (UsesFiringArc(unit))
            {
                // Fixed guns: every facing it can end in on a hex it can stop on.
                foreach (var pose in range.Poses.Keys.Where(p => range.Destinations.ContainsKey(p.Hex)))
                    threat.UnionWith(InRangeFrom(state, unit, pose.Hex, pose.Facing));
            }
            else
            {
                // Passengers fire out of their transport, so getting into one still lets the unit fire from there.
                foreach (var hex in range.Destinations.Keys.Concat(range.Embarks.Keys))
                    threat.UnionWith(InRangeFrom(state, unit, hex));
            }
            return threat;
        }

        var setUpCost = 1;
        var inside = unit.CarriedBy is not null ? state.LocationOf(unit) : (HexCoord?)null; // cannot set up in a transport
        if (unit.IsSetUp && unit.Hex is { } at)
        {
            threat.UnionWith(InRangeFrom(state, unit, at, unit.Facing));
            setUpCost = 2; // pack up first
        }
        var packed = unit.IsSetUp ? Movement.RangeOf(state, unit.With(UnitStatus.NoFire, true)) : range;
        foreach (var (hex, cost) in packed.Destinations)
        {
            if (cost + setUpCost <= packed.Budget && hex != inside && WeaponTeams.CanSetUpAt(state, unit, hex))
                threat.UnionWith(InRangeFrom(state, unit, hex)); // any facing
        }
        return threat;
    }
}
