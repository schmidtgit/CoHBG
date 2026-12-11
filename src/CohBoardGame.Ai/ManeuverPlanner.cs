using CohBoardGame.Model.Content;

namespace CohBoardGame.Ai;

/// <summary>
/// Plays a Maneuver turn one step at a time. A step is a short sequence of actions for one unit: a move; an Assault; a
/// move and set up; pack up, move and set up; setting up (weapon teams, emplacements); a turn; building defenses;
/// switching a T-70 to capturing; a retreat. Each candidate step is tried on a copy of the game and scored with the
/// <see cref="Evaluator"/>; the best one is played if it beats doing nothing. This keeps the search small: it never looks
/// at combinations of units, and the evaluator's damage forecast stands in for looking ahead.
/// </summary>
public sealed partial class ManeuverPlanner(AiWeights w, Random random)
{
    /// <summary>CP each player may spend per turn (rulebook 4.1; the number of turns comes from the Operation, or is 4).</summary>
    public const int CpPerTurn = 3;

    /// <summary>Every candidate step with its score (no noise), best first, and the score of doing nothing (for explaining).</summary>
    public (double Baseline, IReadOnlyList<(IReadOnlyList<GameAction> Step, double Score)> Steps) Ranked(Game game, TeamId team, int cpLeft, EvalContext context)
    {
        var ranked = new List<(IReadOnlyList<GameAction> Step, double Score)>();
        foreach (var step in Candidates(game, team, cpLeft, context.Threat))
        {
            var trial = game.Clone();
            var before = CpSpent(trial, team);
            if (TryApply(trial, step) && CpSpent(trial, team) - before <= cpLeft)
                ranked.Add((step, Evaluator.Score(trial, team, w, context)));
        }
        return (Evaluator.Score(game, team, w, context), ranked.OrderByDescending(r => r.Score).ToList());
    }

    private AiWeights W => w;

    private Random Rng => random;

    /// <summary>
    /// The next step for the team, or null to end its turn: the best single step, or with <see cref="Search"/> planning
    /// whole turns, the next step of the best turn. A retreat it chooses waits for the final retreat step
    /// (<see cref="Retreats"/>): the unit stays where the enemy has to deal with it, and the turn is planned as if it had
    /// gone.
    /// </summary>
    public IReadOnlyList<GameAction>? Next(Game game, TeamId team, int cpLeft, EvalContext context)
    {
        for (var i = 0; i < 12; i++)
        {
            var planned = AsPlanned(game, team);
            var step = Opening(planned, team, cpLeft) is { } ability ? [ability]
                : Search.PlansTurns ? NextPlanned(planned, team, cpLeft, context) : NextStep(planned, team, cpLeft, context);
            if (step is [RetreatUnit retreat])
            {
                _retreats[retreat.Unit] = retreat.To;
                continue;
            }
            return step is null ? null : WithForcedRetreats(planned, step);
        }
        return null;
    }

    /// <summary>
    /// Retreats the team means to make this round and has not made yet (unit and hex): chosen in its turns, made in the
    /// final retreat step (<see cref="FinalRetreats"/>). Retreating early is legal but rarely good: a unit left standing
    /// draws the enemy's moves and fire, and then leaves before the Damage Phase. Only when another of our units is to
    /// end on its hex does it retreat at once (<see cref="WithForcedRetreats"/>).
    /// </summary>
    private readonly Dictionary<UnitId, HexCoord> _retreats = [];

    private int _retreatsRound = -1;

    /// <summary>Where each unit that means to retreat stands on the real board (as of the last <see cref="AsPlanned"/>).</summary>
    private readonly Dictionary<UnitId, HexCoord?> _standing = [];

    /// <summary>The retreats the team means to make this round (<see cref="_retreats"/>).</summary>
    public IReadOnlyDictionary<UnitId, HexCoord> Retreats => _retreats;

    /// <summary>Remembers that the unit is to retreat to <paramref name="to"/> this round (as choosing the retreat does).</summary>
    internal void PlanRetreat(Game game, UnitId unit, HexCoord to)
    {
        AsPlanned(game, game.State[unit].Team);
        _retreats[unit] = to;
    }

    /// <summary>
    /// The game as the team plans it: its units that mean to retreat already retreated (the same game if none). A
    /// retreat that can no longer be made (the unit is gone or cannot retreat) is forgotten, and all of them at a new round.
    /// </summary>
    private Game AsPlanned(Game game, TeamId team)
    {
        if (_retreatsRound != game.Round)
        {
            _retreats.Clear();
            _retreatsRound = game.Round;
        }
        _standing.Clear();
        if (_retreats.Count == 0)
            return game;
        var planned = game.Clone();
        foreach (var (id, to) in _retreats.OrderBy(r => r.Key.Value).ToList())
        {
            if (!game.State.TryGetUnit(id, out var unit) || unit.Team != team || !CanRetreat(unit) || !TryApply(planned, [new RetreatUnit(id, to)]))
                _retreats.Remove(id);
            else
                _standing[id] = unit.Hex;
        }
        return _retreats.Count == 0 ? game : planned;
    }

    /// <summary>
    /// The step as played on the real board: a unit that means to retreat retreats first if the step puts another of our
    /// units on its hex (the plan saw that hex empty). That is the one time an early retreat pays.
    /// </summary>
    private IReadOnlyList<GameAction> WithForcedRetreats(Game planned, IReadOnlyList<GameAction> step)
    {
        if (_retreats.Count == 0)
            return step;
        var after = planned.Clone();
        if (!TryApply(after, step))
            return step;
        var forced = new List<GameAction>();
        foreach (var (id, to) in _retreats.OrderBy(r => r.Key.Value).ToList())
        {
            // Where the unit stands on the real board: the hex it left in the plan.
            if (_standing.GetValueOrDefault(id) is not { } hex)
                continue;
            var there = planned.State.UnitsOn(hex).Select(u => u.Id).ToHashSet();
            if (after.State.UnitsOn(hex).Any(u => !there.Contains(u.Id)))
            {
                forced.Add(new RetreatUnit(id, to));
                _retreats.Remove(id);
            }
        }
        return forced.Count == 0 ? step : [.. forced, .. step];
    }

    /// <summary>For commander abilities used at the start of the Maneuver Phase (strikes, recon, group moves, round buffs).</summary>
    private PurchasePlanner? _commander;

    /// <summary>
    /// A commander ability paid with the team's very first CP of the round (before any unit spent one), if one is worth
    /// its cost now: <see cref="PurchasePlanner.OpeningAbility"/>.
    /// </summary>
    private UseCommanderAbility? Opening(Game game, TeamId team, int cpLeft)
    {
        if (game.State.CommanderOf(team) is not { } commander || commander.AbilityCp > 0 || CpSpent(game, team) > 0
            || !commander.Active<Ability>().Any(a => a.Effect.When == AbilityTiming.ManeuverStart && !commander.UsedThisRound.Contains(a.Tier)))
        {
            return null;
        }
        _commander ??= new PurchasePlanner(w, random);
        return _commander.OpeningAbility(game, team, cpLeft);
    }

    private IReadOnlyList<GameAction>? NextStep(Game game, TeamId team, int cpLeft, EvalContext context)
    {
        var choice = new StepChoice();
        foreach (var _ in ChooseStep(game, team, cpLeft, context, choice))
        {
        }
        return choice.Best;
    }

    private sealed class StepChoice
    {
        public IReadOnlyList<GameAction>? Best { get; set; }
    }

    /// <summary>
    /// The best single step (into <paramref name="choice"/>), if it beats doing nothing by <see cref="AiWeights.MinimumGain"/>;
    /// a little at a time: each item is one candidate scored.
    /// </summary>
    private IEnumerable<bool> ChooseStep(Game game, TeamId team, int cpLeft, EvalContext context, StepChoice choice)
    {
        var bestScore = Evaluator.Score(game, team, w, context) + w.MinimumGain;
        foreach (var step in Candidates(game, team, cpLeft, context.Threat))
        {
            var trial = game.Clone();
            var before = CpSpent(trial, team);
            if (!TryApply(trial, step) || CpSpent(trial, team) - before > cpLeft)
                continue;
            var score = Evaluator.Score(trial, team, w, context) + w.Noise * (random.NextDouble() - 0.5);
            if (score > bestScore)
            {
                bestScore = score;
                choice.Best = step;
            }
            yield return false;
        }
    }

    /// <summary>
    /// The final retreat step at the end of the Maneuver Phase (nobody moves after it): retreat each Infantry unit whose
    /// retreat makes the position better (it would die for nothing, or saves VP). Applied to <paramref name="game"/>.
    /// The retreats planned in the team's turns (<see cref="Retreats"/>) are made now unless staying has turned out
    /// better (they need no <see cref="AiWeights.MinimumGain"/>): the enemy has spent its turns on those units.
    /// </summary>
    public IReadOnlyList<GameAction> FinalRetreats(Game game, TeamId team)
    {
        var context = new EvalContext(game, team, TurnContext.Settled, w);
        var planned = _retreatsRound == game.Round ? _retreats.Keys.ToHashSet() : [];
        _retreats.Clear();
        var retreats = new List<GameAction>();
        for (var i = 0; i < 12; i++)
        {
            var stay = Evaluator.Score(game, team, w, context);
            var bestGain = 0.0;
            GameAction? best = null;
            foreach (var unit in game.State.Units.Where(u => u.Team == team && CanRetreat(u)))
            {
                if (RetreatTarget(game.State, unit, context.Threat) is not { } to)
                    continue;
                var retreat = new RetreatUnit(unit.Id, to);
                var trial = game.Clone();
                if (!TryApply(trial, [retreat]))
                    continue;
                // A planned retreat goes unless staying is better; any other must gain MinimumGain.
                var gain = Evaluator.Score(trial, team, w, context) - stay - (planned.Contains(unit.Id) ? 0 : w.MinimumGain);
                if (gain > bestGain || (gain == bestGain && best is null && planned.Contains(unit.Id)))
                {
                    bestGain = gain;
                    best = retreat;
                }
            }
            if (best is null)
                break;
            best.Apply(game);
            retreats.Add(best);
        }
        return retreats;
    }

    /// <summary>
    /// Turns of 3 CP the team wants this round: each unit with a step that would improve the position (by more than
    /// <see cref="AiWeights.MinimumGain"/>) wants the CP of its best one. Units in position (a set-up mortar or machine gun
    /// with targets, a squad holding its flag) want none, and Speed Dice are free.
    /// </summary>
    public double WantedTurns(Game game, TeamId team)
    {
        var context = new EvalContext(game, team, TurnContext.For(1, Operations.FirstGameTurns, weGoFirst: true), w);
        var baseline = Evaluator.Score(game, team, w, context);
        var best = new Dictionary<UnitId, (double Gain, int Cp)>();
        foreach (var step in Candidates(game, team, CpPerTurn, context.Threat))
        {
            if (Actor(step[0]) is not { } unit)
                continue;
            var trial = game.Clone();
            var before = CpSpent(trial, team);
            if (!TryApply(trial, step) || CpSpent(trial, team) - before is var cp && cp > CpPerTurn)
                continue;
            var gain = Evaluator.Score(trial, team, w, context) - baseline;
            if (gain > w.MinimumGain && (!best.TryGetValue(unit, out var b) || gain > b.Gain))
                best[unit] = (gain, cp);
        }
        return best.Values.Sum(b => b.Cp) / (double)CpPerTurn;
    }

    /// <summary>
    /// The option of this round's Operations card closest to the turns the team wants (times
    /// <see cref="AiWeights.OperationTurns"/>); on a tie the fewer turns, as the enemy moves last and would use the extra
    /// one to react.
    /// </summary>
    public OperationSide PickOperation(Game game, TeamId team)
    {
        var card = game.Operation?.Card ?? throw new InvalidOperationException("No Operations card has been drawn.");
        var wanted = WantedTurns(game, team) * w.OperationTurns;
        return new[] { OperationSide.Top, OperationSide.Bottom }
            .OrderBy(side => Math.Abs(card.Turns(side) - wanted))
            .ThenBy(card.Turns)
            .First();
    }

    /// <summary>The unit an action of a Maneuver step is for.</summary>
    private static UnitId? Actor(GameAction action) => action switch
    {
        MoveUnit a => a.Unit,
        SetUpUnit a => a.Unit,
        PackUpUnit a => a.Unit,
        RotateUnit a => a.Unit,
        BuildDefenses a => a.Unit,
        ToggleCaptureMode a => a.Unit,
        RetreatUnit a => a.Unit,
        ToggleProduction a => a.Unit,
        PantherAdvance a => a.Unit,
        UseCommanderAbility a => a.Unit,
        _ => null,
    };

    /// <summary>CP the team's units have spent this round (Speed Dice are free and not counted).</summary>
    public static int CpSpent(Game game, TeamId team) => game.State.Units.Where(u => u.Team == team).Sum(u => u.CpSpent);

    private static bool CanRetreat(Unit unit) => Retreat.CanRetreat(unit);

    /// <summary>
    /// The safest hex closer to home within a retreat's six steps (which end at the first Retreat Point reached), or
    /// null if none is closer.
    /// </summary>
    public static HexCoord? RetreatTarget(GameState state, Unit unit, ThreatMap threat) =>
        SafestTowardsHome(state, unit, Retreat.Destinations(state, unit), threat);

    /// <summary>
    /// Of <paramref name="options"/>, hexes the unit may retreat to, the safest one towards a Retreat Point: closer to its
    /// Spawn Area, or to the nearest of its Retreat Points (next to a Major, say), than where it is. On equal danger the
    /// one nearest a Retreat Point, then nearest the Spawn Area. Null if none is towards one.
    /// </summary>
    public static HexCoord? SafestTowardsHome(GameState state, Unit unit, IEnumerable<HexCoord> options, ThreatMap threat)
    {
        var knowledge = MapKnowledge.For(state.Map);
        var at = state.LocationOf(unit);
        var toPoint = DistancesToRetreatPoints(state, unit);
        int ToPoint(HexCoord h) => toPoint.GetValueOrDefault(h, 99);
        int ToSpawn(HexCoord h) => knowledge.DistanceToSpawn(unit.Team, h);
        return options
            .Where(h => ToSpawn(h) < ToSpawn(at) || ToPoint(h) < ToPoint(at))
            .OrderBy(h => threat.DangerTo(state, unit with { Hex = h, CarriedBy = null }))
            .ThenBy(ToPoint)
            .ThenBy(ToSpawn)
            .ThenBy(h => h.R).ThenBy(h => h.Q)
            .Cast<HexCoord?>()
            .FirstOrDefault();
    }

    /// <summary>Retreat steps from each hex to the nearest of the unit's Retreat Points (around water and red lines).</summary>
    private static Dictionary<HexCoord, int> DistancesToRetreatPoints(GameState state, Unit unit)
    {
        var points = Retreat.Points(state, unit.Team, unit.Id);
        var distance = points.ToDictionary(h => h, _ => 0);
        var queue = new Queue<HexCoord>(points);
        while (queue.Count > 0)
        {
            var hex = queue.Dequeue();
            foreach (var d in HexDirections.All)
            {
                var next = hex.Neighbor(d);
                if (!distance.ContainsKey(next) && state.Map.Contains(next) && Movement.CanRetreatThrough(state, unit.Type, next, d.Opposite()))
                {
                    distance[next] = distance[hex] + 1;
                    queue.Enqueue(next);
                }
            }
        }
        return distance;
    }

    private static bool TryApply(Game game, IReadOnlyList<GameAction> step)
    {
        try
        {
            foreach (var action in step)
                action.Apply(game);
            return true;
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or KeyNotFoundException)
        {
            return false;
        }
    }

    private IEnumerable<IReadOnlyList<GameAction>> Candidates(Game game, TeamId team, int cpLeft, ThreatMap threat)
    {
        var state = game.State;
        foreach (var unit in state.Units.Where(u => u.Team == team).ToList())
        {
            if (unit.Has(UnitStatus.Retreating) || unit.Has(UnitStatus.Assaulting))
                continue;

            // Badly hurt Infantry under threat may run home (free, any time in our turn).
            if (CanRetreat(unit) && unit.Health <= w.RetreatHealth * unit.Stats.MaxHealth && threat.DangerTo(state, unit) > 0
                && RetreatTarget(state, unit, threat) is { } home)
            {
                yield return [new RetreatUnit(unit.Id, home)];
            }

            var actions = Math.Min(CommandPoints.Available(unit), cpLeft + CommandPoints.SpeedDiceLeft(unit));
            // Commander abilities first: Panther Advance costs no action, and gives the Speed Dice it moves on.
            foreach (var step in CommanderSteps(game, unit, actions))
                yield return step;
            if (actions <= 0)
                continue;

            foreach (var step in DefenseSteps(state, unit, threat))
                yield return step;
            if (unit.Stats.Has(UnitTraits.FireCaptureToggle))
                yield return [new ToggleCaptureMode(unit.Id)];

            if (unit.Type == UnitType.Emplacement)
            {
                foreach (var step in EmplacementSteps(state, unit, actions))
                    yield return step;
                continue;
            }
            if (unit.RequiresSetUp)
            {
                foreach (var step in WeaponTeamSteps(state, unit, actions))
                    yield return step;
                continue;
            }

            var range = Movement.RangeOf(state, unit);
            var heavy = unit.Type.HasPermanentFacing();
            foreach (var (hex, cost) in range.Destinations.Concat(range.Embarks))
            {
                if (cost <= 0 || cost > actions)
                    continue;
                yield return [new MoveUnit(unit.Id, hex)];
                if (heavy && range.Destinations.ContainsKey(hex))
                {
                    // MOV-5: the step may end with a turn for the same CP, so Frontal Armor and the fixed guns can face
                    // where they should without a separate rotation.
                    var cheapest = range.FacingAt(hex);
                    foreach (var (facing, price) in range.FacingsAt(hex))
                    {
                        if (price == cost && facing != cheapest)
                            yield return [new MoveUnit(unit.Id, hex, facing)];
                    }
                }
            }
            // Assaults: fight and take the hex in the same round, and stop the defender neutralizing our flag.
            foreach (var (hex, cost) in range.Assaults)
            {
                if (cost <= actions && !range.Destinations.ContainsKey(hex) && state.HolderAt(hex) is { } defender && defender.Team != team)
                    yield return [new MoveUnit(unit.Id, hex)];
            }
            if (unit.Type.HasPermanentFacing())
            {
                yield return [new RotateUnit(unit.Id, 1)];
                yield return [new RotateUnit(unit.Id, -1)];
            }
        }
    }

    /// <summary>
    /// Commander abilities in the Maneuver Phase, by effect type:
    /// <list type="bullet">
    /// <item>No Fire production: take a No Fire die to produce on a flag we hold (where the unit stands, or after stepping
    /// onto one), for each resource the flag gives; drop it to fire or move on. The evaluator weighs the resource against
    /// the fire given up and the flags it could neutralize instead.</item>
    /// <item>SpeedBoost (before the unit's first CP): pay, then move on the Speed Die it gives.</item>
    /// <item>Prone: drop to the ground where the enemy can hit it (the evaluator sees the heavy cover).</item>
    /// <item>The Panther Advance special rule: with a move of the Command Panther or of one of the Infantry next to it, each
    /// on the Speed Die the advance gives.</item>
    /// </list>
    /// </summary>
    private static IEnumerable<IReadOnlyList<GameAction>> CommanderSteps(Game game, Unit unit, int actions)
    {
        var state = game.State;
        if (state.CommanderOf(unit.Team) is not { } commander)
            yield break;
        if (actions >= 1 && CommanderRules.WhyCannotToggleProduction(state, unit) is null)
        {
            if (unit.Production is not null)
            {
                yield return [new ToggleProduction(unit.Id)];
            }
            else
            {
                foreach (var resource in CommanderRules.ProducibleAt(state, unit.Team, unit.Hex!.Value))
                    yield return [new ToggleProduction(unit.Id, resource)];
                if (actions >= 2)
                {
                    foreach (var (hex, cost) in Movement.RangeOf(state, unit).Destinations)
                    {
                        if (cost <= 0 || cost + 1 > actions)
                            continue;
                        foreach (var resource in CommanderRules.ProducibleAt(state, unit.Team, hex))
                            yield return [new MoveUnit(unit.Id, hex), new ToggleProduction(unit.Id, resource)];
                    }
                }
            }
        }

        foreach (var (tier, _, ability) in commander.Active<Ability>())
        {
            if (ability.Units?.Matches(unit) == false || !PurchasePlanner.Affordable(game.EconomyOf(unit.Team).Stockpile, ability.Cost.Resources))
                continue;
            if (ability.Kind == AbilityKind.SpeedBoost && actions >= 1 && CommanderRules.WhyCannotUse(game, unit.Team, tier, unit.Id) is null)
            {
                var use = new UseCommanderAbility(unit.Team, tier, unit.Id);
                var boosted = unit with { GrantedSpeedDice = unit.GrantedSpeedDice + 1, Health = unit.Health - ability.Cost.Health };
                var shadow = state.Clone();
                shadow.Put(boosted);
                foreach (var (hex, cost) in Movement.RangeOf(shadow, boosted).Destinations)
                {
                    if (cost > CommandPoints.SpeedDiceLeft(unit) && cost <= actions + 1)
                        yield return [use, new MoveUnit(unit.Id, hex)];
                }
            }
            else if (ability.Kind == AbilityKind.Prone && actions >= ability.Cost.Cp && unit.CpSpent > 0
                && CommanderRules.WhyCannotUse(game, unit.Team, tier, unit.Id) is null)
            {
                yield return [new UseCommanderAbility(unit.Team, tier, unit.Id)];
            }
        }

        if (unit.Profile == Commanders.CommandPanther && CommanderRules.WhyCannotAdvance(state, unit) is null
            && game.EconomyOf(unit.Team).Stockpile.Munitions >= CommanderRules.AdvanceCost)
        {
            var advance = new PantherAdvance(unit.Id);
            var boosted = unit with { GrantedSpeedDice = unit.GrantedSpeedDice + 1 };
            var shadow = state.Clone();
            shadow.Put(boosted);
            foreach (var (hex, cost) in Movement.RangeOf(shadow, boosted).Destinations)
            {
                if (cost > 0 && cost <= actions + 1)
                    yield return [advance, new MoveUnit(unit.Id, hex)];
            }
            foreach (var rider in CommanderRules.AdvanceGroup(state, unit).Skip(1))
            {
                var walker = rider with { GrantedSpeedDice = rider.GrantedSpeedDice + 1 };
                shadow.Put(walker);
                foreach (var (hex, cost) in Movement.RangeOf(shadow, walker).Destinations)
                {
                    if (cost == 1)
                        yield return [advance, new MoveUnit(rider.Id, hex)];
                }
            }
        }
    }

    /// <summary>
    /// Battlefield defenses on the unit's hex: wire and a tank trap when it stands on a flag (so the flag holds after it
    /// leaves), sandbags facing the nearest enemy when the enemy is close.
    /// </summary>
    private static IEnumerable<IReadOnlyList<GameAction>> DefenseSteps(GameState state, Unit unit, ThreatMap threat)
    {
        if (Defenses.WhyCannotBuild(state, unit) is not null)
            yield break;
        var hex = state.LocationOf(unit);
        var here = state.HexAt(hex);
        if (state.Map[hex].ControlPoint is not null)
        {
            if (!here.BarbedWire)
                yield return [new BuildDefenses(unit.Id, [new DefensePiece(DefenseKind.BarbedWire)])];
            if (!state.HasTankTrap(hex))
                yield return [new BuildDefenses(unit.Id, [new DefensePiece(DefenseKind.TankTrap)])];
        }
        if (unit.Type.BenefitsFromCover() && unit.Hex is not null)
        {
            var enemies = state.Units.Where(u => u.Team != unit.Team && u.Hex is { } at && at.DistanceTo(hex) <= 6).ToList();
            if (enemies.Count == 0)
                yield break;
            var towards = MapKnowledge.Towards(hex, enemies.MinBy(e => e.Hex!.Value.DistanceTo(hex))!.Hex!.Value);
            foreach (var facing in new[] { towards, towards.Rotate(-1) })
            {
                if ((Defenses.SandbagSides(facing) & ~here.Sandbags) != HexDirectionSet.None)
                    yield return [new BuildDefenses(unit.Id, [new DefensePiece(DefenseKind.Sandbags, facing)])];
            }
        }
    }

    /// <summary>Emplacements never move: set up facing the best arc, or turn the arc (pack up and set up: 2 actions).</summary>
    private static IEnumerable<IReadOnlyList<GameAction>> EmplacementSteps(GameState state, Unit unit, int actions)
    {
        if (!unit.RequiresSetUp || unit.Hex is not { } hex)
            yield break;
        if (!unit.IsSetUp)
        {
            if (WeaponTeams.CanSetUp(state, unit))
            {
                foreach (var facing in Facings(state, unit, hex).Take(2))
                    yield return [new SetUpUnit(unit.Id, facing)];
            }
        }
        else if (actions >= 2)
        {
            var best = Facings(state, unit, hex).First();
            if (best != unit.Facing)
                yield return [new PackUpUnit(unit.Id), new SetUpUnit(unit.Id, best)];
        }
    }

    private IEnumerable<IReadOnlyList<GameAction>> WeaponTeamSteps(GameState state, Unit unit, int actions)
    {
        if (unit.IsSetUp)
        {
            yield return [new PackUpUnit(unit.Id)];
            if (actions >= 2 && unit.Hex is { } at && Facings(state, unit, at).First() is var turnTo && turnTo != unit.Facing)
                yield return [new PackUpUnit(unit.Id), new SetUpUnit(unit.Id, turnTo)];
            if (actions < 3 || unit.Hex is null)
                yield break;
            var packed = CommandPoints.Spend(unit, 1).With(UnitStatus.NoFire, true);
            var range = Movement.RangeOf(state, packed);
            foreach (var (hex, cost) in range.Destinations)
            {
                if (cost > 0 && cost + 2 <= actions && WeaponTeams.CanSetUpAt(state, unit, hex))
                    yield return [new PackUpUnit(unit.Id), new MoveUnit(unit.Id, hex), new SetUpUnit(unit.Id, BestFacing(state, unit, hex))];
            }
            yield break;
        }

        if (unit.Hex is { } here && WeaponTeams.CanSetUp(state, unit))
        {
            foreach (var facing in Facings(state, unit, here).Take(2))
                yield return [new SetUpUnit(unit.Id, facing)];
        }
        var moves = Movement.RangeOf(state, unit);
        foreach (var (hex, cost) in moves.Destinations.Concat(moves.Embarks))
        {
            if (cost <= 0 || cost > actions)
                continue;
            yield return [new MoveUnit(unit.Id, hex)];
            if (cost + 1 <= actions && moves.Destinations.ContainsKey(hex) && WeaponTeams.CanSetUpAt(state, unit, hex))
                yield return [new MoveUnit(unit.Id, hex), new SetUpUnit(unit.Id, BestFacing(state, unit, hex))];
        }
    }

    private static HexDirection BestFacing(GameState state, Unit unit, HexCoord hex) => Facings(state, unit, hex).First();

    /// <summary>
    /// Facings for a weapon team or emplacement at <paramref name="hex"/>, best first: the enemy value its arc covers,
    /// then flags (machine guns count them more: their Overwatch denies them), then simply towards the nearest enemy.
    /// </summary>
    private static IEnumerable<HexDirection> Facings(GameState state, Unit unit, HexCoord hex)
    {
        var enemies = state.Units.Where(u => u.Team != unit.Team && u.Hex is not null).ToList();
        var indirect = unit.Stats.Attacks.Any(a => a.Indirect);
        var machineGun = unit.Stats.Has(UnitTraits.MachineGun);
        var flags = MapKnowledge.For(state.Map).Flags;
        var nearest = enemies.Count > 0 ? enemies.MinBy(e => e.Hex!.Value.DistanceTo(hex))!.Hex!.Value : hex;
        var towards = enemies.Count > 0 ? MapKnowledge.Towards(hex, nearest) : HexDirection.East;
        bool Covers(HexDirection f, HexCoord at, int extra)
        {
            var d = at.DistanceTo(hex);
            return d >= unit.Stats.MinRange && d <= unit.Stats.Range + extra && FiringArc.Contains(hex, f, at)
                && (indirect || !LineOfSight.IsBlockedByBuildings(state, hex, at));
        }
        return HexDirections.All
            .Select(f => (Facing: f, Score:
                enemies.Where(e => Covers(f, e.Hex!.Value, 1))
                    .Sum(e => UnitValues.Of(e) * unit.Stats.Attacks.Sum(a => UnitValues.DieAgainst(a.Type, e.Type)))
                + (machineGun ? 2.0 : 0.5) * flags.Count(flag => Covers(f, flag, 0))
                + (f == towards ? 0.01 : 0)))
            .OrderByDescending(x => x.Score)
            .Select(x => x.Facing);
    }
}
