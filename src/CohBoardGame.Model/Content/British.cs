using CohBoardGame.Model.Units;
using static CohBoardGame.Model.Content.BoardIcons;

namespace CohBoardGame.Model.Content;

/// <summary>British Forces Building Boards. Their emplacements are built next to an Infantry unit with a Wrench.</summary>
public static class British
{
    public const string Faction = "British";

    private static UpgradeEffect FlameNoTransport => new()
    {
        Name = "+1 Flame (no more Transport or Capture)",
        AddAttacks = [Flame],
        RemoveTraits = UnitTraits.Transport | UnitTraits.Capture,
    };

    // ----------------------------------------------------------- British Headquarters (tier 1)

    public static readonly UnitProfile InfantrySection = new()
    {
        Name = "Infantry Section", ShortName = "Inf", Faction = Faction, Tier = 1, Type = UnitType.Infantry,
        Cost = Manpower(4),
        BaseStats = new UnitStats { MaxHealth = 4, Range = 2, Attacks = [AI], Wrenches = 1 },
        Upgrades = [Xp(1, Health), Munitions(3, Add(AP), SightAndRange)],
    };

    public static readonly UnitProfile VickersMg = new()
    {
        Name = "Vickers .303 Machine Gun", ShortName = "MG", Faction = Faction, Tier = 1, Type = UnitType.Infantry, IsWeaponTeam = true,
        Cost = Manpower(4),
        BaseStats = new UnitStats
        {
            MaxHealth = 3, Range = 3, Sight = 3, Attacks = [AI],
            Traits = UnitTraits.MachineGun | UnitTraits.CannotSetUpInTransports,
        },
        Upgrades = [Xp(1, Speed), Munitions(2, Health)],
    };

    public static readonly UnitProfile UniversalCarrier = new()
    {
        Name = "Universal Carrier", ShortName = "UC", Faction = Faction, Tier = 1, Type = UnitType.LightVehicle,
        Cost = Manpower(2, fuel: 1),
        BaseStats = new UnitStats
        {
            MaxHealth = 2, Range = 2, Attacks = [AI], SpeedDice = 1,
            Traits = UnitTraits.Capture | UnitTraits.Transport,
        },
        Upgrades = [Xp(1, Defense), Munitions(3, FlameNoTransport), Munitions(3, FlameNoTransport)],
    };

    // ----------------------------------------------------------- Platoon Command Post (tier 2)

    public static readonly UnitProfile SixPounder = new()
    {
        Name = "6 Pounder Anti Tank Gun", ShortName = "6pdr", Faction = Faction, Tier = 2, Type = UnitType.Infantry, IsWeaponTeam = true,
        Cost = Manpower(3),
        BaseStats = new UnitStats
        {
            MaxHealth = 4, Range = 4, Attacks = [AP],
            Traits = UnitTraits.CannotSetUpInBuildings | UnitTraits.CannotSetUpInTransports,
        },
        Upgrades = [Xp(1, Add(AP)), Munitions(2, Speed)],
    };

    public static readonly UnitProfile MortarEmplacement = new()
    {
        Name = "Mortar Emplacement", ShortName = "MorE", Faction = Faction, Tier = 2, Type = UnitType.Emplacement,
        Cost = Manpower(2, fuel: 3),
        BaseStats = new UnitStats { MaxHealth = 3, Range = 5, MinRange = 2, Attacks = [Indirect(HE), Indirect(HE)] },
        Upgrades = [Xp(2, Splash), Munitions(2, Defense, Camouflage)],
    };

    public static readonly UnitProfile BoforsEmplacement = new()
    {
        Name = "Bofors Emplacement", ShortName = "Bof", Faction = Faction, Tier = 2, Type = UnitType.Emplacement,
        Cost = Manpower(3),
        BaseStats = new UnitStats { MaxHealth = 3, Range = 2, Attacks = [AI, AI], Traits = UnitTraits.AntiAircraft },
        Upgrades = [Xp(1, SightAndRange), Munitions(3, Add(AI))],
    };

    // ----------------------------------------------------------- Company Command Post (tier 3)

    public static readonly UnitProfile Cromwell = new()
    {
        Name = "Cromwell", ShortName = "Crom", Faction = Faction, Tier = 3, Type = UnitType.HeavyVehicle,
        Cost = Manpower(2, fuel: 4),
        BaseStats = new UnitStats { MaxHealth = 4, Range = 2, Attacks = [AP, Fixed(AI)], SpeedDice = 1 },
        Upgrades = [Xp(1, Speed), Munitions(3, Add(AP)), Munitions(3, Add(AP))],
    };

    public static readonly UnitProfile CentaurAa = new()
    {
        Name = "Centaur AA", ShortName = "Cent", Faction = Faction, Tier = 3, Type = UnitType.HeavyVehicle,
        Cost = Manpower(3, fuel: 2),
        BaseStats = new UnitStats
        {
            MaxHealth = 3, Range = 3, Attacks = [AI, AI],
            Traits = UnitTraits.StrafingFire | UnitTraits.AntiAircraft,
        },
        Upgrades =
        [
            Xp(3, new UpgradeEffect { Name = "+2 AI", AddAttacks = [AI, AI] }),
            Munitions(4, SightAndSpotsCamo),
        ],
        Notes = "Strafing Fire: targets two units adjacent to each other.",
    };

    public static readonly UnitProfile Churchill = new()
    {
        Name = "Churchill", ShortName = "Chur", Faction = Faction, Tier = 3, Type = UnitType.HeavyVehicle,
        Cost = Manpower(2, fuel: 4),
        BaseStats = new UnitStats { MaxHealth = 6, Range = 3, Attacks = [AP, AP, Fixed(AI)], Slow = 1 },
        Upgrades = [Xp(2, Defense, RemoveSlow), Munitions(3, Add(Fixed(AI)))],
    };

    public static readonly IReadOnlyList<UnitProfile> All =
        [InfantrySection, VickersMg, UniversalCarrier, SixPounder, MortarEmplacement, BoforsEmplacement, Cromwell, CentaurAa, Churchill];
}
