using Bunit;
using CohBoardGame.Model;
using CohBoardGame.Model.Content;
using CohBoardGame.Model.Hexes;
using CohBoardGame.Model.Log;
using CohBoardGame.Model.Map;
using CohBoardGame.Model.Rules;
using CohBoardGame.Model.State;
using CohBoardGame.Model.Units;
using CohBoardGame.Viewer.Board;

namespace CohBoardGame.Viewer.Tests;

/// <summary>Moving a heavy vehicle on the board: picking the facing it ends with (MOV-5: it may turn after its step).</summary>
public class HeavyFacingTests : BunitContext
{
    public HeavyFacingTests() => JSInterop.Mode = JSRuntimeMode.Loose;

    /// <summary>A free board with a Sherman (or <paramref name="tank"/>, Wehrmacht) facing East, two open hexes ahead of it.</summary>
    private (GameHistory History, BoardSession Session, IRenderedComponent<BoardView> Cut, UnitId Tank, HexCoord At) Board(UnitProfile? tank = null)
    {
        var setup = GameSetup.Create(Maps.All[0], Factions.Us, Factions.Wehrmacht);
        var history = new GameHistory(setup);
        var open = history.Game.State.Map.Tiles
            .Where(t => t.Terrain == Terrain.Open && t.Structure == StructureKind.None && t.ControlPoint is null && !t.PermanentTankTrap && t.SpawnArea is null)
            .Select(t => t.Coord).ToHashSet();
        var at = open.OrderBy(h => h.R).ThenBy(h => h.Q)
            .First(h => open.Contains(h.Neighbor(HexDirection.East)) && open.Contains(h.Neighbor(HexDirection.East).Neighbor(HexDirection.East)));
        var placed = tank is null
            ? history.Do(new PlaceUnit(setup.Team1.Team, UsForces.Sherman.Name, at, HexDirection.East)).Unit!.Value
            : history.Do(new PlaceUnit(setup.Team2.Team, tank.Name, at, HexDirection.East)).Unit!.Value;
        var session = new BoardSession(history);
        var cut = Render<BoardView>(p => p.Add(v => v.S, session));
        return (history, session, cut, placed, at);
    }

    private static void Click(BoardSession session, IRenderedComponent<BoardView> cut, HexCoord hex)
    {
        session.Click(hex);
        cut.Render();
    }

    [Fact]
    public void A_heavy_vehicle_picks_the_facing_it_ends_with()
    {
        var (history, session, cut, tank, at) = Board();
        var ahead = at.Neighbor(HexDirection.East);

        Click(session, cut, at);    // selects the Sherman
        Click(session, cut, ahead); // shows the facings it can end with there
        // Straight on or one tick either way, for the same CP: not any direction.
        Assert.Equal(["Face East (1 CP)", "Face NorthEast (1 CP)", "Face SouthEast (1 CP)"],
            cut.FindAll("g.facing-pick title").Select(t => t.TextContent).Order());
        Assert.Contains("Tap an arrow", session.Message);
        Assert.Equal(at, session.State[tank].Hex); // nothing has moved yet

        // Forward and then a tick left, for 1 CP.
        cut.FindAll("g.facing-pick").Single(a => a.QuerySelector("title")!.TextContent == "Face NorthEast (1 CP)").Click();
        var moved = session.State[tank];
        Assert.Equal((ahead, HexDirection.NorthEast, 1), (moved.Hex!.Value, moved.Facing!.Value, moved.CpSpent));
        Assert.Equal(new MoveUnit(tank, ahead, HexDirection.NorthEast), history.Log[^1].Action);
        Assert.Empty(cut.FindAll("g.facing-pick"));
    }

    [Fact]
    public void Tapping_the_hex_again_takes_the_cheapest_way_as_before()
    {
        var (history, session, cut, tank, at) = Board();
        var ahead = at.Neighbor(HexDirection.East);

        Click(session, cut, at);
        Click(session, cut, ahead);
        Click(session, cut, ahead);

        var moved = session.State[tank];
        Assert.Equal((ahead, HexDirection.East, 1), (moved.Hex!.Value, moved.Facing!.Value, moved.CpSpent));
        Assert.Equal(new MoveUnit(tank, ahead), history.Log[^1].Action);
    }

    [Fact]
    public void A_heavy_vehicle_s_fixed_guns_show_their_arc_and_the_turret_its_all_round_fire()
    {
        var (_, session, cut, tank, at) = Board(Wehrmacht.PanzerIV); // turret AP AP, fixed AI
        HashSet<HexCoord> Arc(HexCoord from, HexDirection facing) => from.Within(Wehrmacht.PanzerIV.BaseStats.Range).Where(h => h != from && FiringArc.Contains(from, facing, h)).ToHashSet();
        int Hatched() => cut.FindAll("polygon.fixed-arc").Count;

        Click(session, cut, at);
        Assert.Contains("turret 2× AP (all round) · fixed AI (front arc only)", cut.Find(".card .team-text-2").ParentElement!.TextContent);
        Assert.Equal(Arc(at, HexDirection.East).Where(session.State.Map.Contains).ToHashSet(), session.FixedArc.ToHashSet());
        Assert.Equal(session.FixedArc.Count, Hatched());

        // Picking where it goes: the arc it would have there, and as each arrow would leave it.
        var ahead = at.Neighbor(HexDirection.East);
        Click(session, cut, ahead);
        Assert.Contains(ahead.Neighbor(HexDirection.East), session.FixedArc);
        cut.FindAll("g.facing-pick").Single(a => a.QuerySelector("title")!.TextContent.StartsWith("Face SouthEast")).MouseOver();
        Assert.Contains(ahead.Neighbor(HexDirection.SouthEast), session.FixedArc);
        Assert.DoesNotContain(ahead.Neighbor(HexDirection.NorthEast), session.FixedArc);
    }
}
