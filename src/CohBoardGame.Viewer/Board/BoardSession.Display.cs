using CohBoardGame.Ai;
using CohBoardGame.Model;
using CohBoardGame.Model.Hexes;
using CohBoardGame.Model.Log;
using CohBoardGame.Model.Rules;
using CohBoardGame.Model.State;
using CohBoardGame.Model.Units;

namespace CohBoardGame.Viewer.Board;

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

    private (int Version, int Position) _trailsFor = (-1, -1);

    private void RefreshTrails()
    {
        if (_trailsFor == (History.Version, History.Position))
            return;
        _trailsFor = (History.Version, History.Position);
        Trails = FindTrails();
    }

    private List<Trail> FindTrails()
    {
        var trails = new List<Trail>();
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
            return trails;
        // The trail each unit last made, and the turn it was in, to join a unit's moves one after another in one turn.
        var latest = new Dictionary<UnitId, (int Trail, int Turn)>();
        var turn = first;
        for (var i = first; i < end; i++)
        {
            if (log[i].Action is BeginTurn)
                turn = i;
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
            var state = History.GameAt(i).State;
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
            if (latest.TryGetValue(unitId, out var before) && before.Turn == turn && trails[before.Trail] is var joined
                && !joined.Assault && joined.Path[^1] == from)
            {
                trails[before.Trail] = joined with { Path = [.. joined.Path, .. path.Skip(1)], Assault = assault };
                continue;
            }
            latest[unitId] = (trails.Count, turn);
            trails.Add(new Trail(unitId, unit.Team, path, assault, i >= last));
        }
        return trails;
    }
}
