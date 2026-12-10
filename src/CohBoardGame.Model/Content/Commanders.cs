using System.Collections.Immutable;
using CohBoardGame.Model.Units;
using static CohBoardGame.Model.Content.BoardIcons;

namespace CohBoardGame.Model.Content;

/// <summary>The free unit a commander tier spawns when it is unlocked (placed by the player afterwards).</summary>
public enum FreeUnitKind : byte
{
    /// <summary>One Infantry unit of the player's choice (from a built Tier Building).</summary>
    Infantry,

    /// <summary>One Infantry unit with all its upgrades (an "OR" upgrade: the player picks the option).</summary>
    UpgradedInfantry,

    /// <summary>One vehicle of the player's choice from the Tier 1 or Tier 2 building.</summary>
    Vehicle,
}

/// <summary>One tier of a commander card: unlocked in order by spending XP, some only once a Tier Building is built.</summary>
/// <param name="Number">1 to 4, left to right on the card.</param>
/// <param name="Cost">XP to unlock it.</param>
/// <param name="Name">A short descriptive label (the card's own ability names are not known).</param>
/// <param name="Text">What it does, as the owner described it.</param>
public sealed record CommanderTier(int Number, string Name, int Cost, string Text)
{
    /// <summary>The Tier Building that must be built before this tier can be unlocked (1: none needed).</summary>
    public int RequiresBuilding { get; init; } = 1;

    /// <summary>The unit it spawns for free, if any.</summary>
    public FreeUnitKind? FreeUnit { get; init; }

    /// <summary>What about this tier is not confirmed by the owner yet (shown to the player), or empty.</summary>
    public string Unverified { get; init; } = "";

    public override string ToString() => $"Tier {Number}: {Name} ({Cost} XP)";
}

/// <summary>
/// A commander card: four tiers bought left to right with XP, and any units only it gives access to. A player picks one
/// commander and cannot switch (CMD-1). The universal commanders are open to every faction.
/// </summary>
public sealed record Commander(string Name, string Summary, ImmutableArray<CommanderTier> Tiers, ImmutableArray<UnitProfile> Units)
{
    /// <summary>The tier that gives access to <see cref="Units"/>.</summary>
    public int UnitsTier { get; init; } = 1;

    public CommanderTier Tier(int number) =>
        number >= 1 && number <= Tiers.Length ? Tiers[number - 1] : throw new ArgumentOutOfRangeException(nameof(number), $"{Name} has tiers 1 to {Tiers.Length}.");

    public override string ToString() => Name;
}

/// <summary>
/// The universal commanders (any faction), as the project owner described them (docs/RULES.md, CMD-5 to CMD-13).
/// Numbers the owner has not confirmed are marked <c>UNVERIFIED</c>.
/// </summary>
public static class Commanders
{
    public const string Faction = "Elite Vehicle Doctrine";

    /// <summary>
    /// Only available through the Elite Vehicle Doctrine (tier 3); one on the field at a time. UNVERIFIED: the strategy
    /// guide in the repo has no Command Panther, so its stats, cost and upgrades are the OKW Panther's.
    /// </summary>
    public static readonly UnitProfile CommandPanther = new()
    {
        Name = "Command Panther", ShortName = "CPan", Faction = Faction, Tier = 3, Type = UnitType.HeavyVehicle,
        Cost = Manpower(3, fuel: 5), MaxInPlay = 1,
        BaseStats = new UnitStats { MaxHealth = 5, Range = 3, Attacks = [AP, AP, AP, Fixed(AI)] },
        Upgrades = [Xp(1, Defense), Munitions(3, Sight)],
        Notes = "UNVERIFIED: stats, cost and upgrades copied from the OKW Panther. Tier 4 of the Elite Vehicle Doctrine: " +
                "pay 2 Munitions to move it and the infantry next to it one hex as if they had a Speed Die.",
    };

    /// <summary>Chris's Infantry Doctrine.</summary>
    public static readonly Commander InfantryDoctrine = new("Chris's Infantry Doctrine",
        "Mobile, dug-in infantry that pays for itself.",
    [
        new CommanderTier(1, "4 CP Infantry", 2,
            "All infantry may spend 4 CP (instead of 3) per Maneuver Phase. This does not add CP to the team's pool."),
        new CommanderTier(2, "No Fire Production", 1,
            "Toggle No Fire on an infantry unit (1 action) to raise the production of the resource point it holds by one.")
        {
            Unverified = "Cost 1 XP (the owner wrote \"1CP\"); the toggle costs 1 action like the T-70's; the unit must " +
                         "stand on a resource point its team holds, and Retreating units do not produce.",
        },
        new CommanderTier(3, "Cover Defense", 4,
            "All infantry get a Defense die whenever they benefit from cover (map cover, buildings, sandbags). " +
            "Spawns one infantry unit of your choice for free.")
        {
            FreeUnit = FreeUnitKind.Infantry,
            Unverified = "The free unit must come from a Tier Building you have built.",
        },
        new CommanderTier(4, "Paid Healing", 4,
            "Pay 2 Munitions to heal 1 Health of an infantry unit (Supply Phase). Spawns one infantry unit with all its " +
            "upgrades for free.")
        {
            FreeUnit = FreeUnitKind.UpgradedInfantry,
            Unverified = "Healing is a Supply Phase purchase, not for Retreating units; the free unit must come from a " +
                         "Tier Building you have built.",
        },
    ], []);

    /// <summary>Elite Vehicle Doctrine.</summary>
    public static readonly Commander EliteVehicleDoctrine = new("Elite Vehicle Doctrine",
        "Hardened vehicles and the Command Panther.",
    [
        new CommanderTier(1, "Speed for Defense", 2,
            "A free purchase (it takes a purchase turn in the Supply Phase): a vehicle loses all Speed Dice and gains one " +
            "Defense die. It may never gain Speed Dice again.")
        {
            Unverified = "Any vehicle may be converted, also one without Speed Dice.",
        },
        new CommanderTier(2, "Paid Repair", 4,
            "Spend 2 Munitions to repair 1 Health of a vehicle, in the Supply Phase. Spawns one vehicle of your choice " +
            "from the Tier 1 or Tier 2 building for free.")
        {
            RequiresBuilding = 2,
            FreeUnit = FreeUnitKind.Vehicle,
            Unverified = "Each repair is a purchase turn; the free vehicle counts towards the vehicle limits.",
        },
        new CommanderTier(3, "Command Panther", 5,
            "Access to the Command Panther, only available through this commander. Only one may be on the field at a time.")
        {
            RequiresBuilding = 3,
            Unverified = "Command Panther stats, cost and upgrades (copied from the OKW Panther).",
        },
        new CommanderTier(4, "Panther Advance", 1,
            "Pay 2 Munitions when activating the Command Panther to move it and all adjacent infantry one hex, as if they " +
            "had a Speed Die.")
        {
            Unverified = "Once per round; it gives the Panther and each adjacent own infantry unit a Speed Die for this " +
                         "round (no CP), even an Elite Vehicle.",
        },
    ], [CommandPanther])
    {
        UnitsTier = 3,
    };

    /// <summary>Commanders every faction may pick.</summary>
    public static readonly IReadOnlyList<Commander> Universal = [InfantryDoctrine, EliteVehicleDoctrine];

    /// <summary>
    /// The faction's core commanders (its own deck, CMD-1). None is modelled yet: they are played with the sandbox (CMD-3).
    /// </summary>
    public static IReadOnlyList<Commander> Core(Faction faction) => [];

    /// <summary>The commanders a faction may pick: the universal ones, and its core ones unless they are left out.</summary>
    public static IEnumerable<Commander> For(Faction faction, bool core) =>
        core ? Universal.Concat(Core(faction)) : Universal;

    /// <summary>Units that only commanders give access to.</summary>
    public static IEnumerable<UnitProfile> Units => Universal.SelectMany(c => c.Units);

    public static Commander? Named(string name) => Universal.FirstOrDefault(c => c.Name == name);
}
