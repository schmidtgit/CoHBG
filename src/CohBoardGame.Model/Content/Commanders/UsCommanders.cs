using CohBoardGame.Model.Units;
using static CohBoardGame.Model.Content.BoardIcons;
using static CohBoardGame.Model.Content.CommanderCards;

namespace CohBoardGame.Model.Content;

/// <summary>US Forces core-set commanders, from <c>data/commanders/us/</c> (docs/commanders/us.md).</summary>
public static class UsCommanders
{
    private const string Images = "data/commanders/us/";

    // ----------------------------------------------------------- commander units

    /// <summary>The Riflemen's cost and upgrades (owner).</summary>
    public static readonly UnitProfile AssaultEngineers = UsForces.Riflemen with
    {
        Name = "Assault Engineers", ShortName = "AEng", Source = Images + "Armor_Company.jpg",
        BaseStats = UsForces.Riflemen.BaseStats with { Attacks = [CloseRange, CloseRange], Wrenches = 2 },
        Notes = "Riflemen with no base AI damage (track with the green Veteran die side); their cost and upgrades.",
    };

    /// <summary>2 AP + 3 AI, all turreted (owner).</summary>
    public static readonly UnitProfile EasyEight = new()
    {
        Name = "Sherman Easy Eight", ShortName = "E8", Faction = UsForces.Faction, Tier = 3, Type = UnitType.HeavyVehicle,
        Cost = Cost(3, fuel: 4), Chassis = UsForces.Sherman.Name, Source = Images + "Armor_Company.jpg",
        BaseStats = new UnitStats { MaxHealth = 4, Range = 3, Attacks = [AP, AP, AI, AI, AI] },
        Notes = "Uses the Sherman chassis.",
    };

    /// <summary>Indirect HE (fires over buildings) but turretless, so only into its Firing Arc; no minimum range (owner).</summary>
    public static readonly UnitProfile Priest = new()
    {
        Name = "Priest", ShortName = "Prst", Faction = UsForces.Faction, Tier = 3, Type = UnitType.HeavyVehicle,
        Cost = Cost(1, fuel: 3), Source = Images + "Mobile_Support_Company.jpg",
        BaseStats = new UnitStats { MaxHealth = 2, Range = 4, Attacks = [Fixed(Indirect(HE)), Fixed(Indirect(HE))] },
        Notes = "Indirect HE, but turretless: it fires only into its Firing Arc. No minimum range.",
    };

    // ----------------------------------------------------------- commanders

    public static readonly Commander Airborne = new("Airborne Company", "Paratroopers, paradrops and the P-47.",
    [
        Tier(1, "Airborne Company", 2,
            "Paratroopers: Spawn a Riflemen squad on any visible non-building hex, but it has Double Slow the first round. " +
            "Limit one Paratrooper per round.",
            new SpawnOption(Only(UsForces.Riflemen), SpawnPlace.VisibleNonBuilding, Cost(5, munitions: 1)) { Slow = 2 }),
        Tier(2, "Raid Point", 4,
            "When spending a first CP cube on an Infantry, you can pay 1 Munitions to Move it again for free as if it is " +
            "spending a Speed die. One Paratrooper spawns for free, counts towards one limit.",
            SpeedBoost(UnitFilter.Infantry, munitions: 1), new FreeUnit(UsForces.Riflemen) { Drop = true }),
        Tier(3, "Paradrop Equipment", 2,
            "Spawn a weapon team on any visible non-building hex, but it has Double Slow the first round. Limit one Paradrop " +
            "per round.",
            new SpawnOption(UnitFilter.WeaponTeams, SpawnPlace.VisibleNonBuilding, Cost(1, munitions: 5)) { Slow = 2 }) with { RequiresBuilding = 2 },
        Tier(4, "P-47 Anti-Tank Rocket Strike", 3,
            "At the start of your Maneuver Phase spend your very first 2 CP and 2 Munitions to target 3 consecutive hexes. In " +
            "the Damage Phase, each hex takes 2 AP damage. One Paratrooper spawns for free, counts towards one limit.",
            Strike(2, 2, 3, AP, AP), new FreeUnit(UsForces.Riflemen) { Drop = true }),
    ]) { Faction = UsForces.Faction, Source = Images + "Airborne_Company.jpg" };

    public static readonly Commander Armor = new("Armor Company", "Assault Engineers, smoke and the Easy Eight.",
    [
        Tier(1, "Armor Company", 3,
            "Riflemen may spawn as Assault Engineers with no base AI damage. Track with Green Veteran die side. One spawns for free.",
            new UnitAccess(AssaultEngineers), new FreeUnit(AssaultEngineers)),
        Tier(2, "Defensive Smoke", 2,
            "Vehicles may pay 2 Munitions to deploy Smoke onto their hex at the beginning of the Damage Phase.",
            Smoke("Vehicles, 2 Munitions")),
        Tier(3, "Armor Tactician", 1,
            "Infantry gain +2 Defense dice when adjacent to Heavy Vehicles, including during Assaults if the assaulted hex is " +
            "adjacent. (Does not apply in buildings, or stack with other cover.)",
            new SituationalDefense(UnitFilter.Infantry, DefenseSituation.NextToOwnHeavyVehicle, 2) { NotInBuildings = true }),
        Tier(4, "Sherman Easy Eight", 4, "Uses the Sherman Chassis. One spawns for free.",
            new UnitAccess(EasyEight), new FreeUnit(EasyEight)) with { RequiresBuilding = 3 },
    ]) { Faction = UsForces.Faction, Source = Images + "Armor_Company.jpg" };

    public static readonly Commander Mechanized = new("Mechanized Company", ".50 cal Jeeps, veteran Greyhounds and Wolverines.",
    [
        Tier(1, "Mechanized Company", 1, ".50 cal Jeeps: The Jeep Munitions AI damage costs 1 less Munitions.",
            new UpgradeChange(Only(UsForces.WillysJeep), 1) { CostDelta = -1 }),
        Tier(2, "Veteran Greyhounds", 4, "All Greyhounds gain their Defense upgrade. One spawns for free.",
            new FreeUpgrade(Only(UsForces.Greyhound)) { Upgrades = [new(0, 0)] }, new FreeUnit(UsForces.Greyhound)) with { RequiresBuilding = 2 },
        Tier(3, "Defensive Smoke", 2,
            "Vehicles may pay 2 Munitions to deploy Smoke onto their hex at the beginning of the Damage Phase.",
            Smoke("Vehicles, 2 Munitions")),
        Tier(4, "Veteran Wolverines", 4, "All Wolverines gain their XP and Munitions upgrades. One spawns for free.",
            new FreeUpgrade(Only(UsForces.Wolverine)) { All = true }, new FreeUnit(UsForces.Wolverine)) with { RequiresBuilding = 3 },
    ]) { Faction = UsForces.Faction, Source = Images + "Mechanized_Company.jpg" };

    public static readonly Commander MobileSupport = new("Mobile Support Company", "Cheap infantry, fast advances, elite AT guns.",
    [
        Tier(1, "Mobile Support Company", 3,
            "US Breakthrough: Pay 1 Fuel for Infantry to cost 1 less Manpower this Supply Phase. One Weapon Team Infantry " +
            "spawns for free.",
            PurchaseDiscount(UnitFilter.Infantry, Cost(fuel: 1), Cost(1)), new FreeUnit(UnitFilter.WeaponTeams)),
        Tier(2, "Combat Group Advance", 1,
            "At the start of your Maneuver Phase spend your very first 1 CP and 3 Munitions for all Infantry to make an " +
            "immediate free Move as if they were spending a Speed die.",
            GroupMove(UnitFilter.Infantry, 1, 3)),
        Tier(3, "Elite M1 57mm Crew", 4,
            "All Anti-Tank Guns gain a +1 Health upgrade and a Speed die upgrade. One spawns for free.",
            new StatChange(Only(UsForces.AtGun), new UpgradeEffect { Name = "+1 Health, Speed Die", AddHealth = 1, AddSpeedDice = 1 }),
            new FreeUnit(UsForces.AtGun)) with { RequiresBuilding = 2 },
        Tier(4, "Priest Call-In", 1, "Priest.", new UnitAccess(Priest)) with { RequiresBuilding = 3 },
    ]) { Faction = UsForces.Faction, Source = Images + "Mobile_Support_Company.jpg" };

    public static readonly Commander Ranger = new("Ranger Company", "Tireless Riflemen, Defensive Stance, veteran Majors.",
    [
        Tier(1, "Ranger Company", 1,
            "Ranger Endurance Training: Riflemen may spend 4 CP per round and their Munitions upgrade costs 1 less Munitions.",
            new StatChange(Only(UsForces.Riflemen), new UpgradeEffect { Name = "4 CP a round", AddCp = 1 }),
            new UpgradeChange(Only(UsForces.Riflemen), 1) { CostDelta = -1 }),
        Tier(2, "Defensive Stance", 1,
            "Riflemen may spend 1 CP to drop to the ground, gaining Heavy Cover this round even if Assaulted. The unit cannot " +
            "spend CP, Move or Retreat this round. (Cannot be used in a building.)",
            Prone(Only(UsForces.Riflemen))),
        Tier(3, "Priest Call-In", 4, "One spawns for free.", new UnitAccess(Priest), new FreeUnit(Priest)) with { RequiresBuilding = 3 },
        Tier(4, "West Point Reserves", 4,
            "Majors gain their XP and Munitions upgrades. Whenever you do not have a Major in play, one Spawns for free during " +
            "the purchase step.",
            new FreeUpgrade(Only(UsForces.Major)) { All = true }, new FreeUnit(UsForces.Major) { Recurring = true }) with { RequiresBuilding = 3 },
    ]) { Faction = UsForces.Faction, Source = Images + "Ranger_Company.jpg" };

    public static readonly Commander ReconSupport = new("Recon Support Company", "Long-range Riflemen, Recon Sweep, airdrops.",
    [
        Tier(1, "Recon Support Company", 1,
            "M1919A6 LMG: The Riflemen AI Munitions upgrade in addition now also gives a +1 Range upgrade when purchased.",
            new UpgradeChange(Only(UsForces.Riflemen), 1) { Option = 1, Adds = PlusRange }),
        Tier(2, "Recon Sweep", 1,
            "At the start of your Maneuver Phase spend your very first 1 CP and 1 Munitions to place an EYE die on any hex. " +
            "That hex, and all adjacent hexes, are visible to your team this round. Spots Camo.",
            Recon(1, 1)),
        Tier(3, "Priest Call-In", 4, "One spawns for free.", new UnitAccess(Priest), new FreeUnit(Priest)) with { RequiresBuilding = 3 },
        Tier(4, "Airdropped Group", 5,
            "Spawn any 2 weapon teams on any visible non-building adjacent hexes, they have Double Slow the first round. " +
            "Limit one per round. One Group spawns for free, counts towards one limit.",
            new TableOnly("Airdropped Group: two weapon teams dropped together (3 Manpower + 6 Munitions); buy and place them by hand."),
            new FreeUnit(UnitFilter.WeaponTeams), new FreeUnit(UnitFilter.WeaponTeams)) with { RequiresBuilding = 2 },
    ]) { Faction = UsForces.Faction, Source = Images + "Recon_Support_Company.jpg" };

    public static readonly IReadOnlyList<Commander> All = [Airborne, Armor, Mechanized, MobileSupport, Ranger, ReconSupport];
}
