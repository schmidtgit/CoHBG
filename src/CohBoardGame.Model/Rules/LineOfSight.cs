using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using CohBoardGame.Model.Hexes;
using CohBoardGame.Model.Map;
using CohBoardGame.Model.State;

namespace CohBoardGame.Model.Rules;

/// <summary>Sight lines through buildings, and cover lines (rulebook 5.6.1, 5.6.2).</summary>
public static class LineOfSight
{
    /// <summary>
    /// Building lines (dark grey, or purple for destroyed) the centre-to-centre line crosses: one each
    /// time it goes into a building and one each time it comes out.
    /// <list type="bullet">
    /// <item>Touching a building, at a corner or along its outer edge, crosses nothing.</item>
    /// <item>Hexes of one multi-hex building have no lines between them, so running along such an inner
    /// edge is inside the building.</item>
    /// <item>The first line of the attacker's own building is ignored when firing out of it.</item>
    /// </list>
    /// </summary>
    public static int BuildingLinesCrossed(GameState state, HexCoord from, HexCoord to)
    {
        // With no building destroyed the answer depends only on the printed map: remember it.
        if (state.HasDestroyedStructures)
            return Count(state, from, to);
        var cache = Cache.GetValue(state.Map, _ => new ConcurrentDictionary<(HexCoord, HexCoord), int>());
        return cache.TryGetValue((from, to), out var lines) ? lines : cache[(from, to)] = Count(state, from, to);
    }

    private static readonly ConditionalWeakTable<GameMap, ConcurrentDictionary<(HexCoord, HexCoord), int>> Cache = new();

    private static int Count(GameState state, HexCoord from, HexCoord to)
    {
        var sections = HexGeometry.Trace(from, to);
        var own = BuildingAt(state, from);
        var ignoredOwnLine = false;
        var lines = 0;

        for (var k = 1; k < sections.Count; k++)
        {
            var leaving = BuildingOf(state, sections[k - 1]);
            var entering = BuildingOf(state, sections[k]);
            if (leaving == entering)
                continue;

            if (leaving is not null)
            {
                if (!ignoredOwnLine && leaving == own)
                    ignoredOwnLine = true;
                else
                    lines++;
            }
            if (entering is not null)
                lines++;
        }
        return lines;
    }

    /// <summary>
    /// Buildings and Destroyed Buildings block sight and (non-indirect) attacks once the line crosses two
    /// building lines: units can see into a building, but not past it.
    /// </summary>
    public static bool IsBlockedByBuildings(GameState state, HexCoord from, HexCoord to) =>
        BuildingLinesCrossed(state, from, to) >= 2;

    /// <summary>
    /// The best cover line on <paramref name="target"/>'s sides that the attack line from
    /// <paramref name="attacker"/> touches (barely touching counts): printed light/heavy cover or sandbags.
    /// None for an attack from the same hex (Assault). Only Infantry benefit, and HE Splash ignores it.
    /// </summary>
    public static CoverLevel LineCover(GameState state, HexCoord target, HexCoord attacker)
    {
        var best = CoverLevel.None;
        foreach (var side in HexGeometry.SidesFacing(target, attacker).Directions())
        {
            var cover = state.CoverOn(target, side);
            if (cover > best)
                best = cover;
        }
        return best;
    }

    /// <summary>
    /// The building a section of the line is inside. Along an edge it is inside only when both sides
    /// belong to the same building; otherwise it is merely touching the outside.
    /// </summary>
    private static BuildingRef? BuildingOf(GameState state, LineSection section)
    {
        var building = BuildingAt(state, section.Hex);
        if (section.OtherHex is not { } other)
            return building;
        return building is not null && building == BuildingAt(state, other) ? building : null;
    }

    /// <summary>
    /// Static Defense Dice Infantry on <paramref name="target"/> get from its building (5.6.1): 3 in a building,
    /// 1 in a destroyed one. None against an attacker inside the same building, including from another hex of a
    /// multi-hex building (whose hexes otherwise keep separate health) and from the same hex (Assault).
    /// </summary>
    public static int BuildingCoverDice(GameState state, HexCoord target, HexCoord attacker)
    {
        if (state.BuildingAt(target) is not { } building)
            return 0;
        if (BuildingAt(state, attacker) == building)
            return 0;
        return state.StructureAt(target).CoverDice();
    }

    private static BuildingRef? BuildingAt(GameState state, HexCoord hex) =>
        state.Map.Contains(hex) ? state.BuildingAt(hex) : null;
}
