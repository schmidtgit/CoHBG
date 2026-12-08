using CohBoardGame.Model.Hexes;
using CohBoardGame.Model.Map;
using CohBoardGame.Model.State;
using CohBoardGame.Model.Units;

namespace CohBoardGame.Model.Rules;

/// <summary>
/// Battlefield Defenses (rulebook 4.1.1): barbed wire, tank traps and sandbags built during play.
/// <list type="bullet">
/// <item>Barbed wire: Infantry cannot move in (they may Assault it); no effect on light vehicles; a heavy vehicle entering destroys it.</item>
/// <item>Tank trap: vehicles cannot move in; no effect on Infantry.</item>
/// <item>Sandbags: Heavy Cover for Infantry on two adjacent sides; a heavy vehicle entering destroys them.</item>
/// </list>
/// </summary>
public static class Defenses
{
    /// <summary>All defenses on a hex share 2 "flat" health: 2 or more damage assigned there in one Damage Phase removes them (DEF-5).</summary>
    public const int FlatHealth = 2;

    /// <summary>
    /// Why the unit cannot build defenses now (DEF-1), or null: it needs a wrench and an action, and cannot build while
    /// retreating, inside a building, or on a hex with an Assault going on. Passengers build on the transport's hex.
    /// </summary>
    public static string? WhyCannotBuild(GameState state, Unit unit)
    {
        if (unit.Stats.Wrenches <= 0)
            return $"The {unit.Profile.Name} has no wrench.";
        if (unit.Has(UnitStatus.Retreating) || unit.Has(UnitStatus.Assaulting))
            return $"The {unit.Profile.Name} cannot build while retreating or assaulting.";
        if (CommandPoints.Available(unit) < 1)
            return $"The {unit.Profile.Name} has no actions left.";
        var hex = state.LocationOf(unit);
        if (state.StructureAt(hex) != StructureKind.None)
            return "Defenses cannot be built inside a building.";
        if (state.AssaulterAt(hex) is not null)
            return "Defenses cannot be built on a hex being assaulted.";
        return null;
    }

    /// <summary>
    /// Builds battlefield defenses on the unit's hex for 1 action (CP or Speed Die): one piece per wrench (DEF-1).
    /// A sandbag token covers its <see cref="DefensePiece.Facing"/> and the next side; tokens add up.
    /// </summary>
    public static Unit Build(GameState state, UnitId id, IReadOnlyList<DefensePiece> pieces)
    {
        var unit = state[id];
        if (WhyCannotBuild(state, unit) is { } problem)
            throw new InvalidOperationException(problem);
        if (pieces.Count == 0 || pieces.Count > unit.Stats.Wrenches)
            throw new InvalidOperationException($"The {unit.Profile.Name} builds 1 to {unit.Stats.Wrenches} pieces per action.");
        var hex = state.LocationOf(unit);
        var after = state.HexAt(hex);
        foreach (var piece in pieces)
        {
            switch (piece.Kind)
            {
                case DefenseKind.BarbedWire when !after.BarbedWire:
                    after = after with { BarbedWire = true };
                    break;
                case DefenseKind.TankTrap when !after.TankTrap && !state.Map[hex].PermanentTankTrap:
                    after = after with { TankTrap = true };
                    break;
                case DefenseKind.Sandbags when piece.Facing is { } side && (SandbagSides(side) & ~after.Sandbags) != HexDirectionSet.None:
                    after = after with { Sandbags = after.Sandbags | SandbagSides(side) };
                    break;
                default:
                    throw new InvalidOperationException($"There is already {piece} on that hex (sandbags need a facing).");
            }
        }
        state.SetHex(hex, after);
        var built = CommandPoints.Spend(unit, 1);
        state.Put(built);
        return built;
    }

    /// <summary>The two sides one sandbag token covers: <paramref name="side"/> and the next side counter-clockwise.</summary>
    public static HexDirectionSet SandbagSides(HexDirection side) => side.ToSet() | side.Rotate(1).ToSet();

    /// <summary>Does a built defense on this hex stop this unit type moving in normally (so it can only Assault)?</summary>
    public static bool Restricts(HexState hex, UnitType type) =>
        (type.BlockedByBarbedWire() && hex.BarbedWire) || (type.BlockedByTankTraps() && hex.TankTrap);

    /// <summary>The hex after a unit of this type enters it: heavy vehicles crush barbed wire and sandbags.</summary>
    public static HexState AfterEntry(HexState hex, UnitType type) =>
        type.CrushesDefenses() ? hex with { BarbedWire = false, Sandbags = HexDirectionSet.None } : hex;
}

public enum DefenseKind : byte
{
    BarbedWire = 0,
    TankTrap = 1,
    Sandbags = 2,
}

/// <summary>One defense a wrench builds; sandbags face a side (they cover it and the next side counter-clockwise).</summary>
public sealed record DefensePiece(DefenseKind Kind, HexDirection? Facing = null)
{
    public override string ToString() => Kind switch
    {
        DefenseKind.BarbedWire => "barbed wire",
        DefenseKind.TankTrap => "a tank trap",
        _ => Facing is { } f ? $"sandbags facing {f}" : "sandbags",
    };
}
