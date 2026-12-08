using System.Collections.Immutable;
using CohBoardGame.Model.Content;

namespace CohBoardGame.Model.State;

/// <summary>
/// A player's commander card on the table: which commander they picked, how many tiers are unlocked, and the free
/// units of unlocked tiers still to be placed. See <see cref="Rules.CommanderRules"/>.
/// </summary>
public sealed record CommanderState(Commander Commander)
{
    /// <summary>Tiers unlocked so far (0 to 4), always the leftmost ones.</summary>
    public int Unlocked { get; init; }

    /// <summary>Tiers whose free unit has not been placed yet.</summary>
    public ImmutableArray<int> FreeUnits { get; init; } = [];

    public bool Has(int tier) => Unlocked >= tier;

    /// <summary>Every tier is unlocked: 2 XP may be traded for 1 Manpower, Fuel or Munitions (CMD-2).</summary>
    public bool IsComplete => Unlocked >= Commander.Tiers.Length;

    /// <summary>The next tier to unlock, or null when all are.</summary>
    public CommanderTier? Next => IsComplete ? null : Commander.Tier(Unlocked + 1);

    public bool Is(Commander commander) => Commander == commander;
}
