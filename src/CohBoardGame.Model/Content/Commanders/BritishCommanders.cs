using CohBoardGame.Model.Units;
using static CohBoardGame.Model.Content.BoardIcons;
using static CohBoardGame.Model.Content.CommanderCards;

namespace CohBoardGame.Model.Content;

/// <summary>British core-set commanders, from <c>data/commanders/british/</c> (docs/commanders/british.md).</summary>
public static class BritishCommanders
{
    private const string Images = "data/commanders/british/";

    // ----------------------------------------------------------- commander units

    /// <summary>UNVERIFIED: the "!" icon read as a Retreat Point.</summary>
    public static readonly UnitProfile ForwardEmplacement = new()
    {
        Name = "Forward Emplacement", ShortName = "FwdE", Faction = British.Faction, Tier = 1, Type = UnitType.Emplacement,
        Cost = Cost(2), Source = Images + "Advanced_Emplacement_regiment.jpg",
        BaseStats = new UnitStats
        {
            MaxHealth = 3, Range = 0, Sight = 4,
            Traits = UnitTraits.SpotsCamo | UnitTraits.Reinforce | UnitTraits.RetreatPoint | UnitTraits.SpawnPoint,
        },
        Notes = "Built next to an Infantry Section. Infantry may spawn next to it, Slowed for their first round. " +
                "UNVERIFIED: the \"!\" icon is a Retreat Point.",
    };

    public static readonly UnitProfile SeventeenPounder = new()
    {
        Name = "17 Pounder Emplacement", ShortName = "17pd", Faction = British.Faction, Tier = 1, Type = UnitType.Emplacement,
        Cost = Cost(5), Source = Images + "Advanced_Emplacement_regiment.jpg",
        BaseStats = new UnitStats { MaxHealth = 4, Range = 4, Attacks = [AP, AP, AP, AP], DefenseDice = 1 },
        Notes = "Built next to an Infantry Section. UNVERIFIED: the shield is a Defense die.",
    };

    public static readonly UnitProfile Staghound = new()
    {
        Name = "Staghound", ShortName = "Stag", Faction = British.Faction, Tier = 2, Type = UnitType.LightVehicle,
        Cost = Cost(2, fuel: 3), Source = Images + "Commando_Regiment.jpg",
        BaseStats = new UnitStats { MaxHealth = 4, Range = 3, Attacks = [AP, AP], SpeedDice = 1 },
    };

    /// <summary>UNVERIFIED: the Infantry Section's cost and upgrades.</summary>
    public static readonly UnitProfile RoyalEngineers = British.InfantrySection with
    {
        Name = "Royal Engineers", ShortName = "RE", Source = Images + "Royal_Engineer_Regiment.jpg",
        BaseStats = British.InfantrySection.BaseStats with { Attacks = [CloseRange, CloseRange], Wrenches = 2 },
        Notes = "An Infantry Section with no base AI damage (track with the green Veteran die side). UNVERIFIED: its cost and upgrades.",
    };

    /// <summary>UNVERIFIED: its dice.</summary>
    public static readonly UnitProfile ChurchillAvre = new()
    {
        Name = "Churchill AVRE", ShortName = "AVRE", Faction = British.Faction, Tier = 3, Type = UnitType.HeavyVehicle,
        Cost = Cost(3, fuel: 5), Chassis = British.Churchill.Name, Source = Images + "Royal_Engineer_Regiment.jpg",
        BaseStats = new UnitStats
        {
            MaxHealth = 6, Range = 2, Attacks = [Fixed(AI), Fixed(AI), HE, HE, HE], Slow = 1, DefenseDice = 1,
            Traits = UnitTraits.HeSplash,
        },
        Notes = "Uses the Churchill chassis. UNVERIFIED: 2 fixed AI and 3 turreted HE with HE Splash.",
    };

    public static readonly UnitProfile ApSniper = new()
    {
        Name = ".55 cal AP Sniper", ShortName = "APSn", Faction = British.Faction, Tier = 1, Type = UnitType.Infantry,
        Cost = Cost(3, munitions: 2), Source = Images + "Special_Weapons_Regiment.jpg",
        BaseStats = new UnitStats
        {
            MaxHealth = 3, Range = 3, MinRange = 3, Sight = 3, Attacks = [AI, AI, AP], Traits = UnitTraits.Camouflage,
        },
    };

    /// <summary>UNVERIFIED: the Churchill's cost and XP Defense upgrade.</summary>
    public static readonly UnitProfile Crocodile = British.Churchill with
    {
        Name = "Churchill Crocodile", ShortName = "Croc", Chassis = British.Churchill.Name, Source = Images + "Special_Weapons_Regiment.jpg",
        BaseStats = British.Churchill.BaseStats with { Attacks = [AP, AP, Fixed(Flame), Fixed(Flame)], Slow = 0 },
        Upgrades = [Xp(2, Defense)],
        Notes = "A Churchill with a forward flamethrower (2 fixed Flame) instead of its AI, without Slow. UNVERIFIED: the " +
                "Churchill's cost and XP Defense upgrade; its Munitions AI upgrade is dropped.",
    };

    // ----------------------------------------------------------- commanders

    public static readonly Commander AdvancedEmplacements = new("Advanced Emplacements", "Forward Emplacements, smoke, the 17 Pounder.",
    [
        Tier(1, "Advanced Emplacements", 1,
            "When targeted during the Damage Phase, each Emplacement may spend 1 Munitions to gain +1 Defense die this round.",
            new TableOnly("A choice once targets are known: the tool's Damage Phase has no window for it; pay and add the die by hand.")),
        Tier(2, "Forward Emplacement", 2,
            "Constructed by Infantry Sections. Infantry can spawn adjacent but have Slow the first round. Spots Camo.",
            new UnitAccess(ForwardEmplacement)),
        Tier(3, "Smoke Emplacement", 4,
            "Each Emplacement can pay 1 Munitions to Smoke their hex at the beginning of the Damage Phase. One Mortar " +
            "Emplacement spawns next to any Infantry Section for free.",
            Smoke("Emplacements, 1 Munitions"), new FreeUnit(British.MortarEmplacement)) with { RequiresBuilding = 2 },
        Tier(4, "17 Pounder Emplacement", 3,
            "Constructed by Infantry Sections. One spawns next to any Infantry Section for free.",
            new UnitAccess(SeventeenPounder), new FreeUnit(SeventeenPounder)),
    ]) { Faction = British.Faction, Source = Images + "Advanced_Emplacement_regiment.jpg" };

    public static readonly Commander Commando = new("Commando Regiment", "Camouflaged infantry, Staghounds, gliders.",
    [
        Tier(1, "Commando Regiment", 3,
            "Covert Training: Infantry can upgrade to Camouflage. One Infantry Section or Vickers MG spawns with Camouflage for free.",
            new ExtraUpgrade(UnitFilter.Infantry, Munitions(3, Camouflage)),
            new FreeUnit(Only(British.InfantrySection, British.VickersMg)) { Slots = [2] }),
        Tier(2, "Forward Emplacement", 2,
            "Constructed by Infantry Sections. Infantry can spawn adjacent but have Slow the first round. Spots Camo.",
            new UnitAccess(ForwardEmplacement)),
        Tier(3, "Staghound Call-In", 4, "One spawns for free.", new UnitAccess(Staghound), new FreeUnit(Staghound)) with { RequiresBuilding = 2 },
        Tier(4, "Commando Glider", 3,
            "Spawn a Forward Emplacement and any 1 Infantry with Slow the first round adjacent to it on any 2 visible adjacent " +
            "non-building hexes. Limit one per round.",
            new TableOnly("Commando Glider: a Forward Emplacement and an Infantry unit dropped together (5 Manpower + 3 Munitions); place them by hand.")),
    ]) { Faction = British.Faction, Source = Images + "Commando_Regiment.jpg" };

    public static readonly Commander InfantrySupport = new("Infantry Support Regiment", "Reinforcing carriers, WASPs, tough sections.",
    [
        Tier(1, "Infantry Support Regiment", 1,
            "Universal Carriers can gain Reinforce for 2 Munitions. Track with green Veteran die side.",
            new ExtraUpgrade(Only(British.UniversalCarrier), Munitions(2, Reinforce))),
        Tier(2, "WASP Flamethrower", 4,
            "Universal Carriers Flame Munitions upgrades each cost 1 less Munitions. WASP Flamethrower Universal Carriers can " +
            "still Reinforce with the Reinforce upgrade. One WASP with both Flame upgrades spawns for free.",
            new UpgradeChange(Only(British.UniversalCarrier), 1) { CostDelta = -1 },
            new UpgradeChange(Only(British.UniversalCarrier), 2) { CostDelta = -1 },
            new FreeUnit(British.UniversalCarrier) { Slots = [1, 2] }),
        Tier(3, "Bolster Infantry Squads", 2,
            "All Infantry Sections and Vickers MGs with their +1 Health upgrade also gain a Defense die upgrade for free.",
            new UpgradeChange(Only(British.InfantrySection), 0) { Adds = Defense },
            new UpgradeChange(Only(British.VickersMg), 1) { Adds = Defense }),
        Tier(4, "Veteran Cromwells", 4,
            "All Cromwells gain their XP Speed die upgrade and both of their AP Munitions upgrades for free. One spawns for free.",
            new FreeUpgrade(Only(British.Cromwell)) { All = true }, new FreeUnit(British.Cromwell)) with { RequiresBuilding = 3 },
    ]) { Faction = British.Faction, Source = Images + "Infantry_Support_Regiment.jpg" };

    public static readonly Commander LendLease = new("Lend Lease Assault Tactics", "Thompsons, Staghounds, infiltrating sections.",
    [
        Tier(1, "Lend Lease Assault Tactics", 2,
            "Thompson SMGs Upgrade: Infantry Sections can pay 4 Munitions to gain 2 Close Range Firepower.",
            new ExtraUpgrade(Only(British.InfantrySection),
                Munitions(4, new UpgradeEffect { Name = "Thompson SMGs (2 Close Range Firepower)", AddAttacks = [CloseRange, CloseRange] }))),
        Tier(2, "Staghound Call-In", 4, "One spawns for free.", new UnitAccess(Staghound), new FreeUnit(Staghound)) with { RequiresBuilding = 2 },
        Tier(3, "Infiltration Commandos", 2,
            "Infantry Sections can spawn adjacent to any empty standard building, but have Slow the first Round. Limit one per round.",
            new SpawnOption(Only(British.InfantrySection), SpawnPlace.NextToEmptyBuilding, Cost(5, munitions: 1))),
        Tier(4, "Veteran Staghounds", 4, "All Staghounds gain a +1 AP Damage upgrade. One spawns for free.",
            new StatChange(Only(Staghound), Add(AP)), new FreeUnit(Staghound)) with { RequiresBuilding = 2 },
    ]) { Faction = British.Faction, Source = Images + "Mobile_Assault.jpg" };

    public static readonly Commander RoyalEngineer = new("Royal Engineer Regiment", "Royal Engineers, vehicle repairs, the AVRE.",
    [
        Tier(1, "Royal Engineer Regiment", 3,
            "Infantry Sections can spawn as Royal Engineers, with no base AI damage. Track with Green Veteran die side. One " +
            "spawns for free.",
            new UnitAccess(RoyalEngineers), new FreeUnit(RoyalEngineers)),
        Tier(2, "Vehicle Crew Repairs", 2,
            "Vehicles may pay 3 Munitions to Smoke their current hex at the beginning of the Damage Phase, then Repair 1 during " +
            "the Supply Phase.",
            Smoke("Vehicles, 3 Munitions, then Repair 1 in the Supply Phase")),
        Tier(3, "Churchill AVRE", 1, "Uses the Churchill Chassis.", new UnitAccess(ChurchillAvre)) with { RequiresBuilding = 3 },
        Tier(4, "Emergency War Speed", 5,
            "When spending your first CP cube on a Vehicle, it may spend 1 Health to immediately Move again for free as if it " +
            "is spending a Speed die. One Churchill AVRE spawns for free.",
            SpeedBoost(UnitFilter.Vehicles, health: 1), new FreeUnit(ChurchillAvre)) with { RequiresBuilding = 3 },
    ]) { Faction = British.Faction, Source = Images + "Royal_Engineer_Regiment.jpg" };

    public static readonly Commander SpecialWeapons = new("Special Weapons Doctrine", "The AP sniper, Hold the Line, Crocodiles.",
    [
        Tier(1, "Special Weapons Doctrine", 3, ".55 cal Armor Piercing Sniper. One spawns for free.",
            new UnitAccess(ApSniper), new FreeUnit(ApSniper)),
        Tier(2, "Hold the Line", 1,
            "Infantry gain +2 Defense dice when within 1 hex of an ally Controlled Point, including when Assaulted or " +
            "Assaulting. (Does not apply in buildings, or stack with other cover.)",
            new SituationalDefense(UnitFilter.Infantry, DefenseSituation.NearOwnPoint, 2) { NotInBuildings = true }),
        Tier(3, "Forward Emplacement", 2,
            "Constructed by Infantry Sections. Infantry can spawn adjacent but have Slow the first round. Spots Camo.",
            new UnitAccess(ForwardEmplacement)),
        Tier(4, "Operation Crocodile", 4,
            "Churchills may spawn with a forward mounted flamethrower dealing 2 Flame damage and without Slow. This replaces " +
            "all Anti-infantry damage on the Churchill. One spawns for free.",
            new UnitAccess(Crocodile), new FreeUnit(Crocodile)) with { RequiresBuilding = 3 },
    ]) { Faction = British.Faction, Source = Images + "Special_Weapons_Regiment.jpg" };

    public static readonly IReadOnlyList<Commander> All = [AdvancedEmplacements, Commando, InfantrySupport, LendLease, RoyalEngineer, SpecialWeapons];
}
