using CohBoardGame.Model.Content;
using CohBoardGame.Model.Hexes;
using CohBoardGame.Model.Map;
using CohBoardGame.Model.State;
using CohBoardGame.Model.Units;

namespace CohBoardGame.Model.Rules;

/// <summary>
/// Spending resources (rulebook 2.4, 4.1.2, 7.4): spawning units, constructing emplacements, buying upgrades and
/// building Tier Buildings. Rules about what may be bought and where are enforced (they throw
/// <see cref="InvalidOperationException"/>); prices are always paid, even into negative stockpiles.
/// </summary>
public static class Purchasing
{
    public static bool IsUnlocked(Game game, TeamId team, UnitProfile profile) => profile.Tier <= game.EconomyOf(team).Tier;

    /// <summary>
    /// How many of one vehicle a team may have in play at once: 2 of each Tier 3 vehicle, 3 of each other vehicle
    /// (rulebook 7.4). Infantry and Emplacements are unlimited. Vehicles sharing a chassis (a commander's "Uses the
    /// Sherman Chassis") share the limit: <see cref="ChassisInPlay"/>.
    /// </summary>
    public static int VehicleLimit(int tier) => tier >= 3 ? 2 : 3;

    public static int InPlay(Game game, TeamId team, UnitProfile profile) =>
        game.State.Units.Count(u => u.Team == team && u.Profile == profile);

    /// <summary>The chassis a vehicle counts under: its <see cref="UnitProfile.Chassis"/>, or its own name.</summary>
    public static string ChassisOf(UnitProfile profile) => profile.Chassis.Length > 0 ? profile.Chassis : profile.Name;

    /// <summary>The team's vehicles in play on the same chassis as this one (itself included).</summary>
    public static int ChassisInPlay(Game game, TeamId team, UnitProfile profile) =>
        game.State.Units.Count(u => u.Team == team && (u.Profile == profile || ChassisOf(u.Profile) == ChassisOf(profile)));

    /// <summary>Whether one more of this unit may be in play (its own limit and the vehicle limits).</summary>
    public static bool WithinLimits(Game game, TeamId team, UnitProfile profile) =>
        (profile.MaxInPlay is not { } limit || InPlay(game, team, profile) < limit)
        && (!profile.Type.IsVehicle() || ChassisInPlay(game, team, profile) < VehicleLimit(profile.Tier));

    /// <summary>One of the team's three starting Infantry: a Tier 1 Infantry unit while free spawns remain.</summary>
    public static bool IsFreeStartingUnit(Game game, TeamId team, UnitProfile profile) =>
        game.EconomyOf(team).FreeSpawns > 0 && profile.Tier == 1 && profile.Type == UnitType.Infantry;

    /// <summary>What spawning this unit on <paramref name="hex"/> costs (starting units are free; some transports give a discount).</summary>
    public static ResourceAmounts PriceOf(Game game, TeamId team, UnitProfile profile, HexCoord? hex = null)
    {
        if (IsFreeStartingUnit(game, team, profile))
            return default;
        if (hex is { } at && OptionFor(game, team, profile, at) is { } option)
            return option.Option.Price;
        var price = profile.Cost + CommanderRules.PriceChange(game.State, team, profile);
        price = new ResourceAmounts(Math.Max(0, price.Manpower), Math.Max(0, price.Fuel), Math.Max(0, price.Munitions), price.Victory);
        if (hex is { } h && profile.Type == UnitType.Infantry && EmptyTransport(game.State, h, game.Setup[team].Player) is { } transport
            && transport.SpawnedInRound == game.Round)
        {
            price -= transport.Profile.PassengerSpawnDiscount;
        }
        return price;
    }

    /// <summary>
    /// Where a new unit may appear.
    /// <list type="bullet">
    /// <item>Emplacements: an empty hex next to an own Infantry unit with a Wrench it has not used this round (not across a
    /// red line, not in water, on a building or on barbed wire).</item>
    /// <item>Others: empty hexes of the Spawn Area; Infantry also into an empty own transport there, or next to a veteran Major;
    /// and next to an own spawn-point emplacement for its tier (OKW Tier Buildings).</item>
    /// </list>
    /// </summary>
    public static IReadOnlySet<HexCoord> SpawnHexes(Game game, TeamId team, UnitProfile profile)
    {
        var options = CommanderRules.SpawnOptions(game.State, team, profile).ToList();
        if (options.Count == 0)
            return NormalSpawnHexes(game, team, profile);
        var hexes = options.Any(o => o.Option.Only) ? [] : new HashSet<HexCoord>(NormalSpawnHexes(game, team, profile));
        foreach (var (tier, option) in options)
            hexes.UnionWith(OptionHexes(game, team, profile, tier, option));
        return hexes;
    }

    /// <summary>
    /// Where a commander's <see cref="SpawnOption"/> lets the unit appear now (none once it was used up this round): any
    /// hex the team sees that is not a building, or next to an empty standard building.
    /// </summary>
    public static IReadOnlySet<HexCoord> OptionHexes(Game game, TeamId team, UnitProfile profile, int tier, SpawnOption option)
    {
        var state = game.State;
        if (CommanderRules.SpawnsThisRound(state, team, tier) >= option.PerRound)
            return new HashSet<HexCoord>();
        IEnumerable<HexCoord> candidates = option.Place switch
        {
            SpawnPlace.VisibleNonBuilding => Visibility.SeenByTeam(state, team).Where(h => state.StructureAt(h) == StructureKind.None),
            _ => state.Map.Tiles.Where(t => state.StructureAt(t.Coord) == StructureKind.Building && !state.UnitsOn(t.Coord).Any())
                .SelectMany(t => state.Map.Neighbors(t.Coord)).Where(h => state.StructureAt(h) == StructureKind.None),
        };
        return candidates.Where(h => CanStandOn(state, h, profile.Type)).ToHashSet();
    }

    /// <summary>
    /// Every hex the unit may spawn on now, with what it costs there (<see cref="PriceOf"/> for each, computed once: a
    /// commander's spawn option prices the hexes only it opens).
    /// </summary>
    public static IReadOnlyDictionary<HexCoord, ResourceAmounts> SpawnOffers(Game game, TeamId team, UnitProfile profile)
    {
        var options = CommanderRules.SpawnOptions(game.State, team, profile).ToList();
        if (options.Count == 0)
            return SpawnHexes(game, team, profile).ToDictionary(h => h, h => PriceOf(game, team, profile, h));
        var offers = new Dictionary<HexCoord, ResourceAmounts>();
        if (!options.Any(o => o.Option.Only))
        {
            foreach (var hex in NormalSpawnHexes(game, team, profile))
                offers[hex] = PriceOf(game, team, profile, hex);
        }
        foreach (var (tier, option) in options)
        {
            foreach (var hex in OptionHexes(game, team, profile, tier, option))
                offers.TryAdd(hex, IsFreeStartingUnit(game, team, profile) ? default : option.Price);
        }
        return offers;
    }

    /// <summary>The commander spawn option a unit would use to appear on this hex, or null for a normal spawn.</summary>
    public static (int Tier, SpawnOption Option)? OptionFor(Game game, TeamId team, UnitProfile profile, HexCoord hex)
    {
        var options = CommanderRules.SpawnOptions(game.State, team, profile).ToList();
        if (options.Count == 0 || (!options.Any(o => o.Option.Only) && NormalSpawnHexes(game, team, profile).Contains(hex)))
            return null;
        foreach (var option in options)
        {
            if (OptionHexes(game, team, profile, option.Tier, option.Option).Contains(hex))
                return option;
        }
        return null;
    }

    private static IReadOnlySet<HexCoord> NormalSpawnHexes(Game game, TeamId team, UnitProfile profile)
    {
        var state = game.State;
        var player = game.Setup[team].Player;
        var hexes = new HashSet<HexCoord>();

        if (profile.Type == UnitType.Emplacement)
        {
            foreach (var builder in Builders(game, team, profile))
            {
                var from = state.LocationOf(builder);
                foreach (var d in HexDirections.All)
                {
                    var hex = from.Neighbor(d);
                    if (CanConstructOn(state, from, d))
                        hexes.Add(hex);
                }
            }
            return hexes;
        }

        foreach (var hex in state.Map.SpawnArea(team))
        {
            if (CanStandOn(state, hex, profile.Type))
                hexes.Add(hex);
            else if (profile.Type == UnitType.Infantry && EmptyTransport(state, hex, player) is not null)
                hexes.Add(hex);
        }
        foreach (var point in state.Units.Where(u => u.Owner == player && u.Hex is not null))
        {
            var spawnsHere = (profile.Type == UnitType.Infantry && point.Stats.Has(UnitTraits.SpawnPoint))
                || point.Profile.SpawnPointForTier == profile.Tier;
            if (spawnsHere)
                hexes.UnionWith(state.Map.Neighbors(point.Hex!.Value).Where(h => CanStandOn(state, h, profile.Type)));
        }
        return hexes;
    }

    /// <summary>
    /// Buys and spawns a unit on <paramref name="hex"/> (into an empty own transport there, for Infantry). Units that
    /// appear next to a spawn point are Slowed for their first round; emplacements use up one of the builder's Wrenches.
    /// </summary>
    public static Unit Spawn(Game game, TeamId team, UnitProfile profile, HexCoord hex, HexDirection? facing = null, UnitId? builder = null,
        bool pairs = true)
    {
        var setup = game.Setup[team];
        var state = game.State;
        if (!setup.Faction.Units.Contains(profile) && !CommanderRules.UnitsFor(state, team).Contains(profile))
        {
            throw new InvalidOperationException(Commanders.Units.Contains(profile)
                ? $"The {profile.Name} needs its commander tier."
                : $"{profile.Name} is not a {setup.Faction.Name} unit.");
        }
        if (!IsUnlocked(game, team, profile))
            throw new InvalidOperationException($"{profile.Name} needs the Tier {profile.Tier} building ({setup.Faction.Building(profile.Tier).Name}).");
        if (profile.MaxInPlay is { } limit && state.Units.Count(u => u.Team == team && u.Profile == profile) >= limit)
            throw new InvalidOperationException($"Only {limit} {profile.Name} may be in play at a time.");
        if (profile.Type.IsVehicle() && ChassisInPlay(game, team, profile) >= VehicleLimit(profile.Tier))
            throw new InvalidOperationException($"Only {VehicleLimit(profile.Tier)} {ChassisOf(profile)} may be in play at a time.");
        if (!SpawnHexes(game, team, profile).Contains(hex))
        {
            throw new InvalidOperationException(profile.Type == UnitType.Emplacement
                ? $"{profile.Name} must be built next to an own Infantry unit with a Wrench it has not used this round (and that was not bought this round)."
                : $"{profile.Name} cannot spawn on {hex}: use the Spawn Area" +
                  (profile.Type == UnitType.Infantry ? ", an empty own transport there, or next to a spawn point." : " or a spawn point for its tier."));
        }

        var free = IsFreeStartingUnit(game, team, profile);
        var price = PriceOf(game, team, profile, hex);
        var route = OptionFor(game, team, profile, hex);
        Unit unit;
        if (profile.Type == UnitType.Infantry && !CanStandOn(state, hex, profile.Type) && EmptyTransport(state, hex, setup.Player) is { } transport)
        {
            unit = state.AddPassenger(profile, setup.Player, team, transport.Id);
        }
        else
        {
            unit = state.AddUnit(profile, setup.Player, team, hex, profile.Type.HasPermanentFacing() ? facing ?? HexDirection.East : null);
        }

        unit = unit with { SpawnedInRound = game.Round };
        if (profile.Type == UnitType.Emplacement)
            UseBuilder(game, team, profile, hex, builder);
        else if (route is { } option)
            unit = unit.With(option.Option.Slow >= 2 ? UnitStatus.DoubleSlowed : UnitStatus.Slowed, true); // a commander's drop
        else if (state.Map[hex].SpawnArea != team)
            unit = unit.With(UnitStatus.Slowed, true); // next to a spawn point
        // Starting infantry (free, in the Spawn Area, not Slowed) are on the board before round 1's Maneuver Phase: they
        // count as there before the round, so they may build in its Supply Phase (EMP-1: a unit bought in a Supply Phase
        // may not build in that one). A Slowed unit keeps this round, so its Slow lasts into the next.
        if (free && !unit.Has(UnitStatus.Slowed) && !unit.Has(UnitStatus.DoubleSlowed))
            unit = unit with { SpawnedInRound = game.Round - 1 };
        state.Put(unit);
        if (route is { } used)
            CommanderRules.CountSpawn(state, team, used.Tier);
        if (pairs && profile.Pair)
            CommanderRules.AddPairedSquad(state, team, profile);

        game.UpdateEconomy(team, e => free
            ? e with { FreeSpawns = e.FreeSpawns - 1 }
            : e with { Stockpile = e.Stockpile - price });
        return unit;
    }

    /// <summary>
    /// The passenger that would have to get out if this upgrade is bought (it makes the vehicle stop being a transport).
    /// </summary>
    public static Unit? PassengerDisplacedBy(Game game, UnitId id, int slot, int option = 0)
    {
        var unit = game.State[id];
        if (slot < 0 || slot >= unit.Upgrades.Length || option < 0 || option >= unit.Upgrades[slot].Options.Length)
            return null;
        var effect = unit.Upgrades[slot].Options[option];
        return (effect.RemoveTraits & UnitTraits.Transport) != 0 ? game.State.PassengerOf(id) : null;
    }

    /// <summary>
    /// Buys an upgrade for a unit, paying XP or Munitions. If the vehicle stops being a transport, its passenger
    /// retreats to <paramref name="unloadTo"/>, which the player picks from <see cref="UnloadHexes"/>.
    /// </summary>
    public static Unit BuyUpgrade(Game game, UnitId id, int slot, int option = 0, HexCoord? unloadTo = null)
    {
        var unit = game.State[id].Purchase(slot, option); // validates before anything changes
        if (PassengerDisplacedBy(game, id, slot, option) is { } passenger)
        {
            CheckUnload(game.State, passenger, unloadTo);
            Unload(game.State, passenger, unloadTo);
        }
        game.State.Put(unit);
        var upgrade = unit.Upgrades[slot];
        game.UpdateEconomy(unit.Team, e => upgrade.Kind == UpgradeKind.Experience
            ? e with { Experience = e.Experience - upgrade.Cost }
            : e with { Stockpile = e.Stockpile - ResourceAmounts.Of(ResourceType.Munitions, upgrade.Cost) });
        return unit;
    }

    /// <summary>What a Tier Building costs the team (a commander may make it cheaper; never below nothing).</summary>
    public static ResourceAmounts BuildingPrice(Game game, TeamId team, TierBuilding building)
    {
        var price = building.Cost + CommanderRules.BuildingPriceChange(game.State, team, building.Tier);
        return new ResourceAmounts(Math.Max(0, price.Manpower), Math.Max(0, price.Fuel), Math.Max(0, price.Munitions));
    }

    /// <summary>The next Tier Building the team can build, or null when all are built.</summary>
    public static TierBuilding? NextBuilding(Game game, TeamId team)
    {
        var tier = game.EconomyOf(team).Tier + 1;
        return game.Setup[team].Faction.Buildings.FirstOrDefault(b => b.Tier == tier);
    }

    /// <summary>An OKW Tier Building that was built but whose emplacement is gone, so it may be built again.</summary>
    public static IEnumerable<TierBuilding> RebuildableBuildings(Game game, TeamId team) =>
        game.Setup[team].Faction.Buildings.Where(b => b.Emplacement is { } e && b.Tier <= game.EconomyOf(team).Tier
            && !game.State.Units.Any(u => u.Team == team && u.Profile == e));

    /// <summary>
    /// Builds the next Tier Building (Tier 2 before Tier 3), unlocking its units. OKW converts one of its supply trucks
    /// (<paramref name="truck"/>) into the building's emplacement on the truck's hex; passengers get out and retreat.
    /// </summary>
    public static TierBuilding BuildNextTier(Game game, TeamId team, UnitId? truck = null, HexCoord? unloadTo = null) =>
        Build(game, team, NextBuilding(game, team) ?? throw new InvalidOperationException("All Tier Buildings are built."), truck, unloadTo);

    /// <summary>
    /// Builds (or, for OKW, rebuilds after it was destroyed) a specific Tier Building. Infantry riding in the converted
    /// truck retreat to <paramref name="unloadTo"/>, picked by the player from <see cref="UnloadHexes"/>.
    /// </summary>
    public static TierBuilding Build(Game game, TeamId team, TierBuilding building, UnitId? truck = null, HexCoord? unloadTo = null)
    {
        var economy = game.EconomyOf(team);
        var rebuild = building.Tier <= economy.Tier;
        if (building.Tier > economy.Tier + 1)
            throw new InvalidOperationException($"Build Tier {economy.Tier + 1} first.");
        if (rebuild && !RebuildableBuildings(game, team).Contains(building))
            throw new InvalidOperationException($"The {building.Name} is already built.");

        if (building.Emplacement is { } emplacement)
        {
            var state = game.State;
            if (truck is not { } truckId || !state.TryGetUnit(truckId, out var vehicle) || vehicle.Team != team
                || !vehicle.Stats.Has(UnitTraits.ConvertsIntoTierBuilding) || vehicle.Hex is not { } hex)
            {
                throw new InvalidOperationException($"Choose one of your supply trucks to convert into the {building.Name}.");
            }
            if (vehicle.Has(UnitStatus.Assaulting) || state.HolderAt(hex)?.Id != truckId || state.AssaulterAt(hex) is not null)
                throw new InvalidOperationException($"The truck must hold its hex alone to become the {building.Name} (not during an Assault).");
            var passenger = state.PassengerOf(truckId);
            if (passenger is not null)
                CheckUnload(state, passenger, unloadTo); // before anything changes

            if (passenger is not null)
                Unload(state, passenger, unloadTo);
            state.Remove(truckId);
            var placed = state.AddUnit(emplacement, vehicle.Owner, team, hex) with { SpawnedInRound = game.Round };
            state.Put(placed);
        }

        var cost = BuildingPrice(game, team, building);
        game.UpdateEconomy(team, e => e with { Tier = Math.Max(e.Tier, building.Tier), Stockpile = e.Stockpile - cost });
        return building;
    }

    /// <summary>Own Infantry with a Wrench left this round that may construct this emplacement.</summary>
    private static IEnumerable<Unit> Builders(Game game, TeamId team, UnitProfile emplacement) =>
        game.State.Units.Where(u => u.Team == team && u.Type == UnitType.Infantry
            && u.Stats.Wrenches > u.ConstructionsThisRound
            && u.SpawnedInRound < game.Round
            && !u.Has(UnitStatus.Retreating)
            && (emplacement.RequiredBuilder == UnitTraits.None || u.Stats.Has(emplacement.RequiredBuilder)));

    /// <summary>Own units that could construct this emplacement on <paramref name="hex"/> this round.</summary>
    public static IEnumerable<Unit> BuildersFor(Game game, TeamId team, UnitProfile emplacement, HexCoord hex) =>
        Builders(game, team, emplacement).Where(b =>
            game.State.LocationOf(b).DirectionTo(hex) is { } d && !game.State.Map.IsImpassable(game.State.LocationOf(b), d));

    /// <summary>Uses one Wrench of the chosen builder (or any able one).</summary>
    private static void UseBuilder(Game game, TeamId team, UnitProfile emplacement, HexCoord hex, UnitId? preferred)
    {
        var able = BuildersFor(game, team, emplacement, hex).ToList();
        var builder = able.FirstOrDefault(b => b.Id == preferred) ?? able.First();
        game.State.Put(builder with { ConstructionsThisRound = builder.ConstructionsThisRound + 1 });
    }

    private static bool CanConstructOn(GameState state, HexCoord from, HexDirection direction)
    {
        var hex = from.Neighbor(direction);
        return state.Map.TryGetTile(hex, out var tile)
            && tile.Terrain == Terrain.Open
            && !state.Map.IsImpassable(from, direction)
            && state.StructureAt(hex) == StructureKind.None
            && !state.HasBarbedWire(hex)
            && !state.UnitsOn(hex).Any();
    }

    /// <summary>
    /// Where a passenger forced out of its vehicle may go: a retreat (see <see cref="Retreat.Destinations"/>).
    /// The rules say "the nearest empty hex towards a Retreat Point"; the player chooses which.
    /// </summary>
    public static IReadOnlySet<HexCoord> UnloadHexes(GameState state, Unit passenger) => Retreat.Destinations(state, passenger);

    private static void CheckUnload(GameState state, Unit passenger, HexCoord? to)
    {
        if (to is not { } hex)
            throw new InvalidOperationException($"Choose where the {passenger.Profile.Name} inside gets out to.");
        if (!UnloadHexes(state, passenger).Contains(hex))
            throw new InvalidOperationException($"The {passenger.Profile.Name} cannot get out to {hex}.");
    }

    /// <summary>The passenger leaves its vehicle for <paramref name="to"/> and is Retreating.</summary>
    private static void Unload(GameState state, Unit passenger, HexCoord? to)
    {
        CheckUnload(state, passenger, to);
        state.Put(passenger.With(UnitStatus.Retreating, true) with { Hex = to, CarriedBy = null });
    }

    private static bool CanStandOn(GameState state, HexCoord hex, UnitType type) => Retreat.CanEndOn(state, hex, type);

    private static Unit? EmptyTransport(GameState state, HexCoord hex, PlayerId owner) =>
        state.HolderAt(hex) is { } holder && holder.Owner == owner && holder.Stats.Has(UnitTraits.Transport)
            && state.PassengerOf(holder.Id) is null ? holder : null;
}
