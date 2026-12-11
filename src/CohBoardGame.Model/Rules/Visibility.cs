using CohBoardGame.Model.Hexes;
using CohBoardGame.Model.State;
using CohBoardGame.Model.Units;

namespace CohBoardGame.Model.Rules;

/// <summary>Sight (rulebook 5.1): what units see, and what a team sees through its spotters.</summary>
public static class Visibility
{
    /// <summary>
    /// Hexes the unit sees from where it is (a passenger from its transport's hex): within its Sight range and
    /// not past a building. Retreating units do not spot. Smoke (<see cref="Smoke"/>): a unit in a smoked hex spots
    /// nothing, a smoked hex is never spotted (an adjacent unit may still attack into it), and a sight line touching a
    /// smoked hex on its way is blocked.
    /// </summary>
    public static IEnumerable<HexCoord> SeenBy(GameState state, Unit unit)
    {
        if (unit.Has(UnitStatus.Retreating))
            yield break;
        var from = state.LocationOf(unit);
        if (state.IsSmoked(from))
            yield break;
        foreach (var hex in from.Within(unit.Stats.Sight))
        {
            if (state.Map.Contains(hex) && !LineOfSight.IsBlockedByBuildings(state, from, hex)
                && !state.IsSmoked(hex) && !Smoke.InTheWay(state, from, hex))
                yield return hex;
        }
    }

    /// <summary>
    /// Every hex any unit of the team sees, and what its commander's recon (EYE die) shows this round (not smoked hexes).
    /// Allies spot for each other, so this is what the team can target.
    /// </summary>
    public static IReadOnlySet<HexCoord> SeenByTeam(GameState state, TeamId team)
    {
        var seen = state.Units.Where(u => u.Team == team).SelectMany(u => SeenBy(state, u)).ToHashSet();
        foreach (var (by, hex) in state.Recon)
        {
            if (by == team)
                seen.UnionWith(hex.Within(1).Where(h => state.Map.Contains(h) && !state.IsSmoked(h)));
        }
        return seen;
    }
}
