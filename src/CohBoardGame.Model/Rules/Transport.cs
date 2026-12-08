using CohBoardGame.Model.Hexes;
using CohBoardGame.Model.State;
using CohBoardGame.Model.Units;

namespace CohBoardGame.Model.Rules;

/// <summary>
/// Transports (rulebook 4.1.2, 4.1.5): a vehicle with the Transport ability carries one Infantry unit of its owner.
/// <list type="bullet">
/// <item>Entering is a move onto the transport's hex (1 CP); leaving is a move to an adjacent hex (1 CP).</item>
/// <item>CP spent on the transport moves both. Infantry may spawn inside a transport.</item>
/// <item>The passenger cannot be targeted, but fires out as if it were a separate unit on the same hex. Weapon
/// Teams cannot set up inside, so they cannot fire.</item>
/// <item>If the transport is destroyed, so is the passenger.</item>
/// </list>
/// </summary>
public static class Transport
{
    /// <summary>Can <paramref name="passenger"/> ride in <paramref name="transport"/> (ignoring where they are)?</summary>
    public static bool CanCarry(GameState state, Unit transport, Unit passenger) =>
        transport.Stats.Has(UnitTraits.Transport)
        && transport.Hex is not null
        && transport.Id != passenger.Id
        && passenger.Type == UnitType.Infantry
        && transport.Owner == passenger.Owner
        && (state.PassengerOf(transport.Id) is not { } current || current.Id == passenger.Id);

    /// <summary>The transport on <paramref name="hex"/> that <paramref name="unit"/> could get into, if any.</summary>
    public static Unit? EnterableAt(GameState state, Unit unit, HexCoord hex) =>
        state.HolderAt(hex) is { } holder && holder.Id != unit.CarriedBy && CanCarry(state, holder, unit) ? holder : null;

    /// <summary>Carried units cannot be targeted; their transport can.</summary>
    public static bool CanBeTargeted(Unit unit) => unit.Hex is not null;

    /// <summary>Destroys a unit and, if it is a transport, its passenger. Returns everything removed (each is worth VP).</summary>
    public static IReadOnlyList<Unit> Destroy(GameState state, UnitId id)
    {
        var destroyed = new List<Unit>();
        if (state.PassengerOf(id) is { } passenger)
        {
            state.Remove(passenger.Id);
            destroyed.Add(passenger);
        }
        destroyed.Insert(0, state[id]);
        state.Remove(id);
        return destroyed;
    }
}
