using CohBoardGame.Model.Dice;
using CohBoardGame.Model.Hexes;
using CohBoardGame.Model.Map;
using CohBoardGame.Model.State;
using CohBoardGame.Model.Units;

namespace CohBoardGame.Model.Rules;

/// <summary>
/// One attacker placing its damage on one target in the Damage Phase (rulebook 5.0.1). Heavy vehicles may place each
/// damage type on a different target (5.0.2): one assignment per type, with <see cref="Only"/> set.
/// An HE Splash unit may instead shell a <see cref="Hex"/> (with no <see cref="Target"/>): its HE then hits every visible
/// unit on that hex and the hexes around it (DFN-8).
/// </summary>
public sealed record Assignment(UnitId Attacker, UnitId? Target = null, DamageType? Only = null, HexCoord? Hex = null);

/// <summary>
/// Dice one attacker places on a target. <see cref="Splash"/>: HE Splash, which hits everything around its centre.
/// <see cref="OffMap"/>: a commander's off-map strike on the target's hex (CMD-3: only building cover, no Frontal Armor).
/// </summary>
public readonly record struct Hit(Unit Attacker, IReadOnlyList<AttackDie> Dice, bool Splash = false, bool OffMap = false);

/// <summary>
/// Everything that decides how much damage a target takes, before dice are rolled (rulebook 5.2-5.7).
/// </summary>
/// <param name="Flame">Flame damage: guaranteed, defense cannot reduce it.</param>
/// <param name="Direct">AI and AP damage (1 each).</param>
/// <param name="HeDice">HE dice, rolled for 0/1/2 damage each.</param>
/// <param name="HeResisted">The target rolls a defense die per HE hit or crit.</param>
/// <param name="ResistedDirect">Defense dice from AI/AP the target resists (one per die).</param>
/// <param name="StaticDice">Cover, Frontal Armor and defense bonuses: rolled once however much damage came.</param>
public readonly record struct DefensePool(int Flame, int Direct, int HeDice, bool HeResisted, int ResistedDirect, int StaticDice)
{
    public bool IsEmpty => Flame == 0 && Direct == 0 && HeDice == 0;
}

/// <summary>The outcome of rolling a <see cref="DefensePool"/>.</summary>
public readonly record struct DamageRoll(int Damage, int Blocked, int DefenseDice, int HeDamage);

/// <summary>Who may attack whom, with which dice, and how the defense works out (rulebook section 5).</summary>
public static class Combat
{
    /// <summary>Probability that one defense die blocks (black or green: 4 of 6 faces).</summary>
    public const double BlockChance = 4.0 / 6.0;

    /// <summary>A unit able to place damage now: has dice, set up if it must be, not Pinned or Retreating.</summary>
    public static bool CanAttack(Unit unit) => Attacks.CanFire(unit);

    /// <summary>
    /// Whether the attacking team may target the unit: it is on the board (not a passenger), the team sees its hex
    /// (spotting), and a Camouflaged unit is spotted by an adjacent enemy or a Spots-Camo unit that sees it (DMG-4).
    /// </summary>
    public static bool IsSpotted(GameState state, Unit target, TeamId by, IReadOnlySet<HexCoord> seenByTeam)
    {
        if (target.Hex is not { } hex || !seenByTeam.Contains(hex))
            return false;
        if (!target.Stats.Has(UnitTraits.Camouflage) || state.ReconSees(by, hex))
            return true;
        return state.Units.Any(u => u.Team == by && !u.Has(UnitStatus.Retreating) && !state.IsSmoked(state.LocationOf(u))
            && (state.LocationOf(u).DistanceTo(hex) <= 1
                || (u.Stats.Has(UnitTraits.SpotsCamo) && Visibility.SeenBy(state, u).Contains(hex))));
    }

    /// <summary>
    /// The attacker's dice that may hit the target from where they stand: in range (Close Range Firepower only at
    /// range 0-1; units that cannot fire at range 1 cannot fire into their own hex), not past a building unless
    /// indirect, inside the Firing Arc for arc-limited dice, and only of type <paramref name="only"/> if given.
    /// Empty if the target cannot be attacked at all, which includes a target immune to every one of those dice (DMG-7).
    /// </summary>
    public static IReadOnlyList<AttackDie> DiceAgainst(GameState state, Unit attacker, Unit target,
        IReadOnlySet<HexCoord> seenByAttackerTeam, DamageType? only = null)
    {
        var dice = Reaching(state, attacker, target, seenByAttackerTeam, only);
        return dice.Any(d => IsRelevant(target, d)) ? dice : [];
    }

    /// <summary>
    /// Whether the attacker could reach the target (sight, range, arc) but the target is immune to every die it would
    /// place, so it may not be targeted (DMG-7): Riflemen at a tank, a flamethrower at a heavy vehicle.
    /// </summary>
    public static bool IsImmune(GameState state, Unit attacker, Unit target, IReadOnlySet<HexCoord> seenByAttackerTeam, DamageType? only = null)
    {
        var dice = Reaching(state, attacker, target, seenByAttackerTeam, only);
        return dice.Count > 0 && !dice.Any(d => IsRelevant(target, d));
    }

    /// <summary>
    /// The attacker's dice that reach a spotted target. With smoke at either end (<see cref="Smoke"/>) only an adjacent
    /// attacker reaches it (or one on the same hex, in an Assault), and that needs no spotting.
    /// </summary>
    private static IReadOnlyList<AttackDie> Reaching(GameState state, Unit attacker, Unit target,
        IReadOnlySet<HexCoord> seenByAttackerTeam, DamageType? only) =>
        !CanAttack(attacker) || target.Team == attacker.Team || target.Hex is not { } to ? []
        : InSmoke(state, state.LocationOf(attacker), to) ? state.LocationOf(attacker).DistanceTo(to) <= 1 ? DiceAt(state, attacker, to, only) : []
        : !IsSpotted(state, target, attacker.Team, seenByAttackerTeam) ? []
        : DiceAt(state, attacker, to, only);

    /// <summary>Whether either hex is smoked.</summary>
    private static bool InSmoke(GameState state, HexCoord from, HexCoord to) => state.HasSmoke && (state.IsSmoked(from) || state.IsSmoked(to));

    /// <summary>
    /// The attacker's dice that reach <paramref name="to"/> from where it stands (range, buildings, smoke, arcs), whatever
    /// is there. Spotting is checked by the callers.
    /// </summary>
    public static IReadOnlyList<AttackDie> DiceAt(GameState state, Unit attacker, HexCoord to, DamageType? only = null)
    {
        if (!CanAttack(attacker))
            return [];
        var from = state.LocationOf(attacker);
        if (Smoke.EndsInSmoke(state, from, to))
            return [];
        var distance = from.DistanceTo(to);
        var stats = attacker.Stats;
        var inRange = distance <= stats.Range && (distance >= stats.MinRange || (distance == 0 && stats.MinRange <= 1));
        bool? blocked = null; // computed only if needed
        var dice = new List<AttackDie>();
        foreach (var die in stats.Attacks)
        {
            if (only is { } type && die.Type != type)
                continue;
            if (die.CloseRange ? distance > 1 : !inRange)
                continue;
            if (!die.Indirect && distance > 1 && (blocked ??= LineOfSight.IsBlockedByBuildings(state, from, to) || Smoke.InTheWay(state, from, to)))
                continue;
            if (ArcLimited(attacker, die) && (attacker.Facing is not { } facing || !FiringArc.Contains(from, facing, to)))
                continue;
            dice.Add(die);
        }
        // Infantry in a bunker add an AP die against anything outside it (BLD-8), within their usual reach.
        if (BunkerBonus(state, attacker, to) && only is null or DamageType.ArmorPiercing && inRange
            && (distance <= 1 || !(blocked ??= LineOfSight.IsBlockedByBuildings(state, from, to) || Smoke.InTheWay(state, from, to)))
            && (!ArcLimited(attacker, BunkerDie) || (attacker.Facing is { } arc && FiringArc.Contains(from, arc, to))))
        {
            dice.Add(BunkerDie);
        }
        return dice;
    }

    /// <summary>The AP die Infantry in a bunker add (BLD-8).</summary>
    public static readonly AttackDie BunkerDie = new(DamageType.ArmorPiercing);

    /// <summary>
    /// Whether the attacker is Infantry stationed in an intact bunker (not assaulting) and <paramref name="to"/> is outside
    /// that bunker: it adds <see cref="BunkerDie"/> (BLD-8). A destroyed bunker gives no bonus.
    /// </summary>
    public static bool BunkerBonus(GameState state, Unit attacker, HexCoord to)
    {
        if (attacker.Type != UnitType.Infantry || attacker.Hex is not { } from || attacker.Has(UnitStatus.Assaulting)
            || !state.Map.Contains(from) || state.StructureAt(from) != StructureKind.Bunker)
            return false;
        return !Buildings.SameBuilding(state, from, to);
    }

    /// <summary>The facing that limits a unit's fire (set-up units, heavy vehicles), or null if it fires all round.</summary>
    public static HexDirection? ArcFacing(Unit unit) => unit.IsSetUp || unit.Type.HasPermanentFacing() ? unit.Facing : null;

    /// <summary>HE Splash turns all of a unit's HE into splash (DFN-8).</summary>
    public static bool HasSplash(Unit unit) => unit.Stats.Has(UnitTraits.HeSplash);

    /// <summary>
    /// Whether the unit's dice of <paramref name="only"/> (null: all of them) shell a hex with HE Splash. A heavy vehicle
    /// with HE Splash that splits its damage by type (DMG-2) shells only with its HE; its other types shoot like anyone's.
    /// </summary>
    public static bool Shells(Unit unit, DamageType? only) => HasSplash(unit) && only is null or DamageType.HighExplosive;

    /// <summary>
    /// The HE dice a splash unit can drop on <paramref name="center"/>: any hex its team sees, in range and arc (and
    /// line of sight unless indirect). Empty if it can't.
    /// </summary>
    public static IReadOnlyList<AttackDie> SplashDiceAt(GameState state, Unit attacker, HexCoord center, IReadOnlySet<HexCoord> seenByAttackerTeam) =>
        HasSplash(attacker) && state.Map.Contains(center) && seenByAttackerTeam.Contains(center)
            ? DiceAt(state, attacker, center, DamageType.HighExplosive)
            : [];

    /// <summary>The splash centre and the hexes around it.</summary>
    public static IEnumerable<HexCoord> SplashArea(GameState state, HexCoord center) =>
        state.Map.Neighbors(center).Prepend(center);

    /// <summary>
    /// Units HE Splash on <paramref name="center"/> hits: every unit on the area's hexes (both sides of an Assault,
    /// not passengers) that the attacking team can see, its own units included.
    /// </summary>
    public static IEnumerable<Unit> SplashVictims(GameState state, TeamId attackerTeam, HexCoord center, IReadOnlySet<HexCoord> seenByAttackerTeam) =>
        SplashArea(state, center)
            .SelectMany(state.UnitsOn)
            .Where(u => u.Team == attackerTeam || IsSpotted(state, u, attackerTeam, seenByAttackerTeam));

    /// <summary>Set-up teams, emplacements and SetsUp vehicles fire only into their arc; heavy vehicles' fixed guns too.</summary>
    public static bool ArcLimited(Unit attacker, AttackDie die) =>
        attacker.RequiresSetUp || (attacker.Type == UnitType.HeavyVehicle && die.Fixed);

    /// <summary>Every enemy the attacker could place damage on now.</summary>
    public static IEnumerable<Unit> Targets(GameState state, Unit attacker, IReadOnlySet<HexCoord> seenByAttackerTeam) =>
        state.Units.Where(t => DiceAgainst(state, attacker, t, seenByAttackerTeam).Count > 0);

    /// <summary>Damage relevant to the target: types it is not immune to (XP-1).</summary>
    public static bool IsRelevant(Unit target, AttackDie die) => DefenseMatrix.IsRelevant(target.Type, die.Type);

    /// <summary>
    /// The defense situation of a target hit by these attacks: damage by type, resistance dice (5.5), and static dice:
    /// the best cover for Infantry (5.6; none while it assaults; HE Splash only triggers building cover, and not from
    /// its own side; one more die under the Infantry Doctrine's tier 3), Frontal Armor for heavy vehicles hit by AP
    /// from inside their front arc (5.7), and defense bonuses.
    /// Splash HE counts as HE dice here; <see cref="Roll"/> takes their results, which were rolled once for the area.
    /// </summary>
    public static DefensePool PoolAgainst(GameState state, Unit target, IEnumerable<Hit> attacks)
    {
        int flame = 0, direct = 0, he = 0, resisted = 0, cover = 0;
        var frontal = false;
        var any = false;
        var to = target.Hex ?? throw new InvalidOperationException($"{target.Profile.Name} is carried and cannot be attacked.");
        foreach (var (attacker, dice, splash, offMap) in attacks)
        {
            if (dice.Count == 0)
                continue;
            any = true;
            var from = state.LocationOf(attacker);
            foreach (var die in dice)
            {
                var resistance = DefenseMatrix.For(target.Type, die.Type);
                if (resistance == Resistance.Immune)
                    continue;
                switch (die.Type)
                {
                    case DamageType.Flame: flame++; break;
                    case DamageType.HighExplosive: he++; break;
                    default:
                        direct++;
                        if (resistance == Resistance.Resistant)
                            resisted++;
                        break;
                }
                if (!offMap && die.Type == DamageType.ArmorPiercing && target.Type.HasFrontalArmor() && target.Facing is { } facing
                    && FiringArc.FrontalArmorApplies(to, facing, from))
                {
                    frontal = true;
                }
            }
            if (target.Type.BenefitsFromCover() && !target.Has(UnitStatus.Assaulting))
            {
                var dice2 = offMap
                    ? (state.BuildingAt(to) is not null ? state.StructureAt(to).CoverDice() : 0)
                    : splash
                    ? (attacker.Team != target.Team ? LineOfSight.BuildingCoverDice(state, to, from) : 0)
                    : CoverDice(state, to, from);
                cover = Math.Max(cover, dice2);
            }
        }
        if (!any)
            return default;
        var heResisted = DefenseMatrix.For(target.Type, DamageType.HighExplosive) == Resistance.Resistant;
        // Dropped to the ground (a commander's Defensive Stance): heavy cover from every side, even when assaulted.
        if (target.Has(UnitStatus.Prone))
            cover = Math.Max(cover, (int)CoverLevel.Heavy);
        // The commander's situational dice: some add to cover (Infantry Doctrine tier 3, CMD-8), some count as cover.
        var (extra, asCover) = CommanderRules.SituationalDefense(state, target, cover);
        cover = Math.Max(cover, asCover);
        var statics = cover + extra + (frontal ? DefenseMatrix.FrontalArmorDice : 0) + target.Stats.DefenseDice;
        return new DefensePool(flame, direct, he, heResisted, resisted, statics);
    }

    /// <summary>Cover Infantry on <paramref name="target"/> get against one attacker: the better of building and line cover.</summary>
    public static int CoverDice(GameState state, HexCoord target, HexCoord attacker) =>
        Math.Max(LineOfSight.BuildingCoverDice(state, target, attacker), (int)LineOfSight.LineCover(state, target, attacker));

    /// <summary>
    /// Rolls a pool: the attacker's HE dice first, then all defense dice together (only if there is damage they can
    /// block). Each success blocks one point of non-Flame damage. <paramref name="splash"/> are HE results already
    /// rolled for an HE Splash area (0, 1 or 2 each); they stand in for that many of the pool's HE dice.
    /// </summary>
    public static DamageRoll Roll(DefensePool pool, IDice dice, IReadOnlyList<int>? splash = null)
    {
        int heDamage = 0, heHits = 0;
        for (var i = 0; i < pool.HeDice; i++)
        {
            var damage = splash is not null && i < splash.Count ? splash[i] : DamageDie.HighExplosiveDamage(dice.Roll());
            heDamage += damage;
            if (damage > 0)
                heHits++;
        }
        var blockable = pool.Direct + heDamage;
        var defense = pool.ResistedDirect + (pool.HeResisted ? heHits : 0) + pool.StaticDice;
        var blocked = 0;
        if (blockable > 0)
        {
            for (var i = 0; i < defense; i++)
            {
                if (DamageDie.BlocksDamage(dice.Roll()))
                    blocked++;
            }
        }
        else
        {
            defense = 0;
        }
        return new DamageRoll(Math.Max(0, blockable - blocked) + pool.Flame, Math.Min(blocked, blockable), defense, heDamage);
    }

    /// <summary>
    /// The exact chance of each amount of damage from a pool: index d is P(damage = d). This is the combat calculator.
    /// The result is shared (cached): do not change it.
    /// </summary>
    public static double[] Odds(DefensePool pool) => OddsCache.GetOrAdd(pool, Compute);

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<DefensePool, double[]> OddsCache = new();

    private static double[] Compute(DefensePool pool)
    {
        var maxDamage = pool.Flame + pool.Direct + 2 * pool.HeDice;
        var odds = new double[maxDamage + 1];
        // HE dice: miss (2/6), hit (3/6), crit (1/6). Enumerate hits and crits.
        for (var hits = 0; hits <= pool.HeDice; hits++)
        {
            for (var crits = 0; crits + hits <= pool.HeDice; crits++)
            {
                var misses = pool.HeDice - hits - crits;
                var p = Multinomial(pool.HeDice, hits, crits, misses) * Math.Pow(3.0 / 6, hits) * Math.Pow(1.0 / 6, crits) * Math.Pow(2.0 / 6, misses);
                var blockable = pool.Direct + hits + 2 * crits;
                var defense = blockable == 0 ? 0 : pool.ResistedDirect + (pool.HeResisted ? hits + crits : 0) + pool.StaticDice;
                for (var blocked = 0; blocked <= defense; blocked++)
                {
                    var q = Binomial(defense, blocked) * Math.Pow(BlockChance, blocked) * Math.Pow(1 - BlockChance, defense - blocked);
                    odds[Math.Max(0, blockable - blocked) + pool.Flame] += p * q;
                }
            }
        }
        return odds;
    }

    public static double Expected(double[] odds)
    {
        var sum = 0.0;
        for (var d = 1; d < odds.Length; d++)
            sum += d * odds[d];
        return sum;
    }

    /// <summary>The chance the damage reaches <paramref name="health"/> (destroying the target).</summary>
    public static double KillChance(double[] odds, int health)
    {
        var sum = 0.0;
        for (var d = Math.Max(health, 0); d < odds.Length; d++)
            sum += odds[d];
        return health <= 0 ? 1 : sum;
    }

    private static double Binomial(int n, int k)
    {
        var result = 1.0;
        for (var i = 1; i <= k; i++)
            result = result * (n - k + i) / i;
        return result;
    }

    private static double Multinomial(int n, int a, int b, int c) => Binomial(n, a) * Binomial(n - a, b) * Binomial(n - a - b, c);
}
