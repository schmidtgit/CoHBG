using CohBoardGame.Model.Dice;
using CohBoardGame.Model.Hexes;
using CohBoardGame.Model.Map;
using CohBoardGame.Model.State;
using CohBoardGame.Model.Units;

namespace CohBoardGame.Model.Rules;

/// <summary>What happened to one attacked unit.</summary>
public sealed record TargetResult(Unit Target, IReadOnlyList<Unit> Attackers, DefensePool Pool, DamageRoll Roll, bool Pinned, bool Destroyed, bool Splashed = false,
    bool Struck = false);

/// <summary>
/// Damage to one building hex (BLD-5): how much it took, its health left, and whether it fell; then
/// <see cref="MustLeave"/> is the unit standing in it, which retreats out of it once the phase is over.
/// </summary>
public sealed record BuildingHit(HexCoord Hex, int Damage, int HealthLeft, bool Destroyed, Unit? MustLeave);

/// <summary>Everything a Damage Phase did.</summary>
public sealed record DamageReport(
    IReadOnlyList<TargetResult> Targets,
    IReadOnlyList<Unit> Destroyed,
    IReadOnlyList<Unit> Pinned,
    IReadOnlyList<HexCoord> Neutralized,
    IReadOnlyDictionary<TeamId, int> Experience,
    IReadOnlyDictionary<TeamId, int> VictoryPoints,
    IReadOnlyList<Unit> AssaultsWon,
    IReadOnlyList<HexCoord> DefensesDestroyed,
    IReadOnlyList<BuildingHit>? Buildings = null)
{
    public IReadOnlyList<BuildingHit> BuildingsHit => Buildings ?? [];
}

/// <summary>
/// The dice a set of assignments places in the Damage Phase, before anything is rolled: on each unit, and on each hex
/// (battlefield defenses fall to 2 dice assigned on their hex, DamagePhase).
/// </summary>
public sealed record AssignedDice(IReadOnlyDictionary<UnitId, IReadOnlyList<Hit>> OnUnits, IReadOnlyDictionary<HexCoord, int> OnHexes)
{
    public static AssignedDice None { get; } = new(new Dictionary<UnitId, IReadOnlyList<Hit>>(), new Dictionary<HexCoord, int>());
}

/// <summary>
/// The Damage Phase (rulebook 5.0): (1) set-up machine guns place damage and pin Infantry; (2) flags are neutralized,
/// all other damage is placed, and each team gains 1 XP plus 1 per enemy unit it placed relevant damage on; (3-4)
/// defenders roll and damage is applied, all at once; (5) destroyed units are removed (1 VP to the other team unless
/// Heroic Sacrifice, 1 XP to the owner) and won Assaults take their hex. Failed Assaults wait for the player.
/// HE Splash (DFN-8) is rolled once per die before everything else and hits every visible unit around its centre,
/// friends included; it triggers only building cover, and not for the shooter's own units.
/// </summary>
public static class DamagePhase
{
    /// <summary>A set-up machine gun: places its damage in step 1 and pins Infantry it targets.</summary>
    public static bool IsPinningMachineGun(Unit unit) => unit.Stats.Has(UnitTraits.MachineGun) && unit.IsSetUp && Combat.CanAttack(unit);

    /// <summary>
    /// Infantry an MG pins: not a set-up MG, not in a building (unless it is assaulting that MG), not carried.
    /// </summary>
    public static bool CanBePinnedBy(GameState state, Unit target, Unit machineGun) =>
        target.Type.CanBePinned() && target.Hex is { } hex
        && !(target.Stats.Has(UnitTraits.MachineGun) && target.IsSetUp)
        && (state.StructureAt(hex) == StructureKind.None
            || (target.Has(UnitStatus.Assaulting) && hex == state.LocationOf(machineGun)));

    /// <summary>The Infantry these machine gun assignments would pin in step 1 (so step 2 can be planned).</summary>
    public static IReadOnlySet<UnitId> Pins(GameState state, IEnumerable<Assignment> machineGunAssignments) =>
        machineGunAssignments
            .Where(a => a.Target is { } id && state.TryGetUnit(a.Attacker, out var mg) && IsPinningMachineGun(mg)
                && state.TryGetUnit(id, out var target) && CanBePinnedBy(state, target, mg))
            .Select(a => a.Target!.Value)
            .ToHashSet();

    /// <summary>
    /// Dice placed on one unit; <see cref="Splash"/> indexes the HE Splash shot it comes from; <see cref="OffMap"/>: a
    /// commander's strike (its attacker stands in for the strike and is not on the board).
    /// </summary>
    private sealed record Placed(Unit Attacker, Unit Target, IReadOnlyList<AttackDie> Dice, int Splash = -1, bool OffMap = false);

    /// <summary>What a commander's off-map strike is, as an attacker.</summary>
    private static readonly UnitProfile OffMapStrike = new()
    {
        Name = "Off-map strike", Type = UnitType.Emplacement, BaseStats = new UnitStats { MaxHealth = 1, Range = 0 },
    };

    /// <summary>
    /// Commander strikes placed this round (CMD-3, CMD-22): their dice land on every unit on the hex, camouflaged or not,
    /// the striking team's own too (owner: friendly fire), with no vision needed, no XP, only building cover and no Frontal
    /// Armor; on an empty hex they hit its defenses. An own unit destroyed only by its own strike scores no VP (as splash).
    /// </summary>
    private static void PlaceStrikes(Game game, List<Placed> placed, List<DefenseShot> onDefenses)
    {
        var state = game.State;
        var id = -1;
        foreach (var strike in state.Strikes)
        {
            var striker = new Unit
            {
                Id = new UnitId(id--), Owner = game.Setup[strike.Team].Player, Team = strike.Team, Profile = OffMapStrike,
                Stats = OffMapStrike.BaseStats, Health = 1, Hex = strike.Hex,
            };
            var victims = state.UnitsOn(strike.Hex).ToList();
            foreach (var victim in victims)
                placed.Add(new Placed(striker, victim, strike.Dice, OffMap: true));
            if (victims.Count == 0 && (state.HexAt(strike.Hex).HasBattlefieldDefenses || Buildings.TakesDamage(state, strike.Hex)))
                onDefenses.Add(new DefenseShot(striker, strike.Hex, strike.Dice));
        }
        state.ClearStrikes();
    }

    /// <summary>Dice placed on a hex's battlefield defenses, or its building (no unit hit, no XP).</summary>
    private sealed record DefenseShot(Unit Attacker, HexCoord Hex, IReadOnlyList<AttackDie> Dice);

    /// <summary>One HE Splash shot: its HE dice are rolled once and hit everything in the area.</summary>
    private sealed record SplashShot(Unit Attacker, HexCoord Center, IReadOnlyList<AttackDie> Dice)
    {
        public List<int> Results { get; } = [];
    }

    public static DamageReport Resolve(Game game, IReadOnlyList<Assignment> assignments, IDice dice)
    {
        var state = game.State;
        Check(state, assignments);
        var seen = game.Setup.Teams.ToDictionary(t => t.Team, t => Visibility.SeenByTeam(state, t.Team));

        // Step 1: machine guns pin what they target.
        var pinned = new List<Unit>();
        var mgStep = assignments.Where(a => IsPinningMachineGun(state[a.Attacker])).ToList();
        var placed = new List<Placed>();
        var shots = new List<SplashShot>();
        var onDefenses = new List<DefenseShot>();
        foreach (var a in mgStep)
        {
            var before = placed.Count;
            Place(state, a, seen, placed, shots, onDefenses);
            foreach (var p in placed.Skip(before).Where(p => p.Target.Team != p.Attacker.Team))
            {
                var target = state[p.Target.Id];
                if (CanBePinnedBy(state, target, p.Attacker) && !target.Has(UnitStatus.Pinned))
                {
                    var pin = target.With(UnitStatus.Pinned, true);
                    state.Put(pin);
                    pinned.Add(pin);
                }
            }
        }

        // Step 2: neutralize, then everything else places its damage (pinned units can't).
        var neutralized = Flags.Neutralize(state);
        foreach (var a in assignments.Where(a => !mgStep.Contains(a)))
            Place(state, a, seen, placed, shots, onDefenses);
        PlaceStrikes(game, placed, onDefenses);

        var experience = game.Setup.Teams.ToDictionary(t => t.Team, t => 1 + placed
            .Where(p => !p.OffMap && p.Attacker.Team == t.Team && p.Target.Team != t.Team && p.Dice.Any(d => Combat.IsRelevant(p.Target, d)))
            .Select(p => p.Target.Id).Distinct().Count());

        // HE Splash is rolled first, once per die, and lands on every unit in its area.
        foreach (var shot in shots)
        {
            foreach (var _ in shot.Dice)
                shot.Results.Add(DamageDie.HighExplosiveDamage(dice.Roll()));
        }

        // Steps 3-4: each target rolls once for everything placed on it; all damage lands together.
        var results = new List<TargetResult>();
        var hitByEnemy = new HashSet<UnitId>();
        // Building damage (BLD-5): the HE and Flame that hit a unit standing in a building hit the building too, whatever
        // the unit's defense rolls; HE Splash once per hex it covers; shots at the building itself.
        var onBuildings = new Dictionary<HexCoord, int>();
        void HitBuilding(HexCoord hex, int damage)
        {
            if (damage > 0 && Buildings.TakesDamage(state, hex))
                onBuildings[hex] = onBuildings.GetValueOrDefault(hex) + damage;
        }
        foreach (var group in placed.GroupBy(p => p.Target.Id).OrderBy(g => g.Key.Value))
        {
            var target = state[group.Key];
            var hits = group.OrderBy(p => p.Splash < 0 ? 1 : 0).ToList(); // splash first: its HE is already rolled
            var pool = Combat.PoolAgainst(state, target, hits.Select(p => new Hit(p.Attacker, p.Dice, p.Splash >= 0, p.OffMap)));
            var splash = hits.Where(p => p.Splash >= 0).SelectMany(p => shots[p.Splash].Results).ToList();
            var roll = Combat.Roll(pool, dice, splash);
            if (!target.Has(UnitStatus.Assaulting))
                HitBuilding(target.Hex!.Value, roll.HeDamage - splash.Take(pool.HeDice).Sum() + pool.Flame);
            var hit = target with { Health = Math.Max(0, target.Health - roll.Damage) };
            state.Put(hit);
            if (group.Any(p => p.Attacker.Team != target.Team))
                hitByEnemy.Add(target.Id);
            results.Add(new TargetResult(hit, group.Where(p => !p.OffMap).Select(p => p.Attacker).DistinctBy(a => a.Id).ToList(), pool, roll,
                pinned.Any(p => p.Id == hit.Id), hit.IsDestroyed, group.Any(p => p.Splash >= 0), group.Any(p => p.OffMap)));
        }

        foreach (var shot in shots)
        {
            foreach (var hex in Combat.SplashArea(state, shot.Center))
                HitBuilding(hex, shot.Results.Sum());
        }
        foreach (var shot in onDefenses.Where(s => Buildings.TakesDamage(state, s.Hex)))
        {
            var damage = 0;
            foreach (var die in shot.Dice.Where(Buildings.Damages))
                damage += die.Type == DamageType.Flame ? 1 : DamageDie.HighExplosiveDamage(dice.Roll());
            HitBuilding(shot.Hex, damage);
        }

        var assigned = DiceOnHexes(state, placed, shots, onDefenses);
        var defensesDestroyed = assigned
            .Where(p => p.Value >= Defenses.FlatHealth && state.HexAt(p.Key).HasBattlefieldDefenses)
            .Select(p => p.Key)
            .OrderBy(h => h.R).ThenBy(h => h.Q)
            .ToList();
        foreach (var hex in defensesDestroyed)
            state.UpdateHex(hex, h => h.WithoutBattlefieldDefenses());

        // Step 5: remove the destroyed, score them, and resolve Assaults whose defender is gone. A unit destroyed only
        // by its own side's splash scores no VP.
        var victory = game.Setup.Teams.ToDictionary(t => t.Team, _ => 0);
        var destroyed = new List<Unit>();
        foreach (var dead in results.Where(r => r.Destroyed).Select(r => r.Target))
        {
            if (!state.TryGetUnit(dead.Id, out _))
                continue;
            foreach (var unit in Transport.Destroy(state, dead.Id))
            {
                destroyed.Add(unit);
                experience[unit.Team]++;
                if (!unit.Stats.Has(UnitTraits.HeroicSacrifice) && hitByEnemy.Contains(dead.Id))
                    victory[game.Other(unit.Team)]++;
            }
        }
        // Fallen buildings: the hex is a Destroyed Building now, and the unit standing in it (if it lives) retreats out of
        // it once the phase is over (BLD-6). It still fought this phase from the building (damage is simultaneous).
        var buildings = new List<BuildingHit>();
        foreach (var (hex, damage) in onBuildings.OrderBy(p => p.Key.R).ThenBy(p => p.Key.Q))
        {
            var fell = Buildings.TakeDamage(state, hex, damage);
            Unit? leaving = null;
            if (fell && state.HolderAt(hex) is { } holder)
            {
                leaving = holder.With(UnitStatus.MustLeaveBuilding, true);
                state.Put(leaving);
            }
            var left = fell ? 0 : Buildings.HealthLeft(state, hex) ?? 0;
            buildings.Add(new BuildingHit(hex, damage, left, fell, leaving));
        }

        var won = new List<Unit>();
        foreach (var assaulter in state.Units.Where(u => Movement.AssaultWon(state, u)).ToList())
            won.Add(Movement.ResolveAssault(state, assaulter.Id));

        foreach (var team in game.Setup.Teams)
        {
            var xp = experience[team.Team];
            var vp = victory[team.Team];
            game.UpdateEconomy(team.Team, e => e with
            {
                Experience = e.Experience + xp,
                Stockpile = e.Stockpile + ResourceAmounts.Of(ResourceType.Victory, vp),
            });
        }
        return new DamageReport(results, destroyed, pinned, neutralized, experience, victory, won, defensesDestroyed, buildings);
    }

    /// <summary>
    /// Each unit places all its damage on one target (or, with HE Splash, on one hex); heavy vehicles may instead split
    /// it by damage type.
    /// </summary>
    private static void Check(GameState state, IReadOnlyList<Assignment> assignments)
    {
        foreach (var group in assignments.GroupBy(a => a.Attacker))
        {
            if (!state.TryGetUnit(group.Key, out var attacker))
                throw new InvalidOperationException($"There is no unit {group.Key} to attack with.");
            var list = group.ToList();
            foreach (var a in list)
            {
                if ((a.Target is null) == (a.Hex is null))
                    throw new InvalidOperationException($"The {attacker.Profile.Name} needs one target: a unit, or a hex to shell with HE Splash.");
                if (a.Hex is { } hex && !Shells(attacker, a) && !state.HexAt(hex).HasBattlefieldDefenses && !Buildings.TakesDamage(state, hex))
                    throw new InvalidOperationException($"Only HE Splash, or an attack on battlefield defenses or a building, can target a hex (not the {attacker.Profile.Name}).");
            }
            if (list.Count == 1 && list[0].Only is null)
                continue;
            if (!attacker.Type.CanSplitDamage() || list.Any(a => a.Only is null) || list.Select(a => a.Only).Distinct().Count() != list.Count)
                throw new InvalidOperationException($"The {attacker.Profile.Name} places all its damage on one target (only heavy vehicles split it by damage type).");
        }
    }

    /// <summary>Whether a hex assignment shells it with HE Splash, rather than shooting the hex's defenses.</summary>
    public static bool Shells(Unit attacker, Assignment a) => Combat.Shells(attacker, a.Only);

    /// <summary>
    /// Places one assignment's dice. HE from an HE Splash unit becomes a splash shot centred on the target (or the hex)
    /// that hits every visible unit around it; its other dice go to the target as usual. Any other unit may shoot a
    /// visible hex's battlefield defenses instead of a unit.
    /// </summary>
    private static void Place(GameState state, Assignment a, IReadOnlyDictionary<TeamId, IReadOnlySet<HexCoord>> seen,
        List<Placed> placed, List<SplashShot> shots, List<DefenseShot> onDefenses)
    {
        if (TryPlace(state, a, seen[state[a.Attacker].Team], placed, shots, onDefenses) is { } refused)
            throw new InvalidOperationException(refused);
    }

    /// <summary>
    /// The dice each unit would take from these assignments, placed as <see cref="Resolve"/> places them: a unit's dice on
    /// its target, HE Splash on every visible unit around its centre (its own side's included). Shots at defenses, and
    /// assignments that could not be placed, add nothing. For forecasts: nothing is rolled and nothing changes.
    /// </summary>
    public static IReadOnlyDictionary<UnitId, IReadOnlyList<Hit>> HitsOn(GameState state, IEnumerable<Assignment> assignments,
        Func<TeamId, IReadOnlySet<HexCoord>> seenBy) => Assigned(state, assignments, seenBy).OnUnits;

    /// <summary>
    /// What these assignments place, as <see cref="Resolve"/> places them, before anything is rolled: the dice on each unit
    /// (<see cref="HitsOn"/>) and the dice on each hex (<see cref="DiceOnHexes"/>, for battlefield defenses).
    /// </summary>
    public static AssignedDice Assigned(GameState state, IEnumerable<Assignment> assignments, Func<TeamId, IReadOnlySet<HexCoord>> seenBy)
    {
        var placed = new List<Placed>();
        var shots = new List<SplashShot>();
        var onDefenses = new List<DefenseShot>();
        foreach (var a in assignments)
        {
            if (state.TryGetUnit(a.Attacker, out var attacker))
                TryPlace(state, a, seenBy(attacker.Team), placed, shots, onDefenses);
        }
        var onUnits = placed.GroupBy(p => p.Target.Id).ToDictionary(g => g.Key,
            g => (IReadOnlyList<Hit>)[.. g.Select(p => new Hit(p.Attacker, p.Dice, p.Splash >= 0))]);
        return new AssignedDice(onUnits, DiceOnHexes(state, placed, shots, onDefenses));
    }

    /// <summary>
    /// Battlefield defenses share 2 flat health: 2 or more damage assigned to anything on the hex removes them all (HE
    /// misses count). The dice assigned on each hex: each unit's relevant dice, splash once per hex it covers, and shots
    /// at the defenses.
    /// </summary>
    private static Dictionary<HexCoord, int> DiceOnHexes(GameState state, List<Placed> placed, List<SplashShot> shots, List<DefenseShot> onDefenses)
    {
        var assigned = new Dictionary<HexCoord, int>();
        void Assign(HexCoord hex, int dice) => assigned[hex] = assigned.GetValueOrDefault(hex) + dice;
        foreach (var p in placed.Where(p => p.Splash < 0))
            Assign(p.Target.Hex!.Value, p.Dice.Count(d => Combat.IsRelevant(p.Target, d)));
        foreach (var shot in shots)
        {
            foreach (var hex in Combat.SplashArea(state, shot.Center))
                Assign(hex, shot.Dice.Count);
        }
        foreach (var shot in onDefenses)
            Assign(shot.Hex, shot.Dice.Count);
        return assigned;
    }

    /// <summary>Places one assignment's dice (see <see cref="Place"/>); returns why it can't, or null.</summary>
    private static string? TryPlace(GameState state, Assignment a, IReadOnlySet<HexCoord> sight,
        List<Placed> placed, List<SplashShot> shots, List<DefenseShot> onDefenses)
    {
        var attacker = state[a.Attacker];
        IReadOnlyList<AttackDie> dice;
        Unit? target = null;
        HexCoord center;
        if (a.Hex is { } defended && !Shells(attacker, a))
        {
            dice = !sight.Contains(defended) ? []
                : state.HexAt(defended).HasBattlefieldDefenses ? Combat.DiceAt(state, attacker, defended, a.Only)
                : Buildings.DiceAt(state, attacker, defended, sight, a.Only);
            if (dice.Count == 0)
                return $"The {attacker.Profile.Name} ({attacker.Id}) cannot shoot the defenses or building at {defended}.";
            onDefenses.Add(new DefenseShot(attacker, defended, dice));
            return null;
        }
        if (a.Hex is { } hex)
        {
            dice = Combat.SplashDiceAt(state, attacker, hex, sight);
            if (dice.Count == 0)
                return $"The {attacker.Profile.Name} ({attacker.Id}) cannot shell {hex}.";
            center = hex;
        }
        else
        {
            if (a.Target is not { } id || !state.TryGetUnit(id, out target))
                return $"There is no unit {a.Target} to attack.";
            dice = Combat.DiceAgainst(state, attacker, target, sight, a.Only);
            if (dice.Count == 0)
            {
                return Combat.IsImmune(state, attacker, target, sight, a.Only)
                    ? $"The {target.Profile.Name} ({target.Id}) is immune to the {attacker.Profile.Name}'s ({attacker.Id}) damage (DMG-7)."
                    : $"The {attacker.Profile.Name} ({attacker.Id}) cannot attack the {target.Profile.Name} ({target.Id}).";
            }
            center = target.Hex!.Value;
        }

        // Split by type, keeping every die: dice are values, so a unit's two AP dice are equal (a set operation such as
        // Except would merge them into one).
        var shells = Combat.HasSplash(attacker);
        var splash = shells ? dice.Where(d => d.Type == DamageType.HighExplosive).ToList() : [];
        var direct = shells ? dice.Where(d => d.Type != DamageType.HighExplosive).ToList() : [.. dice];
        if (splash.Count > 0)
        {
            shots.Add(new SplashShot(attacker, center, splash));
            foreach (var victim in Combat.SplashVictims(state, attacker.Team, center, sight))
                placed.Add(new Placed(attacker, victim, splash, shots.Count - 1));
        }
        if (direct.Count > 0 && target is not null)
            placed.Add(new Placed(attacker, target, direct));
        return null;
    }
}
