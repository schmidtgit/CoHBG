using System.Collections.Immutable;

namespace CohBoardGame.Model.Units;

/// <summary>
/// One damage die a unit places when it attacks (one icon in the Attack column).
/// </summary>
/// <param name="Type">The damage type.</param>
/// <param name="Fixed">
/// Non-turreted (straight arrow): only targets inside the unit's forward Firing Arc. Matters for heavy
/// vehicles; Weapon Teams and Emplacements are always limited to their arc.
/// </param>
/// <param name="Indirect">Indirect HE (curved arrow): fires over Buildings, Destroyed Buildings and Smoke. Still needs spotting.</param>
/// <param name="CloseRange">Close Range Firepower: AI at range 1 only (and in Assaults); not affected by range upgrades.</param>
public readonly record struct AttackDie(DamageType Type, bool Fixed = false, bool Indirect = false, bool CloseRange = false);

/// <summary>Abilities printed in a unit's Bonus column or granted by upgrades.</summary>
[Flags]
public enum UnitTraits
{
    None = 0,
    /// <summary>Vehicle that can capture (Infantry and Emplacements always can).</summary>
    Capture = 1 << 0,
    /// <summary>Vehicle that can carry one Infantry unit.</summary>
    Transport = 1 << 1,
    /// <summary>Heals adjacent allied Infantry (or carried Infantry) by 1 in the Supply Phase.</summary>
    Reinforce = 1 << 3,
    /// <summary>Only targetable when an enemy is adjacent or a Spots Camo unit sees it.</summary>
    Camouflage = 1 << 4,
    /// <summary>Spots Camouflaged units within sight (the icon's +2 Sight belongs in <see cref="UnitStats.Sight"/>).</summary>
    SpotsCamo = 1 << 5,
    /// <summary>Awards no VP when destroyed.</summary>
    HeroicSacrifice = 1 << 6,
    /// <summary>Adjacent non-Building hexes are Retreat Points for allies.</summary>
    RetreatPoint = 1 << 7,
    /// <summary>Machine gun: pins its target, has Overwatch when set up.</summary>
    MachineGun = 1 << 8,
    /// <summary>HE Splash: HE also hits every unit on hexes adjacent to the target hex.</summary>
    HeSplash = 1 << 9,
    CannotSetUpInBuildings = 1 << 10,
    CannotSetUpInTransports = 1 << 11,
    /// <summary>Spends 1 CP to toggle between firing and capturing (e.g. T70).</summary>
    FireCaptureToggle = 1 << 12,
    /// <summary>Allied Infantry may spawn adjacent to it (with Slow for their first round), e.g. a veteran US Major.</summary>
    SpawnPoint = 1 << 13,
    /// <summary>"Has Firing Arc and Setup like a Weapon Team" (e.g. 88mm Flak, Flakvierling, mortar half-track).</summary>
    SetsUp = 1 << 14,
    /// <summary>Anti-aircraft (the plane-target icon): matters for commander air abilities, not modelled yet.</summary>
    AntiAircraft = 1 << 15,
    /// <summary>Strafing Fire: targets two units adjacent to each other (Centaur AA). Not applied automatically.</summary>
    StrafingFire = 1 << 16,
    /// <summary>Can construct OKW Flak Gun emplacements (Sturmpioneers).</summary>
    FlakGunBuilder = 1 << 17,
    /// <summary>Can be converted into an OKW Tier Building (SWS Supply Truck).</summary>
    ConvertsIntoTierBuilding = 1 << 18,
}

/// <summary>
/// A unit's numbers: what is printed on its Building Board row, plus any purchased upgrades.
/// </summary>
public sealed record UnitStats
{
    /// <summary>Default sight range of every unit.</summary>
    public const int DefaultSight = 2;

    /// <summary>Most CP a unit may spend in one round before Slow.</summary>
    public const int MaxCpPerRound = 3;

    public required int MaxHealth { get; init; }

    public int Sight { get; init; } = DefaultSight;

    /// <summary>Maximum attack range (number of range icons).</summary>
    public required int Range { get; init; }

    /// <summary>Closest range it may attack at (greyed-out range icons). Mortars 2, snipers 3.</summary>
    public int MinRange { get; init; } = 1;

    public ImmutableArray<AttackDie> Attacks { get; init; } = [];

    public UnitTraits Traits { get; init; }

    /// <summary>Wrench icons: battlefield defenses per CP, emplacements per Supply Phase, repairs.</summary>
    public int Wrenches { get; init; }

    /// <summary>Speed Dice: each is one free action per round (a move, setting up, building), used before any CP.</summary>
    public int SpeedDice { get; init; }

    /// <summary>Slow icons: each lowers the per-round CP limit by one.</summary>
    public int Slow { get; init; }

    /// <summary>
    /// Extra static Defense Dice every Damage Phase, from any direction: defense upgrades (white shield) and the
    /// black shield bonus (e.g. Brummbar). Stacks with cover and Frontal Armor.
    /// </summary>
    public int DefenseDice { get; init; }

    /// <summary>CP a round above the usual 3 (a commander's "may spend 4 CP per round").</summary>
    public int ExtraCp { get; init; }

    public int CpLimit => Math.Max(0, MaxCpPerRound + ExtraCp - Slow);

    public bool Has(UnitTraits trait) => (Traits & trait) == trait;

    /// <summary>Value equality, comparing the attack dice in order (records compare arrays by reference).</summary>
    public bool SameAs(UnitStats other) =>
        this with { Attacks = [] } == other with { Attacks = [] } && Attacks.SequenceEqual(other.Attacks);
}
