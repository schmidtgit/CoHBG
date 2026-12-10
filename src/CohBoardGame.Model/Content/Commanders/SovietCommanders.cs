using CohBoardGame.Model.Units;
using static CohBoardGame.Model.Content.BoardIcons;
using static CohBoardGame.Model.Content.CommanderCards;

namespace CohBoardGame.Model.Content;

/// <summary>Soviet core-set commanders, from <c>data/commanders/soviet/</c> (docs/commanders/soviet.md).</summary>
public static class SovietCommanders
{
    private const string Images = "data/commanders/soviet/";

    // ----------------------------------------------------------- commander units

    /// <summary>Supply Recon: the Scout Car bought for 3 Munitions; it shares the Scout Car's limit.</summary>
    public static readonly UnitProfile SupplyScoutCar = Soviet.ScoutCar with
    {
        Name = "M3A1 Scout Car (3 Munitions)", ShortName = "M3m", Cost = Cost(munitions: 3), Chassis = Soviet.ScoutCar.Name,
        Source = Images + "Assault_Tactics.jpg",
        Notes = "The Scout Car, bought for 3 Munitions (Supply Recon).",
    };

    /// <summary>NKVD Disruption: two Conscript squads for 5 Munitions (the second is placed like a free unit).</summary>
    public static readonly UnitProfile ConscriptPair = Soviet.Conscripts with
    {
        Name = "Conscripts (NKVD pair)", ShortName = "Con2", Cost = Cost(munitions: 5), Pair = true,
        Source = Images + "NKVD_Disruption_Tactics.jpg",
        Notes = "Two Conscript squads for 5 Munitions: place the second like a free unit.",
    };

    /// <summary>UNVERIFIED: its dice (read as 2 AI + 3 AP, turreted).</summary>
    public static readonly UnitProfile T3485 = new()
    {
        Name = "T-34-85 Medium Tank", ShortName = "T85", Faction = Soviet.Faction, Tier = 3, Type = UnitType.HeavyVehicle,
        Cost = Cost(3, fuel: 4), Chassis = Soviet.T34.Name, Source = Images + "Conscript_Support_Tactics.jpg",
        BaseStats = new UnitStats { MaxHealth = 4, Range = 3, Attacks = [AI, AI, AP, AP, AP] },
        Notes = "Uses the T-34 chassis. UNVERIFIED: 2 AI + 3 AP.",
    };

    public static readonly UnitProfile DShK = new()
    {
        Name = "DShK 38 HMG", ShortName = "DShK", Faction = Soviet.Faction, Tier = 1, Type = UnitType.Infantry, IsWeaponTeam = true,
        Cost = Cost(4, munitions: 1), Source = Images + "Ranged_Tactics.jpg",
        BaseStats = new UnitStats
        {
            MaxHealth = 4, Range = 3, Sight = 3, Attacks = [AI, AI],
            Traits = UnitTraits.MachineGun | UnitTraits.CannotSetUpInTransports,
        },
    };

    private static readonly UnitFilter ScoutCars = Only(Soviet.ScoutCar, SupplyScoutCar) with { Text = "Scout Cars" };

    // ----------------------------------------------------------- commanders

    public static readonly Commander ArmoredAssault = new("Armored Assault Tactics", "Recon Mode, tougher T-70s, smoke.",
    [
        Tier(1, "Armored Assault Tactics", 1,
            "Recon Mode: When spending a first CP cube on a Vehicle, you can pay 2 Munitions to Move it again for free as if " +
            "it is spending a Speed die.",
            SpeedBoost(UnitFilter.Vehicles, munitions: 2)),
        Tier(2, "T-70 Infantry Tank", 4, "All T-70s tanks gain a Defense die upgrade. One spawns for free.",
            new StatChange(Only(Soviet.T70), Defense), new FreeUnit(Soviet.T70)) with { RequiresBuilding = 2 },
        Tier(3, "Smoke Ambush", 2,
            "Vehicles may pay 2 Munitions to deploy Smoke onto their hex at the beginning of the Damage Phase.",
            Smoke("Vehicles, 2 Munitions")),
        Tier(4, "T-80 Two Man Turret", 4,
            "All T-70s tanks gain a +1 Health upgrade and an AI Damage upgrade. One spawns for free.",
            new StatChange(Only(Soviet.T70), Health.Plus(Add(AI))), new FreeUnit(Soviet.T70)) with { RequiresBuilding = 2 },
    ]) { Faction = Soviet.Faction, Source = Images + "Armored_Assault_Tactics.jpg" };

    public static readonly Commander AssaultTactics = new("Assault Tactics", "Producing Scout Cars and fast T-34s.",
    [
        Tier(1, "Assault Tactics", 1,
            "For 1 CP Scout Cars can toggle 'No Fire' mode during the Maneuver Phase to generate +1 of a Capture Point resource " +
            "hex that it is on during the collection step of the Supply Phase.",
            new Production(ScoutCars)),
        Tier(2, "Supply Recon", 3, "Scout Cars may be purchased for 3 Munitions. One Spawns for free.",
            new UnitAccess(SupplyScoutCar), new FreeUnit(Soviet.ScoutCar)),
        Tier(3, "T-34 Wave", 4, "All T-34s gain their Munitions AI upgrade and a Speed die for free. One spawns for free.",
            new FreeUpgrade(Only(Soviet.T34)) { Upgrades = [new(1, 0)] }, new StatChange(Only(Soviet.T34), Speed),
            new FreeUnit(Soviet.T34)) with { RequiresBuilding = 3 },
        Tier(4, "Ramming Maneuver", 1,
            "Assaulting T-34s deal 2 AP damage to any enemy on the Assaulted hex during the Damage Phase. Assaulting T-34s may " +
            "pick a different target with their AP turret damage.",
            new TableOnly("Ramming: an assaulting T-34's 2 extra AP on the assaulted hex are assigned by hand.")),
    ]) { Faction = Soviet.Faction, Source = Images + "Assault_Tactics.jpg" };

    public static readonly Commander ConscriptSupport = new("Conscript Support Tactics", "Bigger Conscripts that hit the dirt, the T-34-85.",
    [
        Tier(1, "Conscript Support Tactics", 3,
            "Conscripts now spawn with their 2 extra squad member Munitions Upgrades. One spawns for free.",
            new FreeUpgrade(Only(Soviet.Conscripts)) { Upgrades = [new(1, 0), new(2, 0)], NewOnly = true }, new FreeUnit(Soviet.Conscripts)),
        Tier(2, "Hit The Dirt", 1,
            "Conscripts may spend 1 CP to drop to the ground, gaining Heavy Cover this round even if Assaulted. The unit cannot " +
            "spend CP, Move or Retreat this round. (Cannot be used in a building.)",
            Prone(Only(Soviet.Conscripts))),
        Tier(3, "Rapid Conscription", 2,
            "At the start of your Maneuver Phase spend your very first 2 CP and 1 Munitions. This round for each damage dealt " +
            "to your Infantry units gain 1 Manpower.",
            new TableOnly("Rapid Conscription: pay 2 CP + 1 Munitions, then add 1 Manpower per damage to your Infantry by hand.")),
        Tier(4, "T-34-85 Medium Tank", 4, "Uses the T34 Chassis. One spawns for free.",
            new UnitAccess(T3485), new FreeUnit(T3485)) with { RequiresBuilding = 3 },
    ]) { Faction = Soviet.Faction, Source = Images + "Conscript_Support_Tactics.jpg" };

    public static readonly Commander EliteArtillery = new("Elite Artillery Tactics", "Recon, cheap mortar shells, fast T-34s.",
    [
        Tier(1, "Elite Artillery Tactics", 1,
            "At the start of your Maneuver Phase spend your very first 1 CP and 1 Munitions to place an EYE die on any hex. " +
            "That hex, and all adjacent hexes, are visible to your team this round. Spots Camo.",
            Recon(1, 1)),
        Tier(2, "Veteran Mortars", 3,
            "Mortar Teams HE damage Munitions upgrade now costs 2 less Munitions. One Mortar Spawns for free.",
            new UpgradeChange(Only(Soviet.MortarTeam), 1) { CostDelta = -2 }, new FreeUnit(Soviet.MortarTeam)),
        Tier(3, "T-34 Wave", 2, "All T-34s gain their Munitions AI upgrade and a Speed die for free.",
            new FreeUpgrade(Only(Soviet.T34)) { Upgrades = [new(1, 0)] }, new StatChange(Only(Soviet.T34), Speed)) with { RequiresBuilding = 3 },
        Tier(4, "Wave and Shell", 5, "One Mortar and one T-34 spawns for free.",
            new FreeUnit(Soviet.MortarTeam), new FreeUnit(Soviet.T34)) with { RequiresBuilding = 3 },
    ]) { Faction = Soviet.Faction, Source = Images + "Elite_Artillery_Tactics.jpg" };

    public static readonly Commander Nkvd = new("NKVD Disruption Tactics", "Conscript waves, a Forward HQ, the IL-2.",
    [
        Tier(1, "NKVD Disruption Tactics", 3, "Two Conscript squads can Spawn for 5 Munitions. One Conscript spawns for free.",
            new UnitAccess(ConscriptPair), new FreeUnit(Soviet.Conscripts)),
        Tier(2, "Forward HQ", 2,
            "Conscripts can convert an adjacent empty standard building to an emplacement. Infantry can Spawn adjacent to it " +
            "with Slow the first round. (Limit 1 at a time.)",
            new TableOnly("Forward HQ: turning a building into an emplacement (2 Manpower; Health 3, Reinforce, Retreat Point, a spawn point) is done by hand.")),
        Tier(3, "IL-2 Anti-Tank Strike", 1,
            "At the start of your Maneuver Phase spend your very first 2 CP and 2 Munitions to target 3 consecutive hexes. In " +
            "the Damage Phase, each hex takes 2 AP damage.",
            Strike(2, 2, 3, AP, AP)),
        Tier(4, "Veteran SU-85s", 4,
            "All SU-85s gain their XP and Munitions upgrades, and no longer have slow. One spawns for free.",
            new FreeUpgrade(Only(Soviet.Su85)) { All = true }, new StatChange(Only(Soviet.Su85), RemoveSlow),
            new FreeUnit(Soviet.Su85)) with { RequiresBuilding = 3 },
    ]) { Faction = Soviet.Faction, Source = Images + "NKVD_Disruption_Tactics.jpg" };

    public static readonly Commander Ranged = new("Soviet Ranged Tactics", "Cheap sniper rounds, the DShK, camouflaged AT guns.",
    [
        Tier(1, "Soviet Ranged Tactics", 1, "Sniper Munitions upgrade choice of AI or AP damage now cost 2 less Munitions.",
            new UpgradeChange(Only(Soviet.Sniper), 1) { CostDelta = -2 }),
        Tier(2, "DShK 38 HMG", 3, "One spawns for free.", new UnitAccess(DShK), new FreeUnit(DShK)),
        Tier(3, "Anti-Tank Ambush Tactics", 4, "All Anti-Tank Guns gain Camouflage. One spawns for free.",
            new StatChange(Only(Soviet.AtGun76), Camo), new FreeUnit(Soviet.AtGun76)) with { RequiresBuilding = 2 },
        Tier(4, "Veteran SU76 Assault Guns", 2, "All SU76s gain their XP Speed die and Munition Health upgrades.",
            new FreeUpgrade(Only(Soviet.Su76)) { All = true }) with { RequiresBuilding = 3 },
    ]) { Faction = Soviet.Faction, Source = Images + "Ranged_Tactics.jpg" };

    public static readonly IReadOnlyList<Commander> All = [ArmoredAssault, AssaultTactics, ConscriptSupport, EliteArtillery, Nkvd, Ranged];
}
