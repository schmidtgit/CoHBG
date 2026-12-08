using System.Collections.Immutable;

namespace CohBoardGame.Model.Units;

/// <summary>The two upgrade slots on a Building Board row (rulebook 7.4): paid in XP or in Munitions.</summary>
public enum UpgradeKind : byte
{
    Experience = 0,
    Munitions = 1,
}

/// <summary>What one upgrade option adds to a unit.</summary>
public sealed record UpgradeEffect
{
    public required string Name { get; init; }
    public ImmutableArray<AttackDie> AddAttacks { get; init; } = [];
    public int AddHealth { get; init; }
    public int AddSight { get; init; }
    public int AddRange { get; init; }
    public int AddDefenseDice { get; init; }
    public int AddSpeedDice { get; init; }

    /// <summary>-1 removes a Slow icon.</summary>
    public int AddSlow { get; init; }

    public int? SetMinRange { get; init; }
    public UnitTraits AddTraits { get; init; }

    /// <summary>Abilities lost, e.g. "Can no longer Transport".</summary>
    public UnitTraits RemoveTraits { get; init; }

    public UnitStats ApplyTo(UnitStats stats) => stats with
    {
        Attacks = stats.Attacks.AddRange(AddAttacks),
        MaxHealth = stats.MaxHealth + AddHealth,
        Sight = stats.Sight + AddSight,
        Range = stats.Range + AddRange,
        DefenseDice = stats.DefenseDice + AddDefenseDice,
        SpeedDice = stats.SpeedDice + AddSpeedDice,
        Slow = Math.Max(0, stats.Slow + AddSlow),
        MinRange = SetMinRange ?? stats.MinRange,
        Traits = (stats.Traits | AddTraits) & ~RemoveTraits,
    };

    public override string ToString() => Name;
}

/// <summary>
/// An upgrade a unit can buy once. Most have one effect; some offer a choice (an "OR" on the board, e.g.
/// Riflemen: +1 AP or +1 AI).
/// </summary>
public sealed record UnitUpgrade(UpgradeKind Kind, int Cost, ImmutableArray<UpgradeEffect> Options)
{
    public UnitUpgrade(UpgradeKind kind, int cost, params UpgradeEffect[] options) : this(kind, cost, ImmutableArray.Create(options))
    {
    }

    public override string ToString() => $"{Kind} {Cost}: {string.Join(" or ", Options)}";
}

/// <summary>A bought upgrade: which slot of the profile's <see cref="UnitProfile.Upgrades"/>, and which option.</summary>
public readonly record struct PurchasedUpgrade(int Slot, int Option);

public static class UnitUpgrades
{
    /// <summary>
    /// The stats the Building Board gives this unit: its profile with the upgrades it bought (and an Elite Vehicle
    /// conversion: no Speed Dice, +1 Defense die).
    /// </summary>
    public static UnitStats BoardStats(this Unit unit)
    {
        var stats = unit.PurchasedUpgrades.Aggregate(unit.Profile.BaseStats,
            (stats, bought) => unit.Profile.Upgrades[bought.Slot].Options[bought.Option].ApplyTo(stats));
        return unit.Has(CommanderBonus.EliteArmor) ? Elite(stats) : stats;
    }

    /// <summary>Elite Vehicle Doctrine tier 1: all Speed Dice lost, one Defense die gained.</summary>
    public static UnitStats Elite(UnitStats stats) => stats with { SpeedDice = 0, DefenseDice = stats.DefenseDice + 1 };

    /// <summary>True when the unit's stats were changed by hand (e.g. for a commander ability the model lacks).</summary>
    public static bool IsAdjusted(this Unit unit) => !unit.Stats.SameAs(unit.BoardStats());

    public static bool HasPurchased(this Unit unit, int slot) => unit.PurchasedUpgrades.Any(p => p.Slot == slot);

    /// <summary>
    /// The unit with an upgrade bought: its stats gain the option's effect and extra health is added to its
    /// current health too. Each upgrade can be bought once. Paying for it is up to the caller.
    /// </summary>
    public static Unit Purchase(this Unit unit, int slot, int option = 0)
    {
        if (slot < 0 || slot >= unit.Profile.Upgrades.Length)
            throw new ArgumentOutOfRangeException(nameof(slot), $"{unit.Profile.Name} has no upgrade {slot}.");
        var upgrade = unit.Profile.Upgrades[slot];
        if (option < 0 || option >= upgrade.Options.Length)
            throw new ArgumentOutOfRangeException(nameof(option), $"{upgrade} has no option {option}.");
        if (unit.HasPurchased(slot))
            throw new InvalidOperationException($"{unit.Id} already has {upgrade}.");

        var effect = upgrade.Options[option];
        var stats = effect.ApplyTo(unit.Stats);
        var upgraded = unit with
        {
            // An Elite Vehicle never gains Speed Dice again.
            Stats = unit.Has(CommanderBonus.EliteArmor) ? stats with { SpeedDice = 0 } : stats,
            Health = unit.Health + effect.AddHealth,
            PurchasedUpgrades = unit.PurchasedUpgrades.Add(new PurchasedUpgrade(slot, option)),
        };
        // A unit that now has to set up (e.g. a half-track becoming a mortar) starts packed up.
        return upgraded.RequiresSetUp && !unit.RequiresSetUp ? upgraded.With(UnitStatus.NoFire, true) : upgraded;
    }
}
