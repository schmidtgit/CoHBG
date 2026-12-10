using System.Collections.Immutable;
using CohBoardGame.Model.Content;
using CohBoardGame.Model.Units;

namespace CohBoardGame.Model.State;

/// <summary>
/// A free unit still to be placed: from the <see cref="Effect"/>-th effect (a <see cref="FreeUnit"/>) of a tier, or the
/// second squad of a pair (<see cref="Unit"/>).
/// </summary>
public sealed record FreeUnitDue(int Tier, int Effect, UnitProfile? Unit = null);

/// <summary>
/// A player's commander card on the table: which commander they picked, how many tiers are unlocked, the free units of
/// unlocked tiers still to be placed, and what its abilities did this round. See <see cref="Rules.CommanderRules"/>.
/// </summary>
public sealed record CommanderState(Commander Commander)
{
    /// <summary>Tiers unlocked so far (0 to 4), always the leftmost ones.</summary>
    public int Unlocked { get; init; }

    /// <summary>Free units still to place, in the order they came.</summary>
    public ImmutableArray<FreeUnitDue> DueUnits { get; init; } = [];

    /// <summary>The tier of each free unit still to place (a tier with two free units appears twice).</summary>
    public ImmutableArray<int> FreeUnits
    {
        get => [.. DueUnits.Select(d => d.Tier)];
        init => DueUnits = [.. value.Select(t => new FreeUnitDue(t, Commander.Tier(t).Effects.Select((e, i) => (e, i)).FirstOrDefault(x => x.e is FreeUnit).i))];
    }

    /// <summary>Tiers whose once-a-round ability (or spawn option) was used this round, once per use.</summary>
    public ImmutableArray<int> UsedThisRound { get; init; } = [];

    /// <summary>Team CP spent on abilities this round (they come out of its Maneuver turn's 3 CP).</summary>
    public int AbilityCp { get; init; }

    public bool Has(int tier) => Unlocked >= tier;

    /// <summary>Every tier is unlocked: 2 XP may be traded for 1 Manpower, Fuel or Munitions (CMD-2).</summary>
    public bool IsComplete => Unlocked >= Commander.Tiers.Length;

    /// <summary>The next tier to unlock, or null when all are.</summary>
    public CommanderTier? Next => IsComplete ? null : Commander.Tier(Unlocked + 1);

    public bool Is(Commander commander) => Commander == commander;

    /// <summary>The effects of the unlocked tiers, with their tier and position in it (left to right).</summary>
    public IEnumerable<(int Tier, int Index, T Effect)> Active<T>() where T : CommanderEffect
    {
        foreach (var tier in Commander.Tiers.Where(t => t.Number <= Unlocked))
        {
            for (var i = 0; i < tier.Effects.Length; i++)
            {
                if (tier.Effects[i] is T effect)
                    yield return (tier.Number, i, effect);
            }
        }
    }

    /// <summary>The commander state at the start of a new round (abilities used this round are back).</summary>
    public CommanderState NewRound() => this with { UsedThisRound = [], AbilityCp = 0 };
}

/// <summary>
/// The commander cards a team drew (CMD-1): it picks one of them. <see cref="Drawn"/>: dealt by the tool (a computer
/// player, a drawn game) rather than typed in from the physical deck. Hands are open: both players may look.
/// </summary>
public sealed record CommanderHand(ImmutableArray<Commander> Cards, bool Drawn)
{
    public bool Contains(Commander commander) => Cards.Contains(commander);
}
