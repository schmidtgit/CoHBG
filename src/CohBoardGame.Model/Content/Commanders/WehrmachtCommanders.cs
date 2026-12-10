using CohBoardGame.Model.Units;
using static CohBoardGame.Model.Content.BoardIcons;
using static CohBoardGame.Model.Content.CommanderCards;

namespace CohBoardGame.Model.Content;

/// <summary>Wehrmacht core-set commanders, from <c>data/commanders/wehrmacht/</c> (docs/commanders/wehrmacht.md).</summary>
public static class WehrmachtCommanders
{
    private const string Images = "data/commanders/wehrmacht/";

    // ----------------------------------------------------------- commander units

    public static readonly UnitProfile Stormtroopers = new()
    {
        Name = "Stormtroopers", ShortName = "Strm", Faction = Wehrmacht.Faction, Tier = 1, Type = UnitType.Infantry,
        Cost = Cost(5, munitions: 1), Source = Images + "Elite_Troops_Doctrine.jpg",
        BaseStats = new UnitStats { MaxHealth = 4, Range = 2, Attacks = [AI, CloseRange] },
        Notes = "Spawn only next to an empty standard building, Slowed for their first round; one a round.",
    };

    public static readonly UnitProfile MgBunker = new()
    {
        Name = "MG Bunker", ShortName = "MGB", Faction = Wehrmacht.Faction, Tier = 1, Type = UnitType.Emplacement,
        Cost = Cost(munitions: 2), Source = Images + "Festung_Armor_Doctrine.jpg",
        BaseStats = new UnitStats { MaxHealth = 2, Range = 2, Attacks = [AI], Traits = UnitTraits.MachineGun },
        Notes = "Built next to Grenadiers, Osttruppen or Panzer Grenadiers (the tool: any Infantry with a Wrench).",
    };

    /// <summary>UNVERIFIED: 4 Manpower + 1 Munitions is the price of the pair.</summary>
    public static readonly UnitProfile Osttruppen = new()
    {
        Name = "Osttruppen", ShortName = "Ost", Faction = Wehrmacht.Faction, Tier = 1, Type = UnitType.Infantry,
        Cost = Cost(4, munitions: 1), Pair = true, Source = Images + "Festung_Armor_Doctrine.jpg",
        BaseStats = new UnitStats
        {
            MaxHealth = 3, Range = 2, Attacks = [AI], Wrenches = 1, SpeedDice = 1, Traits = UnitTraits.HeroicSacrifice,
        },
        Notes = "Two separate squads for each one bought: place the second like a free unit. UNVERIFIED: the price is for the pair.",
    };

    /// <summary>UNVERIFIED: the olive "4" read as its Manpower cost.</summary>
    public static readonly UnitProfile Pak43 = new()
    {
        Name = "Pak 43 Emplacement", ShortName = "Pak", Faction = Wehrmacht.Faction, Tier = 1, Type = UnitType.Emplacement,
        Cost = Cost(4), Source = Images + "Festung_Armor_Doctrine.jpg",
        BaseStats = new UnitStats { MaxHealth = 3, Range = 4, Attacks = [AP, AP, AP] },
        Notes = "Built next to Grenadiers, Osttruppen or Panzer Grenadiers (the tool: any Infantry with a Wrench). UNVERIFIED: cost 4 Manpower.",
    };

    public static readonly UnitProfile Tiger = new()
    {
        Name = "Tiger", ShortName = "Tig", Faction = Wehrmacht.Faction, Tier = 3, Type = UnitType.HeavyVehicle,
        Cost = Cost(3, fuel: 5), Source = Images + "Festung_Armor_Doctrine.jpg",
        BaseStats = new UnitStats { MaxHealth = 6, Range = 2, Attacks = [AP, AP, AP, AI], DefenseDice = 1 },
    };

    // ----------------------------------------------------------- commanders

    public static readonly Commander EliteTroops = new("Elite Troops Doctrine", "Long-range Grenadiers, Stormtroopers, veteran Panzer Grenadiers.",
    [
        Tier(1, "Elite Troops Doctrine", 1,
            "LMG-42: The Grenadiers HE Munitions upgrade in addition now also gives a +1 Range upgrade when purchased.",
            new UpgradeChange(Only(Wehrmacht.Grenadiers), 1) { Adds = PlusRange }),
        Tier(2, "Stormtroopers", 2,
            "Stormtroopers: These spawn adjacent to any standard empty building with Slow the first round. Limit one per round.",
            new UnitAccess(Stormtroopers),
            new SpawnOption(Only(Stormtroopers), SpawnPlace.NextToEmptyBuilding, Stormtroopers.Cost) { Only = true }),
        Tier(3, "G43 Rifles", 3,
            "Grenadiers, Stormtroopers, and Panzer Grenadiers can gain an AI Damage upgrade for 2 Munitions. One Grenadier " +
            "spawns with this upgrade for free.",
            new ExtraUpgrade(Only(Wehrmacht.Grenadiers, Stormtroopers, Wehrmacht.PanzerGrenadiers), Munitions(2, Add(AI))),
            new FreeUnit(Wehrmacht.Grenadiers) { Slots = [2] }) with { RequiresBuilding = 2 },
        Tier(4, "Veteran Panzer Grenadiers", 4,
            "All Panzer Grenadiers gain their XP Defense die upgrade and both of their AP Munitions upgrades for free. One " +
            "spawns for free.",
            new FreeUpgrade(Only(Wehrmacht.PanzerGrenadiers)) { All = true }, new FreeUnit(Wehrmacht.PanzerGrenadiers)) with { RequiresBuilding = 2 },
    ]) { Faction = Wehrmacht.Faction, Source = Images + "Elite_Troops_Doctrine.jpg" };

    public static readonly Commander Festung = new("Festung Armor Doctrine", "MG Bunkers, Osttruppen, the Pak 43 and the Tiger.",
    [
        Tier(1, "Festung Armor Doctrine", 1,
            "MG Bunker: Grenadiers, Osttruppen, and Panzer Grenadiers may construct MG Bunkers for 2 Munitions.",
            new UnitAccess(MgBunker)),
        Tier(2, "Osttruppen", 3,
            "Osttruppen Squads: Two separate squads spawn for each one purchased. One pair spawns for free.",
            new UnitAccess(Osttruppen), new FreeUnit(Osttruppen), new FreeUnit(Osttruppen)),
        Tier(3, "Pak 43 Emplacement", 1, "Grenadiers, Osttruppen, and Panzer Grenadiers can construct a Pak 43 Emplacement.",
            new UnitAccess(Pak43)),
        Tier(4, "Tiger Call-In", 5, "One spawns for free.", new UnitAccess(Tiger), new FreeUnit(Tiger)) with { RequiresBuilding = 3 },
    ]) { Faction = Wehrmacht.Faction, Source = Images + "Festung_Armor_Doctrine.jpg" };

    public static readonly Commander Jaeger = new("Jaeger Infantry Doctrine", "Camouflage, a light barrage, Hull Down, veteran Ostwinds.",
    [
        Tier(1, "Jaeger Infantry Doctrine", 3,
            "Ambush Training: Infantry can upgrade to Camouflage. One Grenadier or MG42 spawns with Camouflage for free.",
            new ExtraUpgrade(UnitFilter.Infantry, Munitions(3, Camouflage)),
            new FreeUnit(Only(Wehrmacht.Grenadiers, Wehrmacht.Mg42Team)) { Slots = [2] }),
        Tier(2, "Panzerwerfer Light Barrage", 1,
            "At the start of your Maneuver Phase spend your very first 1 CP and 1 Munitions to target any 1 hex for 1 HE in " +
            "the Damage Phase.",
            Strike(1, 1, 1, HE)),
        Tier(3, "Hull Down", 1,
            "Grenadiers, Osttruppen, and Panzer Grenadiers may spend 1 CP to surround an adjacent Vehicle in sandbags, giving " +
            "the vehicle 2 Defense dice until the vehicle moves. When it moves, the sandbags are destroyed.",
            new TableOnly("Hull Down: spend the CP and add the vehicle's 2 Defense dice by hand until it moves.")),
        Tier(4, "Veteran Ostwinds", 4, "Ostwinds gain their XP and Muntions upgrades. One spawns for free.",
            new FreeUpgrade(Only(Wehrmacht.Ostwind)) { All = true }, new FreeUnit(Wehrmacht.Ostwind)) with { RequiresBuilding = 3 },
    ]) { Faction = Wehrmacht.Faction, Source = Images + "Jaeger_Infantry_Doctrine.jpg" };

    public static readonly Commander Mechanized = new("Mechanized Doctrine", "Fast infantry, MG42 armored cars, smoke.",
    [
        Tier(1, "Mechanized Doctrine", 1,
            "Mechanized Infantry: Grenadiers, and Panzer Grenadiers can upgrade to gain a +1 Speed die.",
            new ExtraUpgrade(Only(Wehrmacht.Grenadiers, Wehrmacht.PanzerGrenadiers), Munitions(2, Speed))),
        Tier(2, "MG42 Armored Cars", 4,
            "All Sd.Kfz. 222s gain their Munitions AI Damage upgrade and may still purchase their Munitions Defense die " +
            "upgrade. One spawns for free.",
            new FreeUpgrade(Only(Wehrmacht.SdKfz222)) { Upgrades = [new(1, 0)], OthersBuyable = true },
            new FreeUnit(Wehrmacht.SdKfz222)) with { RequiresBuilding = 2 },
        Tier(3, "Smoke Canisters", 2, "Vehicles may pay 2 Munitions to Smoke their hex at the beginning of the Damage Phase.",
            Smoke("Vehicles, 2 Munitions")),
        Tier(4, "Mechanized 222 Surge", 5, "One Sd.Kfz. 222 and One Panzer Grenadier spawn for free.",
            new FreeUnit(Wehrmacht.SdKfz222), new FreeUnit(Wehrmacht.PanzerGrenadiers)) with { RequiresBuilding = 2 },
    ]) { Faction = Wehrmacht.Faction, Source = Images + "Mechanized_Doctrine.jpg" };

    public static readonly Commander Panzerkorps = new("Panzerkorps Doctrine", "A cheaper Panzer Korps, smoke, a vehicle rush.",
    [
        Tier(1, "Panzerkorps Doctrine", 3,
            "German Industry: The Panzer Korp Building costs 2 less fuel. (Tier 3) One Kubelwagen spawns for free.",
            new PriceChange(Cost(fuel: -2)) { BuildingTier = 3 }, new FreeUnit(Wehrmacht.Kubelwagen)),
        Tier(2, "Smoke Canisters", 2, "Vehicles may pay 2 Munitions to Smoke their hex at the beginning of the Damage Phase.",
            Smoke("Vehicles, 2 Munitions")),
        Tier(3, "Armor Blitzkrieg", 1,
            "At the start of your Maneuver Phase spend your very first 1 CP and 3 Munitions for all Vehicles to make an " +
            "immediate free Move as if they were spending a Speed die.",
            GroupMove(UnitFilter.Vehicles, 1, 3)),
        Tier(4, "Elite Sturmpanzer", 5, "Sturmpanzers no longer have slow. One spawns for free.",
            new StatChange(Only(Wehrmacht.Brummbar), RemoveSlow), new FreeUnit(Wehrmacht.Brummbar)) with { RequiresBuilding = 3 },
    ]) { Faction = Wehrmacht.Faction, Source = Images + "Panzer_Korp_Doctrine.jpg" };

    public static readonly Commander Spearhead = new("Spearhead Doctrine", "Spotting light vehicles, incendiary mortars, bombs, the Tiger.",
    [
        Tier(1, "Spearhead Doctrine", 1, "Recon in Force: Light Vehicles can gain +2 Sight and Spot Camo for 2 Munitions.",
            new ExtraUpgrade(UnitFilter.Of(UnitKind.LightVehicle, "Light Vehicles"), Munitions(2, SightAndSpotsCamo))),
        Tier(2, "Incendiary Mortars", 3, "Mortar XP Flame upgrade now only costs 1 XP. One spawns for free.",
            new UpgradeChange(Only(Wehrmacht.MortarTeam), 0) { CostDelta = -1 }, new FreeUnit(Wehrmacht.MortarTeam)) with { RequiresBuilding = 2 },
        Tier(3, "Fragmentation Bomb", 1,
            "At the start of your Maneuver Phase spend your very first 2 CP and 2 Munitions to target 3 consecutive hexes. In " +
            "the Damage Phase, each hex takes 2 HE damage.",
            Strike(2, 2, 3, HE, HE)),
        Tier(4, "Tiger Call-In", 5, "One spawns for free.", new UnitAccess(Tiger), new FreeUnit(Tiger)) with { RequiresBuilding = 3 },
    ]) { Faction = Wehrmacht.Faction, Source = Images + "Spearhead_Doctrine.jpg" };

    public static readonly IReadOnlyList<Commander> All = [EliteTroops, Festung, Jaeger, Mechanized, Panzerkorps, Spearhead];
}
