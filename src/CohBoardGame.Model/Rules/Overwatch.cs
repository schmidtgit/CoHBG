using CohBoardGame.Model.Hexes;
using CohBoardGame.Model.Map;
using CohBoardGame.Model.State;
using CohBoardGame.Model.Units;

namespace CohBoardGame.Model.Rules;

/// <summary>
/// Machine gun Overwatch (rulebook 4.1.4): each time enemy Infantry voluntarily moves onto a hex inside a set-up MG's
/// Firing Arc, range and line of sight, it takes 1 guaranteed damage per MG. Not when retreating, getting into a
/// transport, or entering a building (unless assaulting that MG, when only that MG fires). Cover does not help.
/// </summary>
public static class Overwatch
{
    /// <summary>The set-up enemy machine guns covering <paramref name="hex"/> for this unit.</summary>
    public static IEnumerable<Unit> MachineGunsCovering(GameState state, Unit mover, HexCoord hex) =>
        state.Units.Where(mg => mg.Team != mover.Team && DamagePhase.IsPinningMachineGun(mg) && mg.Hex is { } at
            && mg.Facing is { } facing && FiringArc.Contains(at, facing, hex)
            && at.DistanceTo(hex) <= mg.Stats.Range && at.DistanceTo(hex) >= Math.Min(mg.Stats.MinRange, 1)
            && !LineOfSight.IsBlockedByBuildings(state, at, hex) && !Smoke.Blocks(state, at, hex)
            && (!mover.Stats.Has(UnitTraits.Camouflage) || IsCamoSpotted(state, mg.Team, hex)));

    /// <summary>
    /// Overwatch damage for Infantry moving along <paramref name="path"/> (the hexes entered, in order). The last hex
    /// is skipped when the move ends inside a transport; on an Assault of an MG's hex only that MG fires there.
    /// </summary>
    public static int DamageAlong(GameState state, Unit mover, IReadOnlyList<HexCoord> path, bool embarks, bool assaults)
    {
        if (mover.Type != UnitType.Infantry || mover.Has(UnitStatus.Retreating))
            return 0;
        var damage = 0;
        for (var i = 0; i < path.Count; i++)
        {
            var hex = path[i];
            var last = i == path.Count - 1;
            if (last && embarks)
                continue;
            if (last && assaults && state.HolderAt(hex) is { } defender && DamagePhase.IsPinningMachineGun(defender))
            {
                damage++; // assaulting a set-up MG triggers its Overwatch, even in a building
                continue;
            }
            if (state.StructureAt(hex) != StructureKind.None)
                continue;
            damage += MachineGunsCovering(state, mover, hex).Count();
        }
        return damage;
    }

    private static bool IsCamoSpotted(GameState state, TeamId team, HexCoord hex) =>
        state.ReconSees(team, hex) || state.Units.Any(u => u.Team == team && !u.Has(UnitStatus.Retreating) && !state.IsSmoked(state.LocationOf(u))
            && (state.LocationOf(u).DistanceTo(hex) <= 1
                || (u.Stats.Has(UnitTraits.SpotsCamo) && Visibility.SeenBy(state, u).Contains(hex))));
}
