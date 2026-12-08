namespace CohBoardGame.Model.Units;

/// <summary>
/// What a universal commander changes on one unit (see <see cref="Rules.CommanderRules"/> and docs/RULES.md CMD-5 to
/// CMD-13).
/// </summary>
[Flags]
public enum CommanderBonus : byte
{
    None = 0,

    /// <summary>Infantry Doctrine tier 1: Infantry may spend 4 CP a round instead of 3 (the team's CP stay the same).</summary>
    FourCp = 1 << 0,

    /// <summary>Infantry Doctrine tier 3: +1 Defense die whenever the unit benefits from cover.</summary>
    CoverDefense = 1 << 1,

    /// <summary>
    /// Elite Vehicle Doctrine tier 1: the vehicle lost all Speed Dice and gained a Defense die; it never gains Speed
    /// Dice again (upgrades included).
    /// </summary>
    EliteArmor = 1 << 2,
}
