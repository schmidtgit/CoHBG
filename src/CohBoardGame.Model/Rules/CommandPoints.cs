using CohBoardGame.Model.Units;

namespace CohBoardGame.Model.Rules;

/// <summary>
/// Spending a unit's actions (rulebook 4.1, 4.1.5): at most its CP limit per round, and each Speed Die is one
/// free action that must be used before any CP and does not count towards that limit.
/// </summary>
public static class CommandPoints
{
    /// <summary>Speed Dice left this round: printed ones plus any a commander ability gave for this round.</summary>
    public static int SpeedDiceLeft(Unit unit) => Math.Max(0, unit.Stats.SpeedDice + unit.GrantedSpeedDice - unit.SpeedDiceUsed);

    /// <summary>
    /// CP the unit may spend in a round before a spawn Slow: 3 (more under a commander that raises it, e.g. 4 for
    /// Infantry under the Infantry Doctrine, CMD-6), one less per Slow icon.
    /// </summary>
    public static int RoundLimit(Unit unit) => unit.Stats.CpLimit;

    /// <summary>CP the unit may spend this round: its limit, one less while Slowed (two while Double Slowed).</summary>
    public static int Limit(Unit unit) =>
        Math.Max(0, RoundLimit(unit) - (unit.Has(UnitStatus.Slowed) ? 1 : 0) - (unit.Has(UnitStatus.DoubleSlowed) ? 2 : 0));

    /// <summary>Actions the unit can still take this round: CP left plus unused Speed Dice (none once it went prone).</summary>
    public static int Available(Unit unit) =>
        unit.Has(UnitStatus.Prone) ? 0 : Math.Max(0, Limit(unit) - unit.CpSpent) + SpeedDiceLeft(unit);

    /// <summary>The unit after taking <paramref name="actions"/> actions: Speed Dice first, then CP.</summary>
    public static Unit Spend(Unit unit, int actions)
    {
        if (actions > Available(unit))
            throw new InvalidOperationException($"{unit.Id} has only {Available(unit)} actions left, needs {actions}.");
        var speed = Math.Min(actions, SpeedDiceLeft(unit));
        return unit with { SpeedDiceUsed = unit.SpeedDiceUsed + speed, CpSpent = unit.CpSpent + actions - speed };
    }

    /// <summary>The unit at the start of a new round: all CP and Speed Dice back (Speed Dice given for a round are gone).</summary>
    public static Unit Refresh(Unit unit) =>
        unit with { CpSpent = 0, SpeedDiceUsed = 0, ConstructionsThisRound = 0, GrantedSpeedDice = 0, ExpiringSpeedDice = 0, SpeedGrants = SpeedGrant.None };

    /// <summary>
    /// The unit at the end of its team's Maneuver turn: Speed Dice a group move gave it are gone, used or not (owner); its
    /// other Speed Dice used so far stay used (the expiring ones count as used first).
    /// </summary>
    public static Unit EndTurn(Unit unit)
    {
        if (unit.ExpiringSpeedDice == 0)
            return unit;
        var used = Math.Min(unit.ExpiringSpeedDice, unit.SpeedDiceUsed);
        return unit with
        {
            GrantedSpeedDice = Math.Max(0, unit.GrantedSpeedDice - unit.ExpiringSpeedDice),
            SpeedDiceUsed = unit.SpeedDiceUsed - used,
            ExpiringSpeedDice = 0,
        };
    }
}
