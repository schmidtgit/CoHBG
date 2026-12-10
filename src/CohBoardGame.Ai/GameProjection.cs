using System.Collections.Concurrent;
using CohBoardGame.Model.Content;

namespace CohBoardGame.Ai;

/// <summary>
/// What a team can expect from the rest of the game, for picking its commander (CMD-5): the rounds left, its income per
/// round, the XP it gathers, and the army that income buys for its faction.
/// <list type="bullet">
/// <item>Income: the base income and, for each resource point, its income times the share of the game the team is
/// expected to hold it: more of a point nearer its own spawn than the enemy's (<see cref="AiWeights.HoldSharpness"/>).
/// So a map with little Fuel near a team gives it little Fuel. Later in the game the income the team actually has
/// counts more. A map whose points give no resources (one the tool does not know the economy of) gets the average
/// of the library's maps.</item>
/// <item>Army: what the budget (stockpile and income over the rounds left, less the Tier Buildings still to build) buys:
/// purchases split between units that cost Fuel and the others as the faction's catalogue does, as many as the Manpower
/// pays for at their average prices, and the Fuel decides how heavy: the mix of light and heavy vehicles that spends it.
/// Short of Fuel even for light ones, fewer vehicles (and more infantry); with Fuel to spare even for heavies, more
/// heavies. So a map rich in Fuel fields tanks and a poor one light vehicles and infantry. Each unit of a kind is expected about equally often (at most its in-play limit),
/// next to what is on the board now.</item>
/// <item>Scarcity: how much more of a resource the faction's usual purchases ask for than the budget has, as a factor
/// (1 balanced, above 1 scarce). Munitions slack: Munitions a round left once the army's upgrades are paid for
/// (<see cref="AiWeights.UpgradeMunitionsShare"/> of them).</item>
/// </list>
/// A heuristic, not a forecast: it only has to rank commanders sensibly.
/// </summary>
public sealed class GameProjection
{
    /// <summary>Rounds still to play, at least 1 (<see cref="AiWeights.ExpectedGameRounds"/>, fewer if VP end it sooner).</summary>
    public double RoundsLeft { get; }

    /// <summary>Income expected per round: Manpower, Fuel, Munitions.</summary>
    public (double Manpower, double Fuel, double Munitions) Income { get; }

    /// <summary>What the team has to spend over the rounds left (stockpile and income, less the Tier Buildings to come).</summary>
    public (double Manpower, double Fuel, double Munitions) Budget { get; }

    /// <summary>Demand over supply of each resource, for the faction's usual purchases: 1 balanced, above 1 scarce.</summary>
    public (double Manpower, double Fuel, double Munitions) Scarcity { get; }

    /// <summary>XP gathered per round (<see cref="AiWeights.XpPerRound"/>).</summary>
    public double XpPerRound { get; }

    /// <summary>The team's XP now.</summary>
    public int Experience { get; }

    /// <summary>The Tier Building the team has built.</summary>
    public int BuildingTier { get; }

    /// <summary>Munitions a round left once the expected army's upgrades are paid for (never below 0).</summary>
    public double MunitionsSlack { get; }

    /// <summary>Units of each profile the team is expected to field over the rest of the game, those in play now included.</summary>
    public IReadOnlyDictionary<UnitProfile, double> Army { get; }

    /// <summary>Of <see cref="Army"/>, those still to come (not in play now).</summary>
    public IReadOnlyDictionary<UnitProfile, double> ToCome { get; }

    private GameProjection(double roundsLeft, (double, double, double) income, (double, double, double) budget, (double, double, double) scarcity,
        double xpPerRound, int experience, int buildingTier, double munitionsSlack, IReadOnlyDictionary<UnitProfile, double> army,
        IReadOnlyDictionary<UnitProfile, double> toCome)
    {
        RoundsLeft = roundsLeft;
        Income = income;
        Budget = budget;
        Scarcity = scarcity;
        XpPerRound = xpPerRound;
        Experience = experience;
        BuildingTier = buildingTier;
        MunitionsSlack = munitionsSlack;
        Army = army;
        ToCome = toCome;
    }

    /// <summary>
    /// The projection for <paramref name="team"/>, its faction's units plus <paramref name="extraUnits"/> (a commander's,
    /// when valuing that commander).
    /// </summary>
    public static GameProjection Of(Game game, TeamId team, AiWeights w, IEnumerable<UnitProfile>? extraUnits = null)
    {
        var faction = game.Setup[team].Faction;
        var economy = game.EconomyOf(team);
        var phase = GamePhase.Of(game, w);
        var roundsLeft = Math.Max(1, Math.Min(w.ExpectedGameRounds - (game.Round - 1), phase.RoundsLeft));

        // Income: the map's expectation, and later in the game more of what the team actually collects.
        var expected = MapIncome(game, team, w);
        var actual = game.Income(team);
        var known = Math.Clamp((game.Round - 1) / Math.Max(1, w.ExpectedGameRounds), 0, 1);
        double Blend(double map, int now) => (1 - known) * map + known * now;
        var income = (Blend(expected.Manpower, actual.Manpower), Blend(expected.Fuel, actual.Fuel), Blend(expected.Munitions, actual.Munitions));

        // Budget: stockpile and income over the rounds left, less the Tier Buildings still to build.
        var stock = economy.Stockpile;
        double m = Math.Max(0, stock.Manpower) + income.Item1 * roundsLeft;
        double f = Math.Max(0, stock.Fuel) + income.Item2 * roundsLeft;
        double u = Math.Max(0, stock.Munitions) + income.Item3 * roundsLeft;
        foreach (var building in faction.Buildings.Where(b => b.Tier > economy.Tier))
        {
            m -= building.Cost.Manpower;
            f -= building.Cost.Fuel;
            u -= building.Cost.Munitions;
        }
        (m, f, u) = (Math.Max(0, m), Math.Max(0, f), Math.Max(0, u));

        // Scarcity: the faction's usual spending mix against the budget's, in resource points.
        var demand = ResourceNeeds.DemandShares(faction);
        var supply = m + UnitValues.FuelWorth * f + UnitValues.MunitionsWorth * u;
        double Scarce(double want, double have) => supply <= 0 ? 4 : Math.Clamp(want / Math.Max(0.01, have / supply), 0.25, 4);
        var scarcity = (Scarce(demand.Manpower, m), Scarce(demand.Fuel, UnitValues.FuelWorth * f), Scarce(demand.Munitions, UnitValues.MunitionsWorth * u));

        // Army: in play now, and what the budget buys.
        var own = game.State.Units.Where(x => x.Team == team).GroupBy(x => x.Profile).ToDictionary(g => g.Key, g => (double)g.Count());
        var catalogue = faction.Units.Concat(extraUnits ?? []).Distinct()
            .Where(p => p.Type != UnitType.Emplacement && p.SpawnPointForTier is null && !p.Cost.Equals(default(ResourceAmounts)))
            .ToList();
        // Purchases split between units that cost Fuel and the others as the catalogue does, as many as the Manpower pays
        // for; with too little Fuel for that share, as many Fuel units as it pays for and the Manpower left to the others.
        var toCome = new Dictionary<UnitProfile, double>();
        var fuelUnits = catalogue.Where(p => p.Cost.Fuel > 0).ToList();
        var others = catalogue.Where(p => p.Cost.Fuel == 0 && p.Cost.Manpower > 0).ToList();
        if (fuelUnits.Count + others.Count > 0)
        {
            var share = (double)fuelUnits.Count / (fuelUnits.Count + others.Count);
            var light = fuelUnits.Where(p => p.Type != UnitType.HeavyVehicle).ToList();
            var heavy = fuelUnits.Where(p => p.Type == UnitType.HeavyVehicle).ToList();
            double Avg(IReadOnlyList<UnitProfile> units, Func<ResourceAmounts, int> part, double none) => units.Count > 0 ? units.Average(p => part(p.Cost)) : none;
            var om = Avg(others, c => c.Manpower, 1);
            var lm = Avg(light, c => c.Manpower, Avg(heavy, c => c.Manpower, 0));
            var hm = Avg(heavy, c => c.Manpower, lm);
            var lf = Avg(light, c => c.Fuel, Avg(heavy, c => c.Fuel, 1));
            var hf = Avg(heavy, c => c.Fuel, lf);
            if (light.Count == 0)
                (lm, lf) = (hm, hf);
            if (heavy.Count == 0)
                (hm, hf) = (lm, lf);
            // Vehicles at the catalogue's share of the purchases the Manpower pays for, with heavy share h, and the Fuel that takes.
            double Vm(double h) => (1 - h) * lm + h * hm;
            double Vf(double h) => (1 - h) * lf + h * hf;
            double AtShare(double h) => share * m / Math.Max(0.5, share * Vm(h) + (1 - share) * om);
            double vehicles;
            var heavyShare = 0.0;
            if (AtShare(0) * Vf(0) >= f)
                vehicles = f / Math.Max(0.5, lf); // short of Fuel: fewer, light ones
            else if (AtShare(1) * Vf(1) <= f)
            {
                heavyShare = heavy.Count > 0 ? 1 : 0; // Fuel to spare: all heavy, and more of them than the share
                vehicles = Math.Min(f / Math.Max(0.5, Vf(heavyShare)), m / Math.Max(0.5, Vm(heavyShare)));
            }
            else
            {
                // In between: the heavy share that spends the Fuel.
                double lo = 0, hi = 1;
                for (var k = 0; k < 30; k++)
                {
                    var mid = (lo + hi) / 2;
                    if (AtShare(mid) * Vf(mid) < f)
                        lo = mid;
                    else
                        hi = mid;
                }
                heavyShare = (lo + hi) / 2;
                vehicles = AtShare(heavyShare);
            }
            var rest = others.Count > 0 ? Math.Max(0, m - vehicles * Vm(heavyShare)) / om : 0;
            if (light.Count > 0)
                Spread(light, vehicles * (1 - heavyShare), toCome, own);
            if (heavy.Count > 0)
                Spread(heavy, vehicles * heavyShare, toCome, own);
            if (others.Count > 0)
                Spread(others, rest, toCome, own);
        }

        var army = new Dictionary<UnitProfile, double>(own);
        foreach (var (profile, count) in toCome)
            army[profile] = army.GetValueOrDefault(profile) + count;

        // Munitions left once the army's upgrades are bought (the cheapest option of each Munitions slot).
        var upgrades = army.Sum(p => p.Value * p.Key.Upgrades.Where(x => x.Kind == UpgradeKind.Munitions).Sum(x => x.Cost))
            * w.UpgradeMunitionsShare;
        var slack = Math.Max(0, u - upgrades) / roundsLeft;

        return new GameProjection(roundsLeft, income, (m, f, u), scarcity, Math.Max(0.5, w.XpPerRound), economy.Experience, economy.Tier,
            slack, army, toCome);
    }

    /// <summary>
    /// Shares <paramref name="count"/> purchases evenly between <paramref name="units"/>, none over its in-play limit
    /// (with those in play now); what a capped unit cannot take goes to the others.
    /// </summary>
    private static void Spread(IReadOnlyList<UnitProfile> units, double count, Dictionary<UnitProfile, double> into, IReadOnlyDictionary<UnitProfile, double> own)
    {
        var open = units.ToList();
        var left = count;
        while (left > 0.001 && open.Count > 0)
        {
            var each = left / open.Count;
            left = 0;
            foreach (var p in open.ToList())
            {
                var room = p.MaxInPlay is { } max and > 0 ? Math.Max(0, max - own.GetValueOrDefault(p) - into.GetValueOrDefault(p)) : double.PositiveInfinity;
                var take = Math.Min(each, room);
                into[p] = into.GetValueOrDefault(p) + take;
                left += each - take;
                if (take < each)
                    open.Remove(p);
            }
        }
    }

    private static readonly ConcurrentDictionary<string, (double Manpower, double Fuel, double Munitions)> Typical = new();

    /// <summary>
    /// The income a team can expect per round from the map: the base income and, of each resource point, the share of
    /// the game it is expected to hold it. A map without resource points: the average of the library's maps.
    /// </summary>
    public static (double Manpower, double Fuel, double Munitions) MapIncome(Game game, TeamId team, AiWeights w)
    {
        var map = game.State.Map;
        if (!map.ControlPoints.Any(t => t.ControlPoint!.Income is { } i && i.Manpower + i.Fuel + i.Munitions > 0))
            return Typical.GetOrAdd(w.HoldSharpness.ToString("R", System.Globalization.CultureInfo.InvariantCulture), _ => LibraryAverage(w));
        var knowledge = MapKnowledge.For(map);
        var enemy = game.Setup.Teams.First(t => t.Team != team).Team;
        double mp = Game.BaseIncome.Manpower, fu = Game.BaseIncome.Fuel, mu = Game.BaseIncome.Munitions;
        foreach (var point in map.ControlPoints)
        {
            var share = HoldShare(knowledge.DistanceToSpawn(team, point.Coord), knowledge.DistanceToSpawn(enemy, point.Coord), w.HoldSharpness);
            var income = point.ControlPoint!.Income;
            mp += share * income.Manpower;
            fu += share * income.Fuel;
            mu += share * income.Munitions;
        }
        return (mp, fu, mu);
    }

    /// <summary>
    /// The share of the game a team holds a point <paramref name="own"/> steps from its spawn and <paramref name="enemy"/>
    /// steps from the enemy's: a half when as far from both, more the nearer it is to ours (<paramref name="sharpness"/>
    /// scales the difference), between 0.1 and 0.9.
    /// </summary>
    public static double HoldShare(int own, int enemy, double sharpness)
    {
        if (own + enemy <= 0)
            return 0.5;
        var nearer = (double)enemy / (own + enemy);
        return Math.Clamp(0.5 + (nearer - 0.5) * sharpness, 0.1, 0.9);
    }

    private static (double Manpower, double Fuel, double Munitions) LibraryAverage(AiWeights w)
    {
        var incomes = new List<(double, double, double)>();
        foreach (var entry in Maps.All)
        {
            var setup = GameSetup.Create(entry, Factions.All[0], Factions.All[1]);
            var game = new Game(setup);
            if (!game.State.Map.ControlPoints.Any(t => t.ControlPoint!.Income is { } i && i.Manpower + i.Fuel + i.Munitions > 0))
                continue;
            foreach (var t in setup.Teams)
                incomes.Add(MapIncome(game, t.Team, w));
        }
        return incomes.Count == 0
            ? (Game.BaseIncome.Manpower, Game.BaseIncome.Fuel, Game.BaseIncome.Munitions)
            : (incomes.Average(i => i.Item1), incomes.Average(i => i.Item2), incomes.Average(i => i.Item3));
    }

    /// <summary>The army's make-up: each unit type's share of its value (all 0 with no army).</summary>
    public IReadOnlyDictionary<UnitType, double> Mix => _mix ??= MixOf(Army);

    private IReadOnlyDictionary<UnitType, double>? _mix;

    private static IReadOnlyDictionary<UnitType, double> MixOf(IEnumerable<KeyValuePair<UnitProfile, double>> army)
    {
        var byType = army.GroupBy(p => p.Key.Type).ToDictionary(g => g.Key, g => g.Sum(p => p.Value * UnitValues.Of(p.Key)));
        var total = byType.Values.Sum();
        return total <= 0 ? new Dictionary<UnitType, double>() : byType.ToDictionary(p => p.Key, p => p.Value / total);
    }

    /// <summary>
    /// The make-up of an average army: each faction's catalogue (but emplacements), every unit once, averaged over the
    /// factions. What a matchup is measured against.
    /// </summary>
    public static IReadOnlyDictionary<UnitType, double> AverageMix { get; } = Factions.All
        .Select(f => MixOf(f.Units.Where(p => p.Type != UnitType.Emplacement && p.SpawnPointForTier is null)
            .Select(p => new KeyValuePair<UnitProfile, double>(p, 1))))
        .SelectMany(m => m)
        .GroupBy(p => p.Key)
        .ToDictionary(g => g.Key, g => g.Sum(p => p.Value) / Factions.All.Count);

    /// <summary>What a point of an average unit's Health is worth, in resource points (its price over its Health).</summary>
    public static double ValuePerHealth { get; } = Factions.All
        .SelectMany(f => f.Units.Where(p => p.Type != UnitType.Emplacement && p.SpawnPointForTier is null && p.BaseStats.MaxHealth > 0))
        .Average(p => UnitValues.Of(p) / p.BaseStats.MaxHealth);

    /// <summary>
    /// How well dice of <paramref name="damage"/> hit an army of make-up <paramref name="mix"/>, against an average army
    /// (<see cref="AverageMix"/>): above 1 a good match (AP against a tank army), below 1 a poor one.
    /// </summary>
    public static double Matchup(DamageType damage, IReadOnlyDictionary<UnitType, double> mix)
    {
        double Against(IReadOnlyDictionary<UnitType, double> m) => m.Sum(p => p.Value * UnitValues.DieAgainst(damage, p.Key));
        var average = Against(AverageMix);
        return mix.Count == 0 || average <= 0 ? 1 : Against(mix) / average;
    }

    /// <summary>A unit's dice against an army of make-up <paramref name="mix"/>, as <see cref="Matchup(DamageType, IReadOnlyDictionary{UnitType, double})"/> (1 without dice).</summary>
    public static double Matchup(UnitProfile unit, IReadOnlyDictionary<UnitType, double> mix) =>
        unit.BaseStats.Attacks.IsEmpty ? 1 : unit.BaseStats.Attacks.Average(d => Matchup(d.Type, mix));

    /// <summary>How scarce a cost's resources are for the team, weighted by their share of its worth (1: balanced).</summary>
    public double ScarcityOf(ResourceAmounts cost)
    {
        var worth = UnitValues.Of(cost);
        if (worth <= 0)
            return 1;
        return (cost.Manpower * Scarcity.Manpower + UnitValues.FuelWorth * cost.Fuel * Scarcity.Fuel
            + UnitValues.MunitionsWorth * cost.Munitions * Scarcity.Munitions) / worth;
    }
}
