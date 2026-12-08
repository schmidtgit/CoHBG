using CohBoardGame.Model.Units;

namespace CohBoardGame.Model.Rules;

/// <summary>
/// Spending a unit's actions (rulebook 4.1, 4.1.5): at most its CP limit per round, and each Speed Die is one
/// free action that must be used before any CP and does not count towards that limit.
/// </summary>
public static class CommandPoints
{
    public static int SpeedDiceLeft(Unit unit) => Math.Max(0, unit.Stats.SpeedDice - unit.SpeedDiceUsed);

    /// <summary>CP the unit may spend this round: its limit, one less while Slowed.</summary>
    public static int Limit(Unit unit) => Math.Max(0, unit.Stats.CpLimit - (unit.Has(UnitStatus.Slowed) ? 1 : 0));

    /// <summary>Actions the unit can still take this round: CP left plus unused Speed Dice.</summary>
    public static int Available(Unit unit) => Math.Max(0, Limit(unit) - unit.CpSpent) + SpeedDiceLeft(unit);

    /// <summary>The unit after taking <paramref name="actions"/> actions: Speed Dice first, then CP.</summary>
    public static Unit Spend(Unit unit, int actions)
    {
        if (actions > Available(unit))
            throw new InvalidOperationException($"{unit.Id} has only {Available(unit)} actions left, needs {actions}.");
        var speed = Math.Min(actions, SpeedDiceLeft(unit));
        return unit with { SpeedDiceUsed = unit.SpeedDiceUsed + speed, CpSpent = unit.CpSpent + actions - speed };
    }

    /// <summary>The unit at the start of a new round: all CP and Speed Dice back.</summary>
    public static Unit Refresh(Unit unit) => unit with { CpSpent = 0, SpeedDiceUsed = 0, ConstructionsThisRound = 0 };
}
