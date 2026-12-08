using CohBoardGame.Ai;
using CohBoardGame.Model;
using CohBoardGame.Model.Hexes;
using CohBoardGame.Model.Log;
using CohBoardGame.Model.Rules;
using CohBoardGame.Model.State;
using CohBoardGame.Model.Units;

namespace CohBoardGame.Viewer.Board;

/// <summary>One unit's damage to place, or one damage type of a heavy vehicle that splits its dice.</summary>
public readonly record struct Gun(UnitId Unit, DamageType? Only);

/// <summary>What the person's planned shots at one target are expected to do.</summary>
public sealed record ShotForecast(Unit Target, double ExpectedDamage, double KillChance);

/// <summary>
/// Playing against the computer: the <see cref="MatchFlow"/> runs the rulebook's turn structure, the AI plays its team's
/// steps, and the person's actions are checked against whose step it is (moves only in their turn, within 3 CP;
/// purchases only on their pick). The person places their Damage Phase targets on the board, machine guns first.
/// </summary>
public sealed partial class BoardSession
{
    private MatchPosition? _lastPosition;

    /// <summary>Runs the match when the computer plays a team; null in a table companion game.</summary>
    public MatchFlow? Flow { get; private set; }

    /// <summary>The team the person plays against the computer (null when watching two AIs, or with no AI).</summary>
    public TeamId? Human { get; private set; }

    /// <summary>The teams the computer plays.</summary>
    public IReadOnlyList<TeamId> AiTeams { get; private set; } = [];

    public bool VersusAi => Flow is not null;

    /// <summary>Units the computer's last steps moved, hurt or bought (highlighted on the board).</summary>
    public IReadOnlySet<UnitId> Recent { get; private set; } = new HashSet<UnitId>();

    private readonly List<string> _news = [];

    /// <summary>
    /// What happened since the person's last action (the latest few): the computer's moves, the dice, supply. The
    /// match moves on quickly, so the person can read it back here.
    /// </summary>
    public IReadOnlyList<string> News => _news;

    private const int NewsKept = 14;

    /// <summary>The person did something: what happened before is no longer news.</summary>
    private void PersonActed()
    {
        Recent = new HashSet<UnitId>();
        _news.Clear();
    }

    private void AddNews(IEnumerable<LoggedAction> logged)
    {
        _news.AddRange(logged
            .Where(l => (l.Action is not (EndTurn or EndRetreats or EndPurchases) || IsLastTurn(l.Action)) && !(l.Action is BeginTurn begin && begin.Team == Human))
            .Select(l => l.Text));
        if (_news.Count > NewsKept)
            _news.RemoveRange(0, _news.Count - NewsKept);
    }

    /// <summary>The end of the round's last turn (its log line reveals the Operations card).</summary>
    private bool IsLastTurn(GameAction action) =>
        action is EndTurn end && Game.Operation is { Turns: { } turns } op && end.Turn >= turns && end.Team != op.Team;

    private void StartFlow(IReadOnlyCollection<TeamId>? aiTeams, bool operationsDeck)
    {
        if (aiTeams is not { Count: > 0 })
            return;
        AiTeams = Setup.Teams.Select(t => t.Team).Where(aiTeams.Contains).ToList();
        Flow = new MatchFlow(History, AiTeams.ToDictionary(t => t, t => (IGameAi)new HeuristicAi(AiWeights.ForFaction(Setup[t].Faction.Name), Random.Shared.Next())))
        {
            OperationsDeck = operationsDeck,
        };
        Human = Setup.Teams.Select(t => (TeamId?)t.Team).FirstOrDefault(t => !AiTeams.Contains(t!.Value));
        if (Human is { } me)
            _addTeam = me;
        PlaceProfile = Setup[_addTeam].Faction.Units[0];
    }

    /// <summary>The game record to save: the log, and which teams the computer plays.</summary>
    public GameRecord Record() => History.ToRecord() with { AiTeams = AiTeams.Count > 0 ? AiTeams : null };

    public MatchPosition? Position => Flow?.Position;

    /// <summary>Whether the person may give orders to this unit (against the computer: only to their own).</summary>
    public bool CanCommand(Unit unit) => Flow is null || unit.Team == Human;

    /// <summary>Whether the match is at this step and it is the person's to play.</summary>
    public bool IsHumanStep(MatchStep step) => Flow?.Position is { } p && p.Step == step && Human is { } me && (p.Team == me || step == MatchStep.Damage);

    /// <summary>CP the person has left in their current Maneuver turn.</summary>
    public int CpLeftThisTurn => Flow is { } flow && Human is { } me ? ManeuverPlanner.CpPerTurn - flow.CpSpentThisTurn(me) : 0;

    /// <summary>Whether the computer has something to do now (and the board shows the latest position).</summary>
    public bool AiCanAdvance => Flow is { } flow && History.AtEnd && Unloading is null && flow.CanAdvance;

    /// <summary>
    /// Whether the next step is a decision (an AI playing its part) rather than bookkeeping between steps (rolling for
    /// turn order, beginning a turn, supply, the end of the round).
    /// </summary>
    public static bool IsDecision(MatchPosition p) =>
        p.Step is not (MatchStep.Start or MatchStep.Supply or MatchStep.EndOfRound or MatchStep.Over) && !(p.Step is MatchStep.Maneuver or MatchStep.Operation && !p.Begun);

    /// <summary>
    /// One step of the computer's part. Returns the actions it logged. The units its decisions moved, hurt or bought
    /// since the person's last action are <see cref="Recent"/>.
    /// </summary>
    public IReadOnlyList<LoggedAction> AdvanceAi()
    {
        if (Flow is not { } flow || !History.AtEnd)
            return [];
        var before = Game;
        var decision = IsDecision(flow.Position);
        var count = History.Log.Count;
        if (!flow.Advance())
            return [];
        var logged = History.Log.Skip(count).ToList();
        if (decision)
            Recent = Changed(before, Recent);
        AddNews(logged);
        if (logged.Count > 0)
            Message = string.Join(" ", logged.Select(l => l.Text));
        Refresh();
        return logged;
    }

    /// <summary>Units that are new or different from <paramref name="before"/>, added to <paramref name="already"/>.</summary>
    private HashSet<UnitId> Changed(Game before, IEnumerable<UnitId> already)
    {
        var changed = new HashSet<UnitId>(already.Where(id => State.TryGetUnit(id, out _)));
        foreach (var unit in State.Units)
        {
            if (!before.State.TryGetUnit(unit.Id, out var was) || !ReferenceEquals(was, unit))
                changed.Add(unit.Id);
        }
        return changed;
    }

    /// <summary>The Operations card the person drew and has to pick an option of (null when it is not their pick).</summary>
    public OperationCard? OperationToPick =>
        IsHumanStep(MatchStep.Operation) && Position is { Begun: true } && Game.Operation is { Side: null } op ? op.Card : null;

    /// <summary>The person picks the top (2–4 turns) or bottom (3–5 turns) option of their Operations card.</summary>
    public void PickOperation(OperationSide side)
    {
        if (Human is { } me)
            Do(new PickOperation(me, side), select: false);
    }

    /// <summary>
    /// This round's Operation as the person (or, watching, everyone) knows it: the side picked and, if they picked it,
    /// the number of turns; null before it is picked or without the deck.
    /// </summary>
    public string? OperationText()
    {
        if (Game.Operation is not { Side: { } side } op)
            return null;
        var (min, max) = Operations.Range(side);
        var picker = op.Team == Human ? "You" : TeamName(op.Team);
        var known = Human is null || op.Team == Human ? $": {op.Card.Turns(side)} turns" : "";
        return $"{picker} picked the {(side == OperationSide.Top ? "short" : "long")} Operation ({min}–{max} turns){known}.";
    }

    /// <summary>The number of turns this round as the person knows it in turn <paramref name="turn"/>: "3", or "3–4".</summary>
    public string TurnsText(int turn) => Operations.KnownText(Game, Human ?? Game.FirstThisRound, Human is null ? 0 : turn);

    /// <summary>The person ends their Maneuver turn, final retreat step or purchases, whichever is theirs now.</summary>
    public void EndHumanStep()
    {
        if (Flow is not { } flow || Human is not { } me || flow.Position.Team != me)
            return;
        var p = flow.Position;
        PersonActed();
        Try(() =>
        {
            switch (p.Step)
            {
                case MatchStep.Maneuver: flow.CloseTurn(me); break;
                case MatchStep.FinalRetreats: flow.CloseRetreats(me); break;
                case MatchStep.Purchases: flow.ClosePurchases(me); break;
            }
            Selected = null;
            Message = History.Log[^1].Text;
        });
    }

    /// <summary>The selected Infantry retreats (free): the person taps where, among the hexes towards a Retreat Point.</summary>
    public void StartRetreat()
    {
        if (Selected is not { } unit)
            return;
        Try(() =>
        {
            var hexes = Retreat.Destinations(State, unit);
            if (hexes.Count == 0)
                throw new InvalidOperationException($"There is no room for the {unit.Profile.Name} to retreat.");
            Unloading = new PendingPick(unit, hexes, hex => Do(new RetreatUnit(unit.Id, hex)));
            Message = $"Tap where the {unit.Profile.Name} retreats to (towards a Retreat Point). It cannot act again this round.";
        });
    }

    /// <summary>The person's assault failed: tap where the assaulter retreats to.</summary>
    public void RetreatFailedAssault()
    {
        if (Flow is { } flow && flow.Position is { Step: MatchStep.FailedAssault, Unit: { } id } && State.TryGetUnit(id, out var unit))
        {
            Selected = unit;
            RetreatFromAssault();
        }
    }

    /// <summary>The person's failed assaulter has nowhere to go: leave it for now (sort it out by hand).</summary>
    public void SkipFailedAssault()
    {
        if (Flow is { } flow && flow.Position is { Step: MatchStep.FailedAssault, Unit: { } unit })
        {
            flow.CannotRetreat(unit);
            Unloading = null;
            Refresh();
        }
    }

    /// <summary>When the match moves on to one of the person's steps, get the board ready for it.</summary>
    private void FollowMatch()
    {
        if (Flow is null || Human is not { } me)
            return;
        var position = Flow.Position;
        if (position == _lastPosition)
            return;
        _lastPosition = position;
        if (position.Team != me && position.Step != MatchStep.Damage)
            return;
        switch (position.Step)
        {
            case MatchStep.Setup:
                Tool = Tool.Add;
                BuyMode = true;
                _addTeam = me;
                if (!Purchasing.IsFreeStartingUnit(Game, me, PlaceProfile))
                    PlaceProfile = Setup[me].Faction.Units.FirstOrDefault(p => Purchasing.IsFreeStartingUnit(Game, me, p)) ?? PlaceProfile;
                break;
            case MatchStep.Maneuver or MatchStep.FinalRetreats:
                Tool = Tool.Select;
                break;
            case MatchStep.Damage:
                Tool = Tool.Select;
                Plan.Clear();
                Aiming = null;
                break;
            case MatchStep.FailedAssault when position.Unit is { } id && State.TryGetUnit(id, out var unit):
                Selected = unit;
                var hexes = Retreat.Destinations(State, unit);
                if (hexes.Count > 0)
                {
                    Unloading = new PendingPick(unit, hexes, hex => Do(new ResolveAssault(unit.Id, hex)));
                    Message = $"The {unit.Profile.Name}'s assault failed: tap where it retreats to (towards a Retreat Point).";
                }
                break;
            case MatchStep.Purchases:
                BuyMode = true;
                _addTeam = me;
                break;
        }
    }

    // ------------------------------------------------------------------ the person's Damage Phase

    /// <summary>The person's targets for this Damage Phase step, by gun.</summary>
    public Dictionary<Gun, Assignment> Plan { get; } = [];

    /// <summary>The gun whose target the next tap on the board picks.</summary>
    public Gun? Aiming { get; private set; }

    /// <summary>Hexes the aimed gun can hit (highlighted).</summary>
    public IReadOnlySet<HexCoord> AimTargets { get; private set; } = new HashSet<HexCoord>();

    /// <summary>Damage step 1 comes first: a machine gun is set up and their fire has not been committed yet.</summary>
    public bool MachineGunStep => Flow is { } flow && flow.MachineGunsReady && flow.CommittedMachineGuns is null;

    /// <summary>Units pinned by the machine-gun fire committed this phase (none before step 1 is done).</summary>
    public IReadOnlySet<UnitId> Pinned => Flow?.CommittedMachineGuns is { } fire ? DamagePhase.Pins(State, fire) : new HashSet<UnitId>();

    private IReadOnlySet<HexCoord> SeenByHuman => Human == Team1 ? SeenByTeam1 : SeenByTeam2;

    /// <summary>The person's guns that place damage in the current step: set-up machine guns first, then the rest (not pinned).</summary>
    public IReadOnlyList<Gun> Guns()
    {
        if (!IsHumanStep(MatchStep.Damage) || Human is not { } me)
            return [];
        var machineGunStep = MachineGunStep;
        var pinned = Pinned;
        var guns = new List<Gun>();
        foreach (var unit in State.Units.Where(u => u.Team == me && Combat.CanAttack(u)).OrderBy(u => u.Id.Value))
        {
            if (DamagePhase.IsPinningMachineGun(unit) != machineGunStep || pinned.Contains(unit.Id))
                continue;
            var types = unit.Stats.Attacks.Select(a => a.Type).Distinct().ToList();
            if (unit.Type.CanSplitDamage() && types.Count > 1)
                guns.AddRange(types.Select(t => new Gun(unit.Id, t)));
            else
                guns.Add(new Gun(unit.Id, null));
        }
        return guns;
    }

    /// <summary>Picks the gun whose target the next tap places.</summary>
    public void Aim(Gun gun)
    {
        if (!State.TryGetUnit(gun.Unit, out var unit))
            return;
        Aiming = gun;
        Selected = unit;
        AimTargets = TargetsFor(gun);
        Message = AimTargets.Count == 0
            ? $"The {Label(gun)} has nothing it can hit."
            : $"Tap a highlighted hex for the {Label(gun)}'s target.";
    }

    /// <summary>Hexes a gun can place its damage on: enemy units it can hit, HE Splash centres, defenses it can attack.</summary>
    private HashSet<HexCoord> TargetsFor(Gun gun)
    {
        var targets = new HashSet<HexCoord>();
        if (!State.TryGetUnit(gun.Unit, out var unit))
            return targets;
        var seen = SeenByHuman;
        foreach (var enemy in State.Units.Where(u => u.Team != unit.Team && u.Hex is not null))
        {
            if (Combat.DiceAgainst(State, unit, enemy, seen, gun.Only).Count > 0)
                targets.Add(enemy.Hex!.Value);
        }
        foreach (var tile in State.Map.Tiles)
        {
            var hex = tile.Coord;
            if (Combat.HasSplash(unit) ? Combat.SplashDiceAt(State, unit, hex, seen).Count > 0
                : State.HexAt(hex).HasBattlefieldDefenses && seen.Contains(hex) && Combat.DiceAt(State, unit, hex, gun.Only).Count > 0)
            {
                targets.Add(hex);
            }
        }
        return targets;
    }

    /// <summary>The page picks a gun from the list.</summary>
    public void AimFromList(Gun gun)
    {
        Aim(gun);
        Refresh();
    }

    public void ClearShot(Gun gun)
    {
        Plan.Remove(gun);
        Refresh();
    }

    /// <summary>A gun's name for the person: the unit and where it is, and the damage type for a heavy vehicle splitting its dice.</summary>
    public string Label(Gun gun) =>
        !State.TryGetUnit(gun.Unit, out var unit) ? "unit"
        : gun.Only is { } only ? $"{unit.Profile.Name} {HexText(State.LocationOf(unit))} {DamageLabel(only)}"
        : $"{unit.Profile.Name} {HexText(State.LocationOf(unit))}";

    public static string DamageLabel(DamageType type) => type switch
    {
        DamageType.AntiInfantry => "AI",
        DamageType.ArmorPiercing => "AP",
        DamageType.HighExplosive => "HE",
        _ => "Flame",
    };

    /// <summary>A tap on the board during the person's Damage Phase: aim their own unit, or place the aimed gun's target.</summary>
    private void DamageClick(HexCoord hex)
    {
        var guns = Guns();
        var own = UnitsAt(hex).FirstOrDefault(u => u.Team == Human && guns.Any(g => g.Unit == u.Id));
        if (own is not null && (Aiming is not { } current || !AimTargets.Contains(hex) || current.Unit == own.Id))
        {
            // Tapping a unit again moves on to its next damage type.
            var mine = guns.Where(g => g.Unit == own.Id).ToList();
            var index = Aiming is { } aimed ? mine.IndexOf(aimed) : -1;
            Aim(mine[(index + 1) % mine.Count]);
            return;
        }
        if (Aiming is not { } gun || !State.TryGetUnit(gun.Unit, out var shooter))
        {
            Message = "Tap one of your units that can fire, then its target.";
            return;
        }
        var seen = SeenByHuman;
        var target = State.UnitsOn(hex).FirstOrDefault(u => u.Team != shooter.Team && Combat.DiceAgainst(State, shooter, u, seen, gun.Only).Count > 0);
        Assignment? shot = target is not null ? new Assignment(shooter.Id, target.Id, gun.Only)
            : Combat.HasSplash(shooter) && Combat.SplashDiceAt(State, shooter, hex, seen).Count > 0 ? new Assignment(shooter.Id, Hex: hex)
            : !Combat.HasSplash(shooter) && State.HexAt(hex).HasBattlefieldDefenses && seen.Contains(hex) && Combat.DiceAt(State, shooter, hex, gun.Only).Count > 0
                ? new Assignment(shooter.Id, Only: gun.Only, Hex: hex)
                : null;
        if (shot is null)
        {
            Message = $"The {Label(gun)} cannot hit anything there.";
            return;
        }
        Plan[gun] = shot;
        Message = $"{Label(gun)} → {ShotText(shot)}.";

        // Move on to the next gun without a target that has something to hit.
        var next = guns.Where(g => !Plan.ContainsKey(g) && TargetsFor(g).Count > 0).Cast<Gun?>().FirstOrDefault();
        if (next is { } n)
            Aim(n);
        else
        {
            Aiming = null;
            AimTargets = new HashSet<HexCoord>();
        }
    }

    /// <summary>What a shot is at: the target unit and hex, an HE Splash centre, or a hex's defenses.</summary>
    public string ShotText(Assignment shot) =>
        shot.Target is { } id && State.TryGetUnit(id, out var target) ? $"{target.Profile.Name} at {HexText(target.Hex!.Value)}"
        : shot.Hex is { } hex ? (State.TryGetUnit(shot.Attacker, out var a) && Combat.HasSplash(a) ? $"HE Splash on {HexText(hex)}" : $"defenses at {HexText(hex)}")
        : "nothing";

    public static string HexText(HexCoord hex)
    {
        var (col, row) = Model.Content.MapLibrary.BoardPosition(hex);
        return $"({col},{row})";
    }

    /// <summary>What the planned shots are expected to do to each targeted unit (direct dice only).</summary>
    public IReadOnlyList<ShotForecast> Forecast()
    {
        var seen = SeenByHuman;
        var result = new List<ShotForecast>();
        foreach (var group in Plan.Values.Where(a => a.Target is not null).GroupBy(a => a.Target!.Value))
        {
            if (!State.TryGetUnit(group.Key, out var target))
                continue;
            var hits = group
                .Where(a => State.TryGetUnit(a.Attacker, out _))
                .Select(a => new Hit(State[a.Attacker], Combat.DiceAgainst(State, State[a.Attacker], target, seen, a.Only)))
                .ToList();
            var odds = Combat.Odds(Combat.PoolAgainst(State, target, hits));
            var expected = 0.0;
            for (var d = 1; d < odds.Length; d++)
                expected += d * odds[d];
            result.Add(new ShotForecast(target, expected, Combat.KillChance(odds, target.Health)));
        }
        return result;
    }

    /// <summary>Fills in the targets the AI would pick for the person's guns (they can still change them).</summary>
    public void SuggestTargets()
    {
        if (Human is not { } me || !IsHumanStep(MatchStep.Damage))
            return;
        var guns = Guns().ToHashSet();
        var machineGunStep = MachineGunStep;
        var pinned = Pinned;
        var plan = Targeting.Plan(State, me, AiWeights.ForFaction(Setup[me].Faction.Name), SeenByHuman,
            attackers: u => DamagePhase.IsPinningMachineGun(u) == machineGunStep && !pinned.Contains(u.Id),
            machineGunsPin: machineGunStep, attackDefenses: true);
        Plan.Clear();
        foreach (var shot in plan.Assignments)
        {
            var gun = new Gun(shot.Attacker, shot.Only);
            if (guns.Contains(gun))
                Plan[gun] = shot;
        }
        Aiming = null;
        AimTargets = new HashSet<HexCoord>();
        Message = Plan.Count == 0 ? "Nothing worth shooting at." : "Suggested targets filled in: change any by tapping your unit, then its target.";
        Refresh();
    }

    /// <summary>
    /// Commits the planned shots: in step 1 the machine guns (the AI's fire at the same time, and pins are known), in step
    /// 2 everything else, after which the AI commits its targets and the dice are rolled.
    /// </summary>
    public void Fire()
    {
        if (Flow is not { } flow || !IsHumanStep(MatchStep.Damage))
            return;
        Try(() =>
        {
            if (MachineGunStep)
            {
                var pinned = flow.CommitMachineGuns(Plan.Values.ToList());
                Plan.Clear();
                var names = pinned.Where(id => State.TryGetUnit(id, out _)).Select(id => $"{State[id].Profile.Name} ({TeamName(State[id].Team)})").ToList();
                var shots = flow.CommittedMachineGuns!.Select(a => $"{State[a.Attacker].Profile.Name} → {ShotText(a)}").ToList();
                Message = $"Machine guns: {(shots.Count == 0 ? "none fired" : string.Join("; ", shots))}. " +
                          $"{(names.Count == 0 ? "Nobody is pinned." : $"Pinned (cannot fire or capture): {string.Join(", ", names)}.")} Now the other units' targets.";
            }
            else
            {
                var before = Game;
                PersonActed();
                flow.RollDamage(Plan.Values.ToList());
                Plan.Clear();
                Message = History.Log[^1].Text;
                AddNews([History.Log[^1]]);
                Recent = Changed(before, []);
            }
            Aiming = null;
            AimTargets = new HashSet<HexCoord>();
        });
    }
}
