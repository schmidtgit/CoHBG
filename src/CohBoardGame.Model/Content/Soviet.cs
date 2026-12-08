using CohBoardGame.Model.Units;
using static CohBoardGame.Model.Content.BoardIcons;

namespace CohBoardGame.Model.Content;

/// <summary>Soviet Building Boards.</summary>
public static class Soviet
{
    public const string Faction = "Soviet";

    // ----------------------------------------------------------- Soviet Headquarters (tier 1)

    public static readonly UnitProfile Conscripts = new()
    {
        Name = "Conscripts", ShortName = "Con", Faction = Faction, Tier = 1, Type = UnitType.Infantry,
        Cost = Manpower(4),
        BaseStats = new UnitStats { MaxHealth = 3, Range = 2, Attacks = [AI], Wrenches = 1, SpeedDice = 1 },
        Upgrades = [Xp(2, Add(Flame)), Munitions(3, Health), Munitions(3, Health)],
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
        Upgrades = [Xp(2, Splash), Munitions(4, Add(Indirect(HE)))],
    };

    public static readonly UnitProfile ScoutCar = new()
    {
        Name = "M3A1 Scout Car", ShortName = "M3", Faction = Faction, Tier = 1, Type = UnitType.LightVehicle,
        Cost = Manpower(2, fuel: 1),
        BaseStats = new UnitStats
        {
            MaxHealth = 2, Range = 2, Attacks = [AI], SpeedDice = 1,
            Traits = UnitTraits.Capture | UnitTraits.Transport | UnitTraits.AntiAircraft,
        },
        Upgrades = [Xp(1, Add(AI)), Munitions(3, Defense)],
    };

    // ----------------------------------------------------------- Support Kampaneye (tier 2)

    public static readonly UnitProfile AtGun76 = new()
    {
        Name = "76mm AT Gun", ShortName = "76", Faction = Faction, Tier = 2, Type = UnitType.Infantry, IsWeaponTeam = true,
        Cost = Manpower(5),
        BaseStats = new UnitStats
        {
            MaxHealth = 4, Range = 4, Attacks = [AP, AP],
            Traits = UnitTraits.CannotSetUpInBuildings | UnitTraits.CannotSetUpInTransports,
        },
        Upgrades = [Xp(1, Defense, Add(AP)), Munitions(3, Add(AP))],
    };

    public static readonly UnitProfile Sniper = new()
    {
        Name = "Sniper Squad", ShortName = "Snp", Faction = Faction, Tier = 2, Type = UnitType.Infantry,
        Cost = Manpower(3),
        BaseStats = new UnitStats { MaxHealth = 2, Range = 3, MinRange = 3, Sight = 3, Attacks = [AI, AI], Traits = UnitTraits.Camouflage },
        Upgrades = [Xp(1, Health), Munitions(4, Add(AI), Add(AP))],
    };

    public static readonly UnitProfile T70 = new()
    {
        Name = "T-70 Light Tank", ShortName = "T70", Faction = Faction, Tier = 2, Type = UnitType.HeavyVehicle,
        Cost = Manpower(2, fuel: 3),
        BaseStats = new UnitStats { MaxHealth = 2, Range = 2, Attacks = [AI], SpeedDice = 1, Traits = UnitTraits.FireCaptureToggle },
        Upgrades = [Xp(2, SightAndSpotsCamo), Munitions(3, Speed)],
    };

    // ----------------------------------------------------------- Armor Kampaneye (tier 3)

    public static readonly UnitProfile T34 = new()
    {
        Name = "T-34 Tank", ShortName = "T34", Faction = Faction, Tier = 3, Type = UnitType.HeavyVehicle,
        Cost = Manpower(2, fuel: 3),
        BaseStats = new UnitStats { MaxHealth = 3, Range = 2, Attacks = [AP, AP, AI] },
        Upgrades = [Xp(2, HeroicSacrifice), Munitions(2, Add(AI))],
    };

    public static readonly UnitProfile Su76 = new()
    {
        Name = "SU-76 Assault Gun", ShortName = "SU76", Faction = Faction, Tier = 3, Type = UnitType.HeavyVehicle,
        Cost = Manpower(1, fuel: 4),
        BaseStats = new UnitStats
        {
            MaxHealth = 2, Range = 3, Attacks = [Fixed(HE), Fixed(HE), Fixed(HE)],
            Traits = UnitTraits.AntiAircraft,
        },
        Upgrades = [Xp(1, Speed), Munitions(3, Health)],
        Notes = "Treats all HE as AI against planes.",
    };

    public static readonly UnitProfile Su85 = new()
    {
        Name = "SU-85 Tank Destroyer", ShortName = "SU85", Faction = Faction, Tier = 3, Type = UnitType.HeavyVehicle,
        Cost = Manpower(2, fuel: 4),
        BaseStats = new UnitStats { MaxHealth = 4, Range = 3, Attacks = [Fixed(AP), Fixed(AP), Fixed(AP)], Slow = 1 },
        Upgrades = [Xp(2, Add(Fixed(AP)), RemoveSlow), Munitions(2, Sight)],
    };

    public static readonly IReadOnlyList<UnitProfile> All =
        [Conscripts, MortarTeam, ScoutCar, AtGun76, Sniper, T70, T34, Su76, Su85];
}
