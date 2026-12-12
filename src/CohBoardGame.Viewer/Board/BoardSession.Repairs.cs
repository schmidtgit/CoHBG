using CohBoardGame.Ai;
using CohBoardGame.Model;
using CohBoardGame.Model.Rules;
using CohBoardGame.Model.State;
using CohBoardGame.Model.Units;

namespace CohBoardGame.Viewer.Board;

/// <summary>
/// The person's repairs at the end of the Supply Phase (SUP-12, <see cref="MatchStep.Repairs"/>): each Wrench repairs
/// one adjacent allied vehicle or emplacement by 1, and two Wrenches may go to two units or both to one. The step comes
/// only when that is a choice; it starts filled in with the AI's pick, and Next ends the round with it.
/// </summary>
public sealed partial class BoardSession
{
    /// <summary>The person's repairs: for each mechanic, the target of each of its Wrenches (null: not used).</summary>
    private readonly Dictionary<UnitId, UnitId?[]> _repairs = [];

    /// <summary>
    /// Whether people choose their repairs now (and the board shows the latest position). Over the internet, when this
    /// browser's team has a choice to make and has not locked it in.
    /// </summary>
    public bool RepairStep => History.AtEnd && IsHumanStep(MatchStep.Repairs)
        && (Online is not { } seat || Supply.HasRepairChoice(State, seat.Team) && !Committed);

    /// <summary>The person's units with Wrenches and something to repair, with what each can repair.</summary>
    public IReadOnlyList<(Unit Mechanic, IReadOnlyList<Unit> Targets)> RepairChoices() =>
        !RepairStep ? []
        : [.. Humans.SelectMany(team => Supply.Mechanics(State, team))
            .Select(m => (Mechanic: m, Targets: Supply.RepairTargets(State, m)))
            .Where(c => c.Targets.Count > 0)
            .OrderBy(c => c.Mechanic.Team.Value).ThenBy(c => c.Mechanic.Id.Value)];

    /// <summary>The target of each of the mechanic's Wrenches (null: not used).</summary>
    public IReadOnlyList<UnitId?> RepairsOf(Unit mechanic) => Wrenches(mechanic);

    private UnitId?[] Wrenches(Unit mechanic)
    {
        if (!_repairs.TryGetValue(mechanic.Id, out var wrenches) || wrenches.Length != mechanic.Stats.Wrenches)
            _repairs[mechanic.Id] = wrenches = new UnitId?[mechanic.Stats.Wrenches];
        return wrenches;
    }

    /// <summary>The health each unit gains from the person's repairs as they stand.</summary>
    public IReadOnlyDictionary<UnitId, int> PlannedRepairs() =>
        RepairOrders().GroupBy(r => r.Target).ToDictionary(g => g.Key, g => g.Count());

    /// <summary>The person's repairs as orders, one per Wrench used, for mechanics that can still make them.</summary>
    public IReadOnlyList<RepairOrder> RepairOrders() =>
        [.. RepairChoices().SelectMany(c => Wrenches(c.Mechanic).OfType<UnitId>().Select(t => new RepairOrder(c.Mechanic.Id, t)))];

    /// <summary>
    /// Whether one Wrench of the mechanic may go to the target: one it can repair, with health still missing once the
    /// person's other Wrenches have done their part.
    /// </summary>
    public bool CanRepairWith(Unit mechanic, int wrench, Unit target)
    {
        if (!Supply.RepairTargets(State, mechanic).Any(t => t.Id == target.Id))
            return false;
        var others = RepairOrders().Count(r => r.Target == target.Id) - (Wrenches(mechanic)[wrench] == target.Id ? 1 : 0);
        return target.Stats.MaxHealth - target.Health - others > 0;
    }

    /// <summary>Sets where one of the mechanic's Wrenches goes (null: not used).</summary>
    public void SetRepair(UnitId mechanic, int wrench, UnitId? target)
    {
        if (!RepairStep || !State.TryGetUnit(mechanic, out var unit) || wrench < 0 || wrench >= unit.Stats.Wrenches)
            return;
        if (target is { } id && (!State.TryGetUnit(id, out var repaired) || !CanRepairWith(unit, wrench, repaired)))
        {
            Message = $"The {unit.Profile.Name} cannot repair that: only an adjacent vehicle or emplacement with health missing.";
            Refresh();
            return;
        }
        Wrenches(unit)[wrench] = target;
        Message = null;
        Refresh();
    }

    /// <summary>Fills in the repairs the AI would make, with the standard weights (<see cref="RepairPlanner"/>).</summary>
    public void SuggestRepairs()
    {
        if (!RepairStep)
            return;
        FillRepairs();
        Message = "Repairs filled in where they matter most: change any Wrench in the list, then Next ends the round.";
        Refresh();
    }

    /// <summary>The AI's repairs for the person's teams, as the step's starting point.</summary>
    private void FillRepairs()
    {
        _repairs.Clear();
        var weights = AiWeights.Default.ForGame(Game);
        foreach (var team in Humans)
        {
            var threat = ThreatMap.Against(State, team, enemyTurnsLeft: 4, moversPerTurn: weights.ThreatMovers);
            foreach (var order in RepairPlanner.Plan(State, team, weights, threat))
            {
                var wrenches = Wrenches(State[order.Mechanic]);
                var free = Array.IndexOf(wrenches, null);
                if (free >= 0)
                    wrenches[free] = order.Target;
            }
        }
    }

    /// <summary>The person is done with their repairs: the computer makes its own, and the round ends.</summary>
    public void FinishRepairs()
    {
        if (Flow is not { } flow || !RepairStep)
            return;
        if (IsOnline)
        {
            Try(() => Commit(null, RepairOrders()));
            return;
        }
        PersonActed();
        Try(() =>
        {
            flow.CloseRepairs(RepairOrders());
            _repairs.Clear();
            Message = History.Log[^1].Text;
            RunMatchSteps();
        });
    }
}
