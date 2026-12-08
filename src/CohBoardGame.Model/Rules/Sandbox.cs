using CohBoardGame.Model.Content;
using CohBoardGame.Model.Hexes;
using CohBoardGame.Model.Map;
using CohBoardGame.Model.State;
using CohBoardGame.Model.Units;

namespace CohBoardGame.Model.Rules;

/// <summary>
/// Free board edits for copying the physical table: placing units without paying and moving them without CP. Only
/// what can never be on the board is refused (water, a vehicle in a building or on a tank trap, two units on a hex).
/// </summary>
public static class Sandbox
{
    /// <summary>Vehicles start facing the enemy side: Team 1 spawns on the left, Team 2 on the right.</summary>
    public static HexDirection? StartFacing(TeamId team, UnitProfile profile) =>
        profile.Type.HasPermanentFacing() ? (team == MapLibrary.Team1 ? HexDirection.East : HexDirection.West) : null;

    /// <summary>Why a unit of this type cannot stand on the hex at all, or null if it can.</summary>
    public static string? PlacementProblem(GameState state, HexCoord hex, UnitType type)
    {
        if (!state.Map.TryGetTile(hex, out var tile))
            return "That hex is not on the map.";
        if (tile.Terrain == Terrain.Water)
            return "Nothing can stand in water.";
        if (state.StructureAt(hex) != StructureKind.None && !type.CanEnterStructures())
            return "Only infantry can be in buildings.";
        if (type.BlockedByTankTraps() && state.HasTankTrap(hex))
            return "Vehicles cannot stand on a tank trap.";
        return null;
    }

    /// <summary>The player's transport on the hex, if it has room for a passenger.</summary>
    public static Unit? OwnEmptyTransport(GameState state, HexCoord hex, PlayerId owner) =>
        state.HolderAt(hex) is { } holder && holder.Owner == owner
            && holder.Stats.Has(UnitTraits.Transport) && state.PassengerOf(holder.Id) is null ? holder : null;

    /// <summary>
    /// Puts a new unit on the board for free. Infantry placed on an own empty transport start inside it.
    /// </summary>
    public static Unit Place(Game game, TeamId team, UnitProfile profile, HexCoord hex, HexDirection? facing = null)
    {
        var state = game.State;
        var player = game.Setup[team].Player;
        if (PlacementProblem(state, hex, profile.Type) is { } problem)
            throw new InvalidOperationException(problem);
        if (profile.Type == UnitType.Infantry && OwnEmptyTransport(state, hex, player) is { } transport)
            return state.AddPassenger(profile, player, team, transport.Id);
        if (state.UnitsOn(hex).Any())
            throw new InvalidOperationException("Only one unit per hex (infantry may spawn into an empty own transport).");
        return state.AddUnit(profile, player, team, hex, facing ?? StartFacing(team, profile));
    }

    /// <summary>
    /// Moves a unit anywhere it can stand, without CP or movement rules. Infantry moved onto an own empty transport
    /// get in (packing up first: no setting up inside a vehicle). An Assault in progress is dropped.
    /// </summary>
    public static Unit Reposition(GameState state, UnitId id, HexCoord hex)
    {
        var unit = state[id];
        if (state.LocationOf(unit) == hex && unit.CarriedBy is null)
            throw new InvalidOperationException($"The {unit.Profile.Name} is already there.");

        Unit moved;
        if (unit.Type == UnitType.Infantry && OwnEmptyTransport(state, hex, unit.Owner) is { } transport)
        {
            var packed = unit.RequiresSetUp ? unit.With(UnitStatus.NoFire, true) : unit;
            moved = packed.With(UnitStatus.Assaulting, false) with { Hex = null, CarriedBy = transport.Id };
        }
        else
        {
            if (state.UnitsOn(hex).Any(u => u.Id != id))
                throw new InvalidOperationException("Only one unit per hex.");
            if (PlacementProblem(state, hex, unit.Type) is { } problem)
                throw new InvalidOperationException(problem);
            moved = unit.With(UnitStatus.Assaulting, false) with { Hex = hex, CarriedBy = null };
        }
        state.Put(moved);
        return moved;
    }
}
