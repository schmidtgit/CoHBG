using CohBoardGame.Model.Units;
using static CohBoardGame.Model.Content.BoardIcons;

namespace CohBoardGame.Model.Content;

/// <summary>US Forces Building Boards (core set, no commanders).</summary>
public static class UsForces
{
    public const string Faction = "US";

    // ----------------------------------------------------------- US Headquarters (tier 1)

    public static readonly UnitProfile Riflemen = new()
    {
        Name = "Riflemen", ShortName = "Rif", Faction = Faction, Tier = 1, Type = UnitType.Infantry,
        Cost = Manpower(4),
        BaseStats = new UnitStats { MaxHealth = 4, Range = 2, Attacks = [AI], Wrenches = 1 },
        Upgrades = [Xp(2, Add(AP), Add(AI)), Munitions(3, Add(AP), Add(AI))],
    };

    public static readonly UnitProfile MortarTeam = new()
    {
        Name = "Mortar Team", ShortName = "Mor", Faction = Faction, Tier = 1, Type = UnitType.Infantry, IsWeaponTeam = true,
        Cost = Manpower(4),
        BaseStats = new UnitStats
        {
            MaxHealth = 3, Range = 5, MinRange = 2, Attacks = [Indirect(HE)],
            Traits = UnitTraits.CannotSetUpInBuildings | UnitTraits.CannotSetUpInTransports,
        },
        Upgrades = [Xp(1, Splash), Munitions(2, Speed)],
    };

    public static readonly UnitProfile WillysJeep = new()
    {
        Name = "Willys Jeep", ShortName = "Jeep", Faction = Faction, Tier = 1, Type = UnitType.LightVehicle,
        Cost = Manpower(2, fuel: 1),
        BaseStats = new UnitStats
        {
            MaxHealth = 2, Range = 2, Attacks = [AI], SpeedDice = 1,
            Traits = UnitTraits.Transport | UnitTraits.Capture,
        },
        Upgrades = [Xp(1, Reinforce), Munitions(2, Add(AI))],
    };

    // ----------------------------------------------------------- Company Command Post (tier 2)

    public static readonly UnitProfile MachineGunTeam = new()
    {
        Name = ".50 Cal MG Team", ShortName = "MG", Faction = Faction, Tier = 2, Type = UnitType.Infantry, IsWeaponTeam = true,
        Cost = Manpower(3),
        BaseStats = new UnitStats
        {
            MaxHealth = 3, Range = 3, Sight = 3, Attacks = [AI],
            Traits = UnitTraits.MachineGun | UnitTraits.CannotSetUpInTransports,
        },
        Upgrades = [Xp(1, Speed), Munitions(3, Add(Flame))],
    };

    public static readonly UnitProfile AtGun = new()
    {
        Name = "M1 57mm AT Gun", ShortName = "AT", Faction = Faction, Tier = 2, Type = UnitType.Infantry, IsWeaponTeam = true,
        Cost = Manpower(4),
        BaseStats = new UnitStats
        {
            MaxHealth = 3, Range = 4, Attacks = [AP, AP],
            Traits = UnitTraits.CannotSetUpInBuildings | UnitTraits.CannotSetUpInTransports,
        },
        Upgrades = [Xp(2, Add(AP)), Munitions(3, Camouflage)],
    };

    public static readonly UnitProfile Greyhound = new()
    {
        Name = "M8 Greyhound", ShortName = "M8", Faction = Faction, Tier = 2, Type = UnitType.LightVehicle,
        Cost = Manpower(2, fuel: 3),
        BaseStats = new UnitStats { MaxHealth = 3, Range = 3, Attacks = [AI, AI], SpeedDice = 1 },
        Upgrades = [Xp(1, Defense), Munitions(4, Add(HE))],
    };

    // ----------------------------------------------------------- Battalion Command Post (tier 3)

    public static readonly UnitProfile Major = new()
    {
        Name = "Major", ShortName = "Maj", Faction = Faction, Tier = 3, Type = UnitType.Infantry,
        Cost = Manpower(3), MaxInPlay = 1,
        BaseStats = new UnitStats
        {
            MaxHealth = 3, Range = 3, MinRange = 2, Attacks = [Indirect(HE), Indirect(HE)],
            Traits = UnitTraits.HeSplash | UnitTraits.RetreatPoint | UnitTraits.Reinforce,
        },
        Upgrades =
        [
            Xp(2, new UpgradeEffect { Name = "Spawn point (spawns get Slow)", AddTraits = UnitTraits.SpawnPoint }),
            Munitions(4, SightAndSpotsCamo),
        ],
    };

    public static readonly UnitProfile Sherman = new()
    {
        Name = "M4A3 Sherman", ShortName = "M4", Faction = Faction, Tier = 3, Type = UnitType.HeavyVehicle,
        Cost = Manpower(2, fuel: 4),
        BaseStats = new UnitStats { MaxHealth = 4, Range = 2, Attacks = [AP, AI, AI] },
        Upgrades = [Xp(1, Speed), Munitions(3, Add(AP))],
    };

    public static readonly UnitProfile Wolverine = new()
    {
        Name = "M10 Wolverine", ShortName = "M10", Faction = Faction, Tier = 3, Type = UnitType.HeavyVehicle,
        Cost = Manpower(2, fuel: 3),
        BaseStats = new UnitStats { MaxHealth = 3, Range = 3, Attacks = [AP, AP], SpeedDice = 1 },
        Upgrades = [Xp(3, Add(AP)), Munitions(3, Speed)],
    };

    public static readonly IReadOnlyList<UnitProfile> All =
        [Riflemen, MortarTeam, WillysJeep, MachineGunTeam, AtGun, Greyhound, Major, Sherman, Wolverine];
}
