using System.Diagnostics.CodeAnalysis;
using CohBoardGame.Model.Hexes;
using CohBoardGame.Model.Map;
using CohBoardGame.Model.Units;

namespace CohBoardGame.Model.State;

/// <summary>
/// Identifies one building for sight and cover. All intact hexes of a multi-hex building share a ref;
/// a destroyed building hex is always a building of its own.
/// </summary>
public readonly record struct BuildingRef(int BuildingId, HexCoord? DestroyedHex);

/// <summary>Off-map damage a commander placed on a hex at the start of the Maneuver Phase, dealt in the Damage Phase.</summary>
public sealed record PendingStrike(TeamId Team, HexCoord Hex, System.Collections.Immutable.ImmutableArray<AttackDie> Dice, string Source);

/// <summary>
/// Everything on the board that changes during play: the units and the per-hex state, on top of a
/// shared immutable <see cref="GameMap"/>. Units and hex states are immutable values, so
/// <see cref="Clone"/> is a cheap shallow copy (useful for search/AI).
/// <para>
/// Invariants enforced on every <see cref="Put"/>: at most one unit holds a hex and at most one unit
/// assaults it; a unit is either on a hex or carried by a transport; a transport carries at most one
/// Infantry unit; heavy vehicles always have a facing.
/// </para>
/// </summary>
public sealed class GameState
{
    private readonly Dictionary<UnitId, Unit> _units;
    private readonly Dictionary<HexCoord, HexState> _hexes;
    private readonly Dictionary<HexCoord, UnitId> _holders;    // hex -> unit standing there (not assaulting)
    private readonly Dictionary<HexCoord, UnitId> _assaulters; // hex -> unit assaulting it
    private readonly Dictionary<TeamId, CommanderState> _commanders = [];
    private readonly Dictionary<TeamId, CommanderHand> _hands = [];
    private readonly List<PendingStrike> _strikes = [];
    private readonly List<(TeamId Team, HexCoord Hex)> _recon = [];
    private int _nextUnitId;
    private int _destroyedStructures;
    private int _smoked;

    public GameState(GameMap map) : this(map, [], [], [], [], 1)
    {
    }

    private GameState(
        GameMap map,
        Dictionary<UnitId, Unit> units,
        Dictionary<HexCoord, HexState> hexes,
        Dictionary<HexCoord, UnitId> holders,
        Dictionary<HexCoord, UnitId> assaulters,
        int nextUnitId)
    {
        Map = map;
        _units = units;
        _hexes = hexes;
        _holders = holders;
        _assaulters = assaulters;
        _nextUnitId = nextUnitId;
    }

    public GameMap Map { get; }

    public GameState Clone()
    {
        var copy = new GameState(Map, new(_units), new(_hexes), new(_holders), new(_assaulters), _nextUnitId)
        {
            _destroyedStructures = _destroyedStructures, _smoked = _smoked, BuildingsTakeDamage = BuildingsTakeDamage,
        };
        foreach (var (team, commander) in _commanders)
            copy._commanders[team] = commander;
        foreach (var (team, hand) in _hands)
            copy._hands[team] = hand;
        copy._strikes.AddRange(_strikes);
        copy._recon.AddRange(_recon);
        return copy;
    }

    /// <summary>
    /// Whether any building hex has been destroyed. While none has, sight lines depend only on the printed map, so they
    /// can be cached per map.
    /// </summary>
    public bool HasDestroyedStructures => _destroyedStructures > 0;

    /// <summary>Buildings take damage in the Damage Phase (<see cref="GameSetup.BuildingDamage"/>).</summary>
    public bool BuildingsTakeDamage { get; init; }

    // ------------------------------------------------------------------ units

    public IReadOnlyCollection<Unit> Units => _units.Values;

    public Unit this[UnitId id] =>
        _units.TryGetValue(id, out var unit) ? unit : throw new KeyNotFoundException($"No unit {id}.");

    public bool TryGetUnit(UnitId id, [MaybeNullWhen(false)] out Unit unit) => _units.TryGetValue(id, out unit);

    /// <summary>The unit standing on the hex (not counting an assaulter or carried passengers).</summary>
    public Unit? HolderAt(HexCoord hex) => _holders.TryGetValue(hex, out var id) ? _units[id] : null;

    /// <summary>The unit assaulting the hex, if any.</summary>
    public Unit? AssaulterAt(HexCoord hex) => _assaulters.TryGetValue(hex, out var id) ? _units[id] : null;

    /// <summary>Units physically on the hex: the holder and/or the assaulter (not passengers).</summary>
    public IEnumerable<Unit> UnitsOn(HexCoord hex)
    {
        if (HolderAt(hex) is { } holder) yield return holder;
        if (AssaulterAt(hex) is { } assaulter) yield return assaulter;
    }

    public Unit? PassengerOf(UnitId transport) => _units.Values.FirstOrDefault(u => u.CarriedBy == transport);

    /// <summary>The hex a unit is at, following a passenger to its transport.</summary>
    public HexCoord LocationOf(Unit unit) => unit.Hex ?? this[unit.CarriedBy!.Value].Hex!.Value;

    /// <summary>
    /// Places a new unit at full health. Weapon Teams and Emplacements start packed up (No Fire).
    /// Does not check spawn rules; it only places the unit.
    /// </summary>
    public Unit AddUnit(UnitProfile profile, PlayerId owner, TeamId team, HexCoord hex, HexDirection? facing = null)
    {
        var unit = NewUnit(profile, owner, team) with { Hex = hex, Facing = facing };
        Put(unit);
        return unit;
    }

    /// <summary>Places a new Infantry unit inside one of its owner's transports (Infantry may spawn in transports).</summary>
    public Unit AddPassenger(UnitProfile profile, PlayerId owner, TeamId team, UnitId transport)
    {
        var unit = NewUnit(profile, owner, team) with { CarriedBy = transport };
        Put(unit);
        return unit;
    }

    private Unit NewUnit(UnitProfile profile, PlayerId owner, TeamId team) => Rules.CommanderRules.Stamp(CommanderOf(team), new Unit
    {
        Id = new UnitId(_nextUnitId),
        Owner = owner,
        Team = team,
        Profile = profile,
        Stats = profile.BaseStats,
        Health = profile.BaseStats.MaxHealth,
        Status = profile.RequiresSetUp ? UnitStatus.NoFire : UnitStatus.None,
    }, spawning: true);

    /// <summary>Inserts or replaces a unit (by id), checking the board invariants.</summary>
    public void Put(Unit unit)
    {
        Validate(unit);
        if (_units.TryGetValue(unit.Id, out var old))
            Unindex(old);
        _units[unit.Id] = unit;
        Index(unit);
        _nextUnitId = Math.Max(_nextUnitId, unit.Id.Value + 1);
    }

    /// <summary>
    /// Removes a unit. A transport must be emptied first; to destroy a transport with its passenger use
    /// <see cref="Rules.Transport.Destroy"/>.
    /// </summary>
    public void Remove(UnitId id)
    {
        var unit = this[id];
        if (PassengerOf(id) is { } passenger)
            throw new InvalidOperationException($"{unit} still carries {passenger}; remove the passenger first.");
        Unindex(unit);
        _units.Remove(id);
    }

    private void Validate(Unit unit)
    {
        if ((unit.Hex is null) == (unit.CarriedBy is null))
            throw new InvalidOperationException($"{unit.Id} must be either on a hex or carried, not both or neither.");
        if (unit.Health < 0 || unit.Health > unit.Stats.MaxHealth)
            throw new InvalidOperationException($"{unit.Id} health {unit.Health} is outside 0..{unit.Stats.MaxHealth}.");
        if (unit.Type.HasPermanentFacing() && unit.Facing is null)
            throw new InvalidOperationException($"{unit.Id} is a heavy vehicle and needs a facing.");

        if (unit.Hex is { } hex)
        {
            if (!Map.Contains(hex))
                throw new InvalidOperationException($"{unit.Id}: hex {hex} is not on the map.");
            var index = unit.Has(UnitStatus.Assaulting) ? _assaulters : _holders;
            if (index.TryGetValue(hex, out var other) && other != unit.Id)
                throw new InvalidOperationException(
                    $"{unit.Id} cannot {(index == _assaulters ? "assault" : "stand on")} {hex}: {other} already does.");
        }
        else
        {
            var carrierId = unit.CarriedBy!.Value;
            if (!_units.TryGetValue(carrierId, out var carrier))
                throw new InvalidOperationException($"{unit.Id}: transport {carrierId} does not exist.");
            if (!carrier.Stats.Has(UnitTraits.Transport) || carrier.Hex is null)
                throw new InvalidOperationException($"{unit.Id}: {carrierId} is not a transport on the board.");
            if (unit.Type != UnitType.Infantry)
                throw new InvalidOperationException($"{unit.Id}: only Infantry can be transported.");
            if (carrier.Owner != unit.Owner)
                throw new InvalidOperationException($"{unit.Id}: only its owner's transports can carry it.");
            if (unit.IsSetUp)
                throw new InvalidOperationException($"{unit.Id}: weapon teams cannot be set up inside a transport; pack it up first.");
            if (PassengerOf(carrierId) is { } passenger && passenger.Id != unit.Id)
                throw new InvalidOperationException($"{carrierId} already carries {passenger.Id}.");
        }
    }

    private void Index(Unit unit)
    {
        if (unit.Hex is { } hex)
            (unit.Has(UnitStatus.Assaulting) ? _assaulters : _holders)[hex] = unit.Id;
    }

    private void Unindex(Unit unit)
    {
        if (unit.Hex is not { } hex)
            return;
        var index = unit.Has(UnitStatus.Assaulting) ? _assaulters : _holders;
        if (index.TryGetValue(hex, out var id) && id == unit.Id)
            index.Remove(hex);
    }

    // ------------------------------------------------------------------ commanders

    /// <summary>The team's commander card, or null while it has not picked one.</summary>
    public CommanderState? CommanderOf(TeamId team) => _commanders.GetValueOrDefault(team);

    /// <summary>
    /// Sets a team's commander card and gives its units what the unlocked tiers change for them (units spawned later get
    /// it too): <see cref="Rules.CommanderRules.Stamp"/>.
    /// </summary>
    public void SetCommander(TeamId team, CommanderState commander)
    {
        _commanders[team] = commander;
        foreach (var unit in _units.Values.Where(u => u.Team == team).ToList())
        {
            var stamped = Rules.CommanderRules.Stamp(commander, unit, spawning: false);
            if (stamped != unit)
                _units[unit.Id] = stamped;
        }
    }

    /// <summary>The commander cards the team drew (CMD-1), or null when none were entered.</summary>
    public CommanderHand? HandOf(TeamId team) => _hands.GetValueOrDefault(team);

    public void SetHand(TeamId team, CommanderHand? hand)
    {
        if (hand is null)
            _hands.Remove(team);
        else
            _hands[team] = hand;
    }

    // ------------------------------------------------------------------ commander abilities this round

    /// <summary>Off-map strikes placed this round, dealt in the Damage Phase.</summary>
    public IReadOnlyList<PendingStrike> Strikes => _strikes;

    public void AddStrike(PendingStrike strike) => _strikes.Add(strike);

    public void ClearStrikes() => _strikes.Clear();

    /// <summary>Hexes each team's recon (EYE die) shows this round, with their neighbours.</summary>
    public IReadOnlyList<(TeamId Team, HexCoord Hex)> Recon => _recon;

    public void AddRecon(TeamId team, HexCoord hex) => _recon.Add((team, hex));

    public void ClearRecon() => _recon.Clear();

    /// <summary>Whether the team's recon shows this hex this round.</summary>
    public bool ReconSees(TeamId team, HexCoord hex) => _recon.Any(r => r.Team == team && r.Hex.DistanceTo(hex) <= 1);

    // ------------------------------------------------------------------ hexes

    public HexState HexAt(HexCoord hex) => _hexes.GetValueOrDefault(hex);

    public void SetHex(HexCoord hex, HexState state)
    {
        if (!Map.Contains(hex))
            throw new ArgumentException($"Hex {hex} is not on the map.", nameof(hex));
        _destroyedStructures += (state.StructureDestroyed ? 1 : 0) - (HexAt(hex).StructureDestroyed ? 1 : 0);
        _smoked += (state.Smoke ? 1 : 0) - (HexAt(hex).Smoke ? 1 : 0);
        if (state == default)
            _hexes.Remove(hex);
        else
            _hexes[hex] = state;
    }

    public void UpdateHex(HexCoord hex, Func<HexState, HexState> change) => SetHex(hex, change(HexAt(hex)));

    /// <summary>Hexes whose state differs from the default.</summary>
    public IReadOnlyDictionary<HexCoord, HexState> ChangedHexes => _hexes;

    /// <summary>Whether any hex is smoked (most of the time none is, and sight lines need no smoke check).</summary>
    public bool HasSmoke => _smoked > 0;

    /// <summary>Whether smoke fills the hex this round.</summary>
    public bool IsSmoked(HexCoord hex) => _smoked > 0 && HexAt(hex).Smoke;

    /// <summary>The smoked hexes.</summary>
    public IEnumerable<HexCoord> SmokedHexes => _smoked == 0 ? [] : _hexes.Where(h => h.Value.Smoke).Select(h => h.Key);

    /// <summary>The round is over: the smoke clears.</summary>
    public void ClearSmoke()
    {
        foreach (var hex in SmokedHexes.ToList())
            UpdateHex(hex, h => h with { Smoke = false });
    }

    // ------------------------------------------------- effective terrain (map + changes)

    /// <summary>The structure now on the hex: a destroyed building reads as <see cref="StructureKind.DestroyedBuilding"/>.</summary>
    public StructureKind StructureAt(HexCoord hex)
    {
        var printed = Map[hex].Structure;
        return printed != StructureKind.None && HexAt(hex).StructureDestroyed ? StructureKind.DestroyedBuilding : printed;
    }

    /// <summary>The building the hex belongs to now, or null if there is none.</summary>
    public BuildingRef? BuildingAt(HexCoord hex)
    {
        var tile = Map[hex];
        if (tile.BuildingId is not { } id)
            return null;
        return StructureAt(hex) == StructureKind.DestroyedBuilding ? new BuildingRef(id, hex) : new BuildingRef(id, null);
    }

    public bool HasTankTrap(HexCoord hex) => Map[hex].PermanentTankTrap || HexAt(hex).TankTrap;

    public bool HasBarbedWire(HexCoord hex) => HexAt(hex).BarbedWire;

    // ------------------------------------------------------------------ flags

    /// <summary>The team whose flag is on the hex, if any.</summary>
    public TeamId? FlagAt(HexCoord hex) => HexAt(hex).Controller;

    /// <summary>
    /// Income a team's flags give each Supply Phase (on top of the base income every player has).
    /// In team games each player on the team gains this.
    /// </summary>
    public ResourceAmounts FlagIncome(TeamId team) =>
        Map.ControlPoints.Where(t => FlagAt(t.Coord) == team)
            .Aggregate(default(ResourceAmounts), (sum, t) => sum + t.ControlPoint!.Income);

    /// <summary>
    /// Cover on one side of a hex: the printed line or sandbags, whichever is better (they do not stack).
    /// </summary>
    public CoverLevel CoverOn(HexCoord hex, HexDirection side)
    {
        var printed = Map.CoverOn(hex, side);
        var sandbags = HexAt(hex).Sandbags.Contains(side) ? CoverLevel.Heavy : CoverLevel.None;
        return printed > sandbags ? printed : sandbags;
    }
}
