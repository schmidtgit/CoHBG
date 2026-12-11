using CohBoardGame.Ai;
using CohBoardGame.Model;
using CohBoardGame.Model.Dice;
using CohBoardGame.Model.Hexes;
using CohBoardGame.Model.Log;
using CohBoardGame.Model.Rules;
using CohBoardGame.Model.State;
using CohBoardGame.Model.Units;

namespace CohBoardGame.Viewer.Board;

/// <summary>
/// Dice next to a unit in the Damage Phase, as on the table: before the roll, the attack dice placed on it and the defense
/// dice it will roll (<see cref="MoreDefense"/>: one more per HE hit); after it, <see cref="Rolled"/>: the damage it took
/// and how many of its defense dice blocked.
/// </summary>
public sealed record UnitDice(UnitId Unit, IReadOnlyList<DamageType> Attack, int Defense, bool MoreDefense, DamageRoll? Rolled);

/// <summary>What a move takes: Speed Dice first (free), then CP; and whether the turn's CP still allow it.</summary>
public readonly record struct MoveCost(int Cp, int Speed, bool Affordable)
{
    /// <summary>The label on the hex: the CP it costs, ⚡ for a free Speed Die.</summary>
    public string Label => Speed == 0 ? $"{Cp}" : Cp == 0 ? "⚡" : $"⚡+{Cp}";
}

/// <summary>
/// A move on the board: the unit, the hexes from where it started to where it stopped (a unit's moves one after another
/// in one turn are joined), whether it ended in an assault, and whether it is this turn's or earlier in the round.
/// </summary>
public sealed record Trail(UnitId Unit, TeamId Team, IReadOnlyList<HexCoord> Path, bool Assault, bool ThisTurn);

/// <summary>
/// A unit destroyed this round: as it was just before, where (its transport's hex for a passenger), whether this turn's
/// (or after it, in the Damage Phase), and when, e.g. "in the Damage Phase" or "in US's turn 2".
/// </summary>
public sealed record Loss(Unit Unit, HexCoord Hex, bool ThisTurn, string When);

/// <summary>An assault that failed this round: the hex the unit assaulted, the hex it fell back to, and when.</summary>
public sealed record FailedAssault(Unit Unit, HexCoord Target, HexCoord RetreatTo, bool ThisTurn, string When);

/// <summary>What the board draws on top of the game: move costs as the turn allows them, and the latest moves.</summary>
public sealed partial class BoardSession
{
    /// <summary>
    /// CP the unit's team may still spend in this Maneuver turn (null: no turn limit applies, e.g. on a free board or
    /// outside that team's turn, where the board shows the unit's whole range).
    /// </summary>
    public int? TurnCpLimit(Unit unit) =>
        Flow is { } flow && flow.Position is { Step: MatchStep.Maneuver, Begun: true, Team: { } team } && team == unit.Team && History.AtEnd
            ? CpLeftThisTurn
            : null;

    /// <summary>What a move of <paramref name="actions"/> hexes costs the unit now (Speed Dice are spent first, CP-3).</summary>
    public MoveCost CostOf(Unit unit, int actions)
    {
        var speed = Math.Min(actions, CommandPoints.SpeedDiceLeft(unit));
        var cp = actions - speed;
        return new MoveCost(cp, speed, TurnCpLimit(unit) is not { } limit || cp <= limit);
    }

    /// <summary>
    /// Moves (and retreats) since this round's Maneuver Phase began, up to the board's position: the turn now's, and
    /// every earlier turn's in the round.
    /// </summary>
    public IReadOnlyList<Trail> Trails { get; private set; } = [];

    /// <summary>Units destroyed in the same stretch as <see cref="Trails"/> (removed by hand, or a truck turned into a building, do not count).</summary>
    public IReadOnlyList<Loss> Losses { get; private set; } = [];

    /// <summary>Assaults that failed in the same stretch as <see cref="Trails"/>.</summary>
    public IReadOnlyList<FailedAssault> FailedAssaults { get; private set; } = [];

    /// <summary>
    /// This round's Damage Phase on each unit it hit that is still on the board (up to the board's position): the damage
    /// taken and the defense rolled. Destroyed units show as <see cref="Losses"/>.
    /// </summary>
    public IReadOnlyList<UnitDice> DamageDone { get; private set; } = [];

    private (int Version, int Position) _trailsFor = (-1, -1);

    private void RefreshTrails()
    {
        if (_trailsFor == (History.Version, History.Position))
            return;
        _trailsFor = (History.Version, History.Position);
        (Trails, Losses, FailedAssaults) = FindRound();
        DamageDone = FindDamage();
    }

    /// <summary>The round's Damage Phase replayed from its logged dice, for what it did to each unit.</summary>
    private List<UnitDice> FindDamage()
    {
        var log = History.Log;
        for (var i = History.Position - 1; i >= 0 && log[i].Round == Game.Round; i--)
        {
            if (log[i].Action is not ResolveDamage resolve)
                continue;
            DamageReport report;
            try
            {
                report = DamagePhase.Resolve(History.GameAt(i).Clone(), resolve.Attacks, new RecordedDice(resolve.Dice));
            }
            catch (InvalidOperationException)
            {
                return [];
            }
            return report.Targets
                .Where(t => !t.Destroyed && State.TryGetUnit(t.Target.Id, out var now) && now.Hex is not null)
                .GroupBy(t => t.Target.Id)
                .Select(g => new UnitDice(g.Key, [], 0, false, new DamageRoll(g.Sum(t => t.Roll.Damage), g.Sum(t => t.Roll.Blocked), g.Sum(t => t.Roll.DefenseDice), g.Sum(t => t.Roll.HeDamage))))
                .ToList();
        }
        return [];
    }

    private (List<Trail>, List<Loss>, List<FailedAssault>) FindRound()
    {
        var trails = new List<Trail>();
        var losses = new List<Loss>();
        var failed = new List<FailedAssault>();
        var log = History.Log;
        var end = History.Position;
        var round = Game.Round;
        int first = -1, last = -1;
        for (var i = end - 1; i >= 0 && log[i].Round == round; i--)
        {
            if (log[i].Action is not BeginTurn)
                continue;
            if (last < 0)
                last = i;
            first = i;
        }
        if (first < 0)
            return (trails, losses, failed);
        // The trail each unit last made, and the turn it was in, to join a unit's moves one after another in one turn.
        var latest = new Dictionary<UnitId, (int Trail, int Turn)>();
        var turn = first;
        for (var i = first; i < end; i++)
        {
            if (log[i].Action is BeginTurn)
                turn = i;
            var when = log[i].Action is ResolveDamage or ResolveAssault or RetreatUnit or EndRetreats or EndSmoke
                ? "in the Damage Phase"
                : log[turn].Action is BeginTurn { } inTurn ? $"in {TeamName(inTurn.Team)}'s turn {inTurn.Turn}" : "this round";
            var (before, after) = (History.GameAt(i).State, History.GameAt(i + 1).State);
            if (log[i].Action is not (RemoveUnit or BuildTier))
            {
                foreach (var gone in before.Units.Where(u => !after.TryGetUnit(u.Id, out _)))
                    losses.Add(new Loss(gone, before.LocationOf(gone), i >= last, when));
            }
            if (log[i].Action is ResolveAssault resolved && before.TryGetUnit(resolved.Unit, out var assaulter) && assaulter.Hex is { } assaulted
                && after.TryGetUnit(resolved.Unit, out var retreated) && retreated.Has(UnitStatus.Retreating) && retreated.Hex is { } fellBack && fellBack != assaulted)
                failed.Add(new FailedAssault(assaulter, assaulted, fellBack, i >= last, when));
            (UnitId? Id, HexCoord To) move = log[i].Action switch
            {
                MoveUnit m => (m.Unit, m.To),
                RetreatUnit r => (r.Unit, r.To),
                ResolveAssault { RetreatTo: { } back } a => (a.Unit, back),
                _ => (null, default),
            };
            if (move.Id is not { } unitId)
                continue;
            var to = move.To;
            var state = before;
            if (!state.TryGetUnit(unitId, out var unit))
                continue;
            var from = state.LocationOf(unit);
            if (from == to)
                continue;
            var path = new List<HexCoord> { from };
            var assault = false;
            if (log[i].Action is MoveUnit)
            {
                var range = Movement.RangeOf(state, unit);
                if (range.CanReach(to))
                {
                    path.AddRange(range.PathTo(to));
                    assault = range.Assaults.ContainsKey(to) && !range.Destinations.ContainsKey(to);
                }
            }
            if (path[^1] != to)
                path.Add(to);
            if (latest.TryGetValue(unitId, out var previous) && previous.Turn == turn && trails[previous.Trail] is var joined
                && !joined.Assault && joined.Path[^1] == from)
            {
                trails[previous.Trail] = joined with { Path = [.. joined.Path, .. path.Skip(1)], Assault = assault };
                continue;
            }
            latest[unitId] = (trails.Count, turn);
            trails.Add(new Trail(unitId, unit.Team, path, assault, i >= last));
        }
        return (trails, losses, failed);
    }
}
