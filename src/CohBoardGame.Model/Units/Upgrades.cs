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

    /// <summary>CP a round above the usual 3 (commanders: "may spend 4 CP per round").</summary>
    public int AddCp { get; init; }

    public int AddWrenches { get; init; }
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
        ExtraCp = stats.ExtraCp + AddCp,
        Wrenches = stats.Wrenches + AddWrenches,
        Traits = (stats.Traits | AddTraits) & ~RemoveTraits,
    };

    /// <summary>This effect and then <paramref name="more"/>, as one (a commander making an upgrade give more).</summary>
    public UpgradeEffect Plus(UpgradeEffect more) => this with
    {
        Name = $"{Name}, {more.Name}",
        AddAttacks = AddAttacks.AddRange(more.AddAttacks),
        AddHealth = AddHealth + more.AddHealth,
        AddSight = AddSight + more.AddSight,
        AddRange = AddRange + more.AddRange,
        AddDefenseDice = AddDefenseDice + more.AddDefenseDice,
        AddSpeedDice = AddSpeedDice + more.AddSpeedDice,
        AddSlow = AddSlow + more.AddSlow,
        SetMinRange = more.SetMinRange ?? SetMinRange,
        AddCp = AddCp + more.AddCp,
        AddWrenches = AddWrenches + more.AddWrenches,
        AddTraits = AddTraits | more.AddTraits,
        RemoveTraits = RemoveTraits | more.RemoveTraits,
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

    /// <summary>
    /// A commander's extra upgrade that cannot be bought together with this slot of the unit (and the other way round),
    /// e.g. Recon Tractor and the half-track's mortar.
    /// </summary>
    public int? Excludes { get; init; }

    /// <summary>
    /// Options a commander gave the unit for free while the slot's other options stay on sale ("may still purchase their
    /// Speed die upgrade"): they cannot be bought. The options keep their places, so a bought option's index never shifts.
    /// </summary>
    public ImmutableArray<int> Given { get; init; } = [];

    public override string ToString() => $"{Kind} {Cost}: {string.Join(" or ", Options)}";
}

/// <summary>
/// A bought upgrade: which slot of the unit's <see cref="Unit.Upgrades"/>, and which option; <see cref="Effect"/> is what
/// it gave (with any commander change), when bought through <see cref="UnitUpgrades.Purchase"/>.
/// </summary>
public readonly record struct PurchasedUpgrade(int Slot, int Option)
{
    public UpgradeEffect? Effect { get; init; }

    /// <summary>Which slot and option: <see cref="Effect"/> follows from them (it only records a commander's change).</summary>
    public bool Equals(PurchasedUpgrade other) => Slot == other.Slot && Option == other.Option;

    public override int GetHashCode() => HashCode.Combine(Slot, Option);

    private bool PrintMembers(System.Text.StringBuilder builder)
    {
        builder.Append($"Slot = {Slot}, Option = {Option}");
        return true;
    }
}

public static class UnitUpgrades
{
    /// <summary>
    /// The stats the Building Board gives this unit: its profile with the upgrades it bought (and an Elite Vehicle
    /// conversion: no Speed Dice, +1 Defense die).
    /// </summary>
    public static UnitStats BoardStats(this Unit unit)
    {
        var stats = unit.PurchasedUpgrades.Aggregate(unit.Profile.BaseStats,
            (stats, bought) => (bought.Effect ?? unit.Upgrades[bought.Slot].Options[bought.Option]).ApplyTo(stats));
        stats = unit.CommanderStats.Aggregate(stats, (s, effect) => effect.ApplyTo(s));
        if (unit.RoundBonus is { } bonus)
            stats = bonus.ApplyTo(stats);
        return unit.Has(CommanderBonus.EliteArmor) ? Elite(stats) : stats;
    }

    /// <summary>Elite Vehicle Doctrine tier 1: all Speed Dice lost, one Defense die gained.</summary>
    public static UnitStats Elite(UnitStats stats) => stats with { SpeedDice = 0, DefenseDice = stats.DefenseDice + 1 };

    /// <summary>True when the unit's stats were changed by hand (e.g. for a commander ability the model lacks).</summary>
    public static bool IsAdjusted(this Unit unit) => !unit.Stats.SameAs(unit.BoardStats());

    public static bool HasPurchased(this Unit unit, int slot) => unit.PurchasedUpgrades.Any(p => p.Slot == slot);

    /// <summary>Why the unit cannot buy this upgrade slot now (bought already, or excluded by one it has), or null.</summary>
    public static string? WhyCannotPurchase(this Unit unit, int slot)
    {
        if (slot < 0 || slot >= unit.Upgrades.Length)
            return $"{unit.Profile.Name} has no upgrade {slot + 1}.";
        if (unit.HasPurchased(slot))
            return $"The {unit.Profile.Name} already has {unit.Upgrades[slot]}.";
        if (unit.Upgrades[slot].Excludes is { } other && unit.HasPurchased(other))
            return $"The {unit.Profile.Name} cannot have {unit.Upgrades[slot]} with {unit.Upgrades[other]}.";
        for (var s = 0; s < unit.Upgrades.Length; s++)
        {
            if (unit.Upgrades[s].Excludes == slot && unit.HasPurchased(s))
                return $"The {unit.Profile.Name} cannot have {unit.Upgrades[slot]} with {unit.Upgrades[s]}.";
        }
        return null;
    }

    /// <summary>
    /// The unit with an upgrade bought: its stats gain the option's effect and extra health is added to its
    /// current health too. Each upgrade can be bought once. Paying for it is up to the caller.
    /// </summary>
    public static Unit Purchase(this Unit unit, int slot, int option = 0)
    {
        if (slot < 0 || slot >= unit.Upgrades.Length)
            throw new ArgumentOutOfRangeException(nameof(slot), $"{unit.Profile.Name} has no upgrade {slot}.");
        var upgrade = unit.Upgrades[slot];
        if (option < 0 || option >= upgrade.Options.Length)
            throw new ArgumentOutOfRangeException(nameof(option), $"{upgrade} has no option {option}.");
        if (unit.WhyCannotPurchase(slot) is { } why)
            throw new InvalidOperationException(why);
        if (upgrade.Given.Contains(option))
            throw new InvalidOperationException($"The {unit.Profile.Name} already has {upgrade.Options[option]} from its commander.");
        return unit.Gain(slot, option, upgrade.Options[option]);
    }

    /// <summary>The unit with a slot's option bought (or given for free by a commander), its effect applied.</summary>
    internal static Unit Gain(this Unit unit, int slot, int option, UpgradeEffect effect)
    {
        var stats = effect.ApplyTo(unit.Stats);
        var upgraded = unit with
        {
            // An Elite Vehicle never gains Speed Dice again.
            Stats = unit.Has(CommanderBonus.EliteArmor) ? stats with { SpeedDice = 0 } : stats,
            Health = Math.Max(0, unit.Health + effect.AddHealth),
            PurchasedUpgrades = unit.PurchasedUpgrades.Add(new PurchasedUpgrade(slot, option) { Effect = effect }),
        };
        // A unit that now has to set up (e.g. a half-track becoming a mortar) starts packed up.
        return upgraded.RequiresSetUp && !unit.RequiresSetUp ? upgraded.With(UnitStatus.NoFire, true) : upgraded;
    }
}
