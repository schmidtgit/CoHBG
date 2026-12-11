namespace CohBoardGame.Ai;

/// <summary>
/// A team's damage plan: who shoots whom, what it is expected to be worth, and the chance each unit it hits (enemy, or
/// own unit caught in HE Splash) is destroyed. <see cref="KillVp"/> is the part of the expected value that is the VP of
/// enemy kills.
/// </summary>
public sealed record TargetPlan(IReadOnlyList<Assignment> Assignments, double ExpectedValue, IReadOnlyDictionary<UnitId, double> KillChance, double KillVp = 0)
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
    private sealed record Option(Assignment Assignment, IReadOnlyList<(Unit Victim, Hit Hit)> Hits, IReadOnlyList<(HexCoord Hex, int Dice)> OnHexes,
        IReadOnlyList<(HexCoord Hex, double Damage)>? OnBuildings = null)
    {
        /// <summary>Expected HE and Flame damage to the buildings it hits (BLD-5).</summary>
        public IReadOnlyList<(HexCoord Hex, double Damage)> Buildings => OnBuildings ?? [];
    }

    /// <summary>Expected damage dice do to a building: an HE die 5/6 (0, 1 or 2), a Flame die 1; AI and AP nothing.</summary>
    private static double BuildingDamageOf(IEnumerable<AttackDie> dice) =>
        dice.Sum(d => d.Type switch { DamageType.HighExplosive => 5.0 / 6, DamageType.Flame => 1.0, _ => 0.0 });

    /// <summary>
    /// What <paramref name="expected"/> damage to the building on a hex is worth to <paramref name="team"/> (BLD-5, BLD-6):
    /// progress towards its fall and the chance it falls, for the unit standing in it (enemy: for us; ours: against us).
    /// An empty building is worth its <paramref name="denial"/> (<see cref="BuildingsWorthDenying"/>) per point of its
    /// health the damage takes, or nothing.
    /// </summary>
    private static double BuildingWorth(GameState state, TeamId team, AiWeights w, HexCoord hex, double expected,
        IReadOnlyDictionary<HexCoord, double> denial)
    {
        if (expected <= 0 || Buildings.HealthLeft(state, hex) is not { } health || health <= 0)
            return 0;
        if (state.HolderAt(hex) is not { } holder)
            return denial.TryGetValue(hex, out var denied) ? denied * Math.Min(expected, health) / health : 0;
        var progress = Math.Min(expected, health);
        var falls = Math.Min(1, expected / health);
        var worth = w.BuildingDamage * progress + w.BuildingFall * falls * falls;
        return holder.Team == team ? -w.FriendlyFire * worth : worth;
    }

    /// <summary>
    /// Empty buildings worth shooting down (<see cref="AiWeights.BuildingDenial"/>): those the enemy's Infantry are nearer
    /// to than ours, by the cover dice its fall takes from whoever stands in it later (a house's 3 to a destroyed
    /// building's 1; a bunker also loses its AP die). Nearness is 1 next to it, and falls with the rounds a unit needs to
    /// get there (1 / (1 + steps / pace)).
    /// </summary>
    private static Dictionary<HexCoord, double> BuildingsWorthDenying(GameState state, TeamId team, AiWeights w)
    {
        var worth = new Dictionary<HexCoord, double>();
        if (w.BuildingDenial <= 0 || !state.BuildingsTakeDamage)
            return worth;
        var infantry = state.Units
            .Where(u => u.Type.BenefitsFromCover() && u.Type.CanMove() && !u.Has(UnitStatus.Retreating))
            .Select(u => (Ours: u.Team == team, At: state.LocationOf(u), Pace: Math.Max(1, Evaluator.Pace(state, u))))
            .ToList();
        foreach (var tile in state.Map.Tiles)
        {
            var hex = tile.Coord;
            if (!Buildings.TakesDamage(state, hex) || state.UnitsOn(hex).Any())
                continue;
            double ours = 0, theirs = 0;
            foreach (var (mine, at, pace) in infantry)
            {
                var near = 1 / (1 + Math.Max(0, at.DistanceTo(hex) - 1) / (double)pace);
                if (mine)
                    ours = Math.Max(ours, near);
                else
                    theirs = Math.Max(theirs, near);
            }
            if (theirs <= ours)
                continue;
            var bunker = state.StructureAt(hex) == StructureKind.Bunker;
            var lost = state.StructureAt(hex).CoverDice() - StructureKind.DestroyedBuilding.CoverDice() + (bunker ? 1 : 0);
            worth[hex] = w.BuildingDenial * (bunker ? w.BunkerCover : w.Cover) / Math.Max(0.01, w.ExpectedExchange) * lost * (theirs - ours);
        }
        return worth;
    }

    /// <param name="attackers">Which of the team's units may place damage (null: all that can).</param>
    /// <param name="machineGunsPin">Count the value of pinning (Damage step 1).</param>
    /// <param name="stays">How likely each enemy target is still there at the Damage Phase (1: certain).</param>
    /// <param name="attackDefenses">Also consider shooting enemy wire and tank traps that block a flag we want or a hex we assault.</param>
    /// <param name="thorough">
    /// Search harder than the greedy pass (for a person's suggested targets): also build the plan from groups of shooters
    /// on one target (several shots that together make a sure kill, which none of them is worth alone), then improve both
    /// plans by moving any one shot, or two at once (a shooter takes another target and a second shooter its old one,
    /// which puts each damage type where it works best), and keep the better plan.
    /// </param>
    /// <param name="alreadyPlaced">
    /// Dice already assigned this phase (the machine guns' committed fire, a person's own picks): planned on top of, so
    /// a sure kill isn't shot at again, defenses already cleared aren't either, and a unit already pinned isn't pinned twice.
    /// </param>
    /// <param name="guns">
    /// Which guns to plan for: a unit's, or for a heavy vehicle splitting its damage each of its damage types (null: the
    /// whole unit). All of them if not given; <paramref name="attackers"/> picks the units first.
    /// </param>
    public static TargetPlan Plan(GameState state, TeamId team, AiWeights w, IReadOnlySet<HexCoord> seen,
        Func<Unit, bool>? attackers = null, bool machineGunsPin = false, Func<Unit, double>? stays = null, bool attackDefenses = false,
        bool thorough = false, AssignedDice? alreadyPlaced = null, Func<Unit, DamageType?, bool>? guns = null)
    {
        alreadyPlaced ??= AssignedDice.None;
        var shooters = new List<Shooter>();
        foreach (var unit in state.Units)
        {
            if (unit.Team != team || !Combat.CanAttack(unit) || (attackers is not null && !attackers(unit)))
                continue;
            // A heavy vehicle may split its damage by type (DMG-2): one with HE Splash (Sturmtiger, StuG III D) shells a
            // hex with its HE and aims its other types at anything else, or at the unit on that hex.
            var types = unit.Stats.Attacks.Select(a => a.Type).Distinct().ToList();
            var split = unit.Type.CanSplitDamage() && types.Count > 1;
            foreach (var only in split ? types.Cast<DamageType?>() : [null])
            {
                if (guns is null || guns(unit, only))
                    shooters.Add(new Shooter(unit, only));
            }
        }
        if (shooters.Count == 0)
            return TargetPlan.None;

        var enemies = state.Units.Where(u => u.Team != team && u.Hex is not null).ToList();
        var defenses = attackDefenses ? DefensesWorthClearing(state, team, w) : [];
        var denial = attackDefenses ? BuildingsWorthDenying(state, team, w) : [];
        var options = new List<(Shooter Shooter, List<Option> Options)>();
        foreach (var shooter in shooters)
        {
            var shells = Combat.Shells(shooter.Unit, shooter.Only);
            var list = shells ? SplashOptions(state, shooter, enemies, seen, denial.Keys) : DirectOptions(state, shooter, enemies, seen);
            if (!shells)
            {
                list.AddRange(DefenseOptions(state, shooter, defenses.Keys, seen));
                list.AddRange(BuildingOptions(state, shooter, denial.Keys, seen));
            }
            if (list.Count > 0)
                options.Add((shooter, list));
        }

        var onHex = new Dictionary<HexCoord, int>(alreadyPlaced.OnHexes);
        var onBuilding = new Dictionary<HexCoord, double>();
        var placed = new Dictionary<UnitId, List<Hit>>();
        var current = new Dictionary<UnitId, double>();
        var assignments = new List<Assignment>();
        // Enemies a machine gun already placed pins (a unit is pinned once).
        var alreadyPinned = machineGunsPin
            ? alreadyPlaced.OnUnits
                .Where(p => state.TryGetUnit(p.Key, out var victim) && victim.Team != team
                    && p.Value.Any(h => DamagePhase.IsPinningMachineGun(h.Attacker) && DamagePhase.CanBePinnedBy(state, victim, h.Attacker)))
                .Select(p => p.Key).ToHashSet()
            : [];
        var pinnedByPlan = new HashSet<UnitId>(alreadyPinned);
        var total = 0.0;
        foreach (var (id, hits) in alreadyPlaced.OnUnits)
        {
            if (!state.TryGetUnit(id, out var victim) || victim.Hex is null)
                continue;
            placed[id] = [.. hits];
            current[id] = Value(state, victim, placed[id], w, scoresVp: victim.Team != team);
        }
        // For the thorough search: every shooter's options, and the one the greedy pass picks for each (-1: none).
        var all = thorough ? options.ToList() : null;
        var greedy = thorough ? Enumerable.Repeat(-1, options.Count).ToArray() : null;
        var left = thorough ? Enumerable.Range(0, options.Count).ToList() : null;

        double Gain(Shooter shooter, Option option)
        {
            var gain = 0.0;
            foreach (var (victim, hit) in option.Hits)
            {
                var on = placed.TryGetValue(victim.Id, out var p) ? p : [];
                var delta = Value(state, victim, [.. on, hit], w, scoresVp: victim.Team != team) - current.GetValueOrDefault(victim.Id);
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
            // Buildings an enemy stands in: HE and Flame bring them down (BLD-5, BLD-6).
            foreach (var (hex, damage) in option.Buildings)
            {
                var before = onBuilding.GetValueOrDefault(hex);
                gain += BuildingWorth(state, team, w, hex, before + damage, denial) - BuildingWorth(state, team, w, hex, before, denial);
            }
            if (PinTarget(shooter, option) is { } target && !pinnedByPlan.Contains(target.Id))
                gain += w.Pin * target.Stats.Attacks.Length;
            return gain;
        }

        // The unit this shot pins (a machine gun's on a target that can still fire): a unit is pinned only once, so only
        // the first machine gun placed on it earns the pin.
        Unit? PinTarget(Shooter shooter, Option option) =>
            machineGunsPin && DamagePhase.IsPinningMachineGun(shooter.Unit) && option.Hits is [var (target, _)]
            && !target.Has(UnitStatus.Pinned) && DamagePhase.CanBePinnedBy(state, target, shooter.Unit) && Combat.CanAttack(target)
                ? target
                : null;

        // Greedy: the shot that adds the most, until none adds anything. An option's gain changes only when a shot is
        // placed on one of its victims or hexes, so the others are kept from round to round.
        var gains = options.Select(o => o.Options.Select(option => Gain(o.Shooter, option)).ToArray()).ToList();
        while (options.Count > 0)
        {
            var bestIndex = -1;
            var bestOption = -1;
            Option? best = null;
            var bestGain = 0.0;
            for (var i = 0; i < options.Count; i++)
            {
                var list = options[i].Options;
                for (var j = 0; j < list.Count; j++)
                {
                    if (gains[i][j] > bestGain)
                    {
                        bestGain = gains[i][j];
                        bestIndex = i;
                        bestOption = j;
                        best = list[j];
                    }
                }
            }
            if (best is null)
                break;
            if (PinTarget(options[bestIndex].Shooter, best) is { } pinned)
                pinnedByPlan.Add(pinned.Id);
            if (left is not null)
            {
                greedy![left[bestIndex]] = bestOption;
                left.RemoveAt(bestIndex);
            }
            options.RemoveAt(bestIndex);
            gains.RemoveAt(bestIndex);
            foreach (var (victim, hit) in best.Hits)
            {
                if (!placed.TryGetValue(victim.Id, out var on))
                    placed[victim.Id] = on = [];
                on.Add(hit);
                current[victim.Id] = Value(state, victim, on, w, scoresVp: victim.Team != team);
            }
            foreach (var (hex, dice) in best.OnHexes)
                onHex[hex] = onHex.GetValueOrDefault(hex) + dice;
            foreach (var (hex, damage) in best.Buildings)
                onBuilding[hex] = onBuilding.GetValueOrDefault(hex) + damage;
            assignments.Add(best.Assignment);
            total += bestGain;

            for (var i = 0; i < options.Count; i++)
            {
                var (shooter, list) = options[i];
                for (var j = 0; j < list.Count; j++)
                {
                    if (Touches(list[j], best))
                        gains[i][j] = Gain(shooter, list[j]);
                }
            }
        }

        if (all is not null)
            return Search(state, team, w, all, greedy!, defenses, denial, stays, alreadyPlaced, alreadyPinned, PinTarget);

        var kills = new Dictionary<UnitId, double>();
        var killVp = 0.0;
        foreach (var (id, hits) in placed)
        {
            var victim = state[id];
            kills[id] = Combat.KillChance(Combat.Odds(Combat.PoolAgainst(state, victim, hits)), victim.Health);
            if (victim.Team != team)
                killVp += (stays?.Invoke(victim) ?? 1) * kills[id] * Evaluator.KillVp(state, victim, w);
        }
        return new TargetPlan(assignments, total, kills, killVp);
    }

    /// <summary>
    /// The thorough search (<see cref="Plan"/>): a plan is one option index per shooter (-1: it does not fire), scored as
    /// a whole the way the greedy pass adds it up shot by shot. Starts from the greedy plan and from one built of groups
    /// on a target, improves each by moving one or two shots while that adds anything, and keeps the better.
    /// </summary>
    private static TargetPlan Search(GameState state, TeamId team, AiWeights w, List<(Shooter Shooter, List<Option> Options)> all,
        int[] greedy, Dictionary<HexCoord, double> defenses, Dictionary<HexCoord, double> denial, Func<Unit, double>? stays,
        AssignedDice alreadyPlaced, IReadOnlySet<UnitId> alreadyPinned, Func<Shooter, Option, Unit?> pinTarget)
    {
        const double Better = 1e-9;
        var none = Enumerable.Repeat(-1, all.Count).ToArray();

        // A victim's value depends only on which shots hit it (the dice already placed always do), so it is worked out
        // once per set of shots: a move changes the shots on a few victims, and the rest come from here.
        var values = new Dictionary<(UnitId, string), double>();
        double ValueOf(Unit victim, int[] pick, List<int> shooters)
        {
            var key = (victim.Id, string.Join(',', shooters.Select(i => $"{i}:{pick[i]}")));
            if (values.TryGetValue(key, out var value))
                return value;
            return values[key] = Value(state, victim, HitsOn(victim, pick, shooters), w, scoresVp: victim.Team != team);
        }

        List<Hit> HitsOn(Unit victim, int[] pick, List<int> shooters)
        {
            List<Hit> hits = alreadyPlaced.OnUnits.GetValueOrDefault(victim.Id) is { } already ? [.. already] : [];
            foreach (var i in shooters)
                hits.AddRange(all[i].Options[pick[i]].Hits.Where(h => h.Victim.Id == victim.Id).Select(h => h.Hit));
            return hits;
        }

        // Every unit the plan hits, with the shooters whose shots hit it.
        Dictionary<UnitId, (Unit Victim, List<int> Shooters)> Victims(int[] pick)
        {
            var victims = new Dictionary<UnitId, (Unit Victim, List<int> Shooters)>();
            foreach (var id in alreadyPlaced.OnUnits.Keys)
            {
                if (state.TryGetUnit(id, out var victim) && victim.Hex is not null)
                    victims[id] = (victim, []);
            }
            for (var i = 0; i < pick.Length; i++)
            {
                if (pick[i] < 0)
                    continue;
                foreach (var (victim, _) in all[i].Options[pick[i]].Hits)
                {
                    if (!victims.TryGetValue(victim.Id, out var on))
                        victims[victim.Id] = on = (victim, []);
                    if (on.Shooters is [.., var last] && last == i)
                        continue; // one option hits a victim once
                    on.Shooters.Add(i);
                }
            }
            return victims;
        }

        double Score(int[] pick)
        {
            var score = 0.0;
            foreach (var (victim, shooters) in Victims(pick).Values)
            {
                var value = ValueOf(victim, pick, shooters);
                score += victim.Team == team ? -w.FriendlyFire * value : (stays?.Invoke(victim) ?? 1) * (value + w.ExperienceGain);
            }
            var onHex = new Dictionary<HexCoord, int>(alreadyPlaced.OnHexes);
            var pinned = new HashSet<UnitId>(alreadyPinned);
            for (var i = 0; i < pick.Length; i++)
            {
                if (pick[i] < 0)
                    continue;
                var option = all[i].Options[pick[i]];
                foreach (var (hex, dice) in option.OnHexes)
                    onHex[hex] = onHex.GetValueOrDefault(hex) + dice;
                if (pinTarget(all[i].Shooter, option) is { } target && pinned.Add(target.Id))
                    score += w.Pin * target.Stats.Attacks.Length;
            }
            foreach (var (hex, dice) in onHex)
            {
                if (defenses.TryGetValue(hex, out var worth))
                    score += worth * Math.Min(Defenses.FlatHealth, dice) / Defenses.FlatHealth;
            }
            var onBuilding = new Dictionary<HexCoord, double>();
            for (var i = 0; i < pick.Length; i++)
            {
                if (pick[i] < 0)
                    continue;
                foreach (var (hex, damage) in all[i].Options[pick[i]].Buildings)
                    onBuilding[hex] = onBuilding.GetValueOrDefault(hex) + damage;
            }
            foreach (var (hex, damage) in onBuilding)
                score += BuildingWorth(state, team, w, hex, damage, denial);
            return score;
        }

        // Groups: each step places the single shot, or the group of shots on one enemy, that adds the most per shooter.
        // A group is the shooters that can hit that enemy, best first, cut where the gain per shooter peaks: three units
        // that destroy a squad for certain beat one shot that only scratches it.
        int[] Grouped()
        {
            var pick = (int[])none.Clone();
            var score = Score(pick);
            while (true)
            {
                int[]? bestPick = null;
                var bestRate = Better;
                var free = Enumerable.Range(0, all.Count).Where(i => pick[i] < 0).ToList();
                var gains = new Dictionary<(int, int), double>();
                foreach (var i in free)
                {
                    for (var j = 0; j < all[i].Options.Count; j++)
                    {
                        pick[i] = j;
                        var gain = gains[(i, j)] = Score(pick) - score;
                        pick[i] = -1;
                        if (gain > bestRate)
                        {
                            bestRate = gain;
                            bestPick = (int[])pick.Clone();
                            bestPick[i] = j;
                        }
                    }
                }
                var targets = free.SelectMany(i => all[i].Options.Select(o => o.Assignment.Target)).OfType<UnitId>().Distinct().ToList();
                foreach (var target in targets)
                {
                    var members = free
                        .Select(i => (Shooter: i, Option: all[i].Options.FindIndex(o => o.Assignment.Target == target)))
                        .Where(m => m.Option >= 0)
                        .OrderByDescending(m => gains[(m.Shooter, m.Option)])
                        .ToList();
                    if (members.Count < 2)
                        continue;
                    var trial = (int[])pick.Clone();
                    for (var k = 0; k < members.Count; k++)
                    {
                        trial[members[k].Shooter] = members[k].Option;
                        if (k == 0)
                            continue;
                        var rate = (Score(trial) - score) / (k + 1);
                        if (rate > bestRate)
                        {
                            bestRate = rate;
                            bestPick = (int[])trial.Clone();
                        }
                    }
                }
                if (bestPick is null)
                    return pick;
                pick = bestPick;
                score = Score(pick);
            }
        }

        // Improves a plan while a change adds anything: one shooter takes another option (or holds its fire), or a
        // shooter takes another option and a second shooter the target the first one leaves.
        int[] Improved(int[] start)
        {
            var pick = (int[])start.Clone();
            var score = Score(pick);
            bool Try(int[] trial)
            {
                var s = Score(trial);
                if (s <= score + Better)
                    return false;
                score = s;
                Array.Copy(trial, pick, pick.Length);
                return true;
            }
            for (var pass = 0; pass < 20; pass++)
            {
                var better = false;
                for (var i = 0; i < all.Count; i++)
                {
                    for (var j = -1; j < all[i].Options.Count; j++)
                    {
                        if (j == pick[i])
                            continue;
                        var trial = (int[])pick.Clone();
                        trial[i] = j;
                        better |= Try(trial);
                    }
                }
                for (var i = 0; i < all.Count; i++)
                {
                    if (pick[i] < 0)
                        continue;
                    var leaving = all[i].Options[pick[i]].Assignment;
                    for (var k = 0; k < all.Count; k++)
                    {
                        var takes = k == i ? -1 : all[k].Options.FindIndex(o => o.Assignment.Target == leaving.Target && o.Assignment.Hex == leaving.Hex);
                        if (takes < 0 || takes == pick[k])
                            continue;
                        for (var j = -1; j < all[i].Options.Count; j++)
                        {
                            if (j == pick[i])
                                continue;
                            var trial = (int[])pick.Clone();
                            trial[i] = j;
                            trial[k] = takes;
                            better |= Try(trial);
                        }
                    }
                }
                if (!better)
                    break;
            }
            return pick;
        }

        var fromGreedy = Improved(greedy);
        var fromGroups = Improved(Grouped());
        var plan = Score(fromGroups) > Score(fromGreedy) + Better ? fromGroups : fromGreedy;

        var assignments = new List<Assignment>();
        for (var i = 0; i < plan.Length; i++)
        {
            if (plan[i] >= 0)
                assignments.Add(all[i].Options[plan[i]].Assignment);
        }
        var kills = new Dictionary<UnitId, double>();
        var killVp = 0.0;
        foreach (var (id, (victim, shooters)) in Victims(plan))
        {
            kills[id] = Combat.KillChance(Combat.Odds(Combat.PoolAgainst(state, victim, HitsOn(victim, plan, shooters))), victim.Health);
            if (victim.Team != team)
                killVp += (stays?.Invoke(victim) ?? 1) * kills[id] * Evaluator.KillVp(state, victim, w);
        }
        return new TargetPlan(assignments, Score(plan) - Score(none), kills, killVp);
    }

    /// <summary>Whether a shot placed as <paramref name="placed"/> changes what <paramref name="option"/> adds.</summary>
    private static bool Touches(Option option, Option placed)
    {
        foreach (var (victim, _) in option.Hits)
        {
            foreach (var (other, _) in placed.Hits)
            {
                if (victim.Id == other.Id)
                    return true;
            }
        }
        foreach (var (hex, _) in option.OnHexes)
        {
            foreach (var (other, _) in placed.OnHexes)
            {
                if (hex == other)
                    return true;
            }
        }
        return false;
    }

    private static List<Option> DirectOptions(GameState state, Shooter shooter, List<Unit> enemies, IReadOnlySet<HexCoord> seen)
    {
        var list = new List<Option>();
        foreach (var enemy in enemies)
        {
            var dice = Combat.DiceAgainst(state, shooter.Unit, enemy, seen, shooter.Only);
            var relevant = dice.Count(d => Combat.IsRelevant(enemy, d));
            if (relevant == 0)
                continue;
            var hex = enemy.Hex!.Value;
            var building = !enemy.Has(UnitStatus.Assaulting) && Buildings.TakesDamage(state, hex) ? BuildingDamageOf(dice) : 0;
            list.Add(new Option(new Assignment(shooter.Unit.Id, enemy.Id, shooter.Only), [(enemy, new Hit(shooter.Unit, dice))], [(hex, relevant)],
                building > 0 ? [(hex, building)] : null));
        }
        return list;
    }

    /// <summary>
    /// Every hex on or next to an enemy the splash unit can shell, and every empty building worth bringing down
    /// (<paramref name="emptyBuildings"/>), with everything the blast would hit. A heavy vehicle splitting its damage shells
    /// with its HE only (<see cref="Shooter.Only"/>); otherwise its other dice go to the enemy on the centre.
    /// </summary>
    private static List<Option> SplashOptions(GameState state, Shooter shooter, List<Unit> enemies, IReadOnlySet<HexCoord> seen,
        IEnumerable<HexCoord> emptyBuildings)
    {
        var unit = shooter.Unit;
        var list = new List<Option>();
        var nearEnemies = enemies.SelectMany(e => Combat.SplashArea(state, e.Hex!.Value)).ToHashSet();
        foreach (var center in nearEnemies.Concat(emptyBuildings.Where(b => !nearEnemies.Contains(b))))
        {
            var he = Combat.SplashDiceAt(state, unit, center, seen);
            if (he.Count == 0)
                continue;
            var victims = Combat.SplashVictims(state, unit.Team, center, seen).ToList();
            if (nearEnemies.Contains(center) && !victims.Any(v => v.Team != unit.Team))
                continue;
            var hits = victims.Select(v => (v, new Hit(unit, he, Splash: true))).ToList();

            // Name the enemy on the centre as the target when there is one; any non-HE dice go to it.
            var onCenter = state.UnitsOn(center).FirstOrDefault(u => u.Team != unit.Team);
            var dice = onCenter is null ? [] : Combat.DiceAgainst(state, unit, onCenter, seen, shooter.Only);
            var direct = dice.Where(d => d.Type != DamageType.HighExplosive).ToList();
            if (direct.Count > 0)
                hits.Add((onCenter!, new Hit(unit, direct)));
            var assignment = dice.Count > 0 ? new Assignment(unit.Id, onCenter!.Id, shooter.Only) : new Assignment(unit.Id, Only: shooter.Only, Hex: center);
            // Splash hits every building in the area once; Flame among the other dice hits the centre's building.
            var buildings = Combat.SplashArea(state, center).Where(h => Buildings.TakesDamage(state, h))
                .Select(h => (h, BuildingDamageOf(he) + (h == center && onCenter is { } c && !c.Has(UnitStatus.Assaulting) ? BuildingDamageOf(direct) : 0)))
                .Where(b => b.Item2 > 0).ToList();
            list.Add(new Option(assignment, hits, Combat.SplashArea(state, center).Select(h => (h, he.Count)).ToList(), buildings.Count > 0 ? buildings : null));
        }
        return list;
    }

    /// <summary>Shooting straight at an empty building worth bringing down (no unit hit, no XP): its HE and Flame dice.</summary>
    private static IEnumerable<Option> BuildingOptions(GameState state, Shooter shooter, IEnumerable<HexCoord> hexes, IReadOnlySet<HexCoord> seen)
    {
        foreach (var hex in hexes)
        {
            var dice = Buildings.DiceAt(state, shooter.Unit, hex, seen, shooter.Only);
            if (dice.Count > 0 && !state.HexAt(hex).HasBattlefieldDefenses)
                yield return new Option(new Assignment(shooter.Unit.Id, Only: shooter.Only, Hex: hex), [], [(hex, dice.Count)], [(hex, BuildingDamageOf(dice))]);
        }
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
    /// Defenses on a flag we hold are always left standing, even one that stops our own assault there.
    /// </summary>
    private static Dictionary<HexCoord, double> DefensesWorthClearing(GameState state, TeamId team, AiWeights w)
    {
        var worth = new Dictionary<HexCoord, double>();
        var enemy = state.Units.FirstOrDefault(u => u.Team != team)?.Team;
        Routes? routes = null;
        foreach (var (hex, defenses) in state.ChangedHexes)
        {
            if ((!defenses.BarbedWire && !defenses.TankTrap) || state.FlagAt(hex) == team)
                continue;
            var value = 0.0;
            if (state.AssaulterAt(hex) is { } assaulter && assaulter.Team == team && Model.Rules.Defenses.Restricts(defenses, assaulter.Type))
                value += UnitValues.Of(assaulter);
            if (state.Map[hex].ControlPoint is { } flag)
            {
                var stopsUs = state.Units.Any(u => u.Team == team && u.Type.CanMove() && Model.Rules.Defenses.Restricts(defenses, u.Type));
                if (stopsUs)
                    value += w.DefenseRemoval * Evaluator.IncomeValue(flag.Income, w);
            }
            if (w.RouteClearing > 0)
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
    /// game units count less for themselves (<see cref="AiWeights.UnitWorth"/>) and the VP more. Our own units caught in
    /// our HE Splash score the enemy nothing (<paramref name="scoresVp"/> false): only the unit is lost.
    /// </summary>
    public static double Value(GameState state, Unit target, IReadOnlyList<Hit> hits, AiWeights w, bool scoresVp = true)
    {
        var pool = Combat.PoolAgainst(state, target, hits);
        if (pool.IsEmpty)
            return 0;
        var odds = Combat.Odds(pool);
        var worth = w.UnitWorth * UnitValues.Of(target);
        var alive = UnitValues.Alive(worth, target.Health, target.Stats.MaxHealth, w.HealthShare);
        var kill = alive + (scoresVp ? Evaluator.KillVp(state, target, w) : 0);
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
