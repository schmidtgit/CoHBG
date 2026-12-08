using CohBoardGame.Model.Hexes;
using CohBoardGame.Model.State;
using CohBoardGame.Model.Units;

namespace CohBoardGame.Model.Rules;

/// <summary>Neutralizing and capturing control points (rulebook 5.0.1 step 2 and 7.1).</summary>
public static class Flags
{
    /// <summary>Any unit except Pinned or Retreating Infantry neutralizes an enemy flag it stands on (SUP-1).</summary>
    public static bool CanNeutralize(Unit unit) =>
        !(unit.Type == UnitType.Infantry && (unit.Has(UnitStatus.Pinned) || unit.Has(UnitStatus.Retreating)));

    /// <summary>
    /// Infantry (not Pinned or Retreating; passengers never), Emplacements built before this round, and vehicles with
    /// Capture take a flag they stand on.
    /// </summary>
    public static bool CanCapture(Unit unit, int round) => unit.Type switch
    {
        UnitType.Infantry => unit.Hex is not null && CanNeutralize(unit),
        UnitType.Emplacement => unit.SpawnedInRound < round,
        _ => unit.Stats.Has(UnitTraits.Capture) || IsInCaptureMode(unit),
    };

    /// <summary>A vehicle that toggles between firing and capturing (e.g. T-70), currently set to capture (No Fire).</summary>
    public static bool IsInCaptureMode(Unit unit) => unit.Stats.Has(UnitTraits.FireCaptureToggle) && unit.Has(UnitStatus.NoFire);

    /// <summary>
    /// Switches a fire/capture vehicle between firing and capturing for 1 action (it cannot fire while capturing).
    /// </summary>
    public static Unit ToggleCaptureMode(GameState state, UnitId id)
    {
        var unit = state[id];
        if (!unit.Stats.Has(UnitTraits.FireCaptureToggle))
            throw new InvalidOperationException($"The {unit.Profile.Name} cannot switch to capturing.");
        if (unit.Has(UnitStatus.Retreating) || unit.Has(UnitStatus.Assaulting))
            throw new InvalidOperationException($"The {unit.Profile.Name} cannot switch now.");
        var toggled = CommandPoints.Spend(unit, 1).With(UnitStatus.NoFire, !unit.Has(UnitStatus.NoFire));
        state.Put(toggled);
        return toggled;
    }

    /// <summary>
    /// Damage Phase step 2: units on an enemy flag remove it, unless the hex is being assaulted. Returns the hexes
    /// that became neutral.
    /// </summary>
    public static IReadOnlyList<HexCoord> Neutralize(GameState state)
    {
        var neutralized = new List<HexCoord>();
        foreach (var hex in state.Map.ControlPoints.Select(t => t.Coord))
        {
            if (state.FlagAt(hex) is not { } owner || state.AssaulterAt(hex) is not null || state.HolderAt(hex) is not { } holder)
                continue;
            if (holder.Team != owner && CanNeutralize(holder))
            {
                state.UpdateHex(hex, h => h with { Controller = null });
                neutralized.Add(hex);
            }
        }
        return neutralized;
    }

    /// <summary>
    /// Supply Phase step 1: neutralize again (Assaults are over by now), then each capturing unit takes the flag it
    /// stands on. Returns the flags that changed hands, with their new owner.
    /// </summary>
    public static IReadOnlyList<(HexCoord Hex, TeamId? Owner)> Capture(GameState state, int round)
    {
        var changed = new List<(HexCoord, TeamId?)>();
        foreach (var hex in state.Map.ControlPoints.Select(t => t.Coord))
        {
            if (state.HolderAt(hex) is not { } holder || state.AssaulterAt(hex) is not null)
                continue;
            var owner = state.FlagAt(hex);
            TeamId? next = CanCapture(holder, round) ? holder.Team
                : owner is { } o && o != holder.Team && CanNeutralize(holder) ? null
                : owner;
            if (next != owner)
            {
                state.UpdateHex(hex, h => h with { Controller = next });
                changed.Add((hex, next));
            }
        }
        return changed;
    }

    /// <summary>Victory flags a team holds (for the +3 VP at the end of the game).</summary>
    public static int VictoryFlagsHeldBy(GameState state, TeamId team) =>
        state.Map.ControlPoints.Count(t => state.FlagAt(t.Coord) == team && t.ControlPoint!.Income.Victory > 0);
}
