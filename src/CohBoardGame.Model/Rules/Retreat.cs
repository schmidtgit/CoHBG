using CohBoardGame.Model.Hexes;
using CohBoardGame.Model.Map;
using CohBoardGame.Model.State;
using CohBoardGame.Model.Units;

namespace CohBoardGame.Model.Rules;

/// <summary>Where a unit may be sent when it has to retreat (failed Assault, forced out of a vehicle).</summary>
public static class Retreat
{
    /// <summary>A retreat moves up to six hexes.</summary>
    public const int Distance = 6;

    /// <summary>
    /// Empty hexes the unit can stand on and reach within six legal steps from where it is (it may pass through
    /// units and the defenses that would stop it, but not water or red lines). The rules say "towards a Retreat
    /// Point"; the player picks which.
    /// </summary>
    public static IReadOnlySet<HexCoord> Destinations(GameState state, Unit unit)
    {
        var start = state.LocationOf(unit);
        var reached = new Dictionary<HexCoord, int> { [start] = 0 };
        var queue = new Queue<HexCoord>([start]);
        while (queue.Count > 0)
        {
            var hex = queue.Dequeue();
            if (reached[hex] == Distance)
                continue;
            foreach (var d in HexDirections.All)
            {
                var next = hex.Neighbor(d);
                if (!reached.ContainsKey(next) && Movement.CanRetreatThrough(state, unit.Type, hex, d))
                {
                    reached[next] = reached[hex] + 1;
                    queue.Enqueue(next);
                }
            }
        }
        return reached.Keys.Where(h => h != start && CanEndOn(state, h, unit.Type)).ToHashSet();
    }

    /// <summary>An empty hex the unit type may stand on (no water, no structure it can't enter, no defense that stops it).</summary>
    public static bool CanEndOn(GameState state, HexCoord hex, UnitType type) =>
        state.Map.Contains(hex)
        && state.Map[hex].Terrain != Terrain.Water
        && (state.StructureAt(hex) == StructureKind.None || type.CanEnterStructures())
        && !(type.BlockedByTankTraps() && state.HasTankTrap(hex))
        && !(type.BlockedByBarbedWire() && state.HasBarbedWire(hex))
        && !state.UnitsOn(hex).Any();
}
