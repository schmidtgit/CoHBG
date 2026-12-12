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

/// <summary>Where a gun fires (<see cref="BoardSession.ArcOf"/>).</summary>
public enum GunArc { None, Turret, Fixed, Both, SetUp }

/// <summary>What the planned shots are expected to do to a unit. <see cref="FriendlyFire"/>: its own side's HE Splash hits it.</summary>
public sealed record ShotForecast(Unit Target, double ExpectedDamage, double KillChance, bool FriendlyFire = false);

/// <summary>A unit's chance to be destroyed this Damage Phase by the dice placed on it so far.</summary>
public sealed record KillOdds(UnitId Unit, double Kill);

/// <summary>
/// The match: the <see cref="MatchFlow"/> runs the rulebook's round (two people at the table, a person against the
/// computer, or the computer against itself; not on a free board). The AI plays its teams' steps; people's actions are
/// checked against whose step it is (moves only in their team's turn, within 3 CP; purchases only on their pick). People
/// place their Damage Phase targets on the board, machine guns first (a step where none of their units has anything to
/// shoot at goes by itself). At the table both teams are people, and the steps
/// the match runs itself (rolling for turn order, a turn beginning, the Supply Phase, the end of a round) happen at once.
/// </summary>
public sealed partial class BoardSession
{
    private MatchPosition? _lastPosition;

    /// <summary>Runs the match (at the table both teams are people); null on a free board, where the table is copied by hand.</summary>
    public MatchFlow? Flow { get; private set; }

    /// <summary>The team the person plays against the computer (null at the table, where both teams are people, and when watching two AIs).</summary>
    public TeamId? Human { get; private set; }

    /// <summary>The teams the computer plays (none at the table).</summary>
    public IReadOnlyList<TeamId> AiTeams { get; private set; } = [];

    /// <summary>The teams people play: both at the table, one against the computer, none when watching.</summary>
    public IReadOnlyList<TeamId> Humans { get; private set; } = [];

    /// <summary>Whether a person plays the team on this device (not the computer, not the other player over the internet).</summary>
    public bool IsHuman(TeamId team) => !AiTeams.Contains(team) && !IsRemote(team);

    /// <summary>Whether the computer plays a team (against the computer, or watching it play itself).</summary>
    public bool VersusAi => AiTeams.Count > 0;

    /// <summary>Two people at the table, playing the match: both teams are people, taking turns on this device.</summary>
    public bool AtTable => Flow is not null && AiTeams.Count == 0 && Online is null;

    /// <summary>
    /// The team whose decision the match waits for, when people play it (null: the computer's step, a step the match
    /// runs itself, or the Damage Phase, where every team of people places its damage).
    /// </summary>
    public TeamId? Acting => Position is { Team: { } team } p && IsHuman(team) && IsDecision(p) && p.Step != MatchStep.Damage ? team : null;

    /// <summary>Units the computer's last steps moved, hurt or bought (highlighted on the board).</summary>
    public IReadOnlySet<UnitId> Recent { get; private set; } = new HashSet<UnitId>();

    /// <summary>The person did something: the units the computer changed before are no longer news.</summary>
    private void PersonActed() => Recent = new HashSet<UnitId>();

    private void StartFlow(IReadOnlyCollection<TeamId>? aiTeams, bool operationsDeck, bool table, bool coreCommanders)
    {
        AiTeams = Setup.Teams.Select(t => t.Team).Where(t => aiTeams?.Contains(t) == true).ToList();
        Humans = Setup.Teams.Select(t => t.Team).Where(IsHuman).ToList();
        if (AiTeams.Count == 0 && !table && Online is null)
            return;
        Flow = new MatchFlow(History, AiTeams.ToDictionary(t => t, t =>
            (IGameAi)new HeuristicAi(AiWeights.ForFaction(Setup[t].Faction.Name), Random.Shared.Next(), search: AiSearch)))
        {
            OperationsDeck = operationsDeck,
            CoreCommanders = coreCommanders,
        };
        Human = Humans.Count == 1 && (AiTeams.Count == 1 || Online is not null) ? Humans[0] : null;
        if (Human is { } me)
            _addTeam = me;
        PlaceProfile = Setup[_addTeam].Faction.Units[0];
        RunMatchSteps();
    }

    /// <summary>
    /// At the table, the steps the match runs itself (rolling for turn order, a turn beginning, the Supply Phase, the end
    /// of a round) happen at once, so the board always waits for a person. Over the internet, the browser whose move it
    /// was plays them (and sends them with its move).
    /// </summary>
    private void RunMatchSteps()
    {
        if (Flow is not { } flow || VersusAi || !MayPlayMatchSteps)
            return;
        for (var i = 0; i < 200 && History.AtEnd && Unloading is null && flow.CanAdvance && flow.Advance(); i++)
        {
        }
    }

    /// <summary>The game record to save: the log, which teams the computer plays, and the game's version.</summary>
    public GameRecord Record() => History.ToRecord() with { AiTeams = AiTeams.Count > 0 ? AiTeams : null, Game = Viewer.Online.GameVersion.Current };

    public MatchPosition? Position => Flow?.Position;

    /// <summary>Whether people give orders to this unit (not to the computer's).</summary>
    public bool CanCommand(Unit unit) => IsHuman(unit.Team);

    /// <summary>Whether the match is at this step and people play it (the Damage Phase: whenever a team is played by people).</summary>
    public bool IsHumanStep(MatchStep step) => Position is { } p && p.Step == step
        && (step is MatchStep.Damage or MatchStep.Repairs ? Humans.Count > 0 : p.Team is { } t && IsHuman(t));

    /// <summary>Whether it is this team's purchase pick (or its starting units in Setup) and people play it.</summary>
    public bool CanBuyNow(TeamId team) => Position is { Step: MatchStep.Purchases or MatchStep.Setup } p && p.Team == team && IsHuman(team);

    /// <summary>CP left in the current Maneuver turn of the team whose turn it is (0 outside Maneuver turns).</summary>
    public int CpLeftThisTurn => Flow is { } flow && flow.Position is { Step: MatchStep.Maneuver, Team: { } t } ? ManeuverPlanner.CpPerTurn - flow.CpSpentThisTurn(t) : 0;

    /// <summary>Whether the computer has something to do now (and the board shows the latest position).</summary>
    public bool AiCanAdvance => VersusAi && Flow is { } flow && History.AtEnd && Unloading is null && flow.CanAdvance;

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
    /// <summary>
    /// How hard the computer thinks about a Maneuver turn: whole turns, the best few played against the person's likely
    /// reply, for up to a minute and a half a turn (in the background, see <see cref="ThinkAsync"/>).
    /// </summary>
    public static SearchLimits AiSearch { get; set; } = SearchLimits.Deep with { Seconds = 90 };

    /// <summary>When the computer began thinking about its next step (null: it isn't).</summary>
    public DateTime? ThinkingSince { get; private set; }

    /// <summary>
    /// Lets the computer think about its next step without freezing the page (planning a Maneuver turn can take a
    /// minute): call before <see cref="AdvanceAi"/>, which then plays the step at once. <paramref name="pause"/> is
    /// awaited now and then to let the page update. False if the board changed meanwhile (an undo, a hand
    /// adjustment): think again before advancing.
    /// </summary>
    public Task<bool> ThinkAsync(Func<Task> pause)
    {
        // One search at a time: a second caller (Next while the computer plays) waits for the first.
        if (_thinking is { IsCompleted: false } running)
            return running;
        return _thinking = Think(pause);
    }

    private Task<bool>? _thinking;

    private async Task<bool> Think(Func<Task> pause)
    {
        if (Flow is not { } flow || !AiCanAdvance)
            return true;
        var version = History.Version;
        using var cancel = new CancellationTokenSource();
        ThinkingSince = DateTime.UtcNow;
        try
        {
            await flow.ThinkAsync(async () =>
            {
                await pause();
                if (History.Version != version)
                    await cancel.CancelAsync();
            }, cancel.Token);
        }
        finally
        {
            ThinkingSince = null;
        }
        return History.Version == version;
    }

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

    /// <summary>The Operations card people drew and have to pick an option of (null when it is not their pick).</summary>
    public OperationCard? OperationToPick =>
        IsHumanStep(MatchStep.Operation) && Position is { Begun: true } && Game.Operation is { Side: null } op ? op.Card : null;

    /// <summary>The team that drew the Operations card picks its top (2–4 turns) or bottom (3–5 turns) option.</summary>
    public void PickOperation(OperationSide side)
    {
        if (Acting is { } team && Do(new PickOperation(team, side), select: false))
            RunMatchSteps();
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
        // At the table both teams see this screen: the team that did not pick knows only the side.
        var known = Humans.Count == 0 || op.Team == Human ? $": {op.Card.Turns(side)} turns" : "";
        return $"{picker} picked the {(side == OperationSide.Top ? "short" : "long")} Operation ({min}–{max} turns){known}.";
    }

    /// <summary>
    /// The match card's note on this round's Operation (<see cref="OperationText"/>), with the cards discarded so far.
    /// The header's turn count ("turn 2 of 3–5") already says what the person knows of it. Null before it is picked or
    /// without the deck.
    /// </summary>
    public string? OperationNote()
    {
        if (OperationText() is not { } text)
            return null;
        var discarded = Game.OperationsDiscard.Count > 0
            ? $" Discarded cards (top/bottom): {string.Join(", ", Game.OperationsDiscard.Select(c => $"{c.Top}/{c.Bottom}"))}."
            : "";
        return text + discarded;
    }

    /// <summary>
    /// The number of turns this round as the person knows it in turn <paramref name="turn"/>: "3", or "3–4". At the
    /// table, what the team that did not pick knows (both see the screen); watching, the exact number.
    /// </summary>
    public string TurnsText(int turn) =>
        Human is { } me ? Operations.KnownText(Game, me, turn)
        : AtTable ? Operations.KnownText(Game, Game.Other(Game.FirstThisRound), turn)
        : Operations.KnownText(Game, Game.FirstThisRound);

    /// <summary>The acting team ends its Maneuver turn, final retreat step or purchases, whichever is theirs now.</summary>
    public void EndHumanStep()
    {
        if (Flow is not { } flow || Acting is not { } team || !History.AtEnd)
            return;
        var p = flow.Position;
        PersonActed();
        Try(() =>
        {
            switch (p.Step)
            {
                case MatchStep.Maneuver: flow.CloseTurn(team); break;
                case MatchStep.FinalRetreats: flow.CloseRetreats(team); break;
                case MatchStep.Smoke: flow.CloseSmoke(team); break;
                case MatchStep.Purchases: flow.ClosePurchases(team); break;
                default: return;
            }
            Selected = null;
            Message = History.Log[^1].Text;
            RunMatchSteps();
        });
    }

    /// <summary>
    /// The last thing people did that Undo takes back (null: nothing). Over the internet only this browser's own moves
    /// since the other player's last entry, on its own move.
    /// </summary>
    public LoggedAction? Undoable =>
        !History.AtEnd || Unloading is not null || Flow is not { } flow ? null
        : Online is null ? flow.Undoable
        : MyMove && CurrentCommitStep is null && flow.UndoCount is var n and > 0 && History.Log.Count - n >= _opponentFloor ? flow.Undoable
        : null;

    /// <summary>Takes back the last thing people did (a move, a purchase, ending a step), for good.</summary>
    public void Undo()
    {
        if (Flow is not { } flow || Undoable is not { } last)
            return;
        Try(() =>
        {
            flow.Undo();
            PersonActed();
            Plan.Clear();
            Aiming = null;
            _lastPosition = null;
            Message = $"Undone: {last.Text}";
        });
    }

    /// <summary>Whether the team has finished its purchases this round.</summary>
    public bool DoneBuying(TeamId team)
    {
        for (var i = History.Position - 1; i >= 0 && History.Log[i].Action is not (ResolveDamage or FinishRound or Model.Log.EndRound or StartMatch); i--)
        {
            if (History.Log[i].Action is EndPurchases end && end.Team == team)
                return true;
        }
        return false;
    }

    /// <summary>
    /// In a person's smoke step (at the beginning of the Damage Phase), their units that may smoke their hex now and that
    /// the team can pay for (empty otherwise): the board marks them.
    /// </summary>
    public IReadOnlySet<UnitId> SmokeReady
    {
        get
        {
            if (!History.AtEnd || Position is not { Step: MatchStep.Smoke, Team: { } team } || !IsHuman(team))
                return new HashSet<UnitId>();
            var stock = EconomyOf(team).Stockpile;
            return CommanderRules.SmokeChoices(Game, team)
                .Where(c => FreeTools || (c.Cost.Resources.Munitions <= stock.Munitions && c.Cost.Resources.Fuel <= stock.Fuel
                    && c.Cost.Resources.Manpower <= stock.Manpower))
                .Select(c => c.Unit.Id).ToHashSet();
        }
    }

    /// <summary>
    /// In the person's final retreats, whether a tap on this unit starts its retreat at once (as Retreat… would): their
    /// Infantry that may retreat (<see cref="Retreat.CanRetreat"/>: not assaulting, not retreating already, not dropped to
    /// the ground). Pulling units back is all the step is for.
    /// </summary>
    public bool RetreatsOnTap(Unit unit) => History.AtEnd && IsHumanStep(MatchStep.FinalRetreats) && CanCommand(unit)
        && unit.Team == Position?.Team && Retreat.CanRetreat(unit);

    /// <summary>The selected Infantry retreats (free): the person taps where, among the hexes towards a Retreat Point.</summary>
    public void StartRetreat()
    {
        if (Selected is not { } unit)
            return;
        Try(() =>
        {
            if (!Retreat.CanRetreat(unit))
                throw new InvalidOperationException(unit.Has(UnitStatus.Assaulting) ? $"The {unit.Profile.Name} is assaulting: it cannot retreat."
                    : $"The {unit.Profile.Name} cannot retreat now.");
            var hexes = Retreat.Destinations(State, unit);
            if (hexes.Count == 0)
                throw new InvalidOperationException($"There is no room for the {unit.Profile.Name} to retreat.");
            Unloading = new PendingPick(unit, hexes, hex => Do(new RetreatUnit(unit.Id, hex)));
            Message = $"Tap where the {unit.Profile.Name} retreats to (towards a Retreat Point). It cannot act again this round.";
        });
    }

    /// <summary>
    /// The unit whose assault just failed and that must now fall back (a match's Failed Assault step, either team's),
    /// to mark on the board; null otherwise.
    /// </summary>
    public Unit? RetreatingFromAssault =>
        History.AtEnd && Flow?.Position is { Step: MatchStep.FailedAssault or MatchStep.LeaveBuilding, Unit: { } id } && State.TryGetUnit(id, out var unit) ? unit : null;

    /// <summary>The person's unit must leave its fallen building: tap where it retreats to.</summary>
    public void RetreatFromBuilding()
    {
        if (Flow?.Position is { Step: MatchStep.LeaveBuilding, Unit: { } id } && State.TryGetUnit(id, out var unit))
        {
            Selected = unit;
            var hexes = Retreat.OutOfBuilding(State, unit);
            if (hexes.Count == 0)
            {
                Do(new LeaveBuilding(unit.Id));
                return;
            }
            Unloading = new PendingPick(unit, hexes, hex => Do(new LeaveBuilding(unit.Id, hex)));
            Message = $"The building at {LogText.Hex(unit.Hex!.Value)} fell: tap where the {unit.Profile.Name} retreats to (one hex, out of the building).";
        }
    }

    /// <summary>The person's unit has nowhere to go from its fallen building: it stays, to be moved by hand.</summary>
    public void StayInFallenBuilding()
    {
        if (Flow?.Position is { Step: MatchStep.LeaveBuilding, Unit: { } id })
        {
            Unloading = null;
            Do(new LeaveBuilding(id));
        }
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
            RunMatchSteps();
            Refresh();
        }
    }

    /// <summary>The round in which each team's purchases last opened the buy panel.</summary>
    private readonly Dictionary<TeamId, int> _buyPanelRound = [];

    /// <summary>When the match moves on to one of the person's steps, get the board ready for it.</summary>
    private void FollowMatch()
    {
        if (Flow is null)
            return;
        var position = Flow.Position;
        if (position == _lastPosition)
            return;
        _lastPosition = position;
        if (position.Step is MatchStep.Damage or MatchStep.Repairs ? Humans.Count == 0 : position.Team is not { } me || !IsHuman(me))
            return;
        var team = position.Team ?? Humans[0];
        switch (position.Step)
        {
            case MatchStep.Setup:
                Tool = Tool.Add;
                BuyMode = true;
                AddTeam = team;
                if (!Purchasing.IsFreeStartingUnit(Game, team, PlaceProfile))
                    PlaceProfile = Setup[team].Faction.Units.FirstOrDefault(p => Purchasing.IsFreeStartingUnit(Game, team, p)) ?? PlaceProfile;
                break;
            case MatchStep.Maneuver or MatchStep.FinalRetreats:
                Tool = Tool.Select;
                if (Selected is { } other && other.Team != team)
                    Selected = null; // the other team's unit, selected in its turn
                break;
            case MatchStep.Damage:
                Tool = Tool.Select;
                Plan.Clear();
                Aiming = null;
                break;
            case MatchStep.LeaveBuilding when position.Unit is { } inside && State.TryGetUnit(inside, out var leaving):
                Selected = leaving;
                var exits = Retreat.OutOfBuilding(State, leaving);
                if (exits.Count > 0)
                {
                    Unloading = new PendingPick(leaving, exits, hex => Do(new LeaveBuilding(leaving.Id, hex)));
                    Message = $"The building at {LogText.Hex(leaving.Hex!.Value)} fell: tap one of the highlighted hexes for the {leaving.Profile.Name} to retreat to (out of the building).";
                }
                break;
            case MatchStep.FailedAssault when position.Unit is { } id && State.TryGetUnit(id, out var unit):
                Selected = unit;
                var hexes = Retreat.AfterFailedAssault(State, unit);
                if (hexes.Count > 0)
                {
                    Unloading = new PendingPick(unit, hexes, hex => Do(new ResolveAssault(unit.Id, hex)));
                    Message = $"The {unit.Profile.Name}'s assault on {LogText.Hex(unit.Hex!.Value)} failed: tap one of the highlighted hexes next to it to fall back to.";
                }
                break;
            case MatchStep.Purchases:
                BuyMode = true;
                AddTeam = team;
                // The team's first pick of the round opens the buy panel (later picks keep whatever the player has open).
                if (_buyPanelRound.GetValueOrDefault(team) != Game.Round)
                {
                    _buyPanelRound[team] = Game.Round;
                    Tool = Tool.Add;
                    Selected = null;
                }
                break;
            case MatchStep.Repairs:
                Tool = Tool.Select;
                FillRepairs();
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

    /// <summary>
    /// Step 2's targets are set: people locked theirs in and the computer showed its own. Nothing can be re-aimed; Next
    /// rolls the dice.
    /// </summary>
    public bool TargetsRevealed => Flow?.CommittedTargets is not null;

    /// <summary>
    /// The shots placed so far this Damage Phase: before the targets are revealed, people's planned shots and the
    /// machine-gun fire committed; after, every committed shot (both teams').
    /// </summary>
    public IReadOnlyList<Assignment> PlacedShots() =>
        Flow is not { } flow ? []
        : flow.CommittedTargets is { } targets ? [.. flow.CommittedMachineGuns ?? [], .. targets]
        : [.. Plan.Values, .. flow.CommittedMachineGuns ?? []];

    /// <summary>Units pinned by the machine-gun fire committed this phase (none before step 1 is done).</summary>
    public IReadOnlySet<UnitId> Pinned => Flow?.CommittedMachineGuns is { } fire ? DamagePhase.Pins(State, fire) : new HashSet<UnitId>();

    private IReadOnlySet<HexCoord> SeenBy(TeamId team) => team == Team1 ? SeenByTeam1 : SeenByTeam2;

    /// <summary>People's guns that place damage in the current step: set-up machine guns first, then the rest (not pinned).</summary>
    public IReadOnlyList<Gun> Guns()
    {
        if (!IsHumanStep(MatchStep.Damage) || TargetsRevealed || Committed)
            return [];
        var machineGunStep = MachineGunStep;
        var pinned = Pinned;
        var guns = new List<Gun>();
        foreach (var unit in State.Units.Where(u => IsHuman(u.Team) && Combat.CanAttack(u)).OrderBy(u => u.Team.Value).ThenBy(u => u.Id.Value))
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

    /// <summary>
    /// Whether the gun has something worth a shot: an enemy unit or battlefield defenses in reach, or (HE Splash) an
    /// enemy unit in a blast it can reach, that the blast would hit (spotted: DFN-8). An empty hex a mortar could hit is
    /// not, nor one next to an enemy nobody has spotted.
    /// </summary>
    private bool HasTarget(Gun gun)
    {
        if (!State.TryGetUnit(gun.Unit, out var unit))
            return false;
        var targets = TargetsFor(gun);
        if (!Combat.Shells(unit, gun.Only))
            return targets.Count > 0;
        var seen = SeenBy(unit.Team);
        var enemies = State.Units.Where(u => u.Team != unit.Team && Combat.IsSpotted(State, u, unit.Team, seen)).Select(u => u.Hex!.Value).ToList();
        return targets.Any(hex => enemies.Any(e => e.DistanceTo(hex) <= 1));
    }

    private bool _skippingDamage;

    /// <summary>
    /// A Damage Phase step with nothing to decide goes by itself: people's targets when none of their units has
    /// anything to shoot at (fired in step 1, locked in in step 2), and the roll when nobody fires at all. Otherwise the
    /// person sees the computer's targets before the roll.
    /// </summary>
    private void SkipDamageWithNothingToShoot()
    {
        if (_skippingDamage)
            return;
        _skippingDamage = true;
        try
        {
            var skippedTargets = false;
            for (var step = 0; step < 3 && History.AtEnd && Unloading is null && IsHumanStep(MatchStep.Damage) && !Committed; step++)
            {
                if (TargetsRevealed ? PlacedShots().Count > 0 : Guns().Any(HasTarget))
                    break;
                skippedTargets |= !MachineGunStep && !TargetsRevealed;
                Fire();
            }
            if (skippedTargets && !IsOnline)
                Message = $"{(AtTable ? "No unit" : "None of your units")} had anything to shoot at. {Message}";
        }
        finally
        {
            _skippingDamage = false;
        }
    }

    /// <summary>Picks the gun whose target the next tap places.</summary>
    public void Aim(Gun gun)
    {
        if (!State.TryGetUnit(gun.Unit, out var unit))
            return;
        Aiming = gun;
        Selected = unit;
        AimTargets = TargetsFor(gun);
        var arc = ArcOf(gun) switch
        {
            GunArc.Fixed => " (fixed: only into the shaded front arc)",
            GunArc.SetUp => " (set up: only into the shaded arc)",
            GunArc.Both => " (turret, plus fixed dice that fire only into the shaded front arc)",
            GunArc.Turret => " (turret: all round)",
            _ => "",
        };
        Message = AimTargets.Count == 0
            ? $"The {Label(gun)}{arc} has nothing it can hit."
            : $"Tap a highlighted hex for the {Label(gun)}'s target{arc}.";
    }

    /// <summary>The dice a gun places: all its unit's, or one damage type's for a heavy vehicle splitting its damage.</summary>
    public IReadOnlyList<AttackDie> GunDice(Gun gun) =>
        State.TryGetUnit(gun.Unit, out var unit) ? [.. unit.Stats.Attacks.Where(d => gun.Only is not { } type || d.Type == type)] : [];

    /// <summary>
    /// Where a gun fires: a heavy vehicle's turret all round and its fixed guns only into its front arc (a gun of one
    /// damage type may have both), a set-up team only into its arc. Other units fire all round.
    /// </summary>
    public GunArc ArcOf(Gun gun)
    {
        if (!State.TryGetUnit(gun.Unit, out var unit))
            return GunArc.None;
        var dice = GunDice(gun);
        var limited = dice.Count(d => Combat.ArcLimited(unit, d));
        return unit.Type != UnitType.HeavyVehicle ? (limited > 0 ? GunArc.SetUp : GunArc.None)
            : limited == 0 ? GunArc.Turret
            : limited == dice.Count ? GunArc.Fixed
            : GunArc.Both;
    }

    /// <summary>
    /// The hexes the aimed gun's arc covers within its range, when any of its dice fire only into an arc (shaded on the
    /// board, so it is clear why a target in range cannot be picked).
    /// </summary>
    public IReadOnlySet<HexCoord> AimArc
    {
        get
        {
            if (Aiming is not { } gun || ArcOf(gun) is GunArc.None or GunArc.Turret
                || !State.TryGetUnit(gun.Unit, out var unit) || unit.Facing is not { } facing)
            {
                return new HashSet<HexCoord>();
            }
            return ArcHexes(unit, State.LocationOf(unit), facing);
        }
    }

    /// <summary>The unit's Firing Arc from <paramref name="from"/> facing <paramref name="facing"/>, within its range.</summary>
    private HashSet<HexCoord> ArcHexes(Unit unit, HexCoord from, HexDirection facing)
    {
        var range = Math.Max(1, unit.Stats.Range);
        return State.Map.Tiles.Select(t => t.Coord)
            .Where(h => h != from && from.DistanceTo(h) <= range && FiringArc.Contains(from, facing, h))
            .ToHashSet();
    }

    /// <summary>
    /// Whether the gun can place its damage anywhere: an enemy it can hit (in reach and sight, not immune: DMG-7), an HE
    /// Splash centre, or defenses. The damage card greys out the guns that can't.
    /// </summary>
    public bool CanTarget(Gun gun) => TargetsFor(gun).Count > 0;

    /// <summary>Hexes a gun can place its damage on: enemy units it can hit, HE Splash centres, defenses it can attack.</summary>
    private HashSet<HexCoord> TargetsFor(Gun gun)
    {
        var targets = new HashSet<HexCoord>();
        if (!State.TryGetUnit(gun.Unit, out var unit))
            return targets;
        var seen = SeenBy(unit.Team);
        foreach (var enemy in State.Units.Where(u => u.Team != unit.Team && u.Hex is not null))
        {
            if (Combat.DiceAgainst(State, unit, enemy, seen, gun.Only).Count > 0)
                targets.Add(enemy.Hex!.Value);
        }
        foreach (var tile in State.Map.Tiles)
        {
            var hex = tile.Coord;
            if (Combat.Shells(unit, gun.Only) ? Combat.SplashDiceAt(State, unit, hex, seen).Count > 0
                : DefensesTargetable(unit, hex, gun.Only, seen))
            {
                targets.Add(hex);
            }
        }
        return targets;
    }

    /// <summary>
    /// Whether the unit can shoot the battlefield defenses on a hex: visible and in its reach, its own hex included
    /// (DEF-5; an Assault on wire or tank traps is won by destroying them, ASL-5).
    /// </summary>
    private bool DefensesTargetable(Unit unit, HexCoord hex, DamageType? only, IReadOnlySet<HexCoord> seen) =>
        State.HexAt(hex).HasBattlefieldDefenses ? seen.Contains(hex) && Combat.DiceAt(State, unit, hex, only).Count > 0
        : Buildings.DiceAt(State, unit, hex, seen, only).Count > 0; // or the building itself (BLD-5)

    /// <summary>
    /// While a gun is aimed in the person's Damage Phase, the hexes a tap can do nothing with: nothing there the gun can
    /// hit (out of reach or sight, or immune to its damage: DMG-7), and none of the person's units to aim instead. The
    /// board shows a "blocked" pointer over them, and a tap there does nothing.
    /// </summary>
    public IReadOnlySet<HexCoord> BlockedHexes()
    {
        if (Aiming is null || !History.AtEnd || !IsHumanStep(MatchStep.Damage))
            return new HashSet<HexCoord>();
        var guns = Guns().Select(g => g.Unit).ToHashSet();
        if (guns.Count == 0)
            return new HashSet<HexCoord>();
        return State.Map.Tiles.Select(t => t.Coord)
            .Where(hex => !AimTargets.Contains(hex) && !UnitsAt(hex).Any(u => IsHuman(u.Team) && guns.Contains(u.Id)))
            .ToHashSet();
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
    public string UnitLabel(Gun gun) =>
        State.TryGetUnit(gun.Unit, out var unit) ? $"{unit.Profile.Name} {HexText(State.LocationOf(unit))}" : "unit";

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
        var own = UnitsAt(hex).FirstOrDefault(u => IsHuman(u.Team) && guns.Any(g => g.Unit == u.Id));
        // The aimed unit's own hex can be a target: the enemy it shares the hex with (an Assault), or the hex's
        // defenses (DEF-5: its own hex included; wire or tank traps of a hex it assaults, ASL-5). The tap places the
        // shot, and only once it is placed there does tapping the hex again move on to the unit's next damage type.
        var assaulterHere = Aiming is { } aiming && own is not null && aiming.Unit == own.Id
            && !(Plan.TryGetValue(aiming, out var placed) && TargetHex(placed) == hex)
            && (State.UnitsOn(hex).Any(u => u.Team != own.Team && Combat.DiceAgainst(State, own, u, SeenBy(own.Team), aiming.Only).Count > 0)
                || !Combat.Shells(own, aiming.Only) && DefensesTargetable(own, hex, aiming.Only, SeenBy(own.Team)));
        if (own is not null && !assaulterHere && (Aiming is not { } current || !AimTargets.Contains(hex) || current.Unit == own.Id))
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
        var seen = SeenBy(shooter.Team);
        var target = State.UnitsOn(hex).FirstOrDefault(u => u.Team != shooter.Team && Combat.DiceAgainst(State, shooter, u, seen, gun.Only).Count > 0);
        Assignment? shot = target is not null ? new Assignment(shooter.Id, target.Id, gun.Only)
            : Combat.Shells(shooter, gun.Only) && Combat.SplashDiceAt(State, shooter, hex, seen).Count > 0 ? new Assignment(shooter.Id, Only: gun.Only, Hex: hex)
            : !Combat.Shells(shooter, gun.Only) && DefensesTargetable(shooter, hex, gun.Only, seen)
                ? new Assignment(shooter.Id, Only: gun.Only, Hex: hex)
                : null;
        if (shot is null)
            return; // nothing it can hit there: the board shows the hex as blocked (BlockedHexes)
        Plan[gun] = shot;
        var placedText = $"{Label(gun)} → {ShotText(shot)}.";
        Message = placedText;

        // Move on to the next gun without a target that has something to hit: a heavy vehicle's other damage types first.
        var next = guns.Where(g => !Plan.ContainsKey(g) && TargetsFor(g).Count > 0)
            .OrderBy(g => g.Unit == gun.Unit ? 0 : 1).Cast<Gun?>().FirstOrDefault();
        if (next is { } n)
        {
            Aim(n);
            Message = $"{placedText} {Message}";
        }
        else
        {
            Aiming = null;
            AimTargets = new HashSet<HexCoord>();
        }
    }

    /// <summary>What a shot is at: the target unit and hex, an HE Splash centre, or a hex's defenses.</summary>
    public string ShotText(Assignment shot) =>
        shot.Target is { } id && State.TryGetUnit(id, out var target) ? $"{target.Profile.Name} at {HexText(target.Hex!.Value)}"
        : shot.Hex is { } hex ? (State.TryGetUnit(shot.Attacker, out var a) && DamagePhase.Shells(a, shot) ? $"HE Splash on {HexText(hex)}"
            : State.HexAt(hex).HasBattlefieldDefenses ? $"defenses at {HexText(hex)}" : $"the building at {HexText(hex)}")
        : "nothing";

    private HexCoord? TargetHex(Assignment shot) =>
        shot.Hex ?? (shot.Target is { } id && State.TryGetUnit(id, out var target) ? target.Hex : null);

    public static string HexText(HexCoord hex)
    {
        var (col, row) = Model.Content.MapLibrary.BoardPosition(hex);
        return $"({col},{row})";
    }

    /// <summary>The dice the shots placed so far put on each unit, HE Splash included, as the roll will place them.</summary>
    private IReadOnlyDictionary<UnitId, IReadOnlyList<Hit>> PlacedHits() => DamagePhase.HitsOn(State, PlacedShots(), SeenBy);

    /// <summary>What the planned shots are expected to do to each unit they hit (HE Splash included).</summary>
    public IReadOnlyList<ShotForecast> Forecast()
    {
        var result = new List<ShotForecast>();
        foreach (var (id, hits) in PlacedHits().OrderBy(h => h.Key.Value))
        {
            if (!State.TryGetUnit(id, out var target) || target.Hex is null)
                continue;
            var odds = Combat.Odds(Combat.PoolAgainst(State, target, hits));
            if (odds.Length > 1)
                result.Add(new ShotForecast(target, Combat.Expected(odds), Combat.KillChance(odds, target.Health), hits.Any(h => h.Attacker.Team == target.Team)));
        }
        return result;
    }

    /// <summary>
    /// Each unit's chance to be destroyed this Damage Phase by the dice placed on it so far, shown on the board while
    /// damage is assigned: every unit with dice on it, HE Splash included (it hits the person's own units too, and
    /// enemies only where their side can target them: in sight, and camouflaged ones only when spotted). Only damage
    /// assigned: a gun that is aimed but not yet placed changes nothing.
    /// </summary>
    public IReadOnlyList<KillOdds> Kills()
    {
        if (!History.AtEnd || !IsHumanStep(MatchStep.Damage))
            return [];
        var result = new List<KillOdds>();
        foreach (var (id, hits) in PlacedHits().OrderBy(h => h.Key.Value))
        {
            if (State.TryGetUnit(id, out var unit) && unit.Hex is not null && hits.Any(h => h.Dice.Count > 0))
                result.Add(new KillOdds(id, KillChance(unit, hits)));
        }
        return result;
    }

    /// <summary>The hexes the HE Splash placed this Damage Phase covers: each shell's centre and the hexes around it.</summary>
    public IReadOnlySet<HexCoord> SplashAreas()
    {
        var area = new HashSet<HexCoord>();
        if (!IsHumanStep(MatchStep.Damage))
            return area;
        foreach (var shot in PlacedShots())
        {
            if (!State.TryGetUnit(shot.Attacker, out var attacker) || !DamagePhase.Shells(attacker, shot))
                continue;
            if ((shot.Hex ?? (shot.Target is { } id && State.TryGetUnit(id, out var target) ? target.Hex : null)) is { } center)
                area.UnionWith(Combat.SplashArea(State, center));
        }
        return area;
    }

    private double KillChance(Unit unit, IReadOnlyList<Hit> hits) =>
        Combat.KillChance(Combat.Odds(Combat.PoolAgainst(State, unit, hits)), unit.Health);

    /// <summary>
    /// The dice placed so far in this Damage Phase, by the unit they hit (<see cref="PlacedShots"/>), HE Splash included.
    /// </summary>
    public IReadOnlyList<UnitDice> PlacedDice()
    {
        if (!History.AtEnd || !IsHumanStep(MatchStep.Damage))
            return [];
        var result = new List<UnitDice>();
        foreach (var (id, placed) in PlacedHits().OrderBy(h => h.Key.Value))
        {
            if (!State.TryGetUnit(id, out var target) || target.Hex is null)
                continue;
            var hits = placed.Where(h => h.Dice.Count > 0).ToList();
            if (hits.Count == 0)
                continue;
            var pool = Combat.PoolAgainst(State, target, hits);
            var attack = hits.SelectMany(h => h.Dice).Select(d => d.Type).Order().ToList();
            result.Add(new UnitDice(target.Id, attack, pool.ResistedDirect + pool.StaticDice, pool.HeResisted && pool.HeDice > 0, null));
        }
        return result;
    }

    /// <summary>
    /// Fills in targets for the person's guns that have none (they can still change them; the targets they picked stay):
    /// the plan with the most expected value, found by the AI's targeting searching harder than it does in play
    /// (<see cref="Targeting.Plan"/>, thorough). It weighs with the standard weights, not a faction's trained ones (which
    /// can value a kill so highly that every die chases one), counts each damage type for what it does against each
    /// target, and plans on top of the dice already assigned: the person's own picks and the machine guns' fire.
    /// </summary>
    public void SuggestTargets()
    {
        if (!IsHumanStep(MatchStep.Damage))
            return;
        var free = Guns().Where(g => !Plan.ContainsKey(g)).ToHashSet();
        if (free.Count == 0)
        {
            Message = "Every unit already has a target: clear one (×) to have one suggested.";
            Refresh();
            return;
        }
        var assigned = DamagePhase.Assigned(State, [.. Flow?.CommittedMachineGuns ?? [], .. Plan.Values], SeenBy);
        var weights = AiWeights.Default.ForGame(Game);
        var added = 0;
        foreach (var team in Humans)
        {
            var plan = Targeting.Plan(State, team, weights, SeenBy(team), machineGunsPin: MachineGunStep, attackDefenses: true,
                thorough: true, alreadyPlaced: assigned, guns: (u, only) => free.Contains(new Gun(u.Id, only)));
            foreach (var shot in plan.Assignments)
            {
                var gun = new Gun(shot.Attacker, shot.Only);
                if (free.Contains(gun))
                {
                    Plan[gun] = shot;
                    added++;
                }
            }
        }
        Aiming = null;
        AimTargets = new HashSet<HexCoord>();
        Message = added == 0 ? "Nothing more worth shooting at."
            : $"Suggested targets filled in for {(added == free.Count ? "your units" : "units without one")}: change any by tapping your unit, then its target.";
        Refresh();
    }

    /// <summary>
    /// The Damage Phase's Next: in step 1 commits the machine guns (the computer's fire at the same time, and pins are
    /// known); in step 2 locks in people's other targets, and the computer shows its own; then rolls the dice. At the
    /// table, with no computer to wait for, locking in the targets rolls at once.
    /// </summary>
    public void Fire()
    {
        if (Flow is not { } flow || !IsHumanStep(MatchStep.Damage))
            return;
        if (IsOnline)
        {
            // Over the internet both teams lock in their targets, then the browser whose came last rolls.
            Try(() => Commit([.. Plan.Values], null));
            return;
        }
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
            else if (!TargetsRevealed && VersusAi)
            {
                var targets = flow.CommitTargets(Plan.Values.ToList());
                Plan.Clear();
                var theirs = targets.Where(a => State.TryGetUnit(a.Attacker, out var u) && !IsHuman(u.Team))
                    .Select(a => $"{State[a.Attacker].Profile.Name} → {ShotText(a)}").ToList();
                Message = (theirs.Count == 0 ? "The computer fires at nothing." : $"The computer's targets: {string.Join("; ", theirs)}.")
                          + " Next rolls the dice.";
            }
            else
            {
                var before = Game;
                PersonActed();
                flow.RollDamage(Plan.Values.ToList());
                Plan.Clear();
                Message = History.Log[^1].Text;
                Recent = Changed(before, []);
                RunMatchSteps();
            }
            Aiming = null;
            AimTargets = new HashSet<HexCoord>();
        });
    }
}
