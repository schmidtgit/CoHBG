using System.Collections.Immutable;
using CohBoardGame.Model.Map;
using CohBoardGame.Model.Units;

namespace CohBoardGame.Model.Content;

/// <summary>How far the rules engine enforces a commander tier (docs/RULES.md CMD-3).</summary>
public enum SupportLevel : byte
{
    /// <summary>The rules engine enforces all of it.</summary>
    Modelled,

    /// <summary>
    /// The tool shows the card text and applies what it can (units, free units, stat changes); the player applies the
    /// rest with Adjust (sandbox).
    /// </summary>
    TableOnly,
}

/// <summary>Broad unit kinds a commander card names ("all Infantry", "Vehicles", "weapon teams").</summary>
public enum UnitKind : byte
{
    Any,
    Infantry,
    Vehicle,
    LightVehicle,
    HeavyVehicle,
    Emplacement,
    WeaponTeam,

    /// <summary>A vehicle that sets up like a weapon team (88mm, 105 Howitzer, mortar half-track).</summary>
    VehicleWeaponTeam,
}

/// <summary>
/// Which of the team's units an effect is for: a kind, a list of profiles, or both (and, for units on the board, a
/// trait they must have now, e.g. "Infantry with Heroic Sacrifice"). <see cref="AnyOf"/> joins several filters.
/// </summary>
public sealed record UnitFilter(string Text)
{
    public UnitKind Kind { get; init; }

    /// <summary>These profiles only (empty: any of the kind).</summary>
    public ImmutableArray<UnitProfile> Units { get; init; } = [];

    /// <summary>Only units bought from this Tier Building or lower (null: any).</summary>
    public int? MaxTier { get; init; }

    /// <summary>A unit on the board must have this trait now (e.g. Heroic Sacrifice).</summary>
    public UnitTraits Trait { get; init; }

    /// <summary>Matches when any of these does (instead of the fields above).</summary>
    public ImmutableArray<UnitFilter> AnyOf { get; init; } = [];

    public static UnitFilter Of(string text, params UnitProfile[] units) => new(text) { Units = [.. units] };

    public static UnitFilter Of(UnitKind kind, string text) => new(text) { Kind = kind };

    public static readonly UnitFilter Infantry = Of(UnitKind.Infantry, "Infantry");
    public static readonly UnitFilter Vehicles = Of(UnitKind.Vehicle, "Vehicles");
    public static readonly UnitFilter WeaponTeams = Of(UnitKind.WeaponTeam, "weapon teams");
    public static readonly UnitFilter Emplacements = Of(UnitKind.Emplacement, "Emplacements");

    /// <summary>A kind of unit, as printed (a <see cref="Trait"/> is not checked: it depends on the unit).</summary>
    public bool Matches(UnitProfile profile) => AnyOf.IsEmpty ? Fits(profile, null) : AnyOf.Any(f => f.Matches(profile));

    /// <summary>A unit on the board: its profile, and what it has now (traits, setting up).</summary>
    public bool Matches(Unit unit) => AnyOf.IsEmpty ? Fits(unit.Profile, unit.Stats) : AnyOf.Any(f => f.Matches(unit));

    private bool Fits(UnitProfile profile, UnitStats? now)
    {
        if (!Units.IsEmpty && !Units.Contains(profile))
            return false;
        if (MaxTier is { } tier && profile.Tier > tier)
            return false;
        var stats = now ?? profile.BaseStats;
        if (now is not null && Trait != UnitTraits.None && !stats.Has(Trait))
            return false;
        return Kind switch
        {
            UnitKind.Infantry => profile.Type == UnitType.Infantry,
            UnitKind.Vehicle => profile.Type.IsVehicle(),
            UnitKind.LightVehicle => profile.Type == UnitType.LightVehicle,
            UnitKind.HeavyVehicle => profile.Type == UnitType.HeavyVehicle,
            UnitKind.Emplacement => profile.Type == UnitType.Emplacement,
            UnitKind.WeaponTeam => profile.IsWeaponTeam,
            UnitKind.VehicleWeaponTeam => profile.Type.IsVehicle() && stats.Has(UnitTraits.SetsUp),
            _ => true,
        };
    }

    public override string ToString() => Text;
}

/// <summary>One thing a commander tier does. A tier is a list of these (<see cref="CommanderTier.Effects"/>).</summary>
public abstract record CommanderEffect
{
    /// <summary>Whether the rules engine enforces this effect.</summary>
    public virtual SupportLevel Support => SupportLevel.Modelled;
}

/// <summary>The team may buy these units once the tier is unlocked (they appear in the buy menu).</summary>
public sealed record UnitAccess(ImmutableArray<UnitProfile> Units) : CommanderEffect
{
    public UnitAccess(params UnitProfile[] units) : this(ImmutableArray.Create(units))
    {
    }

    /// <summary>Table-only when one of the units has a printed rule the engine does not apply.</summary>
    public override SupportLevel Support =>
        Units.Any(u => u.TableOnlyRule.Length > 0) ? SupportLevel.TableOnly : SupportLevel.Modelled;
}

/// <summary>The universal commanders' free units, as the owner described them (kept for their tiers).</summary>
public enum FreeUnitKind : byte
{
    /// <summary>One Infantry unit of the player's choice (from a built Tier Building).</summary>
    Infantry,

    /// <summary>One Infantry unit with all its upgrades (an "OR" upgrade: the player picks the option).</summary>
    UpgradedInfantry,

    /// <summary>One vehicle of the player's choice from the Tier 1 or Tier 2 building.</summary>
    Vehicle,
}

/// <summary>
/// A unit placed for free when the tier is unlocked (like a purchase: from a built Tier Building, within the limits,
/// on a hex it could be bought on). The player picks among <see cref="Units"/> (the faction's units and the
/// commander's). <see cref="Recurring"/>: also whenever none of it is in play, in the purchase step.
/// </summary>
public sealed record FreeUnit(UnitFilter Units) : CommanderEffect
{
    public FreeUnit(UnitProfile unit) : this(UnitFilter.Of(unit.Name, unit))
    {
    }

    /// <summary>It comes with every upgrade printed on its row (the player picks each "OR").</summary>
    public bool AllUpgrades { get; init; }

    /// <summary>It comes with these upgrade slots bought (e.g. a Universal Carrier with both Flame upgrades).</summary>
    public ImmutableArray<int> Slots { get; init; } = [];

    /// <summary>It comes with this extra (a commander upgrade, e.g. Camouflage).</summary>
    public UpgradeEffect? Adds { get; init; }

    /// <summary>Whenever the team has none of these in play, one more may be placed for free in the purchase step.</summary>
    public bool Recurring { get; init; }

    /// <summary>
    /// It comes by the team's <see cref="SpawnOption"/> for it, wherever it is placed (a free Paratrooper): it gets the
    /// option's Slow and counts towards its limit a round, so it waits while that round's drop is used.
    /// </summary>
    public bool Drop { get; init; }
}

/// <summary>
/// A lasting change to the team's units of a kind, those in play and those spawned later (<see cref="NewOnly"/>: only
/// those spawned after the unlock): Health, Defense, Speed, Slow, Sight, CP limit, traits, dice.
/// </summary>
public sealed record StatChange(UnitFilter Units, UpgradeEffect Change) : CommanderEffect
{
    public bool NewOnly { get; init; }
}

/// <summary>
/// Printed upgrades the team's units of a kind get for free: each <c>(slot, option)</c> in <see cref="Upgrades"/>, or
/// every slot's first option with <see cref="All"/>. With <see cref="OthersBuyable"/> the slot's other options can still
/// be bought ("may still purchase their Speed die upgrade").
/// </summary>
public sealed record FreeUpgrade(UnitFilter Units) : CommanderEffect
{
    public ImmutableArray<PurchasedUpgrade> Upgrades { get; init; } = [];
    public bool All { get; init; }
    public bool OthersBuyable { get; init; }
    public bool NewOnly { get; init; }
}

/// <summary>A new upgrade the team's units of a kind may buy (after their printed ones).</summary>
public sealed record ExtraUpgrade(UnitFilter Units, UnitUpgrade Upgrade) : CommanderEffect
{
    /// <summary>It cannot be bought with this printed upgrade slot, nor that slot with it ("not with the Mortar Conversion").</summary>
    public int? ExcludesSlot { get; init; }
}

/// <summary>
/// A printed upgrade slot of the team's units of a kind costs <see cref="CostDelta"/> more (negative: less), and/or
/// gives <see cref="Adds"/> as well (with <see cref="Option"/>: only that option). Units that already bought it get
/// <see cref="Adds"/> too.
/// </summary>
public sealed record UpgradeChange(UnitFilter Units, int Slot) : CommanderEffect
{
    public int CostDelta { get; init; }
    public int? Option { get; init; }
    public UpgradeEffect? Adds { get; init; }
}

/// <summary>The team's units of a kind (or, with <see cref="BuildingTier"/>, that Tier Building) cost <see cref="Delta"/> more (negative: less).</summary>
public sealed record PriceChange(ResourceAmounts Delta) : CommanderEffect
{
    public UnitFilter? Units { get; init; }
    public int? BuildingTier { get; init; }
}

/// <summary>When a situational Defense bonus applies.</summary>
public enum DefenseSituation : byte
{
    /// <summary>Whenever cover gives the unit dice (not while assaulting); stacks with that cover.</summary>
    InCover,

    /// <summary>Next to an own Heavy Vehicle (while assaulting: the assaulted hex is next to it).</summary>
    NextToOwnHeavyVehicle,

    /// <summary>Within 1 hex of a point (flag) the team controls.</summary>
    NearOwnPoint,

    /// <summary>While the unit is assaulting.</summary>
    Assaulting,

    /// <summary>In a hex with a barricade (sandbags, owner), also when assaulted, not while assaulting.</summary>
    InBarricade,
}

/// <summary>
/// Extra Defense dice for the team's units of a kind in a situation. Unless it <see cref="StacksWithCover"/>, it is cover:
/// the better of it and other cover counts, also when assaulted or assaulting; <see cref="NotInBuildings"/>: none in a
/// building.
/// </summary>
public sealed record SituationalDefense(UnitFilter Units, DefenseSituation When, int Dice) : CommanderEffect
{
    public bool StacksWithCover { get; init; }
    public bool NotInBuildings { get; init; }
}

/// <summary>
/// No Fire production: a unit of the kind standing on a resource point its team holds may take a No Fire die (1 action)
/// to raise that point's income by 1 of its resource; it cannot fire until it drops the die (1 action).
/// </summary>
public sealed record Production(UnitFilter Units) : CommanderEffect;

/// <summary>Where a <see cref="SpawnOption"/> lets a unit appear.</summary>
public enum SpawnPlace : byte
{
    /// <summary>Any hex the team sees that is not a building and not impassable.</summary>
    VisibleNonBuilding,

    /// <summary>Next to an empty standard (not bunker, not cathedral) building hex.</summary>
    NextToEmptyBuilding,
}

/// <summary>
/// The team's units of a kind may also spawn at <see cref="Place"/> for <see cref="Price"/>, with <see cref="Slow"/> (1 or
/// 2) for their first round, at most <see cref="PerRound"/> a round. <see cref="Only"/>: they spawn only this way.
/// </summary>
public sealed record SpawnOption(UnitFilter Units, SpawnPlace Place, ResourceAmounts Price) : CommanderEffect
{
    public int Slow { get; init; } = 1;
    public int PerRound { get; init; } = 1;
    public bool Only { get; init; }
}

/// <summary>What a paid ability does.</summary>
public enum AbilityKind : byte
{
    /// <summary>Heal (repair) 1 Health of a unit of the kind.</summary>
    Heal,

    /// <summary>A unit of the kind, when first activated this round, gets a Speed Die for the round.</summary>
    SpeedBoost,

    /// <summary>Every unit of the kind gets a Speed Die for the round, to move at once.</summary>
    GroupMove,

    /// <summary>Off-map damage on hexes, dealt in the Damage Phase (CMD-3: no vision, no XP, no non-building cover or Frontal Armor).</summary>
    Strike,

    /// <summary>A hex and its neighbours are seen by the team this round (and camouflage there is spotted).</summary>
    Recon,

    /// <summary>Every unit of the kind gets <see cref="Ability.Buff"/> for the round.</summary>
    RoundBuff,

    /// <summary>A unit of the kind drops to the ground: heavy cover from every side this round, even assaulted; no more CP, moves or retreats.</summary>
    Prone,

    /// <summary>Pay one resource for another (<see cref="Ability.Trades"/>).</summary>
    Exchange,

    /// <summary>Units of the kind cost <see cref="Ability.Discount"/> less for the rest of this Supply Phase.</summary>
    PurchaseDiscount,

    /// <summary>A unit of the kind fills its hex with smoke until the round ends (<see cref="Rules.Smoke"/>).</summary>
    Smoke,
}

/// <summary>When an ability may be used.</summary>
public enum AbilityTiming : byte
{
    /// <summary>"At the start of your Maneuver Phase spend your very first CP": once a round, before the team's first CP.</summary>
    ManeuverStart,

    /// <summary>"When spending a first CP cube on a unit": once a round per unit, before it spends a CP.</summary>
    Activation,

    /// <summary>In the team's Maneuver turn, as a unit action.</summary>
    Maneuver,

    /// <summary>In the Supply Phase, as a purchase.</summary>
    Supply,

    /// <summary>"At the beginning of the Damage Phase", before damage is assigned: once a round per unit.</summary>
    DamageStart,
}

/// <summary>What using an ability costs: team CP (from its Maneuver turn), resources, and Health of the unit.</summary>
public sealed record AbilityCost(int Cp = 0, ResourceAmounts Resources = default, int Health = 0)
{
    public override string ToString()
    {
        var parts = new List<string>();
        if (Cp > 0) parts.Add($"{Cp} CP");
        if (Resources.Manpower > 0) parts.Add($"{Resources.Manpower} Manpower");
        if (Resources.Fuel > 0) parts.Add($"{Resources.Fuel} Fuel");
        if (Resources.Munitions > 0) parts.Add($"{Resources.Munitions} Munitions");
        if (Health > 0) parts.Add($"{Health} Health");
        return parts.Count == 0 ? "free" : string.Join(" + ", parts);
    }
}

/// <summary>
/// A paid ability: what it does (<see cref="Kind"/>), when (<see cref="When"/>), for what (<see cref="Cost"/>), and for which
/// units (<see cref="Units"/>; none for team-wide strikes, recon and trades). Used with the logged
/// <c>UseCommanderAbility</c> action.
/// </summary>
public sealed record Ability(AbilityKind Kind, AbilityTiming When, AbilityCost Cost) : CommanderEffect
{
    public UnitFilter? Units { get; init; }

    /// <summary>Strike: hexes targeted (1, or 3 in a line).</summary>
    public int Hexes { get; init; } = 1;

    /// <summary>Strike: the dice each targeted hex takes.</summary>
    public ImmutableArray<AttackDie> Dice { get; init; } = [];

    /// <summary>RoundBuff: what each unit gets for the round (Defense dice, Camouflage).</summary>
    public UpgradeEffect? Buff { get; init; }

    /// <summary>Exchange: the trades on offer (the player picks one each time).</summary>
    public ImmutableArray<ResourceTrade> Trades { get; init; } = [];

    /// <summary>PurchaseDiscount: how much less each unit of the kind costs.</summary>
    public ResourceAmounts Discount { get; init; }

    /// <summary>Smoke: Health the unit repairs at the end of the round (Supply Phase) after it smoked its hex.</summary>
    public int Repair { get; init; }
}

/// <summary>One exchange of resources: pay <see cref="Give"/>, gain <see cref="Get"/>.</summary>
public sealed record ResourceTrade(ResourceAmounts Give, ResourceAmounts Get)
{
    public override string ToString() => $"{Show(Give)} for {Show(Get)}";

    private static string Show(ResourceAmounts r) => string.Join(" + ", new[]
    {
        r.Manpower > 0 ? $"{r.Manpower} Manpower" : null,
        r.Fuel > 0 ? $"{r.Fuel} Fuel" : null,
        r.Munitions > 0 ? $"{r.Munitions} Munitions" : null,
    }.Where(s => s is not null));
}

/// <summary>A rule with code of its own, behind a named hook (see <see cref="Rules.CommanderRules"/>).</summary>
public sealed record Special(SpecialRule Rule) : CommanderEffect;

/// <summary>The named special rules the engine has.</summary>
public enum SpecialRule : byte
{
    /// <summary>Elite Vehicle Doctrine tier 1: a free purchase swapping a vehicle's Speed Dice for a Defense die (CMD-10).</summary>
    EliteVehicle,

    /// <summary>Elite Vehicle Doctrine tier 4: the Command Panther's advance (CMD-13).</summary>
    PantherAdvance,
}

/// <summary>Card text the engine does not apply: shown, and applied by the player with Adjust (sandbox).</summary>
public sealed record TableOnly(string What) : CommanderEffect
{
    public override SupportLevel Support => SupportLevel.TableOnly;
}
