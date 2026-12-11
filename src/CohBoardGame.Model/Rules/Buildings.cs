using CohBoardGame.Model.Hexes;
using CohBoardGame.Model.Map;
using CohBoardGame.Model.State;
using CohBoardGame.Model.Units;

namespace CohBoardGame.Model.Rules;

/// <summary>
/// Buildings during play (rulebook 5.6.1). A building hex has health (2, a bunker 4: BLD-4) and takes HE and Flame
/// damage in the Damage Phase (BLD-5, <see cref="DamagePhase"/>); at full damage it becomes a Destroyed Building and the
/// unit standing in it retreats out of it (BLD-6). The player can also destroy a hex by hand (<see cref="Destroy"/>).
/// </summary>
public static class Buildings
{
    /// <summary>Whether the hex holds a building that is not destroyed yet (of any kind: the player decides what falls).</summary>
    public static bool IsIntact(GameState state, HexCoord hex) =>
        state.Map.Contains(hex) && state.StructureAt(hex) is not (StructureKind.None or StructureKind.DestroyedBuilding);

    /// <summary>
    /// Whether the hex's building takes damage now: the game models building damage, and it is an intact building that
    /// can be destroyed (a standard building or a bunker; destroyed buildings and the Cathedral cannot).
    /// </summary>
    public static bool TakesDamage(GameState state, HexCoord hex) =>
        state.BuildingsTakeDamage && IsIntact(state, hex) && state.StructureAt(hex).DefaultHealth() is not null;

    /// <summary>The health the building on the hex has left, or null if it takes no damage (<see cref="TakesDamage"/>).</summary>
    public static int? HealthLeft(GameState state, HexCoord hex) =>
        TakesDamage(state, hex) ? Math.Max(0, state.StructureAt(hex).DefaultHealth()!.Value - state.HexAt(hex).StructureDamage) : null;

    /// <summary>Whether two hexes belong to the same building (a multi-hex building, or one hex).</summary>
    public static bool SameBuilding(GameState state, HexCoord a, HexCoord b) =>
        state.Map.Contains(a) && state.Map.Contains(b)
        && state.BuildingAt(a) is { } one && state.BuildingAt(b) is { } other && one == other;

    /// <summary>
    /// The attacker's dice that may shoot the building on <paramref name="hex"/> directly (BLD-5): the team sees it, it
    /// takes damage, no enemy the team could target stands in it (only enemies it cannot target, such as an unspotted
    /// Camouflaged unit, may be inside: they take no damage), and the attacker reaches it with HE or Flame. All the dice
    /// that reach it are placed (they count against battlefield defenses on the hex too), but only HE and Flame damage the
    /// building. Empty if it cannot.
    /// </summary>
    public static IReadOnlyList<AttackDie> DiceAt(GameState state, Unit attacker, HexCoord hex, IReadOnlySet<HexCoord> seenByAttackerTeam,
        DamageType? only = null)
    {
        if (!TakesDamage(state, hex) || !seenByAttackerTeam.Contains(hex)
            || state.UnitsOn(hex).Any(u => u.Team != attacker.Team && Combat.IsSpotted(state, u, attacker.Team, seenByAttackerTeam)))
            return [];
        var dice = Combat.DiceAt(state, attacker, hex, only);
        return dice.Any(Damages) ? dice : [];
    }

    /// <summary>Damage types a building takes: HE and Flame (AI and AP do nothing to it).</summary>
    public static bool Damages(AttackDie die) => die.Type is DamageType.HighExplosive or DamageType.Flame;

    /// <summary>
    /// Damage to the building on a hex in the Damage Phase (BLD-5): at full damage it becomes a Destroyed Building, and
    /// the unit standing in it must retreat out of it once the phase is over (<see cref="UnitStatus.MustLeaveBuilding"/>,
    /// <see cref="Log.LeaveBuilding"/>). Returns whether it was destroyed.
    /// </summary>
    internal static bool TakeDamage(GameState state, HexCoord hex, int damage)
    {
        if (damage <= 0 || !TakesDamage(state, hex))
            return false;
        var health = state.StructureAt(hex).DefaultHealth()!.Value;
        var total = Math.Min(health, state.HexAt(hex).StructureDamage + damage);
        var destroyed = total >= health;
        state.UpdateHex(hex, h => h with { StructureDamage = total, StructureDestroyed = destroyed });
        return destroyed;
    }

    /// <summary>
    /// Destroys one building hex by hand: it becomes a single-hex Destroyed Building (BLD-3). The unit standing in it
    /// retreats one hex out of the building to <paramref name="retreatTo"/>, one of <see cref="Retreat.OutOfBuilding"/>,
    /// and is Retreating for the rest of the round (BLD-6). With nowhere to go it stays, for the player to sort out by
    /// hand, and then <paramref name="retreatTo"/> must be null. An assaulter on the hex is not standing in it: its
    /// Assault resolves as usual. Returns the unit that retreated, if any.
    /// </summary>
    public static Unit? Destroy(GameState state, HexCoord hex, HexCoord? retreatTo = null)
    {
        if (!IsIntact(state, hex))
            throw new InvalidOperationException(state.Map.Contains(hex) && state.StructureAt(hex) == StructureKind.DestroyedBuilding
                ? "That building is already destroyed."
                : "There is no building there.");

        var holder = state.HolderAt(hex);
        var options = holder is null ? new HashSet<HexCoord>() : Retreat.OutOfBuilding(state, holder);
        if (retreatTo is { } to && !options.Contains(to))
            throw new InvalidOperationException(holder is null
                ? "Nobody stands in that building, so nobody retreats."
                : $"The {holder.Profile.Name} cannot retreat to {to}: it goes one hex, out of the building.");
        if (retreatTo is null && options.Count > 0)
            throw new InvalidOperationException($"Choose where the {holder!.Profile.Name} retreats to (one hex, out of the building).");

        var kind = state.StructureAt(hex);
        state.UpdateHex(hex, h => h with { StructureDestroyed = true, StructureDamage = Math.Max(h.StructureDamage, kind.DefaultHealth() ?? 0) });
        return holder is not null && retreatTo is { } destination ? Retreat.MoveTo(state, holder, destination) : null;
    }

    /// <summary>
    /// A unit whose building fell in the Damage Phase leaves it (BLD-6): one hex out of the building to
    /// <paramref name="to"/>, one of <see cref="Retreat.OutOfBuilding"/>, Retreating for the rest of the round. With
    /// nowhere to go it stays (<paramref name="to"/> null), for the player to sort out by hand. An Assault on the hex it
    /// left is then won. Returns the unit as it is now.
    /// </summary>
    public static Unit Leave(GameState state, UnitId id, HexCoord? to)
    {
        var unit = state[id];
        if (!unit.Has(UnitStatus.MustLeaveBuilding) || unit.Hex is not { } from)
            throw new InvalidOperationException($"The {unit.Profile.Name} has no fallen building to leave.");
        var options = Retreat.OutOfBuilding(state, unit);
        if (to is null && options.Count > 0)
            throw new InvalidOperationException($"Choose where the {unit.Profile.Name} retreats to (one hex, out of the building).");
        if (to is { } hex && !options.Contains(hex))
            throw new InvalidOperationException($"The {unit.Profile.Name} cannot retreat to {hex}: it goes one hex, out of the building.");
        var left = (to is { } destination ? Retreat.MoveTo(state, unit, destination) : unit).With(UnitStatus.MustLeaveBuilding, false);
        state.Put(left);
        foreach (var assaulter in state.Units.Where(u => u.Hex == from && Movement.AssaultWon(state, u)).ToList())
            Movement.ResolveAssault(state, assaulter.Id);
        return left;
    }
}
