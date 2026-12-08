using CohBoardGame.Model.Units;
using static CohBoardGame.Model.Content.BoardIcons;

namespace CohBoardGame.Model.Content;

/// <summary>Deutsches Afrikakorps Building Boards.</summary>
public static class Dak
{
    public const string Faction = "DAK";

    // ----------------------------------------------------------- DAK Headquarters (tier 1)

    public static readonly UnitProfile AssaultGrenadiers = new()
    {
        Name = "Assault Grenadiers", ShortName = "AGr", Faction = Faction, Tier = 1, Type = UnitType.Infantry,
        Cost = Manpower(4),
        BaseStats = new UnitStats { MaxHealth = 4, Range = 2, Attacks = [AI], SpeedDice = 1 },
        Upgrades = [Xp(1, CloseRangeFirepower), Xp(1, CloseRangeFirepower), Munitions(3, Health)],
    };

    public static readonly UnitProfile Panzerjaeger = new()
    {
        Name = "Panzerjaeger", ShortName = "PzJ", Faction = Faction, Tier = 1, Type = UnitType.Infantry,
        Cost = Manpower(4),
        BaseStats = new UnitStats { MaxHealth = 3, Range = 3, MinRange = 2, Attacks = [AI], Wrenches = 1 },
        Upgrades = [Xp(1, Add(AP)), Xp(1, Add(AP)), Munitions(4, Camouflage)],
    };

    public static readonly UnitProfile Flakvierling = new()
    {
        Name = "Flakvierling", ShortName = "FlkV", Faction = Faction, Tier = 1, Type = UnitType.LightVehicle,
        Cost = Manpower(2, fuel: 1),
        BaseStats = new UnitStats
        {
            MaxHealth = 2, Range = 2, Attacks = [AI], SpeedDice = 1,
            Traits = UnitTraits.MachineGun | UnitTraits.SetsUp | UnitTraits.AntiAircraft,
        },
        Upgrades = [Xp(1, Health, SightAndRange), Munitions(2, Add(AI))],
    };

    // ----------------------------------------------------------- DAK Mechanized Kompanie (tier 2)

    public static readonly UnitProfile SdKfz250 = new()
    {
        Name = "SdKfz 250 Half-track", ShortName = "250", Faction = Faction, Tier = 2, Type = UnitType.LightVehicle,
        Cost = Manpower(3),
        PassengerSpawnDiscount = Manpower(2),
        BaseStats = new UnitStats { MaxHealth = 2, Range = 0, SpeedDice = 1, Traits = UnitTraits.Transport | UnitTraits.Reinforce },
        Upgrades =
        [
            Xp(1, Health),
            Munitions(4, new UpgradeEffect
            {
                Name = "Mortar Half-track (no more Transport)",
                AddAttacks = [Indirect(HE), Indirect(HE)], AddRange = 4, SetMinRange = 2,
                AddTraits = UnitTraits.SetsUp, RemoveTraits = UnitTraits.Transport,
            }),
        ],
        Notes = "Infantry spawned into it on the round it spawns cost 2 Manpower less.",
    };

    public static readonly UnitProfile StugIIID = new()
    {
        Name = "StuG III D Assault Gun", ShortName = "StuG", Faction = Faction, Tier = 2, Type = UnitType.HeavyVehicle,
        Cost = Manpower(1, fuel: 4),
        BaseStats = new UnitStats { MaxHealth = 2, Range = 2, Attacks = [Fixed(HE), Fixed(AI)], Traits = UnitTraits.HeSplash },
        Upgrades = [Xp(2, Add(Fixed(HE))), Munitions(2, PlusRange, Health)],
    };

    public static readonly UnitProfile EightRad = new()
    {
        Name = "8-Rad", ShortName = "8Rad", Faction = Faction, Tier = 2, Type = UnitType.LightVehicle,
        Cost = Manpower(2, fuel: 3),
        BaseStats = new UnitStats { MaxHealth = 4, Range = 3, Attacks = [AI], SpeedDice = 1, Traits = UnitTraits.FireCaptureToggle },
        Upgrades = [Xp(1, Speed), Munitions(3, Add(Flame))],
    };

    // ----------------------------------------------------------- DAK Panzerarmee Kommand (tier 3)

    public static readonly UnitProfile PanzerIII = new()
    {
        Name = "Panzer III", ShortName = "PzIII", Faction = Faction, Tier = 3, Type = UnitType.HeavyVehicle,
        Cost = Manpower(3, fuel: 2),
        BaseStats = new UnitStats { MaxHealth = 3, Range = 2, Attacks = [AP, AI], SpeedDice = 1 },
        Upgrades = [Xp(2, HeroicSacrifice), Munitions(2, Add(AI)), Munitions(2, Add(AI))],
    };

    public static readonly UnitProfile Flak88 = new()
    {
        Name = "88mm Flak 36 AT Gun", ShortName = "88", Faction = Faction, Tier = 3, Type = UnitType.LightVehicle,
        Cost = Manpower(4),
        BaseStats = new UnitStats
        {
            MaxHealth = 3, Range = 4, Attacks = [AP, AP, AP], SpeedDice = 1, Slow = 1,
            Traits = UnitTraits.SetsUp | UnitTraits.AntiAircraft,
        },
        Upgrades =
        [
            Xp(3, Add(AP)),
            Munitions(3, new UpgradeEffect { Name = "+1 Health, remove Slow", AddHealth = 1, AddSlow = -1 }),
        ],
        Notes = "Treats all AP as AI against planes.",
    };

    public static readonly UnitProfile CommandTiger = new()
    {
        Name = "Command Tiger", ShortName = "CTig", Faction = Faction, Tier = 3, Type = UnitType.HeavyVehicle,
        Cost = Manpower(2, fuel: 5), MaxInPlay = 1,
        BaseStats = new UnitStats { MaxHealth = 6, Range = 2, Attacks = [AI, AP, AP, AP] },
        Upgrades =
        [
            Xp(2, Note("Command: one vehicle per round gains Capture next round")),
            Munitions(2, SightAndSpotsCamo),
        ],
    };

    public static readonly IReadOnlyList<UnitProfile> All =
        [AssaultGrenadiers, Panzerjaeger, Flakvierling, SdKfz250, StugIIID, EightRad, PanzerIII, Flak88, CommandTiger];
}
