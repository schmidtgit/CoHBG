using CohBoardGame.Model.Hexes;
using CohBoardGame.Model.Map;
using CohBoardGame.Model.State;
using CohBoardGame.Model.Units;

namespace CohBoardGame.Model.Rules;

/// <summary>
/// Setting up and packing up (rulebook 4.1.2): Weapon Teams and damage-dealing Emplacements fire only when set
/// up, facing a direction that fixes their Firing Arc. Each costs 1 CP; turning the arc means packing up and
/// setting up again (2 CP). Weapon Teams move only when packed up.
/// </summary>
public static class WeaponTeams
{
    /// <summary>Can it set up where it is now (ignoring CP)? Never inside a transport; not in a building for some teams.</summary>
    public static bool CanSetUpAt(GameState state, Unit unit, HexCoord hex) =>
        unit.RequiresSetUp
        && state.Map.Contains(hex)
        && !(unit.Stats.Has(UnitTraits.CannotSetUpInBuildings) && state.StructureAt(hex) != StructureKind.None);

    public static bool CanSetUp(GameState state, Unit unit) =>
        unit.Hex is { } hex && !unit.IsSetUp && !unit.Has(UnitStatus.Retreating)
        && CommandPoints.Available(unit) >= 1 && CanSetUpAt(state, unit, hex);

    public static bool CanPackUp(Unit unit) => unit.IsSetUp && CommandPoints.Available(unit) >= 1;

    public static Unit SetUp(GameState state, Unit unit, HexDirection facing)
    {
        if (!CanSetUp(state, unit))
            throw new InvalidOperationException($"{unit.Id} cannot set up now.");
        var setUp = CommandPoints.Spend(unit, 1).With(UnitStatus.NoFire, false) with { Facing = facing };
        state.Put(setUp);
        return setUp;
    }

    public static Unit PackUp(GameState state, Unit unit)
    {
        if (!CanPackUp(unit))
            throw new InvalidOperationException($"{unit.Id} cannot pack up now.");
        var packed = CommandPoints.Spend(unit, 1).With(UnitStatus.NoFire, true);
        state.Put(packed);
        return packed;
    }
}
