using AngleSharp.Dom;
using Bunit;
using CohBoardGame.Model;
using CohBoardGame.Model.Content;
using CohBoardGame.Model.Hexes;
using CohBoardGame.Model.Log;
using CohBoardGame.Model.State;
using CohBoardGame.Viewer.Board;
using CohBoardGame.Viewer.Pages;
using Microsoft.AspNetCore.Components.Forms;

namespace CohBoardGame.Viewer.Tests;

/// <summary>Two people at the table: the board runs the match's phases and says whose turn it is and the CP left.</summary>
public class TableMatchTests : BunitContext
{
    public TableMatchTests() => JSInterop.Mode = JSRuntimeMode.Loose;

    private static IElement Hex(IRenderedComponent<BoardView> cut, HexCoord hex)
    {
        var (column, row) = MapLibrary.BoardPosition(hex);
        return cut.FindAll("polygon.hex").Single(p => p.QuerySelector("title")!.TextContent.StartsWith($"column {column}, row {row} "));
    }

    private static void Button<T>(IRenderedComponent<T> cut, string text) where T : Microsoft.AspNetCore.Components.IComponent =>
        cut.FindAll("button").First(b => b.TextContent.Trim() == text).Click();

    private static string Banner<T>(IRenderedComponent<T> cut) where T : Microsoft.AspNetCore.Components.IComponent =>
        cut.Find(".turn-banner").TextContent.Replace(' ', ' ');

    private static string LogText<T>(IRenderedComponent<T> cut) where T : Microsoft.AspNetCore.Components.IComponent =>
        string.Join("\n", cut.FindAll(".log .entries li").Select(l => l.TextContent));

    /// <summary>A match at the table, US going first, four turns a round.</summary>
    private static (GameHistory History, TeamId Us, TeamId Ger) NewMatch()
    {
        var setup = GameSetup.Create(Maps.All[0], Factions.Us, Factions.Wehrmacht);
        var history = new GameHistory(setup);
        history.Do(new StartMatch(setup.Team1.Team));
        return (history, setup.Team1.Team, setup.Team2.Team);
    }

    [Fact]
    public void Two_people_at_the_table_play_the_match_and_a_free_board_does_not()
    {
        var cut = Render<Home>();
        cut.FindAll(".teams > div")[1].QuerySelector("button.seg.human")!.Click();
        cut.FindAll(".settings label.check").First(l => l.TextContent.Contains("Operations Deck")).QuerySelector("input")!.Change(false);
        cut.Find("button.start").Click();

        Assert.Contains("Setup", cut.Find(".turn-banner .phase.on").TextContent);
        Assert.Contains("places starting infantry", Banner(cut));
        Assert.DoesNotContain(cut.FindAll("button"), b => b.TextContent.Trim() == "End round");
        Assert.Contains("collected in the Supply Phase", cut.Find(".economy").TextContent);

        // A saved match at the table loads as one.
        var json = cut.FindComponent<BoardView>().Instance.S.Record().ToJson();
        var loaded = Render<Home>();
        loaded.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText(json, "table.json"));
        Assert.Contains("places starting infantry", Banner(loaded));

        var free = Render<Home>();
        free.FindAll(".settings label.check").First(l => l.TextContent.Contains("Free board")).QuerySelector("input")!.Change(true);
        free.Find("button.start").Click();
        Assert.Empty(free.FindAll(".turn-banner"));
        Assert.Contains(free.FindAll("button"), b => b.TextContent.Trim() == "End round");
    }

    [Fact]
    public void Teams_take_turns_with_three_cp_each_and_a_turn_can_be_undone()
    {
        var (history, us, ger) = NewMatch();
        var session = new BoardSession(history, table: true);
        var cut = Render<BoardView>(p => p.Add(v => v.S, session));

        // Setup: the team going second places its free starting infantry first, then the other.
        Assert.Contains("Wehrmacht · places starting infantry", Banner(cut));
        foreach (var team in new[] { ger, us })
        {
            while (session.EconomyOf(team).FreeSpawns > 0)
            {
                Assert.NotEmpty(cut.FindAll("polygon.spawn-target"));
                Hex(cut, session.SpawnTargets.First()).Click();
            }
        }

        // US's turn 1: 3 CP.
        Assert.Contains("Maneuver", cut.Find(".turn-banner .phase.on").TextContent);
        Assert.Contains("US · turn 1 of 4", Banner(cut));
        Assert.Contains("3 of 3 CP left", Banner(cut));
        Assert.Equal(3, cut.FindAll(".turn-banner .pip.full").Count);

        var rifles = session.State.Units.First(u => u.Team == us);
        Hex(cut, rifles.Hex!.Value).Click();
        var (to, cost) = session.Range!.Destinations.First(d => d.Value > 0);
        Hex(cut, to).Click();
        Assert.Equal(to, session.State[rifles.Id].Hex);
        Assert.Contains($"{3 - cost} of 3 CP left", Banner(cut));

        // The Wehrmacht waits for its own turn.
        var grens = session.State.Units.First(u => u.Team == ger);
        var from = grens.Hex!.Value;
        Hex(cut, from).Click();
        Hex(cut, session.Range!.Destinations.First(d => d.Value > 0).Key).Click();
        Assert.Contains("It is US's turn", cut.Find(".message").TextContent);
        Assert.Equal(from, session.State[grens.Id].Hex);

        Button(cut, "End turn 1");
        Assert.Contains("Wehrmacht · turn 1 of 4", Banner(cut));
        Assert.Contains("3 of 3 CP left", Banner(cut));

        // Undo takes back the end of US's turn (and the Wehrmacht's turn starting), then the move.
        Button(cut, "↶ Undo");
        Assert.Contains("US · turn 1 of 4", Banner(cut));
        Assert.Contains($"{3 - cost} of 3 CP left", Banner(cut));
        Button(cut, "↶ Undo");
        Assert.Contains("3 of 3 CP left", Banner(cut));
        Assert.Equal(rifles.Hex, session.State[rifles.Id].Hex);
    }

    [Fact]
    public void In_their_purchase_pick_units_with_an_upgrade_left_are_marked()
    {
        var (history, us, ger) = NewMatch();
        history.Do(new PlaceUnit(us, "Riflemen", MapLibrary.At(0, 1)));
        history.Do(new PlaceUnit(ger, "Grenadiers", MapLibrary.At(12, 1)));
        for (var turn = 1; turn <= 4; turn++)
        {
            foreach (var team in new[] { us, ger })
            {
                history.Do(new BeginTurn(team, turn));
                history.Do(new EndTurn(team, turn));
            }
        }
        history.Do(new EndRetreats(us));
        history.Do(new EndRetreats(ger));

        var session = new BoardSession(history, table: true); // too far apart to shoot: on to the purchases
        var cut = Render<BoardView>(p => p.Add(v => v.S, session));
        Assert.Equal(Ai.MatchStep.Purchases, session.Position?.Step);
        var buyer = session.Position!.Value.Team!.Value;
        var marked = Assert.Single(cut.FindAll("g.upgrade-left"));
        Assert.Contains(buyer == us ? "unit team-1" : "unit team-2", marked.ParentElement!.ClassName);
        Assert.Contains("upgrade", marked.QuerySelector("title")!.TextContent);

        Button(cut, "Done buying"); // the other team's pick: its unit is marked instead
        Assert.Contains(buyer == us ? "unit team-2" : "unit team-1", Assert.Single(cut.FindAll("g.upgrade-left")).ParentElement!.ClassName);
    }

    [Fact]
    public void Buying_a_tap_on_a_unit_selects_it_for_its_upgrades()
    {
        var (history, us, ger) = NewMatch();
        history.Do(new PlaceUnit(us, "Riflemen", MapLibrary.At(0, 1)));
        history.Do(new PlaceUnit(ger, "Grenadiers", MapLibrary.At(12, 1)));
        for (var turn = 1; turn <= 4; turn++)
        {
            foreach (var team in new[] { us, ger })
            {
                history.Do(new BeginTurn(team, turn));
                history.Do(new EndTurn(team, turn));
            }
        }
        history.Do(new EndRetreats(us));
        history.Do(new EndRetreats(ger));

        var session = new BoardSession(history, table: true);
        var cut = Render<BoardView>(p => p.Add(v => v.S, session));
        Assert.Equal(Ai.MatchStep.Purchases, session.Position?.Step);
        var buyer = session.Position!.Value.Team!.Value;
        var unit = session.State.Units.Single(u => u.Team == buyer);

        // With the buy panel open, the unit is tapped: no unit is bought onto its hex, it is selected instead.
        Button(cut, "Buy unit");
        Assert.Equal(Tool.Add, session.Tool);
        var units = session.State.Units.Count;
        Hex(cut, unit.Hex!.Value).Click();
        Assert.Equal(units, session.State.Units.Count);
        Assert.Equal(Tool.Select, session.Tool);
        Assert.Equal(unit.Id, session.Selected?.Id);
        Assert.NotEmpty(cut.FindAll(".upgrades button"));
    }

    [Fact]
    public void In_the_final_retreats_tapping_infantry_starts_its_retreat()
    {
        var (history, us, ger) = NewMatch();
        history.Do(new PlaceUnit(us, "Riflemen", MapLibrary.At(5, 3)));
        history.Do(new PlaceUnit(ger, "Grenadiers", MapLibrary.At(8, 3)));
        for (var turn = 1; turn <= 4; turn++)
        {
            foreach (var team in new[] { us, ger })
            {
                history.Do(new BeginTurn(team, turn));
                history.Do(new EndTurn(team, turn));
            }
        }

        var session = new BoardSession(history, table: true);
        var cut = Render<BoardView>(p => p.Add(v => v.S, session));
        Assert.Equal(Ai.MatchStep.FinalRetreats, session.Position?.Step);
        var retreating = session.Position!.Value.Team!.Value;
        var unit = session.State.Units.Single(u => u.Team == retreating);

        // One tap on the unit: no Retreat… to press, the hexes it may retreat to are up.
        Hex(cut, unit.Hex!.Value).Click();
        var pick = Assert.IsType<BoardSession.PendingPick>(session.Unloading);
        Assert.Equal(unit.Id, pick.Unit.Id);
        var to = pick.Hexes.First();
        Hex(cut, to).Click();
        Assert.Equal(to, session.State[unit.Id].Hex);
        Assert.Contains(history.Log, l => l.Action is RetreatUnit r && r.Unit == unit.Id);

        // Retreated, it is only selected when tapped again.
        Hex(cut, to).Click();
        Assert.Null(session.Unloading);
        Assert.Equal(unit.Id, session.Selected?.Id);
    }

    [Fact]
    public void The_supply_phase_captures_flags_collects_income_and_scores_step_by_step()
    {
        var (history, us, ger) = NewMatch();
        var flag = history.Game.State.Map.ControlPoints.First(t => history.Game.State.FlagAt(t.Coord) is null).Coord;
        history.Do(new PlaceUnit(us, "Riflemen", flag));
        for (var turn = 1; turn <= 4; turn++)
        {
            foreach (var team in new[] { us, ger })
            {
                history.Do(new BeginTurn(team, turn));
                history.Do(new EndTurn(team, turn));
            }
        }
        history.Do(new EndRetreats(us));
        history.Do(new EndRetreats(ger));

        var session = new BoardSession(history, table: true);
        var cut = Render<BoardView>(p => p.Add(v => v.S, session));

        // Nobody had anything to shoot at, so the Damage Phase rolled by itself.
        Assert.Contains("No unit had anything to shoot at", cut.Find(".message").TextContent);
        Assert.Single(history.Log, l => l.Action is ResolveDamage);

        // The Supply Phase ran by itself, one logged step at a time; purchases wait for the people.
        Assert.Contains("Supply", cut.Find(".turn-banner .phase.on").TextContent);
        Assert.Equal(us, history.Game.State.FlagAt(flag));
        var log = LogText(cut);
        Assert.Contains($"Supply: US Riflemen (U1) captures {Model.Log.LogText.Hex(flag)}", log);
        Assert.Contains("Supply: US collects", log);
        Assert.Contains("Supply: Wehrmacht collects", log);
        Assert.Contains("Supply: VP US", log);
        Assert.Contains("buys, one pick at a time", Banner(cut));
        Assert.Empty(cut.FindAll(".supply-report")); // the log has it; the header says whose pick it is

        Button(cut, "Done buying");
        Assert.Contains("is done buying", cut.Find(".hud-center").GetAttribute("title")); // the other team buys on alone
        Button(cut, "Done buying");

        Assert.Contains("Round 2", Banner(cut));
        Assert.Contains("turn 1 of 4", Banner(cut));
        Assert.Contains("Round 1 ends", LogText(cut));
    }
}
