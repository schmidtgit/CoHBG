using AngleSharp.Dom;
using Bunit;
using CohBoardGame.Model;
using CohBoardGame.Model.Content;
using CohBoardGame.Model.Hexes;
using CohBoardGame.Model.Log;
using CohBoardGame.Model.Rules;
using CohBoardGame.Model.State;
using CohBoardGame.Model.Units;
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
        // Each player starts with a hand dealt to pick a commander from; the header shows its Tier and, until a pick, no
        // commander. Dealing is not a move to undo.
        Assert.Equal(2, cut.FindAll(".commanders .hand-line").Count);
        Assert.Equal(2, cut.FindAll(".hud-team .hud-commander.none").Count);
        Assert.All(cut.FindAll(".hud-team .hud-tier"), t => Assert.Equal("Tier 1", t.TextContent));
        Assert.DoesNotContain(cut.FindAll("button"), b => b.TextContent.Contains("Undo"));
        Assert.Empty(cut.FindAll(".card.stockpiles")); // stockpiles are adjusted by hand only with Sandbox tools

        // A saved match at the table loads as one.
        var json = cut.FindComponent<BoardView>().Instance.S.Record().ToJson();
        var loaded = Render<Home>();
        loaded.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText(json, "table.json"));
        Assert.Contains("places starting infantry", Banner(loaded));

        var free = Render<Home>();
        free.FindAll(".settings label.check").First(l => l.TextContent.Contains("Sandbox")).QuerySelector("input")!.Change(true);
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
        Assert.Equal("$", marked.QuerySelector("text")!.TextContent);

        Button(cut, "Done buying"); // the other team's pick: its unit is marked instead
        Assert.Contains(buyer == us ? "unit team-2" : "unit team-1", Assert.Single(cut.FindAll("g.upgrade-left")).ParentElement!.ClassName);
    }

    [Fact]
    public void The_purchases_open_the_buy_panel_and_a_bought_unit_is_not_selected()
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
        var buyer = session.Position!.Value.Team!.Value;
        Assert.Equal(Tool.Add, session.Tool); // the buy panel is open
        Assert.NotEmpty(cut.FindAll(".picker"));

        // The first team is done: the other's first pick opens the panel for it, and its purchases leave nothing selected.
        Button(cut, "Done buying");
        var other = session.Game.Other(buyer);
        Assert.Equal(other, session.AddTeam);
        Assert.Equal(Tool.Add, session.Tool);
        session.PlaceProfile = session.Setup[other].Faction.Units[0];
        session.Refresh();
        var units = session.State.Units.Count;
        Hex(cut, session.SpawnTargets.First(h => !session.State.Units.Any(u => u.Hex == h))).Click();
        Assert.Equal(units + 1, session.State.Units.Count);
        Assert.Null(session.Selected);
        Assert.Null(session.Range);
        Assert.Empty(cut.FindAll("polygon.move"));
        Assert.Equal(Tool.Add, session.Tool); // still buying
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
    public void In_a_match_a_team_spends_only_what_it_has_unless_sandbox_tools_are_ticked()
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
        var buyer = session.Position!.Value.Team!.Value;
        var e = session.EconomyOf(buyer);
        session.AdjustStockpile(buyer, Model.Map.ResourceType.Munitions, -e.Stockpile.Munitions);
        session.AdjustExperience(buyer, -e.Experience);
        session.AdjustStockpile(buyer, Model.Map.ResourceType.Manpower, -e.Stockpile.Manpower);
        var unit = session.State.Units.Single(u => u.Team == buyer);

        // Upgrades the team cannot pay for are greyed out, and so are units in the buy panel.
        Hex(cut, unit.Hex!.Value).Click();
        Assert.All(cut.FindAll(".upgrades button"), b => Assert.True(b.HasAttribute("disabled")));
        Assert.Contains("Not enough", cut.Find(".upgrades button").GetAttribute("title"));
        var logged = history.Log.Count;
        session.Purchase(0, 0);
        Assert.Equal(logged, history.Log.Count);
        Button(cut, "Buy unit");
        Assert.All(cut.FindAll("button.unit-choice.short"), b => Assert.True(b.HasAttribute("disabled")));
        Assert.NotEmpty(cut.FindAll("button.unit-choice.short"));

        // Sandbox tools let the stockpile go negative.
        cut.FindAll("label.check").First(l => l.TextContent.Contains("Sandbox tools")).QuerySelector("input")!.Change(true);
        Assert.All(cut.FindAll("button.unit-choice.short"), b => Assert.False(b.HasAttribute("disabled")));
        Hex(cut, unit.Hex!.Value).Click();
        Assert.Equal(unit.Id, session.Selected?.Id);
        session.Purchase(0, 0);
        Assert.Equal(logged + 1, history.Log.Count);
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
    public void In_the_final_retreats_assaulting_infantry_cannot_retreat()
    {
        var (history, us, ger) = NewMatch();
        var from = MapLibrary.At(5, 3);
        var target = from.Neighbor(HexDirections.All.First(d => Movement.CanStep(history.Game.State, UnitType.Infantry, from, d)));
        history.Do(new PlaceUnit(us, "Riflemen", from));
        history.Do(new PlaceUnit(ger, "Grenadiers", target));
        var rifles = history.Game.State.Units.Single(u => u.Team == us);
        for (var turn = 1; turn <= 4; turn++)
        {
            foreach (var team in new[] { us, ger })
            {
                history.Do(new BeginTurn(team, turn));
                if (turn == 1 && team == us)
                    history.Do(new MoveUnit(rifles.Id, target));
                history.Do(new EndTurn(team, turn));
            }
        }
        Assert.True(history.Game.State[rifles.Id].Has(UnitStatus.Assaulting));
        if (new BoardSession(history, table: true).Position?.Team == ger)
            history.Do(new EndRetreats(ger));

        var session = new BoardSession(history, table: true);
        var cut = Render<BoardView>(p => p.Add(v => v.S, session));
        Assert.Equal((Ai.MatchStep.FinalRetreats, us), (session.Position?.Step, session.Position?.Team));

        // A tap selects it, with no hexes to retreat to and no Retreat… button.
        for (var tap = 0; tap < 3 && session.Selected?.Id != rifles.Id; tap++)
            Hex(cut, target).Click();
        Assert.Equal(rifles.Id, session.Selected?.Id);
        Assert.Null(session.Unloading);
        Assert.DoesNotContain(cut.FindAll("button"), b => b.TextContent.Trim() == "Retreat…");
    }

    [Fact]
    public void At_the_beginning_of_the_damage_phase_a_team_smokes_its_vehicles_then_is_done()
    {
        var (history, us, ger) = NewMatch();
        history.Do(new PlaceUnit(us, "Willys Jeep", MapLibrary.At(3, 5)));
        history.Do(new PlaceUnit(us, "Willys Jeep", MapLibrary.At(3, 7)));
        history.Do(new PlaceUnit(ger, "Grenadiers", MapLibrary.At(12, 5)));
        history.Do(new ChooseCommander(us, UsCommanders.Armor.Name));
        history.Do(new AdjustExperience(us, UsCommanders.Armor.Tier(1).Cost + UsCommanders.Armor.Tier(2).Cost));
        history.Do(new UnlockCommanderTier(us, 1));
        history.Do(new UnlockCommanderTier(us, 2));
        history.Do(new AdjustStockpile(us, Model.Map.ResourceType.Munitions, 10));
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
        Assert.Equal((Ai.MatchStep.Smoke, us), (session.Position?.Step, session.Position?.Team));
        Assert.Equal(2, cut.FindAll(".smoke-left").Count); // both jeeps may smoke

        Hex(cut, MapLibrary.At(3, 5)).Click();
        cut.FindAll("button").First(b => b.TextContent.Trim().StartsWith("Smoke (")).Click();
        Assert.True(session.State.IsSmoked(MapLibrary.At(3, 5)));
        Assert.Single(cut.FindAll("g.smoke"));
        Assert.Single(cut.FindAll(".smoke-left"));

        // Done: on to the Damage Phase (with nothing in reach it rolls by itself); the smoke stays until the round ends.
        Button(cut, "Done with smoke");
        Assert.Contains(history.Log, l => l.Action is EndSmoke end && end.Team == us);
        Assert.NotEqual(Ai.MatchStep.Smoke, session.Position?.Step);
        Assert.True(session.State.IsSmoked(MapLibrary.At(3, 5)));
        Assert.False(session.State.IsSmoked(MapLibrary.At(3, 7)));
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
