using System.Collections.Concurrent;
using CohBoardGame.Model.Hexes;
using CohBoardGame.Model.State;

namespace CohBoardGame.Model.Rules;

/// <summary>
/// Smoke (a commander ability, rulebook 5.1; SMK-1 to SMK-5): for the rest of the round a smoked hex blocks sight and
/// attacks. A unit in it cannot spot, attacks only adjacent units (its own hex too, for an Assault) and is attacked only by
/// adjacent units. Owner: a sight line is blocked by smoke on its way as by a building: when it passes through a smoked
/// hex, or runs along the edge between two smoked hexes; touching one at a corner or along its outer edge does not block.
/// Indirect fire goes over smoke (but still needs a target it may attack). An adjacent unit does not spot a smoked hex for
/// its allies.
/// </summary>
public static class Smoke
{
    /// <summary>
    /// Whether smoke stops a unit at <paramref name="from"/> seeing or attacking <paramref name="to"/>: one end is smoked
    /// and they are not adjacent, or (unless <paramref name="indirect"/>) smoke is in the way (<see cref="InTheWay"/>).
    /// </summary>
    public static bool Blocks(GameState state, HexCoord from, HexCoord to, bool indirect = false) =>
        state.HasSmoke && from.DistanceTo(to) > 1
        && (state.IsSmoked(from) || state.IsSmoked(to) || (!indirect && InTheWay(state, from, to)));

    /// <summary>Whether one end is smoked and they are not adjacent: then nothing, not even indirect fire, gets through.</summary>
    public static bool EndsInSmoke(GameState state, HexCoord from, HexCoord to) =>
        state.HasSmoke && from.DistanceTo(to) > 1 && (state.IsSmoked(from) || state.IsSmoked(to));

    /// <summary>
    /// Whether smoke between <paramref name="from"/> and <paramref name="to"/> blocks the line, as a building would: it
    /// passes through a smoked hex, or runs along the edge between two smoked hexes (inside the smoke). A line that only
    /// touches a smoked hex, at a corner or along its outer edge, is not blocked.
    /// </summary>
    public static bool InTheWay(GameState state, HexCoord from, HexCoord to) =>
        state.HasSmoke && from.DistanceTo(to) > 1
        && Between(from, to).Any(s => state.IsSmoked(s.Hex) && (s.OtherHex is not { } other || state.IsSmoked(other)));

    /// <summary>
    /// The sections of a sight line between its two ends: inside a hex, or along the edge of two (they depend only on the
    /// geometry: remembered).
    /// </summary>
    private static LineSection[] Between(HexCoord from, HexCoord to) =>
        Lines.GetOrAdd((from, to), key => [.. HexGeometry.Trace(key.From, key.To).Where(s => s.IsAlongEdge || (s.Hex != key.From && s.Hex != key.To))]);

    private static readonly ConcurrentDictionary<(HexCoord From, HexCoord To), LineSection[]> Lines = new();
}
