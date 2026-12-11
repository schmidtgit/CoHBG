using CohBoardGame.Model.Units;
using static CohBoardGame.Model.Content.BoardIcons;
using static CohBoardGame.Model.Content.CommanderCards;

namespace CohBoardGame.Model.Content;

/// <summary>DAK core-set commanders, from <c>data/commanders/dak/</c> (docs/commanders/dak.md).</summary>
public static class DakCommanders
{
    private const string Images = "data/commanders/dak/";

    // ----------------------------------------------------------- commander units

    /// <summary>Its HE is indirect (owner).</summary>
    public static readonly UnitProfile Panzerpioneer = new()
    {
        Name = "Panzerpioneer", ShortName = "PzP", Faction = Dak.Faction, Tier = 1, Type = UnitType.Infantry,
        Cost = Cost(4, munitions: 1), Source = Images + "Defensive_Warfare.jpg",
        BaseStats = new UnitStats { MaxHealth = 5, Range = 3, Attacks = [Indirect(HE)], Wrenches = 2 },
        Notes = "May construct MG Bunkers.",
    };

    public static readonly UnitProfile MgBunker = WehrmachtCommanders.MgBunker with
    {
        Faction = Dak.Faction, Source = Images + "Defensive_Warfare.jpg",
        Notes = "Built by Panzerpioneers (the tool: any Infantry with a Wrench).",
    };

    public static readonly UnitProfile Howitzer105 = new()
    {
        Name = "105 Howitzer", ShortName = "105", Faction = Dak.Faction, Tier = 3, Type = UnitType.LightVehicle,
        Cost = Cost(4), Source = Images + "Defensive_Warfare.jpg",
        BaseStats = new UnitStats
        {
            MaxHealth = 4, Range = 5, Attacks = [Indirect(HE), Indirect(HE), Indirect(HE)], SpeedDice = 1, Slow = 1,
            Traits = UnitTraits.SetsUp,
        },
        Notes = "Has Firing Arc and Setup like a Weapon Team.",
    };

    public static readonly UnitProfile Guastatori = new()
    {
        Name = "Guastatori", ShortName = "Gua", Faction = Dak.Faction, Tier = 1, Type = UnitType.Infantry,
        Cost = Cost(4, munitions: 1), Source = Images + "Desert_Skorpion.jpg",
        BaseStats = new UnitStats { MaxHealth = 4, Range = 2, Attacks = [AI, AI], Wrenches = 2 },
        TableOnlyRule = "When targeting an Emplacement or Infantry in a Building, its AI damage becomes Flame damage, except during Assaults.",
    };

    public static readonly UnitProfile Semovente = new()
    {
        Name = "Semovente Assault Gun", ShortName = "Sem", Faction = Dak.Faction, Tier = 2, Type = UnitType.HeavyVehicle,
        Cost = Cost(2, fuel: 3), Source = Images + "Italian_Coastal.jpg",
        BaseStats = new UnitStats { MaxHealth = 2, Range = 3, Attacks = [Fixed(AP), Fixed(AP)] },
        TableOnlyRule = "Picks either damage type each attack: 2 fixed AP (the tool's dice) or 2 fixed HE (swap them by hand).",
    };

    public static readonly UnitProfile Artillery210 = new()
    {
        Name = "210/22 Artillery Emplacement", ShortName = "210", Faction = Dak.Faction, Tier = 1, Type = UnitType.Emplacement,
        Cost = Cost(5), Source = Images + "Italian_Coastal.jpg",
        BaseStats = new UnitStats { MaxHealth = 4, Range = 6, Attacks = [Indirect(HE), Indirect(HE), Indirect(HE)] },
        Notes = "Constructed by Panzerjaegers, Guastatori and Panzerpioneers (the tool: any Infantry with a Wrench).",
    };

    public static readonly UnitProfile Kradschutzen = new()
    {
        Name = "Kradschützen", ShortName = "Krad", Faction = Dak.Faction, Tier = 1, Type = UnitType.LightVehicle,
        Cost = Cost(2, fuel: 1), Source = Images + "Italian_Combined_Armor.jpg",
        BaseStats = new UnitStats { MaxHealth = 2, Range = 2, Attacks = [AI], SpeedDice = 2, Traits = UnitTraits.Capture },
        TableOnlyRule = "When moving at 2 Health, it may lose 1 Health to place 1 Infantry (Health 1, no tray, Heroic Sacrifice; it " +
                        "spots but cannot spend CP or fire) on the hex it is leaving.",
    };

    public static readonly UnitProfile Bersaglieri = new()
    {
        Name = "Bersaglieri Squad", ShortName = "Ber", Faction = Dak.Faction, Tier = 1, Type = UnitType.Infantry,
        Cost = Cost(4, munitions: 1), Source = Images + "Italian_Combined_Arms.jpg",
        BaseStats = new UnitStats { MaxHealth = 3, Range = 3, Attacks = [AI, AI], DefenseDice = 1 },
        TableOnlyRule = "When spending a first CP cube, it may Move for free as if it is spending a Speed die if it is leaving a " +
                        "Transport or Spawn area.",
    };

    public static readonly UnitProfile Flammpanzer = Dak.PanzerIII with
    {
        Name = "Flammpanzer III", ShortName = "FlPz", Chassis = Dak.PanzerIII.Name, Source = Images + "Armored_Warfare_Support.jpg",
        BaseStats = Dak.PanzerIII.BaseStats with { Attacks = [Flame, AI] },
        Notes = "A Panzer III with Flame instead of AP (Panzer III chassis): one Flame die for its one AP die.",
    };

    private static readonly UpgradeEffect BredaAndBolster = new() { Name = "Breda and Bolster (+2 Health, +1 Sight)", AddHealth = 2, AddSight = 1 };

    // ----------------------------------------------------------- commanders

    public static readonly Commander ArmoredAirpower = new("Armored Airpower Support", "Salvage kits, Panzer Storm, Stukas, veteran Panzer IIIs.",
    [
        Tier(1, "Armored Airpower Support", 1, "Salvage Kits: You may spend 2 Munitions in place of 1 Fuel during the Purchase Phase.",
            Exchange(new ResourceTrade(Cost(munitions: 2), Cost(fuel: 1)))),
        Tier(2, "Panzer Storm", 4,
            "When spending a first CP cube on a Vehicle, you can pay 2 Munitions to Move it again for free as if it is " +
            "spending a Speed die. One StuG D spawns for free.",
            SpeedBoost(UnitFilter.Vehicles, munitions: 2), new FreeUnit(Dak.StugIIID)) with { RequiresBuilding = 2 },
        Tier(3, "Stuka JU-87 Anti-Tank Loiter", 1,
            "At the start of your Maneuver Phase spend your very first 2 CP and 2 Munitions to target 3 consecutive hexes. In " +
            "the Damage Phase, each hex takes 2 AP damage.",
            Strike(2, 2, 3, AP, AP)),
        Tier(4, "Veteran Panzer IIIs", 4, "All Panzer IIIs gain their Muntions AI upgrades and a Defense die for free. One spawns for free.",
            new FreeUpgrade(Only(Dak.PanzerIII)) { Upgrades = [new(1, 0), new(2, 0)] }, new StatChange(Only(Dak.PanzerIII), Defense),
            new FreeUnit(Dak.PanzerIII)) with { RequiresBuilding = 3 },
    ]) { Faction = Dak.Faction, Source = Images + "Armored_Airpowe_Support.jpg" };

    public static readonly Commander ArmoredWarfare = new("Armored Warfare Support", "Cheap AI upgrades, Flammpanzers, veteran 88s.",
    [
        Tier(1, "Armored Warfare Support", 1,
            "Superior Fire Drills: All Flakvierlings and Panzer III AI Munitions damage upgrades cost 1 less Munitions.",
            new UpgradeChange(Only(Dak.Flakvierling), 1) { CostDelta = -1 },
            new UpgradeChange(Only(Dak.PanzerIII), 1) { CostDelta = -1 },
            new UpgradeChange(Only(Dak.PanzerIII), 2) { CostDelta = -1 }),
        Tier(2, "Flammpanzer IIIs", 1,
            "Panzer IIIs may spawn as a Flammpanzer III, losing their AP damage to gain a Flame Damage instead. Uses the Panzer " +
            "III Chassis.",
            new UnitAccess(Flammpanzer)) with { RequiresBuilding = 3 },
        Tier(3, "Battlefield Salvage", 4,
            "Whenever you lose a unit, you may choose to gain a resource in place of an XP. One Flammpanzer III spawns for free.",
            new TableOnly("Battlefield Salvage: take a resource instead of the XP for a lost unit by hand."), new FreeUnit(Flammpanzer)),
        Tier(4, "Veteran Gunners", 4,
            "All 88mm FLAK Guns gain their Muntions Health upgrade, remove Slow, and their AP damage upgrade for free. One spawns for free.",
            new FreeUpgrade(Only(Dak.Flak88)) { All = true }, new FreeUnit(Dak.Flak88)) with { RequiresBuilding = 3 },
    ]) { Faction = Dak.Faction, Source = Images + "Armored_Warfare_Support.jpg" };

    public static readonly Commander DefensiveWarfare = new("Defensive Warfare", "Panzerpioneers, bunkers, howitzers, prepared positions.",
    [
        Tier(1, "Defensive Warfare", 1, "Panzerpioneer. May construct MG Bunkers for 2 Munitions.",
            new UnitAccess(Panzerpioneer, MgBunker)),
        Tier(2, "Recon Tractor", 3,
            "SdKfz 250 Half-Tracks can gain +2 Sight and Spot Camo for 2 Munitions. (Cannot be purchased with the Mortar " +
            "Conversion) One Panzerpioneer spawns for free.",
            new ExtraUpgrade(Only(Dak.SdKfz250), Munitions(2, SightAndSpotsCamo)) { ExcludesSlot = 1 }, new FreeUnit(Panzerpioneer)),
        Tier(3, "105 Howitzer Support", 1, "Has Firing Arc and Setup like a Weapon Team.", new UnitAccess(Howitzer105)) with { RequiresBuilding = 3 },
        Tier(4, "Prepared Positions", 3,
            "At the start of your Maneuver Phase spend your very first 1 CP and 1 Munitions for all of your Emplacements and " +
            "Vehicle Weapon Teams to gain Camouflage and a Defense die this round. One 105 Howitzer spawns for free.",
            RoundBuff(new UnitFilter("Emplacements and Vehicle Weapon Teams")
                {
                    AnyOf = [UnitFilter.Of(UnitKind.Emplacement, "Emplacements"), UnitFilter.Of(UnitKind.VehicleWeaponTeam, "Vehicle Weapon Teams")],
                },
                new UpgradeEffect { Name = "Camouflage and +1 Defense", AddTraits = UnitTraits.Camouflage, AddDefenseDice = 1 }, 1, 1),
            new FreeUnit(Howitzer105)) with { RequiresBuilding = 3 },
    ]) { Faction = Dak.Faction, Source = Images + "Defensive_Warfare.jpg" };

    public static readonly Commander DesertSkorpion = new("Desert Skorpion", "Guastatori, a Nebelwerfer barrage, radio half-tracks.",
    [
        Tier(1, "Desert Skorpion", 3,
            "Guastatori: When targeting an Emplacement or Infantry in a Building, its AI damage becomes Flame damage, except " +
            "during Assaults. One spawns for free.",
            new UnitAccess(Guastatori), new FreeUnit(Guastatori)),
        Tier(2, "Nebelwerfer Light Barrage", 1,
            "At the start of your Maneuver Phase spend your very first 1 CP and 1 Munitions to target any 1 hex for 1 HE in the " +
            "Damage Phase.",
            Strike(1, 1, 1, HE)),
        Tier(3, "250/3 Funkpanzerwagen", 4,
            "SdKfz 250 Half-Tracks can now Spawn Infantry inside but have no Manpower discount and Slow the first round if not " +
            "in the Spawn Area. (Not compatible with the Mortar Conversion.) One spawns for free.",
            new TableOnly("Funkpanzerwagen: Infantry spawning into a half-track outside the Spawn Area is placed by hand."),
            new FreeUnit(Dak.SdKfz250)),
        Tier(4, "105 Howitzer Support", 1, "Has Firing Arc and Setup like a Weapon Team.", new UnitAccess(Howitzer105)) with { RequiresBuilding = 3 },
    ]) { Faction = Dak.Faction, Source = Images + "Desert_Skorpion.jpg" };

    public static readonly Commander ItalianCoastal = new("Italian Coastal", "The Coastal Wall, Semoventi, Panzerjaegers, heavy artillery.",
    [
        Tier(1, "Italian Coastal", 1,
            "Coastal Wall: All Infantry gain a Defense die when in a hex with a barricade, even when Assaulted. This stacks " +
            "with barricade cover providing +1 additional Defense die. (This does not apply when Assaulting).",
            new SituationalDefense(UnitFilter.Infantry, DefenseSituation.InBarricade, 1) { StacksWithCover = true }),
        Tier(2, "Semovente Assault Gun", 1, "Picks either damage type each attack.", new UnitAccess(Semovente)) with { RequiresBuilding = 2 },
        Tier(3, "Coastal Reserves", 3,
            "Panzerjaegers can now purchase a +2 Health upgrade for 3 Munitions. One Panzerjaeger with the +2 Health upgrade " +
            "spawns for free.",
            new ExtraUpgrade(Only(Dak.Panzerjaeger), Munitions(3, new UpgradeEffect { Name = "+2 Health", AddHealth = 2 })),
            new FreeUnit(Dak.Panzerjaeger) { Slots = [3] }),
        Tier(4, "210/22 Artillery Emplacement", 3,
            "Constructed by Panzerjaegers, Guastatori, and Panzerpioneers. One spawns next to any of these Infantry for free.",
            new UnitAccess(Artillery210), new FreeUnit(Artillery210)),
    ]) { Faction = Dak.Faction, Source = Images + "Italian_Coastal.jpg" };

    public static readonly Commander ItalianCombinedArmor = new("Italian Combined Armor", "Transfer depots, Kradschützen, camouflaged Semoventi.",
    [
        Tier(1, "Italian Combined Armor", 1, "Transfer Depots: Pay 1 Fuel for Vehicles to cost 1 less Manpower this Supply Phase.",
            PurchaseDiscount(UnitFilter.Vehicles, Cost(fuel: 1), Cost(1))),
        Tier(2, "Kradschützen Call-In", 3,
            "When moving at 2 Health, it may lose 1 Health to place 1 Infantry on the hex it is leaving with Heroic Sacrifice. " +
            "It spots, but cannot spend CP or fire. One spawns for free.",
            new UnitAccess(Kradschutzen), new FreeUnit(Kradschutzen)),
        Tier(3, "Semovente Assault Gun", 1, "Picks either damage type each attack.", new UnitAccess(Semovente)) with { RequiresBuilding = 2 },
        Tier(4, "Camouflage Netting", 5, "All Semovente gain Camouflage for free. One Kradschützen and Semovente spawn for free.",
            new StatChange(Only(Semovente), Camo), new FreeUnit(Kradschutzen), new FreeUnit(Semovente)) with { RequiresBuilding = 2 },
    ]) { Faction = Dak.Faction, Source = Images + "Italian_Combined_Armor.jpg" };

    public static readonly Commander ItalianCombinedArms = new("Italian Combined Arms", "Kradschützen, Bersaglieri, howitzers.",
    [
        Tier(1, "Italian Combined Arms", 1,
            "Kradschützen: When moving at 2 Health, it may lose 1 Health to place 1 Infantry on the hex it is leaving with " +
            "Heroic Sacrifice. It spots, but cannot spend CP or fire.",
            new UnitAccess(Kradschutzen)),
        Tier(2, "Bersaglieri Squad", 3,
            "When spending a first CP cube, it may Move for free as if it is spending a Speed die if it is leaving a Transport " +
            "or Spawn area. One spawns for free.",
            new UnitAccess(Bersaglieri), new FreeUnit(Bersaglieri)),
        Tier(3, "Breda and Bolster", 1, "Bersaglieri can pay 4 Munitions to gain 2 Health and a Sight die.",
            new ExtraUpgrade(Only(Bersaglieri), Munitions(4, BredaAndBolster))),
        Tier(4, "105 Howitzer Support", 4, "One Bersaglieri spawns with the Breda and Bolster upgrade for free.",
            new UnitAccess(Howitzer105), new FreeUnit(Bersaglieri) { Slots = [0] }) with { RequiresBuilding = 3 },
    ]) { Faction = Dak.Faction, Source = Images + "Italian_Combined_Arms.jpg" };

    public static readonly Commander ItalianFieldEngineers = new("Italian Field Engineers", "Guastatori, Hold the Line, Command Tigers.",
    [
        Tier(1, "Italian Field Engineers", 1,
            "Guastatori: When targeting an Emplacement or Infantry in a Building, its AI damage becomes Flame damage, except " +
            "during Assaults.",
            new UnitAccess(Guastatori)),
        Tier(2, "Hold the Line", 3,
            "Infantry gain +2 Defense dice when within 1 hex of an ally Controlled Point, including when Assaulted or " +
            "Assaulting. (Does not apply in buildings, or stack with other cover.) One Guastatori spawns for free.",
            new SituationalDefense(UnitFilter.Infantry, DefenseSituation.NearOwnPoint, 2) { NotInBuildings = true },
            new FreeUnit(Guastatori)),
        Tier(3, "Smoke and Cover", 1,
            "All Guastatori gain a Defense die, and during the Damage Phase after they are the target of a Machine Gun Pin they " +
            "can choose to Smoke their hex instead of attacking. (Breaks pin if smoke blocks MG line of sight)",
            new StatChange(Only(Guastatori), Defense), new TableOnly("Smoke once pinned, instead of attacking: the Damage Phase has no window for it; place the smoke by hand (Sandbox tools), and lift the pin if the machine gun is not adjacent.")),
        Tier(4, "Counter Offensive", 5,
            "Command Tigers gain their +2 Sight Spots Camo upgrade for free. Whenever you do not have a Command Tiger in play, " +
            "one Spawns for free during the purchase step.",
            new FreeUpgrade(Only(Dak.CommandTiger)) { Upgrades = [new(1, 0)] }, new FreeUnit(Dak.CommandTiger) { Recurring = true }) with { RequiresBuilding = 3 },
    ]) { Faction = Dak.Faction, Source = Images + "Italian_FIeld_Engineers.jpg" };

    public static readonly IReadOnlyList<Commander> All =
    [
        ArmoredAirpower, ArmoredWarfare, DefensiveWarfare, DesertSkorpion, ItalianCoastal, ItalianCombinedArmor, ItalianCombinedArms,
        ItalianFieldEngineers,
    ];
}
