using System.Runtime.CompilerServices;

namespace CohBoardGame.Ai;

/// <summary>What units are worth, in resource points (about one Manpower each).</summary>
public static class UnitValues
{
    /// <summary>Fuel is scarcer than Manpower.</summary>
    public const double FuelWorth = 1.4;
    public const double MunitionsWorth = 0.8;
    public const double ExperienceWorth = 0.7;

    public static double Of(ResourceAmounts cost) => cost.Manpower + FuelWorth * cost.Fuel + MunitionsWorth * cost.Munitions;

    /// <summary>
    /// Price of the profile (free starting units are still worth their price). An OKW Tier Building's emplacement is
    /// bought with no price of its own: it is worth the building and the supply truck converted into it.
    /// </summary>
    public static double Of(UnitProfile profile) =>
        profile.SpawnPointForTier is not null && TierBuildingWorth.TryGetValue(profile, out var worth) ? worth : Math.Max(1.5, Of(profile.Cost));

    private static readonly Dictionary<UnitProfile, double> TierBuildingWorth = Model.Content.Factions.All
        .SelectMany(f => f.Buildings
            .Where(b => b.Emplacement is not null)
            .Select(b => (Emplacement: b.Emplacement!, Worth: Of(b.Cost)
                + Of(f.Units.FirstOrDefault(u => u.BaseStats.Has(UnitTraits.ConvertsIntoTierBuilding))?.Cost ?? default))))
        .ToDictionary<(UnitProfile Emplacement, double Worth), UnitProfile, double>(x => x.Emplacement, x => x.Worth, ReferenceEqualityComparer.Instance);

    /// <summary>The unit's price plus what was spent upgrading it.</summary>
    public static double Of(Unit unit)
    {
        var value = Of(unit.Profile);
        foreach (var bought in unit.PurchasedUpgrades)
        {
            if (bought.Slot >= unit.Upgrades.Length)
                continue;
            var upgrade = unit.Upgrades[bought.Slot];
            value += upgrade.Cost * (upgrade.Kind == UpgradeKind.Experience ? ExperienceWorth : MunitionsWorth);
        }
        return value;
    }

    /// <summary>The unit's value while it lives, at its current health.</summary>
    public static double Alive(Unit unit, double healthShare) =>
        Alive(Of(unit), unit.Health, unit.Stats.MaxHealth, healthShare);

    public static double Alive(double value, int health, int maxHealth, double healthShare) =>
        health <= 0 ? 0 : value * (1 - healthShare + healthShare * Math.Min(health, maxHealth) / Math.Max(1, maxHealth));

    /// <summary>Expected damage of one die of this type against an unprotected target of this type (no cover).</summary>
    public static double DieAgainst(DamageType damage, UnitType target) =>
        DefenseMatrix.For(target, damage) switch
        {
            Resistance.Immune => 0,
            Resistance.Resistant => damage == DamageType.HighExplosive ? 5.0 / 6 * (1 - Combat.BlockChance) : 1 - Combat.BlockChance,
            _ => damage switch
            {
                DamageType.HighExplosive => 5.0 / 6,
                _ => 1,
            },
        };
}

/// <summary>Where a flag lies for a team (<see cref="MapKnowledge.ZoneOf"/>, <see cref="AiWeights.HomeFlags"/>).</summary>
public enum FlagZone
{
    Home,
    Contested,
    Enemy,
}

/// <summary>
/// Facts about a map that never change during a game, computed once: walking distances to every flag and to each
/// team's Spawn Area (around water and red lines, ignoring units and battlefield defenses).
/// </summary>
public sealed class MapKnowledge
{
    private static readonly ConditionalWeakTable<GameMap, MapKnowledge> Cache = new();

    private readonly Dictionary<HexCoord, Dictionary<HexCoord, int>> _toFlag = [];
    private readonly Dictionary<TeamId, Dictionary<HexCoord, int>> _toSpawn = [];

    private MapKnowledge(GameMap map)
    {
        var empty = new GameState(map);
        Flags = map.ControlPoints.Select(t => t.Coord).ToList();
        foreach (var flag in Flags)
            _toFlag[flag] = Walk(empty, [flag]);
        foreach (var team in map.Tiles.Where(t => t.SpawnArea is not null).Select(t => t.SpawnArea!.Value).Distinct())
            _toSpawn[team] = Walk(empty, map.SpawnArea(team).ToList());
    }

    public static MapKnowledge For(GameMap map) => Cache.GetValue(map, m => new MapKnowledge(m));

    public IReadOnlyList<HexCoord> Flags { get; }

    /// <summary>Infantry steps from <paramref name="hex"/> to the flag (a large number if unreachable).</summary>
    public int DistanceToFlag(HexCoord flag, HexCoord hex) => _toFlag[flag].GetValueOrDefault(hex, 99);

    public int DistanceToSpawn(TeamId team, HexCoord hex) => _toSpawn.TryGetValue(team, out var d) ? d.GetValueOrDefault(hex, 99) : 99;

    /// <summary>How near a Spawn Area a flag lies to be the team's home flag (or the enemy's), in Infantry steps.</summary>
    public const int ZoneReach = 3;

    /// <summary>
    /// Where a flag lies for <paramref name="team"/>: within <see cref="ZoneReach"/> steps of its Spawn Area (home), of
    /// <paramref name="enemy"/>'s (enemy), or neither or both (contested).
    /// </summary>
    public FlagZone ZoneOf(TeamId team, TeamId enemy, HexCoord flag)
    {
        var home = DistanceToSpawn(team, flag) <= ZoneReach;
        var theirs = DistanceToSpawn(enemy, flag) <= ZoneReach;
        return home == theirs ? FlagZone.Contested : home ? FlagZone.Home : FlagZone.Enemy;
    }

    private static Dictionary<HexCoord, int> Walk(GameState state, IReadOnlyList<HexCoord> starts)
    {
        var distance = starts.ToDictionary(h => h, _ => 0);
        var queue = new Queue<HexCoord>(starts);
        while (queue.Count > 0)
        {
            var hex = queue.Dequeue();
            foreach (var d in HexDirections.All)
            {
                var next = hex.Neighbor(d);
                if (!distance.ContainsKey(next) && Movement.CanStep(state, UnitType.Infantry, hex, d))
                {
                    distance[next] = distance[hex] + 1;
                    queue.Enqueue(next);
                }
            }
        }
        return distance;
    }

    /// <summary>The side of <paramref name="from"/> that points most directly at <paramref name="to"/>.</summary>
    public static HexDirection Towards(HexCoord from, HexCoord to) =>
        HexDirections.All.MinBy(d => from.Neighbor(d).DistanceTo(to) * 100 + Angle(from, d, to));

    private static int Angle(HexCoord from, HexDirection d, HexCoord to)
    {
        var step = from.Neighbor(d) - from;
        var target = to - from;
        // Larger dot product = closer direction; return a small tie-breaker (lower is better).
        var dot = step.Q * target.Q + step.R * target.R + step.S * target.S;
        return -dot;
    }
}

/// <summary>
/// Steps to every flag as Infantry or as a vehicle walks them (vehicles stay out of buildings and printed tank traps),
/// counting the battlefield defenses standing now: entering a hex whose wire or tank trap stops the unit costs
/// <see cref="AiWeights.DefenseDetour"/> extra steps, for the round it takes to assault or shoot it clear. So a unit
/// goes round a short wall but still heads for a gap it can blast open, and a vehicle parked behind a tank trap no
/// longer believes the flag beyond it is next door (<see cref="MapKnowledge"/> ignores defenses and vehicles' terrain).
/// Cached per map, set of defenses and detour, so the many positions a turn scores share them.
/// </summary>
public sealed class Routes
{
    private static readonly ConditionalWeakTable<GameMap, System.Collections.Concurrent.ConcurrentDictionary<string, Routes>> Cache = new();
    private const int CacheLimit = 512;

    private readonly GameMap _map;
    private readonly IReadOnlyDictionary<HexCoord, HexState> _defenses;
    private readonly int _detour;
    private readonly Dictionary<HexCoord, int>[] _infantry;
    private readonly Dictionary<HexCoord, int>[] _vehicle;

    private Routes(GameMap map, IReadOnlyDictionary<HexCoord, HexState> defenses, int detour)
    {
        _map = map;
        _defenses = defenses;
        _detour = detour;
        Flags = map.ControlPoints.Select(t => t.Coord).ToList();
        _infantry = new Dictionary<HexCoord, int>[Flags.Count];
        _vehicle = new Dictionary<HexCoord, int>[Flags.Count];
    }

    public IReadOnlyList<HexCoord> Flags { get; }

    /// <summary>The routes with the defenses on the board now (leaving out <paramref name="cleared"/>, as if shot away).</summary>
    public static Routes For(GameState state, AiWeights w, HexCoord? cleared = null)
    {
        var defenses = new SortedDictionary<HexCoord, HexState>(Comparer<HexCoord>.Create((a, b) => a.Q != b.Q ? a.Q.CompareTo(b.Q) : a.R.CompareTo(b.R)));
        foreach (var (hex, h) in state.ChangedHexes)
        {
            if ((h.BarbedWire || h.TankTrap) && hex != cleared)
                defenses[hex] = new HexState { BarbedWire = h.BarbedWire, TankTrap = h.TankTrap };
        }
        var detour = Math.Max(0, (int)Math.Round(w.DefenseDetour));
        var key = new System.Text.StringBuilder().Append(detour);
        foreach (var (hex, h) in defenses)
            key.Append(';').Append(hex.Q).Append(',').Append(hex.R).Append(h.BarbedWire ? 'w' : '-').Append(h.TankTrap ? 't' : '-');
        var byDefenses = Cache.GetValue(state.Map, _ => new());
        if (byDefenses.Count > CacheLimit)
            byDefenses.Clear();
        return byDefenses.GetOrAdd(key.ToString(), _ => new Routes(state.Map, defenses, detour));
    }

    /// <summary>Steps a unit of this type at <paramref name="hex"/> needs to reach the flag (a large number if it cannot).</summary>
    public int DistanceToFlag(HexCoord flag, HexCoord hex, UnitType type)
    {
        var index = IndexOf(flag);
        var vehicle = type.IsVehicle();
        var table = vehicle ? _vehicle : _infantry;
        if (table[index] is not { } distances)
        {
            // Two threads may both work it out; either answer is the same.
            table[index] = distances = Walk(flag, vehicle ? UnitType.LightVehicle : UnitType.Infantry);
        }
        return distances.GetValueOrDefault(hex, 99);
    }

    private int IndexOf(HexCoord flag)
    {
        for (var i = 0; i < Flags.Count; i++)
        {
            if (Flags[i] == flag)
                return i;
        }
        throw new ArgumentException($"{flag} is not a flag.");
    }

    /// <summary>Cheapest steps from every hex onto the flag: each hex entered costs 1, plus the detour if its defenses stop the unit.</summary>
    private Dictionary<HexCoord, int> Walk(HexCoord flag, UnitType type)
    {
        var terrain = new GameState(_map);
        var distance = new Dictionary<HexCoord, int> { [flag] = 0 };
        var queue = new PriorityQueue<HexCoord, int>();
        queue.Enqueue(flag, 0);
        while (queue.TryDequeue(out var hex, out var cost))
        {
            if (cost > distance[hex])
                continue;
            var enter = cost + 1 + (_defenses.TryGetValue(hex, out var d) && Defenses.Restricts(d, type) ? _detour : 0);
            foreach (var direction in HexDirections.All)
            {
                var from = hex.Neighbor(direction);
                if (distance.TryGetValue(from, out var known) && known <= enter)
                    continue;
                if (!_map.TryGetTile(from, out _) || !Movement.CanStep(terrain, type, from, direction.Opposite()))
                    continue;
                distance[from] = enter;
                queue.Enqueue(from, enter);
            }
        }
        return distance;
    }
}
