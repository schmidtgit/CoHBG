using System.Collections.Immutable;
using CohBoardGame.Model.Hexes;
using CohBoardGame.Model.Map;

namespace CohBoardGame.Model.Units;

/// <summary>A kind of unit, as printed on a Building Board / Commander card. Shared by all its instances.</summary>
public sealed record UnitProfile
{
    public required string Name { get; init; }

    /// <summary>A few letters for a counter on the board.</summary>
    public string ShortName { get; init; } = "";

    public required UnitType Type { get; init; }

    public string Faction { get; init; } = "";

    /// <summary>The Tier Building Board it is bought from (1-3).</summary>
    public int Tier { get; init; } = 1;

    /// <summary>Price to spawn it (Manpower and Fuel).</summary>
    public ResourceAmounts Cost { get; init; }

    /// <summary>At most this many may be in play at once (e.g. the US Major), or null for no limit.</summary>
    public int? MaxInPlay { get; init; }

    /// <summary>The upgrades printed on its row: usually one XP and one Munitions upgrade.</summary>
    public ImmutableArray<UnitUpgrade> Upgrades { get; init; } = [];

    /// <summary>For units of this tier, this emplacement is a spawn point (OKW Tier Buildings): spawn adjacent with Slow.</summary>
    public int? SpawnPointForTier { get; init; }

    /// <summary>An emplacement that only a builder with this ability can construct (OKW Flak Gun: Sturmpioneers).</summary>
    public UnitTraits RequiredBuilder { get; init; }

    /// <summary>Price cut for Infantry spawned into this transport in the round it spawned (SdKfz 250: 2 Manpower).</summary>
    public ResourceAmounts PassengerSpawnDiscount { get; init; }

    /// <summary>Printed abilities the rules model does not apply (shown to the player).</summary>
    public string Notes { get; init; } = "";

    /// <summary>
    /// A commander unit's printed rule the engine does not apply (the player applies it with Adjust); empty when every
    /// printed rule is modelled. Makes the tier giving the unit Table-only (CMD-3).
    /// </summary>
    public string TableOnlyRule { get; init; } = "";

    /// <summary>
    /// Vehicles that share a chassis share the vehicle limit ("Uses the Sherman Chassis"); empty: its own. See
    /// <see cref="Rules.Purchasing.VehicleLimit"/>.
    /// </summary>
    public string Chassis { get; init; } = "";

    /// <summary>Buying one spawns two separate squads (Osttruppen): the second is placed like a commander's free unit.</summary>
    public bool Pair { get; init; }

    /// <summary>Where the card came from (commander units: the card image), for the owner's checks.</summary>
    public string Source { get; init; } = "";

    /// <summary>
    /// Mortar, MG and AT gun teams: Infantry that spawn packed up and must set up (1 CP) to fire,
    /// and pack up (1 CP) to move.
    /// </summary>
    public bool IsWeaponTeam { get; init; }

    public required UnitStats BaseStats { get; init; }

    /// <summary>Weapon Teams, units that set up like them and damage-dealing Emplacements must be set up to fire.</summary>
    public bool RequiresSetUp => IsWeaponTeam || BaseStats.Has(UnitTraits.SetsUp) || (Type == UnitType.Emplacement && !BaseStats.Attacks.IsEmpty);
}

/// <summary>Commander abilities that give a unit a Speed Die (each once a round per unit).</summary>
[Flags]
public enum SpeedGrant : byte
{
    None = 0,
    /// <summary>Panther Advance (Elite Vehicle Doctrine tier 4).</summary>
    Advance = 1 << 0,
    /// <summary>A speed boost: "when spending a first CP cube on X, pay ... to move it again".</summary>
    Boost = 1 << 1,
    /// <summary>A group move: "all X make an immediate free Move".</summary>
    GroupMove = 1 << 2,
}

/// <summary>Status dice on a unit.</summary>
[Flags]
public enum UnitStatus : ushort
{
    None = 0,
    /// <summary>Packed up / No Fire: cannot fire. A Weapon Team can only move while it has this.</summary>
    NoFire = 1 << 0,
    /// <summary>Pinned Infantry cannot assign damage, neutralize or capture. Removed in the Supply Phase.</summary>
    Pinned = 1 << 1,
    /// <summary>Retreating Infantry cannot attack, capture, build, spend CP or be reinforced.</summary>
    Retreating = 1 << 2,
    /// <summary>The unit sits on an enemy-held hex (or a defense it cannot normally enter) it is assaulting.</summary>
    Assaulting = 1 << 4,
    /// <summary>Slow for its first round, e.g. after spawning next to a veteran US Major (one CP less).</summary>
    Slowed = 1 << 3,
    /// <summary>Double Slow for its first round (a commander's paradrop: two CP less).</summary>
    DoubleSlowed = 1 << 5,
    /// <summary>Dropped to the ground this round (Defensive Stance, Hit the Dirt): heavy cover, no CP, no moves or retreats.</summary>
    Prone = 1 << 6,
    /// <summary>Smoked its hex with a smoke that also repairs it at the end of the round (Vehicle Crew Repairs).</summary>
    SmokeRepair = 1 << 7,
    /// <summary>
    /// Its building was destroyed in the Damage Phase: it retreats out of it before the Supply Phase (BLD-6,
    /// <see cref="Log.LeaveBuilding"/>).
    /// </summary>
    MustLeaveBuilding = 1 << 8,
}

/// <summary>
/// One unit on the board. Immutable: change it with <c>with</c> and store it back with
/// <see cref="State.GameState.Put"/>, which keeps the occupancy rules.
/// </summary>
public sealed record Unit
{
    public required UnitId Id { get; init; }

    public required PlayerId Owner { get; init; }

    public required TeamId Team { get; init; }

    public required UnitProfile Profile { get; init; }

    /// <summary>Current stats: profile stats with purchased upgrades applied.</summary>
    public required UnitStats Stats { get; init; }

    /// <summary>Current health (Infantry: figures in the tray). Can reach 0 before removal in Damage Phase step 5.</summary>
    public required int Health { get; init; }

    /// <summary>The hex it stands on; null while carried in a transport.</summary>
    public HexCoord? Hex { get; init; }

    /// <summary>The transport carrying it, if any.</summary>
    public UnitId? CarriedBy { get; init; }

    /// <summary>
    /// The flat side it faces. Always set for heavy vehicles; set for Weapon Teams and Emplacements
    /// when they set up (it fixes their Firing Arc). Null for units that fire in every direction.
    /// </summary>
    public HexDirection? Facing { get; init; }

    public UnitStatus Status { get; init; }

    /// <summary>CP spent on this unit this round.</summary>
    public int CpSpent { get; init; }

    /// <summary>Speed Dice used this round.</summary>
    public int SpeedDiceUsed { get; init; }

    /// <summary>Emplacements this unit has constructed this round (one per Wrench).</summary>
    public int ConstructionsThisRound { get; init; }

    /// <summary>The round it was spawned in (0 when placed outside a <see cref="State.Game"/>).</summary>
    public int SpawnedInRound { get; init; }

    /// <summary>Upgrades bought for this unit (already applied to <see cref="Stats"/>), and those its commander gave it.</summary>
    public ImmutableArray<PurchasedUpgrade> PurchasedUpgrades { get; init; } = [];

    private readonly ImmutableArray<UnitUpgrade> _upgrades;

    /// <summary>
    /// The upgrades it may buy: its profile's, as its team's commander changed them (cheaper, giving more, an option given
    /// away), then the commander's extra ones. Stamped by <see cref="Rules.CommanderRules.Stamp"/>.
    /// </summary>
    public ImmutableArray<UnitUpgrade> Upgrades
    {
        get => _upgrades.IsDefault ? Profile.Upgrades : _upgrades;
        init => _upgrades = value;
    }

    /// <summary>Keys of the commander effects already applied to this unit (so each applies once).</summary>
    public ImmutableArray<int> CommanderEffects { get; init; } = [];

    /// <summary>Stat changes its commander made (already in <see cref="Stats"/>; kept for <see cref="UnitUpgrades.BoardStats"/>).</summary>
    public ImmutableArray<UpgradeEffect> CommanderStats { get; init; } = [];

    /// <summary>A commander ability's change for this round only (in <see cref="Stats"/> until the round ends).</summary>
    public UpgradeEffect? RoundBonus { get; init; }

    /// <summary>
    /// Commander effects on this unit. Team-wide tiers are stamped on every unit they apply to (and on units spawned
    /// later) by <see cref="State.GameState"/>; per-unit ones (Elite Vehicle conversion) are bought. See
    /// <see cref="Rules.CommanderRules"/>.
    /// </summary>
    public CommanderBonus Bonuses { get; init; }

    /// <summary>
    /// Infantry Doctrine tier 2: the unit took a No Fire die to raise the production of this resource by one (it
    /// cannot fire); null while it is not producing. See <see cref="Rules.CommanderRules.Production"/>.
    /// </summary>
    public ResourceType? Production { get; init; }

    /// <summary>
    /// Speed Dice a commander ability gave it (the Command Panther's advance, a speed boost, a group move). Used like
    /// printed Speed Dice; gone when the round ends, those of a group move already at the end of the team's turn
    /// (<see cref="ExpiringSpeedDice"/>).
    /// </summary>
    public int GrantedSpeedDice { get; init; }

    /// <summary>
    /// The commander abilities that gave it a Speed Die this round: each is once a round per unit, even after a group
    /// move's die expired at the end of the turn.
    /// </summary>
    public SpeedGrant SpeedGrants { get; init; }

    public bool Has(SpeedGrant grant) => (SpeedGrants & grant) == grant;

    /// <summary>
    /// Of <see cref="GrantedSpeedDice"/>, those a group move gave ("all Infantry make an immediate free Move"): used in
    /// that turn, before or after CP, or gone at the end of the team's turn (owner).
    /// </summary>
    public int ExpiringSpeedDice { get; init; }

    public bool Has(CommanderBonus bonus) => (Bonuses & bonus) == bonus;

    public UnitType Type => Profile.Type;

    public bool Has(UnitStatus status) => (Status & status) == status;

    public Unit With(UnitStatus status, bool on) => this with { Status = on ? Status | status : Status & ~status };

    /// <summary>Must be set up to fire (it may gain or lose this through upgrades).</summary>
    public bool RequiresSetUp =>
        Profile.IsWeaponTeam || Stats.Has(UnitTraits.SetsUp) || (Type == UnitType.Emplacement && !Stats.Attacks.IsEmpty);

    /// <summary>Set up and able to fire (for units that need setting up).</summary>
    public bool IsSetUp => RequiresSetUp && !Has(UnitStatus.NoFire);

    public bool IsDestroyed => Health <= 0;

    public override string ToString() => $"{Id} {Profile.Name} [{Team}] hp {Health}/{Stats.MaxHealth} at {(object?)Hex ?? $"in {CarriedBy}"}";
}
