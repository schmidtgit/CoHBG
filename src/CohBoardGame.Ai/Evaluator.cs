namespace CohBoardGame.Ai;

/// <summary>
/// Where in the round a decision is made. <see cref="OurTurnsLeft"/> and <see cref="EnemyTurnsLeft"/> count the Maneuver
/// turns still to come after the current moment: an enemy with no turns left cannot dodge, flank or move into range
/// before the Damage Phase. With the Operations Deck the team that did not pick the Operation does not know how many
/// turns there are: then the counts are what is left if there are more turns at all, and <see cref="OurMoreChance"/>
/// and <see cref="EnemyMoreChance"/> how likely that is (1 when known).
/// </summary>
public readonly record struct TurnContext(int Turn, int OurTurnsLeft, int EnemyTurnsLeft, double OurMoreChance = 1, double EnemyMoreChance = 1)
{
    /// <summary>After the Maneuver Phase (final retreats, the Damage Phase): nobody moves any more.</summary>
    public static TurnContext Settled { get; } = new(0, 0, 0);

    /// <summary>Our turn <paramref name="turn"/> of <paramref name="turns"/>; the team going first plays each turn before the other.</summary>
    public static TurnContext For(int turn, int turns, bool weGoFirst) =>
        new(turn, turns - turn, weGoFirst ? turns - turn + 1 : turns - turn);

    /// <summary>
    /// Our turn <paramref name="turn"/> when the round has one of <paramref name="possible"/> turns, each listed number as
    /// likely as the next (a number can be listed more than once); those below <paramref name="turn"/> are ruled out.
    /// </summary>
    public static TurnContext Guess(int turn, IReadOnlyList<int> possible, bool weGoFirst)
    {
        var left = possible.Where(t => t >= turn).Select(t => t - turn).ToList();
        if (left.Count == 0)
            return For(turn, turn, weGoFirst);
        if (left.Distinct().Count() == 1)
            return For(turn, turn + left[0], weGoFirst);
        var ours = left.Where(l => l > 0).ToList();
        var theirs = weGoFirst ? left.Select(l => l + 1).ToList() : ours;
        return new(turn,
            ours.Count == 0 ? 0 : (int)Math.Round(ours.Average(), MidpointRounding.AwayFromZero),
            theirs.Count == 0 ? 0 : (int)Math.Round(theirs.Average(), MidpointRounding.AwayFromZero),
            ours.Count / (double)left.Count,
            theirs.Count / (double)left.Count);
    }

    /// <summary>
    /// Our turn <paramref name="turn"/> this round, as far as <paramref name="team"/> knows the number of turns
    /// (<see cref="Operations.TurnsKnownTo"/>: exactly if it picked the Operation, else the odds from the cards it has not seen).
    /// </summary>
    public static TurnContext Known(Game game, TeamId team, int turn)
    {
        var weGoFirst = team == game.FirstThisRound;
        var possible = Operations.TurnsKnownTo(game, team);
        return possible.Count == 0 ? For(turn, Operations.FirstGameTurns, weGoFirst) : Guess(turn, possible, weGoFirst);
    }

    /// <summary>Whether we may still get another turn after this one.</summary>
    public bool OurMore => OurTurnsLeft > 0 && OurMoreChance > 0;
}

/// <summary>
/// Where the enemy could place damage before the next Damage Phase: from where its units stand, and (if it has turns
/// left) after moving. Enemy units do not move during our turn, so this is worked out once per turn. A team spends only
/// 3 CP a turn, so only a few of the units that would have to move to reach a hex can actually come: the strongest
/// <c>movers</c> per remaining turn count.
/// </summary>
public sealed class ThreatMap
{
    /// <summary>
    /// One enemy unit that can hit a hex: its expected damage against each unit type (and the part of it defense can
    /// block: all but Flame), whether it must move first, where it stands, and whether it has AP dice (which, from inside
    /// a heavy vehicle's front arc, bring its Frontal Armor).
    /// </summary>
    private sealed record Threat(double[] ByType, double[] Blockable, bool Here, HexCoord From, bool Ap);

    private static readonly int TypeCount = Enum.GetValues<UnitType>().Length;

    private readonly Dictionary<HexCoord, List<Threat>> _threats = [];
    private readonly HashSet<HexCoord> _spotted = [];
    private double _afterMoving = 1;
    private double _frontFromMovers;
    private int _movers;

    private ThreatMap()
    {
    }

    public static ThreatMap Empty { get; } = new();

    /// <summary>
    /// The threat to <paramref name="team"/>'s units from every enemy unit. Hexes an enemy can hit only after moving
    /// count <paramref name="afterMoving"/> as much as hexes it can hit from where it stands (it may not come); with no
    /// turns left it cannot move at all, and each turn lets it spend at most 3 CP, which moves about
    /// <paramref name="moversPerTurn"/> units into range. A passenger fires from wherever its transport drives.
    /// Camouflaged units are only in danger where an enemy can get next to them or a Spots-Camo unit can see them.
    /// An enemy that must move first and now stands in a heavy vehicle's front arc counts
    /// <paramref name="frontFromMovers"/> as much towards its Frontal Armor as one firing from where it stands (it may
    /// drive round to the flank).
    /// </summary>
    public static ThreatMap Against(GameState state, TeamId team, double afterMoving = 1, int enemyTurnsLeft = 4, double moversPerTurn = 1,
        double frontFromMovers = 0.5)
    {
        var map = new ThreatMap
        {
            _afterMoving = afterMoving,
            _frontFromMovers = Math.Clamp(frontFromMovers, 0, 1),
            _movers = (int)Math.Ceiling(Math.Max(0, moversPerTurn) * enemyTurnsLeft - 1e-9),
        };
        foreach (var enemy in state.Units.Where(u => u.Team != team && !u.Has(UnitStatus.Retreating)))
        {
            var moves = enemyTurnsLeft > 0 && enemy.Type.CanMove() ? Movement.RangeOf(state, Capped(enemy, enemyTurnsLeft)) : null;
            var at = state.LocationOf(enemy);
            map.MarkSpotting(enemy, at, moves);
            if (enemy.Stats.Attacks.IsEmpty)
                continue;
            var here = Combat.CanAttack(enemy)
                ? Attacks.InRangeFrom(state, enemy, at, Combat.ArcFacing(enemy)).ToHashSet()
                : [];
            var reach = moves is not null ? new HashSet<HexCoord>(Attacks.ThreatRange(state, moves)) : [];
            if (enemyTurnsLeft > 0 && enemy.CarriedBy is { } carrier && Combat.CanAttack(enemy))
            {
                // Riding along: the transport's moves carry the passenger, which fires out from where it stops.
                var drive = Movement.RangeOf(state, Capped(state[carrier], enemyTurnsLeft));
                foreach (var stop in drive.Destinations.Keys)
                    reach.UnionWith(Attacks.InRangeFrom(state, enemy, stop));
            }
            // A heavy vehicle with a turret and fixed guns: from where it stands its turret fires all round, its fixed
            // guns only into its front arc; elsewhere they fire only after it turns (CP, so like a unit that must move),
            // which it can't with its CP spent.
            var mixed = enemy.Type == UnitType.HeavyVehicle && !Attacks.UsesFiringArc(enemy) && enemy.Stats.Attacks.Any(d => d.Fixed)
                && Combat.ArcFacing(enemy) is not null;
            var canTurn = moves is { Budget: >= 1 };
            var all = Threat(enemy.Stats.Attacks, true);
            Threat? turret = null, fixedLater = null, later = null;
            foreach (var hex in reach.Concat(here).Distinct())
            {
                if (!map._threats.TryGetValue(hex, out var list))
                    map._threats[hex] = list = [];
                if (!here.Contains(hex))
                {
                    list.Add(later ??= Threat(enemy.Stats.Attacks, false));
                }
                else if (mixed && !FiringArc.Contains(at, enemy.Facing!.Value, hex))
                {
                    list.Add(turret ??= Threat(enemy.Stats.Attacks.Where(d => !d.Fixed), true));
                    if (canTurn && reach.Contains(hex))
                        list.Add(fixedLater ??= Threat(enemy.Stats.Attacks.Where(d => d.Fixed), false));
                }
                else
                {
                    list.Add(all);
                }
            }

            Threat Threat(IEnumerable<AttackDie> dice, bool fromHere)
            {
                double[] byType = new double[TypeCount], blockable = new double[TypeCount];
                for (var t = 0; t < TypeCount; t++)
                {
                    byType[t] = dice.Sum(d => UnitValues.DieAgainst(d.Type, (UnitType)t));
                    blockable[t] = dice.Where(d => d.Type != DamageType.Flame).Sum(d => UnitValues.DieAgainst(d.Type, (UnitType)t));
                }
                return new Threat(byType, blockable, fromHere, at, dice.Any(d => d.Type == DamageType.ArmorPiercing));
            }
        }
        return map;
    }

    /// <summary>Hexes where the enemy could spot a camouflaged unit: next to where it can stand, or in a spotter's sight.</summary>
    private void MarkSpotting(Unit enemy, HexCoord at, MovementRange? moves)
    {
        var stands = moves is null ? [at] : moves.Destinations.Keys.Append(at);
        if (enemy.Stats.Has(UnitTraits.SpotsCamo))
        {
            var reach = enemy.Stats.Sight + (moves is null ? 0 : stands.Max(h => h.DistanceTo(at)));
            _spotted.UnionWith(at.Within(reach));
            return;
        }
        foreach (var hex in stands)
        {
            _spotted.Add(hex);
            foreach (var d in HexDirections.All)
                _spotted.Add(hex.Neighbor(d));
        }
    }

    /// <summary>The unit with at most 3 CP per remaining turn (Speed Dice stay free).</summary>
    private static Unit Capped(Unit unit, int turns) =>
        unit with { CpSpent = Math.Max(unit.CpSpent, CommandPoints.Limit(unit) - ManeuverPlanner.CpPerTurn * turns) };

    /// <summary>
    /// Expected unprotected damage the enemy could put on this unit where it stands (none on a passenger, which cannot be
    /// targeted, nor on a camouflaged unit no enemy can spot there): every unit already in range, plus the strongest of
    /// those that would have to move, as many as the enemy's remaining CP can bring.
    /// A heavy vehicle's Frontal Armor (5.7) takes off what its blocks are worth, but no more than the damage defense can
    /// block (all but Flame) of the enemies with AP dice in its front arc: the enemy may shoot with its flankers alone.
    /// </summary>
    public double DangerTo(GameState state, Unit unit)
    {
        if (unit.Hex is not { } hex || !_threats.TryGetValue(hex, out var list)
            || (unit.Stats.Has(UnitTraits.Camouflage) && !_spotted.Contains(hex)))
        {
            return 0;
        }
        var type = (int)unit.Type;
        HexDirection? facing = unit.Type.HasFrontalArmor() ? unit.Facing : null;
        bool InFront(Threat t) => facing is { } f && t.Ap && FiringArc.FrontalArmorApplies(hex, f, t.From);
        double danger = 0, front = 0;
        List<(double Damage, Threat Threat)>? movers = null;
        foreach (var threat in list)
        {
            var damage = threat.ByType[type];
            if (threat.Here)
            {
                danger += damage;
                if (InFront(threat))
                    front += threat.Blockable[type];
            }
            else if (_movers > 0)
            {
                (movers ??= []).Add((damage, threat));
            }
        }
        if (movers is not null)
        {
            foreach (var (damage, threat) in movers.OrderByDescending(m => m.Damage).Take(_movers))
            {
                danger += _afterMoving * damage;
                if (InFront(threat))
                    front += _frontFromMovers * _afterMoving * threat.Blockable[type];
            }
        }
        if (front > 0)
            danger -= Math.Min(front, DefenseMatrix.FrontalArmorDice * Combat.BlockChance);
        return danger;
    }
}

/// <summary>
/// What the evaluator knows about the moment it judges: where the enemy can still hit, who still moves this round,
/// and the enemy's sight (its units do not move during our turn); for OKW, where a truck would make a good Tier Building.
/// </summary>
public sealed class EvalContext
{
    public EvalContext(Game game, TeamId me, TurnContext turn, AiWeights? w = null)
    {
        Turn = turn;
        Threat = ThreatMap.Against(game.State, me, afterMoving: turn.EnemyTurnsLeft > 0 ? turn.EnemyMoreChance : 1,
            enemyTurnsLeft: turn.EnemyTurnsLeft, moversPerTurn: (w ?? AiWeights.Default).ThreatMovers,
            frontFromMovers: (w ?? AiWeights.Default).FrontFromMovers);
        EnemySight = Visibility.SeenByTeam(game.State, game.Other(me));
        TierSites = turn.Turn > 0 ? TierSitePlan.For(game, me, (w ?? AiWeights.Default).ForGame(game)) : null;
    }

    public TurnContext Turn { get; }
    public ThreatMap Threat { get; }
    public IReadOnlySet<HexCoord> EnemySight { get; }

    /// <summary>OKW: site values for the Tier Building a truck is to become at the coming Supply Phase (null: none).</summary>
    internal TierSitePlan? TierSites { get; }
}

/// <summary>
/// Scores a position for one team (higher is better), in resource points:
/// <list type="bullet">
/// <item>VP, unit value on the board (less once the game is about to end), unspent resources;</item>
/// <item>the Damage Phase if it came now: machine guns pin first, then everything else; damage on enemy units that can
/// still move away this round counts less (they may not stay to be shot);</item>
/// <item>who holds each flag after this round's Supply Phase (neutralized unless assaulted or pinned, captured by
/// survivors, taken by winning assaulters), the pull of other flags, wire and tank traps on our flags, machine guns
/// covering flags;</item>
/// <item>exposure of our units to what the enemy can still reach, cover, and actions we can still use this round;</item>
/// <item>the health our Wrenches will repair at the end of the round (SUP-12), against the enemy's.</item>
/// </list>
/// Every factor is weighted by <see cref="AiWeights"/>.
/// </summary>
public static class Evaluator
{
    /// <param name="breakdown">If given, receives each term of the score by name (for explaining a choice).</param>
    private static long _scored;

    /// <summary>Positions scored so far, by every thread (for timing the search).</summary>
    public static long Scored => Interlocked.Read(ref _scored);

    public static double Score(Game game, TeamId me, AiWeights w, EvalContext? context = null, IDictionary<string, double>? breakdown = null)
    {
        Interlocked.Increment(ref _scored);
        w = w.ForGame(game);
        var phase = w.Phase ?? GamePhase.Early;
        var state = game.State;
        var opp = game.Other(me);
        var knowledge = MapKnowledge.For(state.Map);
        var routes = Routes.For(state, w);
        var turn = context?.Turn ?? TurnContext.Settled;
        var score = 0.0;
        void Add(string term, double value)
        {
            score += value;
            if (breakdown is not null)
                breakdown[term] = breakdown.TryGetValue(term, out var sum) ? sum + value : value;
        }

        // Score and stockpiles; near the end resources lose their value and units count less (see AiWeights.AtPhase).
        var material = w.Material;
        // Ahead, losses and exposure weigh more; behind, less (AiWeights.LeadCaution).
        var caution = w.LeadCaution == 0 ? 1 : Math.Exp(w.LeadCaution * Lead(game, me));
        Add("vp", w.VictoryPoint * (game.VictoryPoints(me) - game.VictoryPoints(opp)));
        Add("stockpile", material * w.Stockpile * (StockValue(game.EconomyOf(me)) - StockValue(game.EconomyOf(opp))));
        foreach (var unit in state.Units)
        {
            var value = material * UnitValues.Alive(unit, w.HealthShare);
            Add("material", unit.Team == me ? value : -value);
        }

        // The Damage Phase, if it came now: machine guns pin first; pinned Infantry neither fire nor take flags.
        var seenMe = Visibility.SeenByTeam(state, me);
        var seenOpp = context?.EnemySight ?? Visibility.SeenByTeam(state, opp);
        var mgMine = Targeting.Plan(state, me, w, seenMe, DamagePhase.IsPinningMachineGun, machineGunsPin: true);
        var mgTheirs = Targeting.Plan(state, opp, w, seenOpp, DamagePhase.IsPinningMachineGun, machineGunsPin: true);
        var pinned = DamagePhase.Pins(state, mgMine.Assignments.Concat(mgTheirs.Assignments));
        bool Fires(Unit u) => !DamagePhase.IsPinningMachineGun(u) && !pinned.Contains(u.Id);
        double EnemyStays(Unit u) =>
            (CanStillMove(u, turn.EnemyTurnsLeft) ? 1 - w.Evasion * turn.EnemyMoreChance : 1)
            * (Retreat.CanRetreat(u) ? 1 - w.RetreatEvasion : 1);
        double WeStay(Unit u) => CanStillMove(u, turn.OurTurnsLeft) ? 1 - w.OwnEvasion * turn.OurMoreChance : 1;
        var mine = Targeting.Plan(state, me, w, seenMe, Fires, stays: EnemyStays);
        var theirs = Targeting.Plan(state, opp, w, seenOpp, Fires, stays: WeStay);
        // The damage counts by the weight of the exchange (our losses more, by LossAversion); the VP kills score count
        // as VP, like any other.
        Add("fire", w.ExpectedExchange * (mgMine.ExpectedValue - mgMine.KillVp + mine.ExpectedValue - mine.KillVp));
        Add("fired at", -w.ExpectedExchange * w.LossAversion * caution
            * (mgTheirs.ExpectedValue - mgTheirs.KillVp + theirs.ExpectedValue - theirs.KillVp));
        Add("kill vp", mgMine.KillVp + mine.KillVp - mgTheirs.KillVp - theirs.KillVp);

        // Flags: what each is worth to each team (by its need), who holds them after this round, the Victory flag bonus
        // as the end nears, the pull of flags still to take, and defenses on our flags.
        var needMine = ResourceNeeds.Of(game, me, w);
        var needTheirs = ResourceNeeds.Of(game, opp, w);
        var kills = Combine(mgMine.KillChance, mine.KillChance, mgTheirs.KillChance, theirs.KillChance);

        // Sure kills: a unit that cannot get away (no move or retreat left) and cannot survive the dice is off the board
        // and a VP banked. Squared, so a sure kill counts in full and a coin flip a quarter; ours count against (only
        // kills by the other side score: HE Splash on one's own units does not).
        if (w.SureKill != 0)
        {
            double Banked(Unit unit, double chance) =>
                (material * AtStake(state, unit, w) + KillCount(state, unit) * w.VictoryPoint) * chance * chance;
            var sure = 0.0;
            foreach (var (id, chance) in Combine(mgMine.KillChance, mine.KillChance))
            {
                if (state[id] is var unit && unit.Team != me)
                    sure += Banked(unit, chance * EnemyStays(unit));
            }
            foreach (var (id, chance) in Combine(mgTheirs.KillChance, theirs.KillChance))
            {
                if (state[id] is var unit && unit.Team == me)
                    sure -= Banked(unit, chance * WeStay(unit));
            }
            Add("sure kills", w.SureKill * sure);
        }
        // What each flag matters to us by where it lies (AiWeights.HomeFlags, ContestedFlags, EnemyFlags).
        double Zone(HexCoord flag) => w.FlagsIn(knowledge.ZoneOf(me, opp, flag));
        var (flags, victoryFlags) = ProjectedFlags(game, me, w, kills, pinned, needMine, needTheirs, Zone);
        Add("flags", flags);
        if (w.ProductionValue > 0)
            Add("production", w.ProductionValue * (Production(state, me, kills, needMine, w) - Production(state, opp, kills, needTheirs, w)));
        if (phase.Endgame > 0 && w.FlagMajority > 0)
            Add("majority", w.FlagMajority * phase.Endgame * Game.VictoryFlagBonus * w.VictoryPoint * Math.Clamp(victoryFlags, -1, 1));
        Add("pressure", w.FlagPressure * (Pressure(game, me, routes, w, needMine, needTheirs, Zone, moves: true)
            - Pressure(game, opp, routes, w, needTheirs, needMine, Zone, moves: turn.EnemyTurnsLeft > 0)));
        Add("fortification", Fortification(game, me, knowledge, w, needMine) - Fortification(game, opp, knowledge, w, needTheirs));
        Add("weapon cover", WeaponCover(game, me, w) - WeaponCover(game, opp, w));
        if (w.Presence > 0)
            Add("presence", w.Presence * Presence(game, me, routes, w, needMine, needTheirs, Zone));
        if (w.Engagement > 0)
            Add("engagement", w.Engagement * (Engagement(state, me, w) - Engagement(state, opp, w)));
        // The health Wrenches bring back at the end of the round (SUP-12): damaged vehicles and emplacements next to them.
        if (w.RepairValue > 0)
            Add("repair", w.RepairValue * material * (RepairPlanner.Value(state, me, w) - RepairPlanner.Value(state, opp, w)));

        // Our units: exposure, weapons covering the enemy, cover, and actions still to use this round.
        var enemyHexes = state.Units.Where(u => u.Team == opp && u.Hex is not null).Select(u => u.Hex!.Value).ToList();
        var spareActions = 0;
        foreach (var unit in state.Units)
        {
            if (unit.Team != me)
                continue;
            if (CanStillMove(unit, turn.OurTurnsLeft))
                spareActions += Math.Min(3, CommandPoints.Available(unit));
            if (unit.Hex is not { } hex)
            {
                // A passenger cannot be targeted at all (better than any cover) while its transport lives; the
                // transport's exposure counts it.
                var from = state.LocationOf(unit);
                if (unit.Type.BenefitsFromCover() && enemyHexes.Any(e => e.DistanceTo(from) <= 6))
                    Add("cover", w.Cover * w.PassengerCover);
                continue;
            }
            if (context is not null && unit.Health > 0)
            {
                var danger = context.Threat.DangerTo(state, unit);
                if (danger > 0)
                {
                    // In the endgame a lost unit is above all a VP for the enemy. (Before then the VP of the kills the
                    // enemy can make where our units stand count in "kill vp"; where it could still reach them, the
                    // unit's value is what this weighs.)
                    var stake = material * AtStake(state, unit, w) + w.ExposureKillVp * phase.Endgame * KillVp(state, unit, w);
                    Add("exposure", -w.Exposure * caution * stake * Math.Min(1, danger / unit.Health));
                }
            }
            if (unit.IsSetUp)
                Add("arc", w.ArcCoverage * ArcTargets(state, unit, opp, unit.Stats.Attacks));
            else if (unit.Type == UnitType.HeavyVehicle && w.FixedGunArc > 0 && unit.Stats.Attacks.Any(a => a.Fixed))
                Add("fixed arc", w.FixedGunArc * ArcTargets(state, unit, opp, unit.Stats.Attacks.Where(a => a.Fixed)));
            if (unit.Type.BenefitsFromCover() && enemyHexes.Count > 0)
            {
                var enemy = enemyHexes.MinBy(e => e.DistanceTo(hex));
                if (enemy.DistanceTo(hex) <= 6)
                    Add("cover", (state.StructureAt(hex) == StructureKind.Bunker ? w.BunkerCover : w.Cover) * Combat.CoverDice(state, hex, enemy));
            }
        }
        Add("flexibility", w.Flexibility * turn.OurMoreChance * Math.Min(spareActions, ManeuverPlanner.CpPerTurn * turn.OurTurnsLeft));
        if (turn.OurMore && w.Spread > 0 && game.Round > w.OpeningRounds)
        {
            // CP spread over many units rather than poured into one: each can still follow up later this round (not in
            // the opening, the race for the flags: AiWeights.OpeningRounds).
            var concentration = state.Units.Where(u => u.Team == me).Sum(u => u.CpSpent * (u.CpSpent - 1));
            Add("spread", -w.Spread * turn.OurMoreChance * concentration);
        }

        // OKW: the best-placed supply truck drives to a good site for the Tier Building it is to become this Supply Phase.
        if (context?.TierSites is { } sites && w.TierSitePull > 0)
            Add("tier site", w.TierSitePull * sites.Best(state, me));
        return score;
    }

    /// <summary>What losing the unit costs: its value, and for a loaded transport its passenger's too (both die).</summary>
    public static double AtStake(GameState state, Unit unit, AiWeights w) =>
        UnitValues.Alive(unit, w.HealthShare)
        + (unit.Stats.Has(UnitTraits.Transport) && state.PassengerOf(unit.Id) is { } passenger
            ? UnitValues.Alive(passenger, w.HealthShare)
            : 0);

    /// <summary>The VP the enemy scores for destroying the unit (and its passenger, who dies with it), at the value of a VP.</summary>
    public static double KillVp(GameState state, Unit unit, AiWeights w) => KillCount(state, unit) * w.VictoryPoint;

    /// <summary>VP the enemy scores for destroying the unit: 1, plus 1 for a passenger who dies with it (none for Heroic Sacrifice).</summary>
    public static int KillCount(GameState state, Unit unit)
    {
        var kills = unit.Stats.Has(UnitTraits.HeroicSacrifice) ? 0 : 1;
        if (unit.Stats.Has(UnitTraits.Transport) && state.PassengerOf(unit.Id) is { } passenger && !passenger.Stats.Has(UnitTraits.HeroicSacrifice))
            kills++;
        return kills;
    }

    /// <summary>
    /// -1..1: our VP margin over the VP the leader still needs to win (0 without a VP target). Five ahead with ten still
    /// to score is 0.5; any lead once the leader needs one more VP is 1.
    /// </summary>
    public static double Lead(Game game, TeamId me)
    {
        if (game.VictoryTarget <= 0)
            return 0;
        var mine = game.VictoryPoints(me);
        var theirs = game.VictoryPoints(game.Other(me));
        var toGo = Math.Max(1, game.VictoryTarget - Math.Max(mine, theirs));
        return Math.Clamp((mine - theirs) / (double)toGo, -1, 1);
    }

    /// <summary>A unit that can still get out of the way this round: its side has turns left and it has an action to move.</summary>
    private static bool CanStillMove(Unit unit, int turnsLeft) =>
        turnsLeft > 0 && unit.Type.CanMove() && !unit.Has(UnitStatus.Assaulting) && !unit.Has(UnitStatus.Retreating)
        && CommandPoints.Available(unit) >= (unit.IsSetUp ? 2 : 1);

    public static double IncomeValue(ResourceAmounts income, AiWeights w) =>
        w.VictoryIncome * income.Victory + w.ManpowerIncome * income.Manpower
        + w.FuelIncome * income.Fuel + w.MunitionsIncome * income.Munitions;

    private static double StockValue(Economy economy) =>
        UnitValues.Of(economy.Stockpile with { Victory = 0 }) + UnitValues.ExperienceWorth * economy.Experience;

    /// <summary>Chance each unit is destroyed, combining independent plans.</summary>
    private static Dictionary<UnitId, double> Combine(params IReadOnlyDictionary<UnitId, double>[] plans)
    {
        var survive = new Dictionary<UnitId, double>();
        foreach (var plan in plans)
        {
            foreach (var (id, kill) in plan)
                survive[id] = survive.GetValueOrDefault(id, 1) * (1 - kill);
        }
        return survive.ToDictionary(p => p.Key, p => 1 - p.Value);
    }

    /// <summary>
    /// Expected income value of the flags after this round's Supply Phase, ours minus theirs (each valued by its holder's
    /// needs, so taking a flag the enemy needs hurts it more), and the expected Victory flags we hold more than them. A
    /// unit on an enemy flag neutralizes it in the Damage Phase (even if it then dies) unless the hex is being assaulted
    /// or the unit is pinned, and captures it if it survives. An assaulter that destroys the defender and survives takes
    /// the hex and captures.
    /// </summary>
    private static (double Value, double VictoryFlags) ProjectedFlags(Game game, TeamId me, AiWeights w, IReadOnlyDictionary<UnitId, double> kills,
        IReadOnlySet<UnitId> pinned, ResourceNeeds mine, ResourceNeeds theirs, Func<HexCoord, double> zone)
    {
        var state = game.State;
        double Dies(Unit u) => kills.GetValueOrDefault(u.Id);
        bool Captures(Unit u) => Flags.CanCapture(u, game.Round) && !pinned.Contains(u.Id);
        bool Neutralizes(Unit u) => Flags.CanNeutralize(u) && !pinned.Contains(u.Id);
        var total = 0.0;
        var victoryFlags = 0.0;
        foreach (var tile in state.Map.ControlPoints)
        {
            var hex = tile.Coord;
            var income = tile.ControlPoint!.Income;
            var owner = state.FlagAt(hex);
            double pMe, pThem;
            if (state.HolderAt(hex) is not { } holder)
            {
                (pMe, pThem) = Owner(owner);
            }
            else if (state.AssaulterAt(hex) is { } assaulter)
            {
                // No neutralization; the defender keeps the hex unless destroyed while the assaulter survives.
                var taken = Dies(holder) * (1 - Dies(assaulter));
                var (keepMe, keepThem) = Captures(holder) ? Owner(holder.Team) : Owner(owner);
                var (takeMe, takeThem) = Captures(assaulter) ? Owner(assaulter.Team) : Owner(owner);
                var (restMe, restThem) = Owner(owner);
                var held = 1 - Dies(holder);
                pMe = held * keepMe + taken * takeMe + (1 - held - taken) * restMe;
                pThem = held * keepThem + taken * takeThem + (1 - held - taken) * restThem;
            }
            else
            {
                var afterNeutralize = owner is { } o && o != holder.Team && Neutralizes(holder) ? null : owner;
                var survives = 1 - Dies(holder);
                var (capMe, capThem) = Captures(holder) ? Owner(holder.Team) : Owner(afterNeutralize);
                var (restMe, restThem) = Owner(afterNeutralize);
                pMe = survives * capMe + (1 - survives) * restMe;
                pThem = survives * capThem + (1 - survives) * restThem;
            }
            total += zone(hex) * (mine.ValueOf(income, w) * pMe - theirs.ValueOf(income, w) * pThem);
            if (income.Victory > 0)
                victoryFlags += pMe - pThem;
        }
        return (total, victoryFlags);

        (double Me, double Them) Owner(TeamId? team) => team is null ? (0, 0) : team == me ? (1, 0) : (0, 1);
    }

    /// <summary>
    /// Infantry Doctrine tier 2 (CMD-7): the resource each producing unit adds at this Supply Phase, valued by the team's
    /// needs, if it survives on its flag. A producing unit cannot fire (that is counted in the exchange), so this weighs
    /// production against shooting, and against moving on to neutralize enemy flags.
    /// </summary>
    private static double Production(GameState state, TeamId team, IReadOnlyDictionary<UnitId, double> kills, ResourceNeeds needs, AiWeights w)
    {
        var total = 0.0;
        foreach (var unit in state.Units)
        {
            if (unit.Team == team && unit.Production is { } resource && unit.Hex is { } hex && !unit.Has(UnitStatus.Retreating)
                && CommanderRules.ProducibleAt(state, team, hex).Contains(resource))
            {
                total += (1 - kills.GetValueOrDefault(unit.Id)) * needs.ValueOf(ResourceAmounts.Of(resource), w);
            }
        }
        return total;
    }

    /// <summary>
    /// For each flag the team does not hold and has no unit on: its value times how close a capturing unit is (1/2 one
    /// step away, 1/3 two steps, ...), where fast units are closer (<see cref="Slowness"/>). A unit takes one flag a round
    /// (<see cref="AiWeights.SharedFlagPull"/>): one standing on a flag it is taking pulls towards no other, the others are
    /// matched one to a flag, the most value × pull first, and a flag left without a unit feels its nearest one's pull at
    /// that share. A flag the enemy holds is worth its value to us plus what losing it costs the enemy; each counts by its
    /// zone (<paramref name="zone"/>, what it matters to the evaluating team). A unit that cannot get onto the flag this
    /// round (more steps than its CP left, or <paramref name="moves"/> false: the team has no turn left) pulls it at
    /// <see cref="AiWeights.LaterPull"/>. Passengers count: they get out next to the flag. Units on flags count in <see cref="ProjectedFlags"/>, and so does a unit assaulting one (by the odds that
    /// it takes the hex), so it adds no pull to the flag it assaults: standing on the hex is not holding it, and counting
    /// it here made hopeless assaults on fortified flags look like a step onto them. Distances follow
    /// <see cref="Routes"/>: around terrain the unit cannot cross, and slowed by defenses in the way.
    /// </summary>
    private static double Pressure(Game game, TeamId team, Routes routes, AiWeights w, ResourceNeeds mine, ResourceNeeds theirs,
        Func<HexCoord, double> zone, bool moves)
    {
        var state = game.State;
        var capturers = state.Units
            .Where(u => u.Team == team && CouldCapture(u, game.Round))
            .Select(u => (Hex: state.LocationOf(u), u.Type, Assaults: u.Has(UnitStatus.Assaulting) ? u.Hex : null,
                Weight: u.Profile.IsWeaponTeam ? w.WeaponTeamCapture : 1.0, Slowness: Slowness(state, u, w),
                // A passenger gets as far as its transport drives this round, and steps out.
                Cp: !moves ? 0 : CommandPoints.Available(u)
                    + (u.CarriedBy is { } carrier && state.TryGetUnit(carrier, out var transport) ? CommandPoints.Available(transport) : 0),
                // On a flag it is taking (or assaulting): that is its flag this round.
                Committed: u.Hex is { } at && state.Map[at].ControlPoint is not null && state.FlagAt(at) != team))
            .ToList();
        if (capturers.Count == 0)
            return 0;
        var flags = new List<(double Value, double[] Pull)>();
        foreach (var flag in routes.Flags)
        {
            var owner = state.FlagAt(flag);
            if (owner == team || state.HolderAt(flag)?.Team == team)
                continue;
            var pull = new double[capturers.Count];
            for (var j = 0; j < capturers.Count; j++)
            {
                var c = capturers[j];
                if (c.Assaults == flag)
                    continue;
                var steps = routes.DistanceToFlag(flag, c.Hex, c.Type);
                pull[j] = c.Weight / (1 + c.Slowness * steps) * (steps <= c.Cp ? 1 : w.LaterPull);
            }
            var income = state.Map[flag].ControlPoint!.Income;
            var value = mine.ValueOf(income, w) + (owner is not null ? w.PressureDenial * theirs.ValueOf(income, w) : 0);
            flags.Add((zone(flag) * value, pull));
        }
        var shared = Math.Clamp(w.SharedFlagPull, 0, 1);
        var matched = new double[flags.Count];
        if (shared < 1)
        {
            // One flag per free unit, the most value × pull first.
            var flagTaken = new bool[flags.Count];
            var unitTaken = capturers.Select(c => c.Committed).ToArray();
            while (true)
            {
                int bestFlag = -1, bestUnit = -1;
                var best = 0.0;
                for (var i = 0; i < flags.Count; i++)
                {
                    if (flagTaken[i])
                        continue;
                    for (var j = 0; j < capturers.Count; j++)
                    {
                        if (!unitTaken[j] && flags[i].Value * flags[i].Pull[j] > best)
                            (best, bestFlag, bestUnit) = (flags[i].Value * flags[i].Pull[j], i, j);
                    }
                }
                if (bestFlag < 0)
                    break;
                matched[bestFlag] = flags[bestFlag].Pull[bestUnit];
                flagTaken[bestFlag] = unitTaken[bestUnit] = true;
            }
        }
        var pressure = 0.0;
        for (var i = 0; i < flags.Count; i++)
            pressure += flags[i].Value * Math.Max(matched[i], shared * flags[i].Pull.Max());
        return pressure;
    }

    /// <summary>
    /// For each flag, our share of the firepower both teams could bring onto it next round, from -1 (all theirs) to 1 (all
    /// ours), times what the flag is worth to both (to us to hold, to them to lose). Firepower is measured against the
    /// Infantry that take flags and (<see cref="AiWeights.ThreatMix"/>) against the enemy army as it is: a tank destroyer
    /// facing tanks counts for what it does to them. Units count by their value: fully if
    /// they can fire on the flag after a round's move (or already can), else by 1/rounds² for the rounds they need (an
    /// emplacement only where it stands). Contested flags draw the army in, and a unit left far behind, like a tank
    /// idling at its spawn, adds little until it moves up.
    /// </summary>
    private static double Presence(Game game, TeamId me, Routes routes, AiWeights w, ResourceNeeds mine, ResourceNeeds theirs, Func<HexCoord, double> zone)
    {
        var state = game.State;
        var opp = game.Other(me);
        var armies = new Dictionary<TeamId, double[]> { [me] = ArmyMix(state, me), [opp] = ArmyMix(state, opp) };
        // What a unit threatens on a flag: its dice against the Infantry that would take it, or (ThreatMix) against the
        // enemy army as it is, so anti-tank units facing vehicles count; machine guns also pin; by health. MGs and
        // snipers covering a flag count as much as the squads on it.
        double Threat(Unit u)
        {
            var dice = u.Stats.Attacks;
            var infantry = BoardRead.Capacity(dice, UnitType.Infantry);
            var mix = Math.Clamp(w.ThreatMix, 0, 1);
            var army = armies[u.Team == me ? opp : me];
            var vsArmy = 0.0;
            for (var t = 0; t < army.Length; t++)
                vsArmy += army[t] * BoardRead.Capacity(dice, (UnitType)t);
            var threat = army.Sum() > 0 ? (1 - mix) * infantry + mix * vsArmy : infantry;
            return threat * (u.Stats.Has(UnitTraits.MachineGun) ? 1 + w.ThreatPins : 1)
                * (0.5 + 0.5 * u.Health / Math.Max(1.0, u.Stats.MaxHealth));
        }
        var fighters = state.Units
            .Where(u => !u.Stats.Attacks.IsEmpty && !u.Has(UnitStatus.Retreating))
            .Select(u => (Mine: u.Team == me, At: state.LocationOf(u), u.Type, u.Stats.Range, Pace: Pace(state, u), Value: Threat(u)))
            .ToList();
        var total = 0.0;
        foreach (var tile in state.Map.ControlPoints)
        {
            double ours = 0, enemy = 0;
            foreach (var f in fighters)
            {
                // In range now, it already threatens the flag (and whoever steps onto it); otherwise it has to move
                // there first, which counts less, and less still the more rounds it takes.
                var reach = 1.0;
                if (tile.Coord.DistanceTo(f.At) > f.Range)
                {
                    var steps = routes.DistanceToFlag(tile.Coord, f.At, f.Type) - f.Range;
                    if (f.Pace <= 0)
                        continue;
                    var rounds = Math.Max(0, steps) / (double)f.Pace;
                    reach = w.ThreatMove / Math.Max(1, rounds * rounds);
                }
                if (f.Mine)
                    ours += f.Value * reach;
                else
                    enemy += f.Value * reach;
            }
            if (ours + enemy <= 0)
                continue;
            var income = tile.ControlPoint!.Income;
            total += zone(tile.Coord) * (mine.ValueOf(income, w) + theirs.ValueOf(income, w)) * (ours - enemy) / (ours + enemy);
        }
        return total;
    }

    /// <summary>Each unit type's share of the team's army by value (all 0 with no army), Retreating units left out.</summary>
    private static double[] ArmyMix(GameState state, TeamId team)
    {
        var shares = new double[Enum.GetValues<UnitType>().Length];
        foreach (var unit in state.Units)
        {
            if (unit.Team == team && !unit.Has(UnitStatus.Retreating))
                shares[(int)unit.Type] += UnitValues.Of(unit);
        }
        var total = shares.Sum();
        for (var t = 0; total > 0 && t < shares.Length; t++)
            shares[t] /= total;
        return shares;
    }

    /// <summary>
    /// A unit that can take flags, or could once it gets out: Infantry riding in a transport count (they cannot capture
    /// from inside). Emplacements never move, so they pull towards nothing.
    /// </summary>
    public static bool CouldCapture(Unit unit, int round) =>
        unit.Type != UnitType.Emplacement
        && (Flags.CanCapture(unit, round) || (unit.CarriedBy is not null && unit.Type == UnitType.Infantry && Flags.CanNeutralize(unit)));

    /// <summary>
    /// Hexes the unit covers in a round: its CP (at most 3) and Speed Dice; a passenger rides its transport's moves and
    /// then walks its own.
    /// </summary>
    public static int Pace(GameState state, Unit unit)
    {
        var moves = BoardRead.Moves(unit);
        if (unit.CarriedBy is { } carrier && state.TryGetUnit(carrier, out var transport))
            moves += BoardRead.Moves(transport);
        return moves;
    }

    /// <summary>How much longer than for Infantry (3 moves a round) each step to a flag takes this unit: (3 / pace) to the <see cref="AiWeights.SpeedPressure"/>.</summary>
    internal static double Slowness(GameState state, Unit unit, AiWeights w) =>
        w.SpeedPressure == 0 ? 1 : Math.Pow(UnitStats.MaxCpPerRound / (double)Math.Max(1, Pace(state, unit)), w.SpeedPressure);

    /// <summary>
    /// Wire (against Infantry) and tank traps (against vehicles) on the team's flags: the enemy must assault and put 2
    /// damage on the hex to take them. Weighted by how much of the enemy's army each one stops: by the share of its
    /// army, or (<see cref="AiWeights.FortifyReach"/>) by the enemy units that could come for that flag soon, each by how
    /// many rounds it needs to get there.
    /// </summary>
    private static double Fortification(Game game, TeamId team, MapKnowledge knowledge, AiWeights w, ResourceNeeds needs)
    {
        var state = game.State;
        var enemies = state.Units.Where(u => u.Team != team && u.Type.CanMove() && !u.Has(UnitStatus.Retreating)).ToList();
        if (enemies.Count == 0)
            return 0;
        var infantry = enemies.Count(u => u.Type == UnitType.Infantry) / (double)enemies.Count;
        var vehicles = 1 - infantry;
        var reachShare = Math.Clamp(w.FortifyReach, 0, 1);
        var total = 0.0;
        foreach (var tile in state.Map.ControlPoints)
        {
            if (state.FlagAt(tile.Coord) != team)
                continue;
            var defenses = state.HexAt(tile.Coord);
            if (!defenses.BarbedWire && !defenses.TankTrap)
                continue;
            var stopped = (defenses.BarbedWire ? infantry : 0) + (defenses.TankTrap ? vehicles : 0);
            if (reachShare > 0)
            {
                double coming = 0, held = 0;
                foreach (var enemy in enemies)
                {
                    var rounds = knowledge.DistanceToFlag(tile.Coord, state.LocationOf(enemy)) / (double)Math.Max(1, Pace(state, enemy));
                    var soon = rounds <= 1 ? 1 : 1 / (rounds * rounds);
                    coming += soon;
                    if (Model.Rules.Defenses.Restricts(defenses, enemy.Type))
                        held += soon;
                }
                stopped = (1 - reachShare) * stopped + reachShare * held / Math.Max(1, coming);
            }
            total += w.Fortify * stopped * needs.ValueOf(tile.ControlPoint!.Income, w);
        }
        return total;
    }

    /// <summary>
    /// Flags and ground the team's set-up weapons cover. Machine guns deny it (enemy Infantry moving there take Overwatch
    /// damage, and pinned Infantry cannot take flags); mortars, AT guns and emplacements set up over the flags are ready
    /// for whatever comes to fight for them.
    /// </summary>
    private static double WeaponCover(Game game, TeamId team, AiWeights w)
    {
        var state = game.State;
        var total = 0.0;
        foreach (var weapon in state.Units)
        {
            if (weapon.Team != team || !weapon.IsSetUp || !Combat.CanAttack(weapon) || weapon.Hex is not { } at || weapon.Facing is not { } facing)
                continue;
            var machineGun = weapon.Stats.Has(UnitTraits.MachineGun);
            var covered = Attacks.InRangeFrom(state, weapon, at, facing).ToList();
            if (machineGun)
                total += w.MachineGunArea * covered.Count;
            foreach (var hex in covered)
            {
                if (state.Map[hex].ControlPoint is { } flag && state.FlagAt(hex) != game.Other(team))
                    total += (machineGun ? w.MachineGunDenial : w.WeaponFlagCover) * IncomeValue(flag.Income, w);
            }
        }
        return total;
    }

    /// <summary>
    /// What the team's units could hit next round: for each unit and enemy, the enemy's value times the share of its
    /// health the unit's dice take, by how sure they are to meet (in range after the unit's own move, or only if both
    /// move). A passenger moves with its transport and cannot be hit, so a loaded transport driving up adds its
    /// passenger's guns without offering it as a target.
    /// </summary>
    private static double Engagement(GameState state, TeamId team, AiWeights w)
    {
        var total = 0.0;
        var targets = state.Units.Where(u => u.Team != team && u.Hex is not null).ToList();
        if (targets.Count == 0)
            return 0;
        foreach (var unit in state.Units)
        {
            if (unit.Team != team || unit.Stats.Attacks.IsEmpty || unit.Has(UnitStatus.Retreating))
                continue;
            var at = state.LocationOf(unit);
            var moves = BoardRead.Moves(unit);
            if (unit.CarriedBy is { } carrier && state.TryGetUnit(carrier, out var transport))
                moves = Math.Max(moves, BoardRead.Moves(transport));
            foreach (var target in targets)
            {
                var distance = target.Hex!.Value.DistanceTo(at);
                var reach = distance <= unit.Stats.Range + moves ? 1
                    : distance <= unit.Stats.Range + moves + BoardRead.Moves(target) ? w.ReachBothMove / Math.Max(0.05, w.ReachOneMove)
                    : 0;
                if (reach > 0)
                    total += reach * UnitValues.Of(target) * Math.Min(1, BoardRead.Capacity(unit.Stats.Attacks, target.Type) / Math.Max(1, target.Health));
            }
        }
        return total;
    }

    /// <summary>
    /// Enemy value inside the arc and range (one hex more) of a set-up unit or of a heavy vehicle's fixed guns, whether
    /// or not they can fire at it right now, times what <paramref name="dice"/> do to it.
    /// </summary>
    private static double ArcTargets(GameState state, Unit unit, TeamId enemy, IEnumerable<AttackDie> dice)
    {
        if (unit.Hex is not { } hex || unit.Facing is not { } facing)
            return 0;
        var arcDice = dice.ToList();
        var indirect = arcDice.Any(a => a.Indirect);
        return state.Units
            .Where(e => e.Team == enemy && e.Hex is { } at && at.DistanceTo(hex) <= unit.Stats.Range + 1
                && at.DistanceTo(hex) >= unit.Stats.MinRange && FiringArc.Contains(hex, facing, at)
                && (indirect || !LineOfSight.IsBlockedByBuildings(state, hex, at)))
            .Sum(e => UnitValues.Of(e) * arcDice.Sum(a => UnitValues.DieAgainst(a.Type, e.Type)));
    }
}
