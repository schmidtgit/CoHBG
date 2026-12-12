using CohBoardGame.Ai;
using CohBoardGame.Model;
using CohBoardGame.Model.Content;
using CohBoardGame.Model.Hexes;
using CohBoardGame.Model.Log;
using CohBoardGame.Model.Map;
using CohBoardGame.Model.Rules;
using CohBoardGame.Model.State;
using CohBoardGame.Model.Units;

namespace CohBoardGame.Viewer.Board;

public enum Tool
{
    /// <summary>Select units and move them by the rules (CP, terrain, assaults, transports).</summary>
    Select,
    /// <summary>Place a new unit for the chosen team.</summary>
    Add,
    /// <summary>Move a unit anywhere for free, to copy the physical board.</summary>
    Reposition,
    BarbedWire,
    TankTrap,
    Sandbags,
    Flag,
    Remove,
}

public enum SightOverlay
{
    None,
    Team1,
    Team2,
    Both,
}

/// <summary>
/// Everything the viewer shows and does on top of the model: the game, the active tool and the derived overlays
/// (sight, movement and attack range). The page only renders this.
/// <para>
/// It is a semi-sandbox: normal actions follow the rules, but units can be repositioned freely and their stats
/// adjusted by hand, for effects the model does not know yet (e.g. commander abilities).
/// </para>
/// <para>
/// Every change goes through <see cref="History"/> as a logged <see cref="GameAction"/>, so the game can be stepped
/// back and forth, saved and replayed.
/// </para>
/// </summary>
public sealed partial class BoardSession
{
    private TeamId _addTeam;

    /// <param name="aiTeams">Teams the computer plays (none: two people, at the table or on a free board).</param>
    /// <param name="operationsDeck">Each round's turns come from the Operations Deck (else 4).</param>
    /// <param name="table">With no computer: two people play the match by the rules (else a free board, copied by hand).</param>
    /// <param name="coreCommanders">The factions' core commanders are dealt as well as the universal ones.</param>
    /// <param name="dealHands">Each team the people play starts with its commander hand dealt (<see cref="DealHands"/>).</param>
    /// <param name="online">This browser's part in a game over the internet (<see cref="BoardSession.Online"/>).</param>
    public BoardSession(GameSetup setup, IReadOnlyCollection<TeamId>? aiTeams = null, bool operationsDeck = true, bool table = false, bool coreCommanders = true,
        bool dealHands = false, OnlineSeat? online = null)
        : this(new GameHistory(setup), aiTeams: aiTeams, operationsDeck: operationsDeck, table: table, coreCommanders: coreCommanders, dealHands: dealHands,
            online: online)
    {
    }

    /// <param name="message">Shown first, e.g. how loading a saved game went.</param>
    /// <param name="aiTeams">Teams the computer plays (none: two people, at the table or on a free board).</param>
    /// <param name="operationsDeck">For a new match (a saved one already says).</param>
    /// <param name="table">With no computer: two people play the match by the rules (else a free board, copied by hand).</param>
    /// <param name="coreCommanders">For a new match: the factions' core commanders are dealt (a saved one already says).</param>
    /// <param name="dealHands">For a new game (an empty log): each team the people play starts with its commander hand dealt.</param>
    /// <param name="online">This browser's part in a game over the internet (both teams' hands are dealt by the host).</param>
    public BoardSession(GameHistory history, string? message = null, IReadOnlyCollection<TeamId>? aiTeams = null, bool operationsDeck = true, bool table = false, bool coreCommanders = true,
        bool dealHands = false, OnlineSeat? online = null)
    {
        History = history;
        Online = online;
        Setup = history.Setup;
        Layout = BoardLayout.For(Setup.Map);
        _addTeam = Setup.Team1.Team;
        PlaceProfile = Setup.Team1.Faction.Units[0];
        Message = message;
        // Before the match starts, so the hands come ahead of its first step (and Undo never takes them back).
        if (dealHands && history.Log.Count == 0)
            DealHands(aiTeams ?? [], coreCommanders);
        if (online is not null)
            _confirmed = [];
        StartFlow(aiTeams, operationsDeck, table, coreCommanders);
        Refresh();
    }

    /// <summary>The game and its log. The board shown is <see cref="GameHistory.Game"/> at the log's position.</summary>
    public GameHistory History { get; }
    public GameSetup Setup { get; }
    public Game Game => History.Game;
    public GameState State => Game.State;

    /// <summary>Add unit by the rules (paid, Spawn Area, unlocked tiers) or place it freely to match the table.</summary>
    public bool BuyMode { get; set; } = true;

    /// <summary>Where the unit being bought may spawn (highlighted while adding in Buy mode).</summary>
    public IReadOnlySet<HexCoord> SpawnTargets { get; private set; } = new HashSet<HexCoord>();
    public BoardLayout Layout { get; }
    public Tool Tool { get; set; } = Tool.Select;
    public SightOverlay Sight { get; set; } = SightOverlay.None;

    public TeamId Team1 => Setup.Team1.Team;
    public TeamId Team2 => Setup.Team2.Team;

    /// <summary>The team the Add tool places units for; switching team picks one of its faction's units.</summary>
    public TeamId AddTeam
    {
        get => _addTeam;
        set
        {
            _addTeam = value;
            if (!Setup[value].Faction.Units.Contains(PlaceProfile) && !CommanderUnits(value).Contains(PlaceProfile))
                PlaceProfile = Setup[value].Faction.Units[0];
        }
    }

    /// <summary>The unit the Add tool places.</summary>
    public UnitProfile PlaceProfile { get; set; }

    public Unit? Selected { get; private set; }
    public MovementRange? Range { get; private set; }
    public IReadOnlySet<HexCoord> Threat { get; private set; } = new HashSet<HexCoord>();
    public IReadOnlySet<HexCoord> SeenByTeam1 { get; private set; } = new HashSet<HexCoord>();
    public IReadOnlySet<HexCoord> SeenByTeam2 { get; private set; } = new HashSet<HexCoord>();

    /// <summary>Camouflaged units the other team has spotted (DMG-4), so it may target them.</summary>
    public IReadOnlySet<UnitId> SpottedCamo { get; private set; } = new HashSet<UnitId>();
    public string? Message { get; private set; }

    /// <summary>A unit that must be moved before an action completes (forced out of a vehicle, failed Assault); the player taps a hex.</summary>
    public sealed record PendingPick(Unit Unit, IReadOnlySet<HexCoord> Hexes, Action<HexCoord> Complete);

    public PendingPick? Unloading { get; private set; }

    /// <summary>The last hex tapped, whose details the page shows (touch screens have no hover).</summary>
    public HexCoord? Inspected { get; private set; }

    public string TeamName(TeamId team) => Setup[team].Faction.Name;

    public string Describe(Unit unit) => $"{unit.Profile.Name} ({TeamName(unit.Team)})";

    public ResourceAmounts Income(TeamId team) => Game.Income(team);

    public Economy EconomyOf(TeamId team) => Game.EconomyOf(team);

    public void Click(HexCoord hex)
    {
        if (!BlockedHexes().Contains(hex))
            Message = null; // a tap on a hex the aimed gun can't shoot at does nothing: its prompt stays
        Inspected = hex;
        if (Unloading is { } pending)
        {
            if (!State.TryGetUnit(pending.Unit.Id, out _))
            {
                Unloading = null; // the unit is gone; nothing to finish
            }
            else if (pending.Hexes.Contains(hex))
            {
                Unloading = null;
                Try(() => pending.Complete(hex));
                return;
            }
            else if (UnitsAt(hex).Any(RetreatsOnTap))
            {
                Unloading = null; // another of their Infantry, in the final retreats: it retreats instead (below)
            }
            else
            {
                Message = $"Tap a highlighted hex for the {pending.Unit.Profile.Name}, or Cancel.";
                return;
            }
        }
        if (Aimed is { } aim)
        {
            Aim(aim, hex);
            Refresh();
            return;
        }
        if (PlacingFree is { } placing)
        {
            if (SpawnTargets.Contains(hex))
                PlaceFreeUnit(placing, hex);
            else
                Message = $"Tap a highlighted spawn hex for the free {placing.Profile.Name}, or Cancel.";
            Refresh();
            return;
        }
        if (IsHumanStep(Ai.MatchStep.Damage) && History.AtEnd && Tool == Tool.Select)
        {
            DamageClick(hex);
            Refresh();
            return;
        }
        switch (Tool)
        {
            case Tool.Select: SelectOrMove(hex); break;
            // A unit never spawns on an occupied hex: while buying, a tap on a unit selects it (for its upgrades, say)
            // and leaves the Buy tool, so there is no need to switch to Select first.
            case Tool.Add when BuyMode && !SpawnTargets.Contains(hex) && UnitsAt(hex).Count > 0:
                Tool = Tool.Select;
                SelectNext(hex);
                break;
            case Tool.Add: if (BuyMode) BuyUnit(hex); else AddUnit(hex, Setup[AddTeam]); break;
            case Tool.Reposition: RepositionOrSelect(hex); break;
            case Tool.BarbedWire: Do(new SetBarbedWire(hex, !State.HexAt(hex).BarbedWire)); break;
            case Tool.TankTrap: Do(new SetTankTrap(hex, !State.HexAt(hex).TankTrap)); break;
            case Tool.Sandbags: Do(new SetSandbags(hex, NextSandbags(State.HexAt(hex).Sandbags))); break;
            case Tool.Flag: CycleFlag(hex); break;
            case Tool.Remove: RemoveAt(hex); break;
        }
        Refresh();
    }

    /// <summary>
    /// Ends the round: both teams collect income, unplaced starting infantry are lost, and every unit gets its CP and
    /// Speed Dice back (hand-given extra actions end). Buy at the end of a round, before pressing this.
    /// </summary>
    public void EndRound()
    {
        Unloading = null;
        Do(new EndRound(), select: false);
    }

    /// <summary>Wipes the board (logged, so it can be stepped back).</summary>
    public void Restart()
    {
        Selected = null;
        Unloading = null;
        Inspected = null;
        Do(new RestartGame(), select: false);
    }

    // ------------------------------------------------------------------ the log

    public IReadOnlyList<LoggedAction> Log => History.Log;

    /// <summary>Shows the board after the first <paramref name="position"/> actions; a new action then discards the later ones.</summary>
    public void Seek(int position)
    {
        History.Seek(position);
        Unloading = null;
        PlacingFree = null;
        Aimed = null;
        Message = null;
        Refresh();
    }

    /// <summary>
    /// Why the match does not allow a person's action now (null: it does). At the table the action is checked for the
    /// team it is for; wiping the board is always allowed (the match starts again), and with Sandbox tools so is setting
    /// either team's commander by hand.
    /// </summary>
    private string? WhyNot(MatchFlow flow, GameAction action) =>
        WhyNotOnline(action) is { } online ? online
        : action is RestartGame ? null
        : action is ChooseCommander { Sandbox: true } ? FreeTools ? null : "Setting a commander by hand needs Sandbox tools."
        : Humans.Count == 0 ? MatchFlow.IsSandbox(action) ? null : "The computer plays both sides; Sandbox tools change the board by hand."
        : flow.WhyNot(action, Human ?? MatchFlow.TeamOf(action, Game) ?? flow.Position.Team ?? Team1) ?? Overspends(action);

    /// <summary>Sandbox tools ticked in a match: place, move and adjust anything by hand, and spend more than the team has.</summary>
    public bool SandboxTools { get; set; }

    /// <summary>The full set of tools: always on a free board; in a match, when <see cref="SandboxTools"/> are ticked.</summary>
    public bool FreeTools => Flow is null || SandboxTools;

    /// <summary>
    /// Why a purchase or paid ability would take a stockpile or XP below zero (null: it would not, or the tools allow it).
    /// Stockpiles may go negative (P-1), but only with the full set of tools (<see cref="FreeTools"/>): in a match without
    /// them, a team spends only what it has. Tries the action on a copy of the game.
    /// </summary>
    public string? Overspends(GameAction action)
    {
        if (FreeTools || action is not (Model.Log.BuyUnit or BuyUpgrade or BuildTier or Model.Log.UnlockCommanderTier
                or UseCommanderAbility or Model.Log.CommanderHeal or Model.Log.PantherAdvance))
            return null;
        var trial = Game.Clone();
        try
        {
            action.Apply(trial);
        }
        catch (InvalidOperationException)
        {
            return null; // the action itself says why not when it is done
        }
        foreach (var team in new[] { Setup.Team1.Team, Setup.Team2.Team })
        {
            var (before, after) = (Game.EconomyOf(team), trial.EconomyOf(team));
            var missing = new List<string>();
            foreach (var type in new[] { ResourceType.Manpower, ResourceType.Fuel, ResourceType.Munitions })
            {
                if (after.Stockpile[type] < 0 && after.Stockpile[type] < before.Stockpile[type])
                    missing.Add($"{Math.Min(-after.Stockpile[type], before.Stockpile[type] - after.Stockpile[type])} {type}");
            }
            if (after.Experience < 0 && after.Experience < before.Experience)
                missing.Add($"{Math.Min(-after.Experience, before.Experience - after.Experience)} XP");
            if (missing.Count > 0)
                return $"Not enough: {string.Join(", ", missing)} short. Tick Sandbox tools to spend more than you have.";
        }
        return null;
    }

    public string SaveFileName() =>
        $"coh-{Setup.Map.Id}-{Setup.Team1.Faction.Name}-vs-{Setup.Team2.Faction.Name}-round{Game.Round}-{DateTime.Now:yyyyMMdd-HHmm}.json"
            .ToLowerInvariant().Replace(' ', '-');

    /// <summary>
    /// Applies and logs an action; its log line becomes the message, and the unit it made or moved is selected.
    /// Returns false (with the reason as the message) if the rules or the board do not allow it.
    /// </summary>
    private bool Do(GameAction action, bool select = true)
    {
        if (Flow is { } flow && WhyNot(flow, action) is { } why)
        {
            Message = why;
            Refresh();
            return false;
        }
        try
        {
            PersonActed();
            var outcome = History.Do(action);
            Message = outcome.Text;
            if (action is RestartGame)
                DealHands(AiTeams, Game.CoreCommanders); // the wiped board has no hands: the match starts again with new ones
            if (select && outcome.Unit is { } id && State.TryGetUnit(id, out var unit))
                Selected = unit;
            RunMatchSteps();
            return true;
        }
        catch (InvalidOperationException e)
        {
            Message = e.Message;
            return false;
        }
        finally
        {
            Refresh();
        }
    }

    // ------------------------------------------------------------------ economy

    public void BuildNextTier(TeamId team)
    {
        if (Purchasing.NextBuilding(Game, team) is { } next)
            Build(team, next);
    }

    /// <summary>
    /// Builds a Tier Building. OKW converts a supply truck: the selected one, or its only one.
    /// </summary>
    public void Build(TeamId team, TierBuilding building) => Try(() =>
    {
        UnitId? truck = null;
        if (building.Emplacement is not null)
        {
            var trucks = State.Units.Where(u => u.Team == team && u.Hex is not null && u.Stats.Has(UnitTraits.ConvertsIntoTierBuilding)).ToList();
            truck = Selected is { } s && trucks.Any(t => t.Id == s.Id) ? s.Id
                : trucks.Count == 1 ? trucks[0].Id
                : throw new InvalidOperationException(trucks.Count == 0
                    ? $"Buy an SWS Supply Truck and drive it where the {building.Name} should stand."
                    : $"Select the supply truck to convert into the {building.Name}.");
        }
        void Complete(HexCoord? unloadTo)
        {
            if (Do(new BuildTier(team, building.Tier, truck, unloadTo), select: false) && truck is not null)
                Selected = null;
        }

        if (truck is { } id && State.PassengerOf(id) is { } passenger)
            AskWhereToUnload(passenger, hex => Complete(hex));
        else
            Complete(null);
    });

    /// <summary>Waits for the player to tap where a forced-out passenger goes, then finishes the action.</summary>
    private void AskWhereToUnload(Unit passenger, Action<HexCoord> complete)
    {
        var hexes = Purchasing.UnloadHexes(State, passenger);
        if (hexes.Count == 0)
            throw new InvalidOperationException($"There is no room for the {passenger.Profile.Name} to get out.");
        Unloading = new PendingPick(passenger, hexes, complete);
        Message = $"The {passenger.Profile.Name} must get out and retreat: tap a highlighted hex (towards a Retreat Point).";
    }

    // ------------------------------------------------------------------ assaults

    /// <summary>The selected assaulter takes the hex (its target is gone).</summary>
    public void TakeAssaultedHex()
    {
        if (Selected is { } unit)
            Do(new ResolveAssault(unit.Id));
    }

    /// <summary>The selected assaulter failed: the player taps where it retreats to (one hex back).</summary>
    public void RetreatFromAssault()
    {
        if (Selected is not { } unit)
            return;
        Try(() =>
        {
            var hexes = Retreat.AfterFailedAssault(State, unit);
            if (hexes.Count == 0)
                throw new InvalidOperationException($"There is no room for the {unit.Profile.Name} to retreat.");
            Unloading = new PendingPick(unit, hexes, hex => Do(new ResolveAssault(unit.Id, hex)));
            Message = $"The assault failed: tap where the {unit.Profile.Name} retreats to (one hex back, towards a Retreat Point).";
        });
    }

    // ------------------------------------------------------------------ buildings

    /// <summary>Sandbox: smoke placed on, or cleared from, a hex by hand.</summary>
    public void SetSmoke(HexCoord hex, bool smoke) => Do(new Model.Log.SetSmoke(hex, smoke), select: false);

    /// <summary>
    /// Sandbox: the building on <paramref name="hex"/> is destroyed (building damage is not modelled yet). The unit standing
    /// in it retreats one hex out of the building: the player taps where.
    /// </summary>
    public void DestroyBuilding(HexCoord hex)
    {
        Try(() =>
        {
            if (State.HolderAt(hex) is not { } unit || Retreat.OutOfBuilding(State, unit) is not { Count: > 0 } hexes)
            {
                Do(new DestroyBuilding(hex));
                return;
            }
            Unloading = new PendingPick(unit, hexes, to => Do(new DestroyBuilding(hex, to)));
            Message = $"The building falls: tap where the {unit.Profile.Name} inside retreats to (one hex, out of the building).";
        });
    }

    public void CancelUnload()
    {
        Unloading = null;
        Message = "Cancelled.";
        Refresh();
    }

    public void AdjustStockpile(TeamId team, ResourceType type, int delta) => Do(new AdjustStockpile(team, type, delta), select: false);

    public void AdjustExperience(TeamId team, int delta) => Do(new AdjustExperience(team, delta), select: false);

    /// <summary>Sandbox: set the built tier without paying.</summary>
    public void AdjustTier(TeamId team, int delta)
    {
        var tier = Math.Clamp(EconomyOf(team).Tier + delta, 1, Setup[team].Faction.Buildings.Count);
        if (tier != EconomyOf(team).Tier)
            Do(new SetTier(team, tier), select: false);
    }

    private void BuyUnit(HexCoord hex)
    {
        // An emplacement is built by the selected unit if it can; otherwise by any able neighbour.
        var builder = PlaceProfile.Type == UnitType.Emplacement
            ? Purchasing.BuildersFor(Game, AddTeam, PlaceProfile, hex).OrderBy(b => b.Id == Selected?.Id ? 0 : 1).FirstOrDefault()
            : null;
        // Not selected afterwards: the next purchase follows, and a new unit's movement range is no help there.
        Do(new BuyUnit(AddTeam, PlaceProfile.Name, hex, Sandbox.StartFacing(State.Map, AddTeam, PlaceProfile), builder?.Id), select: false);
    }

    private void Try(Action action)
    {
        try
        {
            action();
        }
        catch (InvalidOperationException e)
        {
            Message = e.Message;
        }
        Refresh();
    }

    public void Select(UnitId id)
    {
        Selected = State.TryGetUnit(id, out var unit) ? unit : null;
        Refresh();
    }

    /// <summary>Units on a hex, including a passenger inside a transport there.</summary>
    public List<Unit> UnitsAt(HexCoord hex)
    {
        var units = new List<Unit>();
        foreach (var unit in State.UnitsOn(hex))
        {
            units.Add(unit);
            if (State.PassengerOf(unit.Id) is { } passenger)
                units.Add(passenger);
        }
        return units;
    }

    // ------------------------------------------------------------------ rule-following actions

    private void SelectOrMove(HexCoord hex)
    {
        if (Selected is { } unit && Range is not null && Range.CanReach(hex) && Range.CostTo(hex) > 0)
        {
            // A heavy vehicle that can end facing more than one way there picks its facing first (arrows on the hex:
            // straight on or one tick either side, as MOV-5 lets each step turn once, before or after it moves, for
            // the same CP; further turns are rotations of their own). Tapping the hex again takes the cheapest.
            if (unit.Type.HasPermanentFacing() && FacingChoice?.Hex != hex && Range.FacingsAt(hex) is { Count: > 1 } facings)
            {
                _facingChoice = (unit.Id, History.Version, hex, facings);
                Message = $"Tap an arrow for the way the {unit.Profile.Name} should face at {HexText(hex)}, or the hex again to face {Range.FacingAt(hex)} ({CostOf(unit, Range.CostTo(hex)).Label} CP).";
                return;
            }
            _facingChoice = null;
            Do(new MoveUnit(unit.Id, hex));
            return;
        }
        _facingChoice = null;
        SelectNext(hex);
        if (Selected is { } tapped && RetreatsOnTap(tapped))
            StartRetreat(); // in the final retreats, tapping Infantry is pressing Retreat…
    }

    private (UnitId Unit, int Version, HexCoord Hex, IReadOnlyDictionary<HexDirection, int> Facings)? _facingChoice;

    /// <summary>
    /// A heavy vehicle's move waiting for the facing it ends with: the hex, and each facing it can end with there and the
    /// moves that costs. Null when there is none (any action, or another unit selected, drops it).
    /// </summary>
    public (HexCoord Hex, IReadOnlyDictionary<HexDirection, int> Facings)? FacingChoice =>
        _facingChoice is { } c && c.Version == History.Version && Selected?.Id == c.Unit ? (c.Hex, c.Facings) : null;

    /// <summary>Moves the selected heavy vehicle to the hex of <see cref="FacingChoice"/>, ending facing <paramref name="facing"/>.</summary>
    private (UnitId Unit, int Version, HexCoord Hex, HexDirection Facing)? _arcPreview;

    /// <summary>Shows the selected heavy vehicle's fixed-gun arc as it would be at <paramref name="hex"/> facing <paramref name="facing"/> (null: as it is).</summary>
    public void PreviewArc(HexCoord? hex, HexDirection? facing) =>
        _arcPreview = Selected is { } unit && hex is { } at && facing is { } towards ? (unit.Id, History.Version, at, towards) : null;

    /// <summary>
    /// The selected heavy vehicle's fixed guns' arc within range (they fire only into it; its turret fires all round):
    /// as previewed (an arrow or turn button under the pointer), else at the destination being picked, facing the way
    /// tapping it again would leave it, else where it stands. Empty for other units.
    /// </summary>
    public IReadOnlySet<HexCoord> FixedArc
    {
        get
        {
            if (Selected is not { } unit || unit.Type != UnitType.HeavyVehicle || !unit.Stats.Attacks.Any(a => a.Fixed)
                || unit.Facing is not { } facing || unit.Hex is null)
            {
                return new HashSet<HexCoord>();
            }
            var (from, towards) = _arcPreview is { } p && p.Unit == unit.Id && p.Version == History.Version ? (p.Hex, p.Facing)
                : FacingChoice is { } choice && Range is { } range ? (choice.Hex, range.FacingAt(choice.Hex))
                : (unit.Hex.Value, facing);
            return ArcHexes(unit, from, towards);
        }
    }

    public void MoveFacing(HexDirection facing)
    {
        if (FacingChoice is not { } choice || Selected is not { } unit)
            return;
        _facingChoice = null;
        Message = null;
        Do(new MoveUnit(unit.Id, choice.Hex, facing));
    }

    /// <summary>Tapping the same hex again cycles through the units there, including a passenger.</summary>
    private void SelectNext(HexCoord hex)
    {
        var here = UnitsAt(hex);
        var index = Selected is { } current ? here.FindIndex(u => u.Id == current.Id) : -1;
        Selected = here.Count == 0 ? null : here[(index + 1) % here.Count];
    }

    /// <summary>Buys an upgrade for the selected unit, paying its team's XP or Munitions.</summary>
    public void Purchase(int slot, int option)
    {
        if (Selected is not { } unit || unit.HasPurchased(slot))
            return;
        Try(() =>
        {
            void Complete(HexCoord? unloadTo) => Do(new BuyUpgrade(unit.Id, slot, option, unloadTo));

            if (Purchasing.PassengerDisplacedBy(Game, unit.Id, slot, option) is { } passenger)
                AskWhereToUnload(passenger, hex => Complete(hex));
            else
                Complete(null);
        });
    }

    public void SetUp(HexDirection facing) => Act(unit => new SetUpUnit(unit.Id, facing));

    /// <summary>The selected wrench unit builds a defense on its hex for 1 action (sandbags face <paramref name="facing"/>).</summary>
    public void BuildDefense(DefenseKind kind, HexDirection? facing = null) =>
        Act(unit => new BuildDefenses(unit.Id, [new DefensePiece(kind, facing)]));

    /// <summary>The selected fire/capture vehicle (e.g. T-70) switches mode for 1 action.</summary>
    public void ToggleCaptureMode() => Act(unit => new ToggleCaptureMode(unit.Id));

    public void PackUp() => Act(unit => new PackUpUnit(unit.Id));

    public void Rotate(int ticks) => Act(unit => new RotateUnit(unit.Id, ticks));

    // ------------------------------------------------------------------ setting up the board

    private void AddUnit(HexCoord hex, TeamSetup team) => Do(new PlaceUnit(team.Team, PlaceProfile.Name, hex));

    /// <summary>
    /// Tap a unit to pick it, then tap an empty hex (or an own empty transport, for infantry) to put it there
    /// without spending anything. Tapping another unit picks that one instead.
    /// </summary>
    private void RepositionOrSelect(HexCoord hex)
    {
        if (Selected is not { } unit || State.LocationOf(unit) == hex)
        {
            SelectNext(hex);
            return;
        }
        var intoTransport = unit.Type == UnitType.Infantry && Sandbox.OwnEmptyTransport(State, hex, unit.Owner) is not null;
        if (!intoTransport && State.UnitsOn(hex).Any())
        {
            SelectNext(hex);
            return;
        }
        Do(new RepositionUnit(unit.Id, hex));
    }

    private void CycleFlag(HexCoord hex)
    {
        var current = State.FlagAt(hex);
        Do(new SetFlag(hex, current == Team1 ? Team2 : current == Team2 ? null : Team1), select: false);
    }

    private void RemoveAt(HexCoord hex)
    {
        var units = UnitsAt(hex); // a passenger is listed last, so it is removed before its transport
        if (units.Count > 0)
            Do(new RemoveUnit(units[^1].Id), select: false);
        else if (State.HexAt(hex).HasBattlefieldDefenses)
            Do(new ClearDefenses(hex), select: false);
        else
            Message = "Nothing to remove there.";
    }

    /// <summary>Each tap turns the sandbag token one side further; after all six orientations it is removed.</summary>
    private static HexDirection? NextSandbags(HexDirectionSet current)
    {
        if (current == HexDirectionSet.None)
            return HexDirection.East;
        foreach (var side in HexDirections.All)
        {
            if (current == Defenses.SandbagSides(side))
                return side == HexDirection.SouthEast ? null : side.Rotate(1);
        }
        return null;
    }

    // ------------------------------------------------------------------ sandbox adjustments

    /// <summary>Damage or heal the selected unit. Healing past full health raises its maximum.</summary>
    public void AdjustHealth(int delta) => Act(u => new AdjustHealth(u.Id, delta));

    /// <summary>Give or take actions this round (e.g. a commander's extra movement). Resets at End round.</summary>
    public void AdjustActions(int delta)
    {
        if (Selected is { } u && (delta > 0 || CommandPoints.Available(u) > 0))
            Do(new AdjustActions(u.Id, delta));
    }

    public void AdjustSight(int delta) => Act(u => new AdjustSight(u.Id, delta));

    public void AdjustRange(int delta) => Act(u => new AdjustRange(u.Id, delta));

    public void AddAttack(DamageType type) => Act(u => new AddAttack(u.Id, type));

    public void RemoveAttack() => Act(u => new RemoveAttack(u.Id));

    public void ToggleStatus(UnitStatus status) => Act(u => new SetStatus(u.Id, status, !u.Has(status)));

    /// <summary>Back to the stats its Building Board and bought upgrades give.</summary>
    public void ResetStats() => Act(u => new ResetStats(u.Id));

    /// <summary>An action for the selected unit.</summary>
    private void Act(Func<Unit, GameAction> action)
    {
        if (Selected is { } unit)
            Do(action(unit));
    }

    /// <summary>Recomputes overlays after the page changed a setting (tool, team, unit to place).</summary>
    public void Refresh()
    {
        Selected = Selected is { } s && State.TryGetUnit(s.Id, out var current) ? current : null;
        if (Flow is not null && History.AtEnd)
            FollowMatch(); // first: a new step may pick the tool, the team and the unit the overlays below are for
        Range = Selected is { } unit ? Movement.RangeOf(State, unit) : null;
        Threat = Range is not null ? Attacks.ThreatRange(State, Range) : new HashSet<HexCoord>();
        SeenByTeam1 = Visibility.SeenByTeam(State, Team1);
        SeenByTeam2 = Visibility.SeenByTeam(State, Team2);
        SpottedCamo = State.Units.Where(u => u.Stats.Has(UnitTraits.Camouflage)
                && Combat.IsSpotted(State, u, Game.Other(u.Team), u.Team == Team1 ? SeenByTeam2 : SeenByTeam1))
            .Select(u => u.Id).ToHashSet();
        RefreshTrails();
        // A free commander unit waits to be placed only while its tier still has one (not after an undo, say).
        if (PlacingFree is { } placing && (!History.AtEnd || !CommanderRules.DueFreeUnits(Game, placing.Team).Any(d => d.Tier == placing.Tier)))
            PlacingFree = null;
        if (!History.AtEnd)
            Aimed = null;
        SpawnTargets = PlacingFree is { } free ? Purchasing.SpawnHexes(Game, free.Team, free.Profile)
            : Tool == Tool.Add && BuyMode && Purchasing.WithinLimits(Game, AddTeam, PlaceProfile) ? Purchasing.SpawnHexes(Game, AddTeam, PlaceProfile)
            : new HashSet<HexCoord>();
        if (Flow is not null)
        {
            if (!IsHumanStep(Ai.MatchStep.Damage) || !History.AtEnd || Committed)
            {
                Aiming = null;
                AimTargets = new HashSet<HexCoord>();
            }
            SkipStuckAssaultsOnline();
            SkipDamageWithNothingToShoot(); // last: it fires, which refreshes again
        }
    }
}
