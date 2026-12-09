namespace CohBoardGame.Ai;

/// <summary>
/// A team's damage plan: who shoots whom, what it is expected to be worth, and the chance each unit it hits (enemy, or
/// own unit caught in HE Splash) is destroyed.
/// </summary>
public sealed record TargetPlan(IReadOnlyList<Assignment> Assignments, double ExpectedValue, IReadOnlyDictionary<UnitId, double> KillChance)
{
    public static TargetPlan None { get; } = new([], 0, new Dictionary<UnitId, double>());
}

/// <summary>
/// Chooses Damage Phase targets greedily: each step adds the single assignment (an attacker, or one damage type of a
/// heavy vehicle) that adds the most expected value, given everything already placed. Focus fire comes out of this
/// naturally, because a kill is worth more than the damage that leads to it. HE Splash units also consider shelling
/// any hex next to enemies, weighing every unit in the blast, own units counting against.
/// </summary>
public static class Targeting
{
    private readonly record struct Shooter(Unit Unit, DamageType? Only);

    /// <summary>One way to place a shooter's dice: the units it hits, and the dice it puts on each hex (for defenses).</summary>
    private sealed record Option(Assignment Assignment, IReadOnlyList<(Unit Victim, Hit Hit)> Hits, IReadOnlyList<(HexCoord Hex, int Dice)> OnHexes);

    /// <param name="attackers">Which of the team's units may place damage (null: all that can).</param>
    /// <param name="machineGunsPin">Count the value of pinning (Damage step 1).</param>
    /// <param name="stays">How likely each enemy target is still there at the Damage Phase (1: certain).</param>
    /// <param name="attackDefenses">Also consider shooting enemy wire and tank traps that block a flag we want or a hex we assault.</param>
    public static TargetPlan Plan(GameState state, TeamId team, AiWeights w, IReadOnlySet<HexCoord> seen,
        Func<Unit, bool>? attackers = null, bool machineGunsPin = false, Func<Unit, double>? stays = null, bool attackDefenses = false)
    {
        var shooters = new List<Shooter>();
        foreach (var unit in state.Units)
        {
            if (unit.Team != team || !Combat.CanAttack(unit) || (attackers is not null && !attackers(unit)))
                continue;
            // A heavy vehicle may split its damage by type; one with HE Splash (Sturmtiger) shells one hex instead, its
            // other dice going to the unit on it (SplashOptions).
            var types = unit.Stats.Attacks.Select(a => a.Type).Distinct().ToList();
            if (unit.Type.CanSplitDamage() && types.Count > 1 && !Combat.HasSplash(unit))
                shooters.AddRange(types.Select(t => new Shooter(unit, t)));
            else
                shooters.Add(new Shooter(unit, null));
        }
        if (shooters.Count == 0)
            return TargetPlan.None;

        var enemies = state.Units.Where(u => u.Team != team && u.Hex is not null).ToList();
        var defenses = attackDefenses ? DefensesWorthClearing(state, team, w) : [];
        var options = new List<(Shooter Shooter, List<Option> Options)>();
        foreach (var shooter in shooters)
        {
            var list = Combat.HasSplash(shooter.Unit) ? SplashOptions(state, shooter.Unit, enemies, seen) : DirectOptions(state, shooter, enemies, seen);
            if (!Combat.HasSplash(shooter.Unit))
                list.AddRange(DefenseOptions(state, shooter, defenses.Keys, seen));
            if (list.Count > 0)
                options.Add((shooter, list));
        }

        var onHex = new Dictionary<HexCoord, int>();
        var placed = new Dictionary<UnitId, List<Hit>>();
        var current = new Dictionary<UnitId, double>();
        var assignments = new List<Assignment>();
        var total = 0.0;
        while (options.Count > 0)
        {
            var bestIndex = -1;
            Option? best = null;
            var bestGain = 0.0;
            for (var i = 0; i < options.Count; i++)
            {
                var (shooter, list) = options[i];
                foreach (var option in list)
                {
                    var gain = 0.0;
                    foreach (var (victim, hit) in option.Hits)
                    {
                        var on = placed.TryGetValue(victim.Id, out var p) ? p : [];
                        var delta = Value(state, victim, [.. on, hit], w) - current.GetValueOrDefault(victim.Id);
                        if (victim.Team == team)
                        {
                            gain -= w.FriendlyFire * delta;
                            continue;
                        }
                        var there = stays?.Invoke(victim) ?? 1;
                        gain += there * delta;
                        if (on.Count == 0)
                            gain += there * w.ExperienceGain;
                    }
                    // Defenses share 2 flat health: credit each die up to the second one on a hex worth clearing.
                    foreach (var (hex, dice) in option.OnHexes)
                    {
                        if (defenses.TryGetValue(hex, out var worth))
                        {
                            var before = onHex.GetValueOrDefault(hex);
                            gain += worth * (Math.Min(Defenses.FlatHealth, before + dice) - Math.Min(Defenses.FlatHealth, before)) / Defenses.FlatHealth;
                        }
                    }
                    if (machineGunsPin && DamagePhase.IsPinningMachineGun(shooter.Unit) && option.Hits is [var (target, _)]
                        && !target.Has(UnitStatus.Pinned) && DamagePhase.CanBePinnedBy(state, target, shooter.Unit) && Combat.CanAttack(target))
                    {
                        gain += w.Pin * target.Stats.Attacks.Length;
                    }
                    if (gain > bestGain)
                    {
                        bestGain = gain;
                        bestIndex = i;
                        best = option;
                    }
                }
            }
            if (best is null)
                break;
            options.RemoveAt(bestIndex);
            foreach (var (victim, hit) in best.Hits)
            {
                if (!placed.TryGetValue(victim.Id, out var on))
                    placed[victim.Id] = on = [];
                on.Add(hit);
                current[victim.Id] = Value(state, victim, on, w);
            }
            foreach (var (hex, dice) in best.OnHexes)
                onHex[hex] = onHex.GetValueOrDefault(hex) + dice;
            assignments.Add(best.Assignment);
            total += bestGain;
        }

        var kills = new Dictionary<UnitId, double>();
        foreach (var (id, hits) in placed)
        {
            var victim = state[id];
            kills[id] = Combat.KillChance(Combat.Odds(Combat.PoolAgainst(state, victim, hits)), victim.Health);
        }
        return new TargetPlan(assignments, total, kills);
    }

    private static List<Option> DirectOptions(GameState state, Shooter shooter, List<Unit> enemies, IReadOnlySet<HexCoord> seen)
    {
        var list = new List<Option>();
        foreach (var enemy in enemies)
        {
            var dice = Combat.DiceAgainst(state, shooter.Unit, enemy, seen, shooter.Only);
            var relevant = dice.Count(d => Combat.IsRelevant(enemy, d));
            if (relevant > 0)
                list.Add(new Option(new Assignment(shooter.Unit.Id, enemy.Id, shooter.Only), [(enemy, new Hit(shooter.Unit, dice))], [(enemy.Hex!.Value, relevant)]));
        }
        return list;
    }

    /// <summary>Every hex on or next to an enemy the splash unit can shell, with everything the blast would hit.</summary>
    private static List<Option> SplashOptions(GameState state, Unit unit, List<Unit> enemies, IReadOnlySet<HexCoord> seen)
    {
        var list = new List<Option>();
        foreach (var center in enemies.SelectMany(e => Combat.SplashArea(state, e.Hex!.Value)).Distinct())
        {
            var he = Combat.SplashDiceAt(state, unit, center, seen);
            if (he.Count == 0)
                continue;
            var victims = Combat.SplashVictims(state, unit.Team, center, seen).ToList();
            if (!victims.Any(v => v.Team != unit.Team))
                continue;
            var hits = victims.Select(v => (v, new Hit(unit, he, Splash: true))).ToList();

            // Name the enemy on the centre as the target when there is one; any non-HE dice go to it.
            var onCenter = state.UnitsOn(center).FirstOrDefault(u => u.Team != unit.Team);
            var dice = onCenter is null ? [] : Combat.DiceAgainst(state, unit, onCenter, seen);
            var direct = dice.Where(d => d.Type != DamageType.HighExplosive).ToList();
            if (direct.Count > 0)
                hits.Add((onCenter!, new Hit(unit, direct)));
            var assignment = dice.Count > 0 ? new Assignment(unit.Id, onCenter!.Id) : new Assignment(unit.Id, Hex: center);
            list.Add(new Option(assignment, hits, Combat.SplashArea(state, center).Select(h => (h, he.Count)).ToList()));
        }
        return list;
    }

    /// <summary>Shooting straight at a hex's defenses (no unit hit, no XP).</summary>
    private static IEnumerable<Option> DefenseOptions(GameState state, Shooter shooter, IEnumerable<HexCoord> hexes, IReadOnlySet<HexCoord> seen)
    {
        foreach (var hex in hexes)
        {
            if (!seen.Contains(hex))
                continue;
            var dice = Combat.DiceAt(state, shooter.Unit, hex, shooter.Only);
            if (dice.Count > 0)
                yield return new Option(new Assignment(shooter.Unit.Id, Only: shooter.Only, Hex: hex), [], [(hex, dice.Count)]);
        }
    }

    /// <summary>
    /// Wire and tank traps worth 2 damage: on a flag we do not hold that stop our flag takers; any that stop one of our
    /// assaults (it fails while they stand); and any whose removal brings our units closer to the flags we want than it
    /// brings the enemy's to theirs (<see cref="RouteGain"/>), such as a tank trap sealing the road our vehicles need.
    /// Defenses on our own flags are left standing.
    /// </summary>
    private static Dictionary<HexCoord, double> DefensesWorthClearing(GameState state, TeamId team, AiWeights w)
    {
        var worth = new Dictionary<HexCoord, double>();
        var enemy = state.Units.FirstOrDefault(u => u.Team != team)?.Team;
        Routes? routes = null;
        foreach (var (hex, defenses) in state.ChangedHexes)
        {
            if (!defenses.BarbedWire && !defenses.TankTrap)
                continue;
            var value = 0.0;
            if (state.AssaulterAt(hex) is { } assaulter && assaulter.Team == team && Model.Rules.Defenses.Restricts(defenses, assaulter.Type))
                value += UnitValues.Of(assaulter);
            if (state.Map[hex].ControlPoint is { } flag && state.FlagAt(hex) != team)
            {
                var stopsUs = state.Units.Any(u => u.Team == team && u.Type.CanMove() && Model.Rules.Defenses.Restricts(defenses, u.Type));
                if (stopsUs)
                    value += w.DefenseRemoval * Evaluator.IncomeValue(flag.Income, w);
            }
            if (w.RouteClearing > 0 && state.FlagAt(hex) != team)
            {
                routes ??= Routes.For(state, w);
                var cleared = Routes.For(state, w, cleared: hex);
                var gain = RouteGain(state, team, routes, cleared, w) - (enemy is { } other ? RouteGain(state, other, routes, cleared, w) : 0);
                // In damage terms: the Evaluator weighs pull by FlagPressure and damage by ExpectedExchange.
                value += w.RouteClearing * w.FlagPressure / Math.Max(0.01, w.ExpectedExchange) * Math.Max(0, gain);
            }
            if (value > 0)
                worth[hex] = value;
        }
        return worth;
    }

    /// <summary>
    /// How much nearer the team's units get to the flags it does not hold with one hex's defenses gone: per flag, the
    /// change in its nearest unit's pull (1 / (1 + slowness × steps), as in the Evaluator's pressure) times the flag's
    /// income value.
    /// </summary>
    private static double RouteGain(GameState state, TeamId team, Routes before, Routes after, AiWeights w)
    {
        var movers = state.Units
            .Where(u => u.Team == team && u.Type.CanMove() && !u.Has(UnitStatus.Retreating))
            .Select(u => (At: state.LocationOf(u), u.Type, Slowness: Evaluator.Slowness(state, u, w)))
            .ToList();
        if (movers.Count == 0)
            return 0;
        var gain = 0.0;
        foreach (var flag in before.Flags)
        {
            if (state.FlagAt(flag) == team)
                continue;
            double now = 0, then = 0;
            foreach (var (at, type, slowness) in movers)
            {
                now = Math.Max(now, 1 / (1 + slowness * before.DistanceToFlag(flag, at, type)));
                then = Math.Max(then, 1 / (1 + slowness * after.DistanceToFlag(flag, at, type)));
            }
            gain += (then - now) * Evaluator.IncomeValue(state.Map[flag].ControlPoint!.Income, w);
        }
        return gain;
    }

    /// <summary>
    /// Expected value of the damage these hits do to the unit: the value it loses with its health, and on a kill all of
    /// it plus the VP it scores; a transport's passenger dies with it (its value and another VP). Near the end of the
    /// game units count less for themselves (<see cref="AiWeights.UnitWorth"/>) and the VP more.
    /// </summary>
    public static double Value(GameState state, Unit target, IReadOnlyList<Hit> hits, AiWeights w)
    {
        var pool = Combat.PoolAgainst(state, target, hits);
        if (pool.IsEmpty)
            return 0;
        var odds = Combat.Odds(pool);
        var worth = w.UnitWorth * UnitValues.Of(target);
        var alive = UnitValues.Alive(worth, target.Health, target.Stats.MaxHealth, w.HealthShare);
        var kill = alive + Evaluator.KillVp(state, target, w);
        if (target.Stats.Has(UnitTraits.Transport) && state.PassengerOf(target.Id) is { } passenger)
            kill += w.UnitWorth * UnitValues.Alive(passenger, w.HealthShare);
        var value = 0.0;
        for (var d = 1; d < odds.Length; d++)
        {
            if (odds[d] == 0)
                continue;
            value += odds[d] * (d >= target.Health
                ? kill
                : alive - UnitValues.Alive(worth, target.Health - d, target.Stats.MaxHealth, w.HealthShare));
        }
        return value;
    }
}
