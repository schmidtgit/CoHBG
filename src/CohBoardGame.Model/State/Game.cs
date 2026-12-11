using CohBoardGame.Model.Hexes;
using CohBoardGame.Model.Map;
using CohBoardGame.Model.Rules;
using CohBoardGame.Model.Units;

namespace CohBoardGame.Model.State;

/// <summary>
/// A game in progress: its setup, the board, the round number and each team's economy.
/// Purchases are made with <see cref="Purchasing"/>.
/// </summary>
public sealed class Game
{
    /// <summary>Every player's income before flags: 1 Manpower, 1 Fuel, 1 Munitions (rulebook 2.2).</summary>
    public static readonly ResourceAmounts BaseIncome = new(Manpower: 1, Fuel: 1, Munitions: 1);

    /// <summary>Each player starts with three Infantry squads from their Tier 1 Building Board.</summary>
    public const int StartingInfantry = 3;

    private readonly Dictionary<TeamId, Economy> _economies;

    public Game(GameSetup setup)
    {
        Setup = setup;
        State = setup.NewBoard();
        _economies = setup.Teams.ToDictionary(t => t.Team, _ => new Economy
        {
            Stockpile = setup.Map.StartingStockpile,
            FreeSpawns = StartingInfantry,
        });
    }

    private Game(GameSetup setup, GameState state, int round, Dictionary<TeamId, Economy> economies, Game match)
    {
        Setup = setup;
        State = state;
        Round = round;
        _economies = economies;
        FirstTeam = match.FirstTeam;
        VictoryTarget = match.VictoryTarget;
        Winner = match.Winner;
        UsesOperations = match.UsesOperations;
        CoreCommanders = match.CoreCommanders;
        Operation = match.Operation;
        _operationsDiscard = [.. match._operationsDiscard];
    }

    public GameSetup Setup { get; }
    public GameState State { get; private set; }
    public int Round { get; private set; } = 1;

    /// <summary>The 1 vs 1 Medium game ends at 21 VP (FLOW-5).</summary>
    public const int DefaultVictoryTarget = 21;

    /// <summary>VP for the team holding the most Victory flags when the game ends (none on a tie).</summary>
    public const int VictoryFlagBonus = 3;

    /// <summary>The team that went first in round 1 (it wins ties); null until a match is started.</summary>
    public TeamId? FirstTeam { get; private set; }

    /// <summary>VP that end the game in Supply step 3.</summary>
    public int VictoryTarget { get; private set; } = DefaultVictoryTarget;

    /// <summary>Set when the game has ended.</summary>
    public TeamId? Winner { get; private set; }

    public bool IsOver => Winner is not null;

    private readonly List<OperationCard> _operationsDiscard = [];

    /// <summary>Whether each round's number of turns comes from the Operations Deck (Full Game Rules, FLOW-4).</summary>
    public bool UsesOperations { get; private set; }

    /// <summary>
    /// Whether the teams may pick their faction's core commanders as well as the universal ones (CMD-1); off, only the
    /// universal commanders are dealt. On until a match says otherwise.
    /// </summary>
    public bool CoreCommanders { get; private set; } = true;

    /// <summary>This round's Operations card, once the team going first has drawn it; null before (and without the deck).</summary>
    public OperationDraw? Operation { get; private set; }

    /// <summary>Operations cards played in earlier rounds, face up (everyone may look).</summary>
    public IReadOnlyList<OperationCard> OperationsDiscard => _operationsDiscard;

    /// <summary>
    /// Maneuver turns each team gets this round: 4 in the First Game Rules, else the picked Operation's (null while it
    /// is still to be drawn or picked).
    /// </summary>
    public int? TurnsThisRound => UsesOperations ? Operation?.Turns : Operations.FirstGameTurns;

    /// <summary>
    /// Starts a full game with turn order: <paramref name="firstTeam"/> goes first in round 1. With
    /// <paramref name="operationsDeck"/> each round's turns come from the Operations Deck (else 4, First Game Rules).
    /// Without <paramref name="coreCommanders"/> only the universal commanders may be picked.
    /// </summary>
    public void StartMatch(TeamId firstTeam, int victoryTarget = DefaultVictoryTarget, bool operationsDeck = false, bool coreCommanders = true)
    {
        _ = Setup[firstTeam];
        FirstTeam = firstTeam;
        VictoryTarget = victoryTarget;
        UsesOperations = operationsDeck;
        CoreCommanders = coreCommanders;
        Operation = null;
        _operationsDiscard.Clear();
        Winner = null;
    }

    /// <summary>
    /// Maneuver Phase step 1 (Full Game Rules): the team going first draws this round's Operations card. When every
    /// card has been used the discard pile is shuffled back in first.
    /// </summary>
    public void DrawOperation(TeamId team, OperationCard card)
    {
        if (!UsesOperations)
            throw new InvalidOperationException("This game is played without the Operations Deck (First Game Rules: 4 turns a round).");
        if (Operation is not null)
            throw new InvalidOperationException("This round's Operations card has already been drawn.");
        if (team != FirstThisRound)
            throw new InvalidOperationException("The team going first this round draws the Operations card.");
        if (_operationsDiscard.Count >= Operations.Deck.Count)
            _operationsDiscard.Clear();
        if (!Operations.DrawPile(this).Contains(card))
            throw new InvalidOperationException($"There is no {card} card left in the Operations Deck.");
        Operation = new OperationDraw(team, card);
    }

    /// <summary>The team that drew this round's Operations card picks its top (2–4 turns) or bottom (3–5 turns) option.</summary>
    public void PickOperation(TeamId team, OperationSide side)
    {
        if (Operation is not { } op)
            throw new InvalidOperationException("No Operations card has been drawn this round.");
        if (op.Team != team)
            throw new InvalidOperationException("Only the team that drew the Operations card picks its option.");
        if (op.Side is not null)
            throw new InvalidOperationException("This round's Operation has already been picked.");
        Operation = op with { Side = side };
    }

    /// <summary>The team going first this round: the first team alternates every round (FLOW-2).</summary>
    public TeamId FirstThisRound => FirstTeam is { } first
        ? (Round % 2 == 1 ? first : Other(first))
        : Setup.Team1.Team;

    public TeamId Other(TeamId team) => team == Setup.Team1.Team ? Setup.Team2.Team : Setup.Team1.Team;

    public int VictoryPoints(TeamId team) => EconomyOf(team).Stockpile.Victory;

    public Economy EconomyOf(TeamId team) => _economies[team];

    /// <summary>Replaces a team's economy (purchases, or corrections by hand).</summary>
    public void SetEconomy(TeamId team, Economy economy) => _economies[team] = economy;

    public void UpdateEconomy(TeamId team, Func<Economy, Economy> change) => _economies[team] = change(_economies[team]);

    /// <summary>
    /// What the team collects each Supply Phase: base income plus its flags (and +1 per producing unit under a commander's
    /// No Fire production, <see cref="CommanderRules.Production"/>).
    /// </summary>
    public ResourceAmounts Income(TeamId team) => BaseIncome + State.FlagIncome(team) + CommanderRules.Production(State, team);

    /// <summary>Clears the board and economies back to the start of the game.</summary>
    public void Restart()
    {
        State = Setup.NewBoard();
        Round = 1;
        Winner = null;
        Operation = null;
        _operationsDiscard.Clear();
        foreach (var team in Setup.Teams)
            _economies[team.Team] = new Economy { Stockpile = Setup.Map.StartingStockpile, FreeSpawns = StartingInfantry };
    }

    /// <summary>
    /// Ends the round the quick way (table companion): won Assaults take their hex (failed ones wait for
    /// <see cref="Movement.ResolveAssault"/>), income is collected (flags as set by hand), then <see cref="FinishRound"/>.
    /// A full game uses <see cref="CollectSupply"/> and <see cref="FinishRound"/> with purchases in between.
    /// </summary>
    public IReadOnlyList<Healing> EndRound()
    {
        foreach (var assaulter in State.Units.Where(u => Movement.AssaultWon(State, u)).ToList())
            Movement.ResolveAssault(State, assaulter.Id);
        foreach (var team in Setup.Teams)
        {
            var income = Income(team.Team);
            UpdateEconomy(team.Team, e => e with { Stockpile = e.Stockpile + income });
        }
        return FinishRound();
    }

    /// <summary>
    /// Supply Phase steps 1-3: flags are captured (SUP-1), every team collects its income, and the game ends if a team
    /// has reached <see cref="VictoryTarget"/>: the team holding the most Victory flags gets 3 bonus VP (none on a
    /// tie), most VP wins, and a tie goes to the team that went first in round 1.
    /// </summary>
    public SupplyReport CollectSupply()
    {
        if (IsOver)
            throw new InvalidOperationException("The game is over.");
        var captured = Flags.Capture(State, Round);
        var incomes = Setup.Teams.ToDictionary(t => t.Team, t => Income(t.Team));
        foreach (var (team, income) in incomes)
            UpdateEconomy(team, e => e with { Stockpile = e.Stockpile + income });
        var (bonus, winner) = CheckVictory();
        return new SupplyReport(captured, incomes, bonus, winner);
    }

    /// <summary>
    /// Supply Phase step 2 for one team: its income (base income plus its flags, VP from Victory flags) goes into its
    /// stockpile. Returns the income. A full game does this team by team after capturing (<see cref="Flags.ChangeAt"/>).
    /// </summary>
    public ResourceAmounts CollectIncome(TeamId team)
    {
        if (IsOver)
            throw new InvalidOperationException("The game is over.");
        var income = Income(team);
        UpdateEconomy(team, e => e with { Stockpile = e.Stockpile + income });
        return income;
    }

    /// <summary>
    /// Supply Phase step 3: once a team has reached <see cref="VictoryTarget"/> the game ends: the team holding the most
    /// Victory flags gets 3 bonus VP (none on a tie), most VP wins, and a tie goes to the team that went first in round
    /// 1. Returns the team that got the bonus and the winner (both null while the game goes on).
    /// </summary>
    public (TeamId? Bonus, TeamId? Winner) CheckVictory()
    {
        if (IsOver)
            throw new InvalidOperationException("The game is over.");
        if (!Setup.Teams.Any(t => VictoryPoints(t.Team) >= VictoryTarget))
            return (null, null);
        TeamId? bonus = null;
        var held = Setup.Teams.ToDictionary(t => t.Team, t => Flags.VictoryFlagsHeldBy(State, t.Team));
        var most = held.Values.Max();
        if (held.Values.Count(v => v == most) == 1)
        {
            bonus = held.Single(p => p.Value == most).Key;
            UpdateEconomy(bonus.Value, e => e with { Stockpile = e.Stockpile + new ResourceAmounts(Victory: VictoryFlagBonus) });
        }
        var first = FirstTeam ?? Setup.Team1.Team;
        Winner = VictoryPoints(first) >= VictoryPoints(Other(first)) ? first : Other(first);
        return (bonus, Winner);
    }

    /// <summary>
    /// Supply Phase step 5 and the end of the round: unplaced starting Infantry are lost, the Operations card goes to the
    /// discard pile, Pins and Retreats are removed
    /// (the retreat is taken as finished), units are reinforced and repaired (<see cref="Supply.ReinforceAndRepair"/>:
    /// <paramref name="repairs"/> as the teams chose them, or null for each Wrench on the most damaged target), units get
    /// their CP and Speed Dice back, and a spawn Slow ends once the unit has had its first round. Returns the healing done.
    /// </summary>
    public IReadOnlyList<Healing> FinishRound(IReadOnlyList<RepairOrder>? repairs = null)
    {
        foreach (var team in Setup.Teams)
            UpdateEconomy(team.Team, e => e with { FreeSpawns = 0 });
        if (Operation is { } played)
            _operationsDiscard.Add(played.Card);
        Operation = null;
        CommanderRules.NewRound(State, Setup.Teams.Select(t => t.Team));
        var retreated = State.Units.Where(u => u.Has(UnitStatus.Retreating)).Select(u => u.Id).ToHashSet();
        foreach (var unit in State.Units.ToList())
        {
            var refreshed = CommandPoints.Refresh(unit).With(UnitStatus.Pinned, false).With(UnitStatus.Retreating, false)
                .With(UnitStatus.MustLeaveBuilding, false);
            if (unit.Has(UnitStatus.Slowed) && unit.SpawnedInRound < Round)
                refreshed = refreshed.With(UnitStatus.Slowed, false);
            if (unit.Has(UnitStatus.DoubleSlowed) && unit.SpawnedInRound < Round)
                refreshed = refreshed.With(UnitStatus.DoubleSlowed, false);
            State.Put(refreshed);
        }
        var smoke = CommanderRules.SmokeRepairs(State);
        var healed = Supply.ReinforceAndRepair(State, repairs, retreated);
        Round++;
        return [.. smoke, .. healed];
    }

    public Game Clone() => new(Setup, State.Clone(), Round, new Dictionary<TeamId, Economy>(_economies), this);
}

/// <summary>What Supply Phase steps 1-3 did.</summary>
public sealed record SupplyReport(
    IReadOnlyList<(HexCoord Hex, TeamId? Owner)> Flags,
    IReadOnlyDictionary<TeamId, ResourceAmounts> Income,
    TeamId? VictoryFlagBonus,
    TeamId? Winner);
