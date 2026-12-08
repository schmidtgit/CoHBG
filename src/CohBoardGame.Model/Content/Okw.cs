using CohBoardGame.Model.Map;
using CohBoardGame.Model.Units;
using static CohBoardGame.Model.Content.BoardIcons;

namespace CohBoardGame.Model.Content;

/// <summary>
/// Oberkommando West Building Boards. The Tier 2 and 3 buildings are emplacements converted from an SWS Supply Truck;
/// units of that tier may spawn next to them (Slow for their first round).
/// </summary>
public static class Okw
{
    public const string Faction = "OKW";

    // ----------------------------------------------------------- Oberkommando West HQ (tier 1)

    public static readonly UnitProfile Sturmpioneers = new()
    {
        Name = "Sturmpioneers", ShortName = "Pio", Faction = Faction, Tier = 1, Type = UnitType.Infantry,
        Cost = Manpower(4),
        BaseStats = new UnitStats
        {
            MaxHealth = 3, Range = 2, Attacks = [AI, CloseRange], Wrenches = 2,
            Traits = UnitTraits.FlakGunBuilder,
        },
        Upgrades = [Xp(2, Add(AP))],
        Notes = "Munitions column: Construct Flak Gun (buy the Flak Gun, 4 Munitions each, built like an emplacement).",
    };

    public static readonly UnitProfile Volksgrenadiers = new()
    {
        Name = "Volksgrenadiers", ShortName = "Volk", Faction = Faction, Tier = 1, Type = UnitType.Infantry,
        Cost = Manpower(4),
        BaseStats = new UnitStats { MaxHealth = 3, Range = 3, Attacks = [AI], DefenseDice = 1 },
        Upgrades = [Xp(1, Health), Xp(1, Health), Munitions(4, Add(AP), Add(AI))],
    };

    public static readonly UnitProfile SupplyTruck = new()
    {
        Name = "SWS Supply Truck", ShortName = "SWS", Faction = Faction, Tier = 1, Type = UnitType.LightVehicle,
        Cost = Manpower(2, fuel: 1),
        BaseStats = new UnitStats
        {
            MaxHealth = 2, Range = 0, SpeedDice = 1,
            Traits = UnitTraits.Transport | UnitTraits.Capture | UnitTraits.ConvertsIntoTierBuilding,
        },
        Upgrades = [Xp(1, Health), Munitions(2, Reinforce)],
        Notes = "Converts into a Tier Building; infantry inside get out and retreat.",
    };

    /// <summary>
    /// Built next to Sturmpioneers (their Munitions column). Each one costs 4 Munitions; they may keep building new
    /// ones as long as they can pay, one per Wrench per round.
    /// </summary>
    public static readonly UnitProfile FlakGun = new()
    {
        Name = "Flak Gun", ShortName = "Flak", Faction = Faction, Tier = 1, Type = UnitType.Emplacement,
        Cost = new ResourceAmounts(Munitions: 4),
        RequiredBuilder = UnitTraits.FlakGunBuilder,
        BaseStats = new UnitStats { MaxHealth = 2, Range = 3, Attacks = [AI, AI], Traits = UnitTraits.AntiAircraft },
    };

    // ----------------------------------------------------------- OKW Battlegroup (tier 2)

    public static readonly UnitProfile Battlegroup = new()
    {
        Name = "OKW Battlegroup", ShortName = "BG", Faction = Faction, Tier = 2, Type = UnitType.Emplacement,
        SpawnPointForTier = 2,
        BaseStats = new UnitStats
        {
            MaxHealth = 3, Range = 0, Sight = 4,
            Traits = UnitTraits.Reinforce | UnitTraits.SpotsCamo,
        },
    };

    public static readonly UnitProfile Raketenwerfer = new()
    {
        Name = "Raketenwerfer", ShortName = "Rak", Faction = Faction, Tier = 2, Type = UnitType.Infantry, IsWeaponTeam = true,
        Cost = Manpower(3),
        BaseStats = new UnitStats { MaxHealth = 3, Range = 4, Attacks = [AP], Traits = UnitTraits.CannotSetUpInTransports },
        Upgrades = [Xp(1, Speed), Munitions(3, Add(AP)), Munitions(3, Add(AP))],
    };

    public static readonly UnitProfile StukaHalftrack = new()
    {
        Name = "Stuka Halftrack", ShortName = "Stuka", Faction = Faction, Tier = 2, Type = UnitType.LightVehicle,
        Cost = Manpower(1, fuel: 4),
        BaseStats = new UnitStats { MaxHealth = 3, Range = 3, MinRange = 2, Attacks = [Indirect(HE), Indirect(HE)], SpeedDice = 1 },
        Upgrades = [Xp(2, PlusRange), Munitions(4, Splash)],
    };

    public static readonly UnitProfile Luchs = new()
    {
        Name = "Luchs Light Tank", ShortName = "Luchs", Faction = Faction, Tier = 2, Type = UnitType.HeavyVehicle,
        Cost = Manpower(2, fuel: 3),
        BaseStats = new UnitStats { MaxHealth = 2, Range = 2, Sight = 3, Attacks = [AI, AI] },
        Upgrades = [Xp(1, Health), Munitions(3, Speed, Defense)],
    };

    // ----------------------------------------------------------- Schwerer Panzer HQ (tier 3)

    public static readonly UnitProfile SchwererPanzerHq = new()
    {
        Name = "Schwerer Panzer HQ", ShortName = "SPHQ", Faction = Faction, Tier = 3, Type = UnitType.Emplacement,
        SpawnPointForTier = 3,
        BaseStats = new UnitStats { MaxHealth = 3, Range = 4, Attacks = [AP], Traits = UnitTraits.AntiAircraft },
        Notes = "Treats AP as AI against planes.",
    };

    public static readonly UnitProfile Obersoldaten = new()
    {
        Name = "Obersoldaten", ShortName = "Ober", Faction = Faction, Tier = 3, Type = UnitType.Infantry,
        Cost = Manpower(4),
        BaseStats = new UnitStats { MaxHealth = 4, Range = 3, Attacks = [AI, Flame], Traits = UnitTraits.Camouflage },
        Upgrades = [Xp(1, Add(AI)), Munitions(3, Speed)],
    };

    public static readonly UnitProfile Panther = new()
    {
        Name = "Panther", ShortName = "Pan", Faction = Faction, Tier = 3, Type = UnitType.HeavyVehicle,
        Cost = Manpower(3, fuel: 5),
        BaseStats = new UnitStats { MaxHealth = 5, Range = 3, Attacks = [AP, AP, AP, Fixed(AI)] },
        Upgrades = [Xp(1, Defense), Munitions(3, Sight)],
    };

    public static readonly UnitProfile Sturmtiger = new()
    {
        Name = "Sturmtiger", ShortName = "StTi", Faction = Faction, Tier = 3, Type = UnitType.HeavyVehicle,
        Cost = Manpower(2, fuel: 6),
        BaseStats = new UnitStats
        {
            MaxHealth = 7, Range = 2, Attacks = [Fixed(HE), Fixed(HE), Fixed(AI), Fixed(AI)], Slow = 1,
            Traits = UnitTraits.HeSplash,
        },
        Upgrades = [Xp(2, Add(Fixed(HE))), Munitions(2, Defense)],
    };

    /// <summary>Units bought from the boards (the Tier Building emplacements are built by converting a truck).</summary>
    public static readonly IReadOnlyList<UnitProfile> All =
        [Sturmpioneers, Volksgrenadiers, SupplyTruck, FlakGun, Raketenwerfer, StukaHalftrack, Luchs, Obersoldaten, Panther, Sturmtiger];
}
