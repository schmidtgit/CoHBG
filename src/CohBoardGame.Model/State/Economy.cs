using CohBoardGame.Model.Map;

namespace CohBoardGame.Model.State;

/// <summary>
/// A team's HQ board: stockpiles, experience and the Tier Buildings it has built. Stockpiles may go negative:
/// the tool warns but lets the table decide.
/// </summary>
public sealed record Economy
{
    /// <summary>Manpower, Fuel, Munitions and Victory Points on hand.</summary>
    public ResourceAmounts Stockpile { get; init; }

    /// <summary>XP, spent on XP upgrades (and commander tiers).</summary>
    public int Experience { get; init; }

    /// <summary>Highest Tier Building built (1 = only the Headquarters).</summary>
    public int Tier { get; init; } = 1;

    /// <summary>Starting Infantry still to place for free (three Tier 1 Infantry in the first round).</summary>
    public int FreeSpawns { get; init; }
}
