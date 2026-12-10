using System.Collections.Immutable;
using CohBoardGame.Model.Map;
using CohBoardGame.Model.Units;
using static CohBoardGame.Model.Content.BoardIcons;

namespace CohBoardGame.Model.Content;

/// <summary>
/// One tier of a commander card: unlocked in order by spending XP, some only once a Tier Building is built. What it
/// does is a list of typed <see cref="Effects"/>; the card's own words are <see cref="Text"/>.
/// </summary>
/// <param name="Number">1 to 4, left to right on the card.</param>
/// <param name="Name">The name printed on the card (the universal commanders' are descriptive labels).</param>
/// <param name="Cost">XP to unlock it.</param>
/// <param name="Text">What the card says.</param>
public sealed record CommanderTier(int Number, string Name, int Cost, string Text)
{
    /// <summary>The Tier Building that must be built before this tier can be unlocked (1: none needed).</summary>
    public int RequiresBuilding { get; init; } = 1;

    /// <summary>What the tier does, in the engine's terms.</summary>
    public ImmutableArray<CommanderEffect> Effects { get; init; } = [];

    /// <summary>What about this tier is not confirmed by the owner yet (shown to the player), or empty.</summary>
    public string Unverified { get; init; } = "";

    /// <summary>Modelled when the engine enforces every effect; Table-only otherwise (CMD-3).</summary>
    public SupportLevel Support => Effects.Any(e => e.Support == SupportLevel.TableOnly) ? SupportLevel.TableOnly : SupportLevel.Modelled;

    /// <summary>The units this tier gives access to.</summary>
    public IEnumerable<UnitProfile> Units => Effects.OfType<UnitAccess>().SelectMany(a => a.Units);

    /// <summary>Its free units placed once, when it is unlocked (not the recurring ones).</summary>
    public IEnumerable<FreeUnit> FreeUnits => Effects.OfType<FreeUnit>().Where(f => !f.Recurring);

    /// <summary>The tier's paid ability, if it has one.</summary>
    public Ability? Ability => Effects.OfType<Ability>().FirstOrDefault();

    public override string ToString() => $"Tier {Number}: {Name} ({Cost} XP)";
}

/// <summary>
/// A commander card: four tiers bought left to right with XP. A player picks one commander and cannot switch (CMD-1).
/// <see cref="Faction"/> is null for the universal commanders, which are shuffled into every faction's deck.
/// </summary>
public sealed record Commander(string Name, string Summary, ImmutableArray<CommanderTier> Tiers)
{
    /// <summary>The faction whose deck it belongs to (<see cref="Content.Faction.Name"/>), or null for a universal one.</summary>
    public string? Faction { get; init; }

    /// <summary>The card image it was transcribed from (empty for the universal commanders).</summary>
    public string Source { get; init; } = "";

    /// <summary>Units only this commander gives access to (by <see cref="UnitAccess"/> tiers).</summary>
    public ImmutableArray<UnitProfile> Units => [.. Tiers.SelectMany(t => t.Units).Distinct()];

    /// <summary>The first tier that gives access to units (the Elite Vehicle Doctrine's Command Panther: 3).</summary>
    public int UnitsTier => Tiers.FirstOrDefault(t => t.Units.Any())?.Number ?? 1;

    /// <summary>Modelled when every tier is: computer players are only dealt these.</summary>
    public bool IsModelled => Tiers.All(t => t.Support == SupportLevel.Modelled);

    public CommanderTier Tier(int number) =>
        number >= 1 && number <= Tiers.Length ? Tiers[number - 1] : throw new ArgumentOutOfRangeException(nameof(number), $"{Name} has tiers 1 to {Tiers.Length}.");

    public override string ToString() => Name;
}

/// <summary>
/// Every commander the tool knows: the two universal ones (any faction; docs/RULES.md CMD-5 to CMD-13) and each
/// faction's core set (docs/commanders/*.md). Numbers the owner has not confirmed are marked <c>UNVERIFIED</c>.
/// </summary>
public static class Commanders
{
    public const string Faction = "Elite Vehicle Doctrine";

    /// <summary>
    /// Only available through the Elite Vehicle Doctrine (tier 3); one on the field at a time. UNVERIFIED: no card for it
    /// is in the repo, so its stats, cost and upgrades are the OKW Panther's.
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

    private static readonly AbilityCost TwoMunitions = new(Resources: new ResourceAmounts(Munitions: 2));

    /// <summary>Chris's Infantry Doctrine.</summary>
    public static readonly Commander InfantryDoctrine = new("Chris's Infantry Doctrine",
        "Mobile, dug-in infantry that pays for itself.",
    [
        new CommanderTier(1, "4 CP Infantry", 2,
            "All infantry may spend 4 CP (instead of 3) per Maneuver Phase. This does not add CP to the team's pool.")
        {
            Effects = [new StatChange(UnitFilter.Infantry, new UpgradeEffect { Name = "4 CP a round", AddCp = 1 })],
        },
        new CommanderTier(2, "No Fire Production", 1,
            "Toggle No Fire on an infantry unit (1 action) to raise the production of the resource point it holds by one.")
        {
            Effects = [new Production(UnitFilter.Infantry)],
            Unverified = "Cost 1 XP (the owner wrote \"1CP\"); the toggle costs 1 action like the T-70's; the unit must " +
                         "stand on a resource point its team holds, and Retreating units do not produce.",
        },
        new CommanderTier(3, "Cover Defense", 4,
            "All infantry get a Defense die whenever they benefit from cover (map cover, buildings, sandbags). " +
            "Spawns one infantry unit of your choice for free.")
        {
            Effects =
            [
                new SituationalDefense(UnitFilter.Infantry, DefenseSituation.InCover, 1) { StacksWithCover = true },
                new FreeUnit(UnitFilter.Infantry),
            ],
            Unverified = "The free unit must come from a Tier Building you have built.",
        },
        new CommanderTier(4, "Paid Healing", 4,
            "Pay 2 Munitions to heal 1 Health of an infantry unit (Supply Phase). Spawns one infantry unit with all its " +
            "upgrades for free.")
        {
            Effects =
            [
                new Ability(AbilityKind.Heal, AbilityTiming.Supply, TwoMunitions) { Units = UnitFilter.Infantry },
                new FreeUnit(UnitFilter.Infantry) { AllUpgrades = true },
            ],
            Unverified = "Healing is a Supply Phase purchase, not for Retreating units; the free unit must come from a " +
                         "Tier Building you have built.",
        },
    ]);

    /// <summary>Elite Vehicle Doctrine.</summary>
    public static readonly Commander EliteVehicleDoctrine = new("Elite Vehicle Doctrine",
        "Hardened vehicles and the Command Panther.",
    [
        new CommanderTier(1, "Speed for Defense", 2,
            "A free purchase (it takes a purchase turn in the Supply Phase): a vehicle loses all Speed Dice and gains one " +
            "Defense die. It may never gain Speed Dice again.")
        {
            Effects = [new Special(SpecialRule.EliteVehicle)],
            Unverified = "Any vehicle may be converted, also one without Speed Dice.",
        },
        new CommanderTier(2, "Paid Repair", 4,
            "Spend 2 Munitions to repair 1 Health of a vehicle, in the Supply Phase. Spawns one vehicle of your choice " +
            "from the Tier 1 or Tier 2 building for free.")
        {
            RequiresBuilding = 2,
            Effects =
            [
                new Ability(AbilityKind.Heal, AbilityTiming.Supply, TwoMunitions) { Units = UnitFilter.Vehicles },
                new FreeUnit(new UnitFilter("a vehicle from the Tier 1 or Tier 2 building") { Kind = UnitKind.Vehicle, MaxTier = 2 }),
            ],
            Unverified = "Each repair is a purchase turn; the free vehicle counts towards the vehicle limits.",
        },
        new CommanderTier(3, "Command Panther", 5,
            "Access to the Command Panther, only available through this commander. Only one may be on the field at a time.")
        {
            RequiresBuilding = 3,
            Effects = [new UnitAccess(CommandPanther)],
            Unverified = "Command Panther stats, cost and upgrades (copied from the OKW Panther).",
        },
        new CommanderTier(4, "Panther Advance", 1,
            "Pay 2 Munitions when activating the Command Panther to move it and all adjacent infantry one hex, as if they " +
            "had a Speed Die.")
        {
            Effects = [new Special(SpecialRule.PantherAdvance)],
            Unverified = "Once per round; it gives the Panther and each adjacent own infantry unit a Speed Die for this " +
                         "round (no CP), even an Elite Vehicle.",
        },
    ]);

    /// <summary>Commanders every faction may pick (shuffled into every faction's deck).</summary>
    public static readonly IReadOnlyList<Commander> Universal = [InfantryDoctrine, EliteVehicleDoctrine];

    /// <summary>Each faction's own commanders (core set), by <see cref="Content.Faction.Name"/>.</summary>
    public static IReadOnlyList<Commander> OfFaction(string faction) => faction switch
    {
        UsForces.Faction => UsCommanders.All,
        Wehrmacht.Faction => WehrmachtCommanders.All,
        British.Faction => BritishCommanders.All,
        Soviet.Faction => SovietCommanders.All,
        Okw.Faction => OkwCommanders.All,
        Dak.Faction => DakCommanders.All,
        _ => [],
    };

    /// <summary>A faction's commander deck: its own commanders and the universal ones (CMD-1).</summary>
    public static IReadOnlyList<Commander> DeckFor(Faction faction) => [.. OfFaction(faction.Name), .. Universal];

    private static readonly Lazy<IReadOnlyList<Commander>> AllCommanders =
        new(() => [.. Universal, .. Factions.All.SelectMany(f => OfFaction(f.Name))]);

    /// <summary>Every commander the tool knows.</summary>
    public static IReadOnlyList<Commander> All => AllCommanders.Value;

    private static readonly Lazy<IReadOnlyList<UnitProfile>> AllUnits = new(() => [.. All.SelectMany(c => c.Units).Distinct()]);

    /// <summary>Units that only commanders give access to.</summary>
    public static IReadOnlyList<UnitProfile> Units => AllUnits.Value;

    /// <summary>The commander with this name (any faction), or null.</summary>
    public static Commander? Named(string name) => All.FirstOrDefault(c => c.Name == name);
}
