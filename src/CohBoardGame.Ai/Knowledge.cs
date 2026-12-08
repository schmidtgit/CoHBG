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
            var upgrade = unit.Profile.Upgrades[bought.Slot];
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
