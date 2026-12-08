using CohBoardGame.Model.Hexes;
using CohBoardGame.Model.Map;
using CohBoardGame.Model.State;
using CohBoardGame.Model.Units;

namespace CohBoardGame.Model.Rules;

/// <summary>
/// Buildings destroyed during play (rulebook 5.6.1). The model does not track building damage yet (BLD-5): the player
/// marks the hex destroyed, and the model applies what follows.
/// </summary>
public static class Buildings
{
    /// <summary>Whether the hex holds a building that is not destroyed yet (of any kind: the player decides what falls).</summary>
    public static bool IsIntact(GameState state, HexCoord hex) =>
        state.Map.Contains(hex) && state.StructureAt(hex) is not (StructureKind.None or StructureKind.DestroyedBuilding);

    /// <summary>
    /// Destroys one building hex: it becomes a single-hex Destroyed Building (BLD-3). The unit standing in it retreats one
    /// hex out of the building to <paramref name="retreatTo"/>, one of <see cref="Retreat.OutOfBuilding"/>, and is
    /// Retreating for the rest of the round (BLD-6). With nowhere to go it stays, for the player to sort out by hand, and
    /// then <paramref name="retreatTo"/> must be null. An assaulter on the hex is not standing in it: its Assault
    /// resolves as usual. Returns the unit that retreated, if any.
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
}
