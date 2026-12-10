using CohBoardGame.Model.Units;
using static CohBoardGame.Model.Content.BoardIcons;
using static CohBoardGame.Model.Content.CommanderCards;

namespace CohBoardGame.Model.Content;

/// <summary>OKW core-set commanders, from <c>data/commanders/okw/</c> (docs/commanders/okw.md).</summary>
public static class OkwCommanders
{
    private const string Images = "data/commanders/okw/";

    // ----------------------------------------------------------- commander units

    /// <summary>UNVERIFIED: range 3 with minimum range 2 (one grey crosshair), and its cost (red circle read as Munitions).</summary>
    public static readonly UnitProfile Panzerfusilier = new()
    {
        Name = "Panzerfüsilier", ShortName = "PzF", Faction = Okw.Faction, Tier = 1, Type = UnitType.Infantry,
        Cost = Cost(4, munitions: 1), Source = Images + "Breakthrough_Doctrine.jpg",
        BaseStats = new UnitStats { MaxHealth = 4, Range = 3, MinRange = 2, Attacks = [AP, AP], SpeedDice = 1 },
        Notes = "UNVERIFIED: minimum range 2 and cost 4 Manpower + 1 Munitions.",
    };

    public static readonly UnitProfile Kettenkrad = new()
    {
        Name = "Kettenkrad", ShortName = "Kett", Faction = Okw.Faction, Tier = 1, Type = UnitType.LightVehicle,
        Cost = Cost(2, fuel: 1), Source = Images + "Elite_Armored_Doctrine.jpg",
        BaseStats = new UnitStats
        {
            MaxHealth = 1, Range = 0, SpeedDice = 2,
            Traits = UnitTraits.Camouflage | UnitTraits.HeroicSacrifice | UnitTraits.Capture,
        },
    };

    public static readonly UnitProfile Puma = new()
    {
        Name = "Puma", ShortName = "Puma", Faction = Okw.Faction, Tier = 2, Type = UnitType.LightVehicle,
        Cost = Cost(2, fuel: 3), Source = Images + "Firestorm_Doctrine.jpg",
        BaseStats = new UnitStats { MaxHealth = 3, Range = 3, Attacks = [AP, AP, AI], SpeedDice = 1 },
    };

    /// <summary>UNVERIFIED: its HE is direct (the guide: it "cannot shoot over buildings").</summary>
    public static readonly UnitProfile LeFH18 = new()
    {
        Name = "LeFH 18 Artillery", ShortName = "LeFH", Faction = Okw.Faction, Tier = 1, Type = UnitType.Emplacement,
        Cost = Cost(munitions: 4), RequiredBuilder = UnitTraits.FlakGunBuilder, Source = Images + "Fortifications_Doctrine.jpg",
        BaseStats = new UnitStats { MaxHealth = 3, Range = 5, Attacks = [HE, HE] },
        Notes = "Built by Sturmpioneers. UNVERIFIED: its HE is direct, not indirect.",
    };

    public static readonly UnitProfile VeteranLeFH18 = LeFH18 with
    {
        Name = "Veteran LeFH 18 Artillery", ShortName = "vLeFH", Source = Images + "Scavenge_Doctrine.jpg",
        BaseStats = LeFH18.BaseStats with { Attacks = [HE, HE, HE] },
        Notes = "Built by Sturmpioneers; the LeFH 18 with its HE upgrade. UNVERIFIED: its HE is direct.",
    };

    /// <summary>UNVERIFIED: the boxed AP icon read as a 4th AP die; the olive "4" as its Manpower cost.</summary>
    public static readonly UnitProfile VeteranPak43 = new()
    {
        Name = "Veteran Pak 43", ShortName = "vPak", Faction = Okw.Faction, Tier = 1, Type = UnitType.Emplacement,
        Cost = Cost(4), RequiredBuilder = UnitTraits.FlakGunBuilder, Source = Images + "Fortifications_Doctrine.jpg",
        BaseStats = new UnitStats { MaxHealth = 3, Range = 4, Attacks = [AP, AP, AP, AP] },
        Notes = "Built by Sturmpioneers. UNVERIFIED: 4 AP (3 + its AP upgrade) and cost 4 Manpower.",
    };

    /// <summary>UNVERIFIED: same cost and upgrades as the Volksgrenadiers.</summary>
    public static readonly UnitProfile StG44Volksgrenadiers = Okw.Volksgrenadiers with
    {
        Name = "StG44 Volksgrenadiers", ShortName = "StG", Source = Images + "Grand_Offense_Doctrine.jpg",
        BaseStats = Okw.Volksgrenadiers.BaseStats with { Attacks = [AI, AI], DefenseDice = 0 },
        Notes = "UNVERIFIED: the Volksgrenadiers' cost and upgrades.",
    };

    public static readonly UnitProfile JaegerRecon = new()
    {
        Name = "Jaeger Recon Squad", ShortName = "Jäg", Faction = Okw.Faction, Tier = 1, Type = UnitType.Infantry,
        Cost = Cost(3), Source = Images + "Scavenge_Doctrine.jpg",
        BaseStats = new UnitStats
        {
            MaxHealth = 4, Range = 2, Sight = 4, Attacks = [AI], Traits = UnitTraits.Camouflage | UnitTraits.SpotsCamo,
        },
    };

    // ----------------------------------------------------------- commanders

    public static readonly Commander Breakthrough = new("Breakthrough Doctrine", "Heroic infantry and cheaper Panthers.",
    [
        Tier(1, "Breakthrough Doctrine", 1,
            "They will not die old: Pay 3 Munitions to upgrade an Infantry with Heroic Sacrifice. All Infantry with Heroic " +
            "Sacrifice gain +1 Defense die when Assaulting.",
            new ExtraUpgrade(UnitFilter.Infantry, Munitions(3, HeroicSacrifice)),
            new SituationalDefense(UnitFilter.Infantry with { Text = "Infantry with Heroic Sacrifice", Trait = UnitTraits.HeroicSacrifice },
                DefenseSituation.Assaulting, 1) { StacksWithCover = true }),
        Tier(2, "Panzerfüsilier", 3, "One spawns for free.", new UnitAccess(Panzerfusilier), new FreeUnit(Panzerfusilier)),
        Tier(3, "Breakthrough Tactics", 3,
            "At the start of your Maneuver Phase spend your very first 1 CP and 3 Munitions for all Infantry to make an " +
            "immediate free Move as if they were spending a Speed die. One Volksgrenadier spawns for free.",
            GroupMove(UnitFilter.Infantry, 1, 3), new FreeUnit(Okw.Volksgrenadiers)),
        Tier(4, "Panther Reinforcements", 2, "Panthers cost 1 less manpower and 1 less fuel.",
            new PriceChange(Cost(-1, -1)) { Units = Only(Okw.Panther) }) with { RequiresBuilding = 3 },
    ]) { Faction = Okw.Faction, Source = Images + "Breakthrough_Doctrine.jpg" };

    public static readonly Commander EliteArmored = new("Elite Armored Doctrine", "Kettenkrads, tougher Luchs and a vehicle rush.",
    [
        Tier(1, "Elite Armored Doctrine", 1, "Kettenkrad.", new UnitAccess(Kettenkrad)),
        Tier(2, "Heavy Luchs", 4,
            "All Luchs tanks gain their Defense die Munitions upgrade and may still purchase their Munitions Speed die " +
            "upgrade. One spawns for free.",
            new FreeUpgrade(Only(Okw.Luchs)) { Upgrades = [new(1, 1)], OthersBuyable = true }, new FreeUnit(Okw.Luchs)) with { RequiresBuilding = 2 },
        Tier(3, "Grand Assault", 4,
            "At the start of your Maneuver Phase spend your very first 1 CP and 3 Munitions for all Vehicles to make an " +
            "immediate free Move as if they were spending a Speed die. One Kettenkrad spawns for free.",
            GroupMove(UnitFilter.Vehicles, 1, 3), new FreeUnit(Kettenkrad)),
        Tier(4, "Sturmtiger Reinforcements", 2, "Sturmtigers cost 2 less fuel.",
            new PriceChange(Cost(fuel: -2)) { Units = Only(Okw.Sturmtiger) }) with { RequiresBuilding = 3 },
    ]) { Faction = Okw.Faction, Source = Images + "Elite_Armored_Doctrine.jpg" };

    public static readonly Commander Firestorm = new("Firestorm Doctrine", "Flamethrowers, Pumas and veteran Stukas.",
    [
        Tier(1, "Firestorm Doctrine", 2, "Flammenwerfer 35: Equip a Sturmpioneer squad with a flamethrower.",
            new ExtraUpgrade(Only(Okw.Sturmpioneers), Munitions(4, Add(Flame)))),
        Tier(2, "Kettenkrad Call-In", 1, "Kettenkrad.", new UnitAccess(Kettenkrad)),
        Tier(3, "Puma Call-In", 4, "One spawns for free.", new UnitAccess(Puma), new FreeUnit(Puma)) with { RequiresBuilding = 2 },
        Tier(4, "Rocket Support", 4, "Stuka Halftracks gain their XP and Munitions upgrades for free. One spawns for free.",
            new FreeUpgrade(Only(Okw.StukaHalftrack)) { All = true }, new FreeUnit(Okw.StukaHalftrack)) with { RequiresBuilding = 2 },
    ]) { Faction = Okw.Faction, Source = Images + "Firestorm_Doctrine.jpg" };

    public static readonly Commander Fortifications = new("Fortifications Doctrine", "Camouflaged guns and artillery.",
    [
        Tier(1, "Fortifications Doctrine", 1,
            "At the start of your Maneuver Phase spend your very first 1 CP and 1 Munitions for all of your Flak, Pak 43, " +
            "and LeFH 18 Artillery Emplacements to gain Camouflage this round.",
            RoundBuff(Only(Okw.FlakGun, VeteranPak43, LeFH18, VeteranLeFH18) with { Text = "Flak, Pak 43 and LeFH 18 emplacements" }, Camo, 1, 1)),
        Tier(2, "LeFH 18 Artillery", 1, "Sturmpioneers can construct an artillery emplacement for 4 Munitions.", new UnitAccess(LeFH18)),
        Tier(3, "Scout Luchs", 4,
            "All Luchs tanks gain their Speed die Munitions upgrade and may still purchase their Munitions Defense die " +
            "upgrade. One spawns for free.",
            new FreeUpgrade(Only(Okw.Luchs)) { Upgrades = [new(1, 0)], OthersBuyable = true }, new FreeUnit(Okw.Luchs)) with { RequiresBuilding = 2 },
        Tier(4, "Veteran Pak 43", 4,
            "Sturmpioneers can construct a Veteran Pak 43 Emplacement, which has an AP upgrade. One spawns for free adjacent " +
            "to a Sturmpioneer.",
            new UnitAccess(VeteranPak43), new FreeUnit(VeteranPak43)),
    ]) { Faction = Okw.Faction, Source = Images + "Fortifications_Doctrine.jpg" };

    public static readonly Commander GrandOffense = new("Grand Offense Doctrine", "StG44 infantry, Pumas and HEAT shells.",
    [
        Tier(1, "Grand Offense Doctrine", 1,
            "Volksgrenadiers can now spawn as StG44 Rifle Volksgrenadiers with 1 additional AI damage, but no longer have a " +
            "Defense die.",
            new UnitAccess(StG44Volksgrenadiers)),
        Tier(2, "Puma Call-In", 1, "Puma.", new UnitAccess(Puma)) with { RequiresBuilding = 2 },
        Tier(3, "Kettenkrad Engineers", 3, "Kettenkrads can Repair and build Battlefield Defenses. One spawns for free.",
            new UnitAccess(Kettenkrad), new StatChange(Only(Kettenkrad), new UpgradeEffect { Name = "Wrench", AddWrenches = 1 }),
            new FreeUnit(Kettenkrad)),
        Tier(4, "HEAT Shells", 5, "Pumas and Panthers may pay 3 Munitions for an AP damage upgrade. One Panther spawns for free.",
            new ExtraUpgrade(Only(Puma, Okw.Panther), Munitions(3, Add(AP))), new FreeUnit(Okw.Panther)) with { RequiresBuilding = 3 },
    ]) { Faction = Okw.Faction, Source = Images + "Grand_Offense_Doctrine.jpg" };

    public static readonly Commander Scavenge = new("Scavenge Doctrine", "Manpower for fuel, Jaegers, Pumas, veteran artillery.",
    [
        Tier(1, "Scavenge Doctrine", 1,
            "Thorough Salvage: You may spend 2 Manpower in the place of 1 Fuel or 2 Munitions during the Purchase Phase.",
            Exchange(new ResourceTrade(Cost(2), Cost(fuel: 1)), new ResourceTrade(Cost(2), Cost(munitions: 2)))),
        Tier(2, "Jaeger Recon Squad", 3, "Spots Camo. One spawns for free.", new UnitAccess(JaegerRecon), new FreeUnit(JaegerRecon)),
        Tier(3, "Puma Call-In", 4, "One spawns for free.", new UnitAccess(Puma), new FreeUnit(Puma)) with { RequiresBuilding = 2 },
        Tier(4, "Veteran LeFH 18 Artillery", 2, "Sturmpioneers can construct a veteran artillery emplacement with a HE upgrade.",
            new UnitAccess(VeteranLeFH18)),
    ]) { Faction = Okw.Faction, Source = Images + "Scavenge_Doctrine.jpg" };

    public static readonly IReadOnlyList<Commander> All = [Breakthrough, EliteArmored, Firestorm, Fortifications, GrandOffense, Scavenge];
}
