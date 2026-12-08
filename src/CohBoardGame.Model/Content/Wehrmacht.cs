using CohBoardGame.Model.Units;
using static CohBoardGame.Model.Content.BoardIcons;

namespace CohBoardGame.Model.Content;

/// <summary>Wehrmacht Building Boards (core set, no commanders).</summary>
public static class Wehrmacht
{
    public const string Faction = "Wehrmacht";

    // ----------------------------------------------------------- Wehrmacht Headquarters (tier 1)

    public static readonly UnitProfile Grenadiers = new()
    {
        Name = "Grenadiers", ShortName = "Gren", Faction = Faction, Tier = 1, Type = UnitType.Infantry,
        Cost = Manpower(4),
        BaseStats = new UnitStats { MaxHealth = 4, Range = 2, Attacks = [AI], Wrenches = 1 },
        Upgrades = [Xp(2, Camouflage), Munitions(3, Add(Indirect(HE)))],
    };

    public static readonly UnitProfile Mg42Team = new()
    {
        Name = "MG42 Team", ShortName = "MG42", Faction = Faction, Tier = 1, Type = UnitType.Infantry, IsWeaponTeam = true,
        Cost = Manpower(4),
        BaseStats = new UnitStats
        {
            MaxHealth = 3, Range = 3, Sight = 3, Attacks = [AI],
            Traits = UnitTraits.MachineGun | UnitTraits.CannotSetUpInTransports,
        },
        Upgrades = [Xp(1, Add(AI)), Munitions(3, Add(AI), Defense)],
    };

    public static readonly UnitProfile Kubelwagen = new()
    {
        Name = "Kubelwagen", ShortName = "Kub", Faction = Faction, Tier = 1, Type = UnitType.LightVehicle,
        Cost = Manpower(2, fuel: 1),
        BaseStats = new UnitStats
        {
            MaxHealth = 2, Range = 2, Attacks = [AI], SpeedDice = 1,
            Traits = UnitTraits.Transport | UnitTraits.Capture,
        },
        Upgrades = [Xp(1, Reinforce), Munitions(2, Speed)],
    };

    // ----------------------------------------------------------- Panzergrenadier Kompanie (tier 2)

    public static readonly UnitProfile PanzerGrenadiers = new()
    {
        Name = "Panzer Grenadiers", ShortName = "PzG", Faction = Faction, Tier = 2, Type = UnitType.Infantry,
        Cost = Manpower(5),
        BaseStats = new UnitStats { MaxHealth = 5, Range = 3, Attacks = [AI, AP], Wrenches = 1 },
        // The Munitions upgrade is printed twice, so it can be bought twice.
        Upgrades = [Xp(1, Defense), Munitions(3, Add(AP)), Munitions(3, Add(AP))],
    };

    public static readonly UnitProfile MortarTeam = new()
    {
        Name = "Mortar Team", ShortName = "Mor", Faction = Faction, Tier = 2, Type = UnitType.Infantry, IsWeaponTeam = true,
        Cost = Manpower(3),
        BaseStats = new UnitStats
        {
            MaxHealth = 3, Range = 5, MinRange = 2, Attacks = [Indirect(HE)],
            Traits = UnitTraits.CannotSetUpInBuildings | UnitTraits.CannotSetUpInTransports,
        },
        Upgrades = [Xp(2, Add(Indirect(Flame))), Munitions(2, Speed)],
    };

    public static readonly UnitProfile SdKfz222 = new()
    {
        Name = "SdKfz 222", ShortName = "222", Faction = Faction, Tier = 2, Type = UnitType.LightVehicle,
        Cost = Manpower(2, fuel: 3),
        BaseStats = new UnitStats { MaxHealth = 3, Range = 3, Attacks = [AP, AI], SpeedDice = 1 },
        Upgrades = [Xp(1, Speed), Munitions(3, Add(AI), Defense)],
    };

    // ----------------------------------------------------------- Panzer Korps (tier 3)

    public static readonly UnitProfile Ostwind = new()
    {
        Name = "Flakpanzer Ostwind", ShortName = "Ost", Faction = Faction, Tier = 3, Type = UnitType.HeavyVehicle,
        Cost = Manpower(3, fuel: 2),
        BaseStats = new UnitStats { MaxHealth = 3, Range = 2, Attacks = [AI, AI, AI], SpeedDice = 1 },
        Upgrades = [Xp(2, Add(AI)), Munitions(3, SightAndSpotsCamo)],
    };

    public static readonly UnitProfile PanzerIV = new()
    {
        Name = "Panzer IV", ShortName = "PzIV", Faction = Faction, Tier = 3, Type = UnitType.HeavyVehicle,
        Cost = Manpower(2, fuel: 4),
        BaseStats = new UnitStats { MaxHealth = 4, Range = 3, Attacks = [AP, AP, Fixed(AI)] },
        Upgrades = [Xp(2, Defense), Munitions(2, Add(Fixed(AI)))],
    };

    public static readonly UnitProfile Brummbar = new()
    {
        Name = "Sturmpanzer Brummbar", ShortName = "Brum", Faction = Faction, Tier = 3, Type = UnitType.HeavyVehicle,
        Cost = Manpower(1, fuel: 5),
        BaseStats = new UnitStats
        {
            MaxHealth = 5, Range = 3, Attacks = [Fixed(HE), Fixed(HE)], Slow = 1,
            DefenseDice = 1, // black shield bonus
        },
        Upgrades = [Xp(1, Splash, Add(Fixed(HE))), Munitions(3, PlusRange)],
    };

    public static readonly IReadOnlyList<UnitProfile> All =
        [Grenadiers, Mg42Team, Kubelwagen, PanzerGrenadiers, MortarTeam, SdKfz222, Ostwind, PanzerIV, Brummbar];
}
