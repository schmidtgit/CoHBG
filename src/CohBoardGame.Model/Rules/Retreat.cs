using CohBoardGame.Model.Hexes;
using CohBoardGame.Model.Map;
using CohBoardGame.Model.State;
using CohBoardGame.Model.Units;

namespace CohBoardGame.Model.Rules;

/// <summary>
/// Where a unit may go when it retreats (rulebook 4.2, owner's rulings). A full retreat (RET-2, a passenger forced out
/// of its vehicle) moves up to six hexes and ends at the first Retreat Point it reaches. A failed Assault (ASL-5) and a
/// destroyed building (BLD-6) push the unit back one hex. The rules say "towards a Retreat Point"; which hex is the
/// player's choice (P-2), so these are the hexes to choose from.
/// </summary>
public static class Retreat
{
    /// <summary>A full retreat moves up to six hexes.</summary>
    public const int Distance = 6;

    /// <summary>
    /// The team's Retreat Points (RET-1): every hex of its Spawn Area, and every non-building hex next to one of its
    /// units with the Retreat Point ability that is on the board and not retreating itself (<paramref name="except"/>,
    /// the unit that retreats, never counts).
    /// </summary>
    public static IReadOnlySet<HexCoord> Points(GameState state, TeamId team, UnitId? except = null)
    {
        var points = state.Map.SpawnArea(team).ToHashSet();
        foreach (var unit in state.Units)
        {
            if (unit.Team != team || unit.Id == except || unit.Hex is not { } at
                || !unit.Stats.Has(UnitTraits.RetreatPoint) || unit.Has(UnitStatus.Retreating))
                continue;
            foreach (var d in HexDirections.All)
            {
                var next = at.Neighbor(d);
                if (state.Map.Contains(next) && state.StructureAt(next) == StructureKind.None)
                    points.Add(next);
            }
        }
        return points;
    }

    /// <summary>
    /// Whether the unit may start a (full) retreat now: Infantry on the board, not assaulting, not dropped to the ground
    /// (a commander's Defensive Stance), and not already retreating this round (a retreat moves it once, up to six hexes).
    /// </summary>
    public static bool CanRetreat(Unit unit) =>
        unit.Type == UnitType.Infantry && unit.Hex is not null && !unit.Has(UnitStatus.Assaulting) && !unit.Has(UnitStatus.Retreating)
        && !unit.Has(UnitStatus.Prone);

    /// <summary>
    /// A full retreat (RET-2, owner): the empty hexes the unit can reach in up to six legal steps (it may pass through
    /// units and the defenses that would stop it, not water or red lines). The retreat ends at the first Retreat Point
    /// of its team it reaches where it can stop: it never moves on past one, so a hex beyond is a choice only by a way
    /// around it. Passing through a Retreat Point it cannot stop on (taken, or wire in the way) is fine.
    /// </summary>
    public static IReadOnlySet<HexCoord> Destinations(GameState state, Unit unit)
    {
        var points = Points(state, unit.Team, unit.Id);
        var destinations = new HashSet<HexCoord>();
        foreach (var (hex, steps) in Walk(state, unit, Distance, stopsAt: h => points.Contains(h) && CanEndOn(state, h, unit.Type)))
        {
            if (steps > 0 && CanEndOn(state, hex, unit.Type))
                destinations.Add(hex);
        }
        return destinations;
    }

    /// <summary>
    /// After a failed Assault (ASL-5, owner): the assaulter goes back one hex, to an empty neighbour of the assaulted hex
    /// (the player picks the one towards a Retreat Point). Only if every neighbour is taken or blocked, the nearest
    /// empty hexes it can retreat to.
    /// </summary>
    public static IReadOnlySet<HexCoord> AfterFailedAssault(GameState state, Unit unit) => Nearest(state, unit, _ => true);

    /// <summary>
    /// Out of a destroyed building (BLD-6, owner): the unit standing in it goes one hex, to an empty neighbour that is
    /// not part of the same building. Only if there is none, the nearest such hexes it can retreat to.
    /// </summary>
    public static IReadOnlySet<HexCoord> OutOfBuilding(GameState state, Unit unit)
    {
        var building = state.Map[state.LocationOf(unit)].BuildingId;
        return Nearest(state, unit, h => building is null || state.Map[h].BuildingId != building);
    }

    /// <summary>An empty hex the unit type may stand on (no water, no structure it can't enter, no defense that stops it).</summary>
    public static bool CanEndOn(GameState state, HexCoord hex, UnitType type) =>
        state.Map.Contains(hex)
        && state.Map[hex].Terrain != Terrain.Water
        && (state.StructureAt(hex) == StructureKind.None || type.CanEnterStructures())
        && !(type.BlockedByTankTraps() && state.HasTankTrap(hex))
        && !(type.BlockedByBarbedWire() && state.HasBarbedWire(hex))
        && !state.UnitsOn(hex).Any();

    /// <summary>
    /// Moves the unit to <paramref name="to"/> as a retreat: it gets out of any transport, stops assaulting, packs up if
    /// it was set up, and is Retreating for the rest of the round. Does not check where it goes.
    /// </summary>
    internal static Unit MoveTo(GameState state, Unit unit, HexCoord to)
    {
        var packed = unit.RequiresSetUp ? unit.With(UnitStatus.NoFire, true) : unit;
        var moved = packed.With(UnitStatus.Assaulting, false).With(UnitStatus.Retreating, true) with { Hex = to, CarriedBy = null };
        state.Put(moved);
        return moved;
    }

    /// <summary>The empty hexes nearest to the unit (fewest retreat steps, at most six) that <paramref name="accept"/> allows.</summary>
    private static IReadOnlySet<HexCoord> Nearest(GameState state, Unit unit, Func<HexCoord, bool> accept)
    {
        var nearest = new HashSet<HexCoord>();
        var best = int.MaxValue;
        foreach (var (hex, steps) in Walk(state, unit, Distance, stopsAt: _ => false))
        {
            if (steps > best)
                break;
            if (steps == 0 || !CanEndOn(state, hex, unit.Type) || !accept(hex))
                continue;
            best = steps;
            nearest.Add(hex);
        }
        return nearest;
    }

    /// <summary>
    /// Every hex the unit reaches in up to <paramref name="limit"/> retreat steps from where it is, with the fewest steps
    /// (its own hex at 0), nearest first. A hex where <paramref name="stopsAt"/> holds ends the way: nothing is reached
    /// through it.
    /// </summary>
    /// <remarks>
    /// A list, not an iterator: in the published (AOT-compiled) viewer, a <c>yield return</c> at the top of this
    /// <c>while</c> loop froze the page in the next garbage collection (dotnet/runtime#134743).
    /// </remarks>
    private static List<(HexCoord Hex, int Steps)> Walk(GameState state, Unit unit, int limit, Func<HexCoord, bool> stopsAt)
    {
        var start = state.LocationOf(unit);
        var reached = new Dictionary<HexCoord, int> { [start] = 0 };
        var queue = new Queue<HexCoord>([start]);
        var walked = new List<(HexCoord Hex, int Steps)>();
        while (queue.Count > 0)
        {
            var hex = queue.Dequeue();
            var steps = reached[hex];
            walked.Add((hex, steps));
            if (steps == limit || (steps > 0 && stopsAt(hex)))
                continue;
            foreach (var d in HexDirections.All)
            {
                var next = hex.Neighbor(d);
                if (!reached.ContainsKey(next) && Movement.CanRetreatThrough(state, unit.Type, hex, d))
                {
                    reached[next] = steps + 1;
                    queue.Enqueue(next);
                }
            }
        }
        return walked;
    }
}
