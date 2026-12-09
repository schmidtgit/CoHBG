using AngleSharp.Dom;
using Bunit;
using CohBoardGame.Model;
using CohBoardGame.Model.Content;
using CohBoardGame.Model.Log;
using CohBoardGame.Model.State;
using CohBoardGame.Viewer.Board;
using CohBoardGame.Viewer.Pages;
using Microsoft.AspNetCore.Components.Forms;

namespace CohBoardGame.Viewer.Tests;

/// <summary>A person against the computer: the match runs the rulebook's round and the person plays their steps.</summary>
public class VersusComputerTests : BunitContext
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);

    public VersusComputerTests() => JSInterop.Mode = JSRuntimeMode.Loose;

    private static IElement Hex<T>(IRenderedComponent<T> cut, int column, int row) where T : Microsoft.AspNetCore.Components.IComponent =>
        cut.FindAll("polygon.hex").Single(p => p.QuerySelector("title")!.TextContent.StartsWith($"column {column}, row {row} "));

    /// <summary>Finds and clicks in one go on the renderer's thread: the computer's moves re-render the page in between.</summary>
    private static void Tap<T>(IRenderedComponent<T> cut, Func<IElement> find) where T : Microsoft.AspNetCore.Components.IComponent =>
        cut.InvokeAsync(() => find().Click()).GetAwaiter().GetResult();

    private static void TapHex<T>(IRenderedComponent<T> cut, int column, int row) where T : Microsoft.AspNetCore.Components.IComponent =>
        Tap(cut, () => Hex(cut, column, row));

    private static void Button<T>(IRenderedComponent<T> cut, string text) where T : Microsoft.AspNetCore.Components.IComponent =>
        Tap(cut, () => cut.FindAll("button").First(b => b.TextContent.Trim() == text));

    private static string Step<T>(IRenderedComponent<T> cut) where T : Microsoft.AspNetCore.Components.IComponent =>
        cut.FindAll(".match-card .step").FirstOrDefault()?.TextContent ?? "";

    private IRenderedComponent<Home> StartAgainstComputer()
    {
        var cut = Render<Home>();
        Button(cut, "Me against the computer");
        cut.Find("button.start").Click();
        Button(cut, "Fast");
        return cut;
    }

    [Fact]
    public void The_computer_plays_every_faction_including_okw_and_dak()
    {
        var cut = Render<Home>();
        cut.FindAll(".teams > div")[1].QuerySelectorAll("button.choice").First(b => b.TextContent == "OKW").Click();
        Button(cut, "Watch the computer play itself");
        cut.FindAll(".teams > div")[0].QuerySelectorAll("button.choice").First(b => b.TextContent == "DAK").Click();

        foreach (var team in cut.FindAll(".teams > div"))
            Assert.All(team.QuerySelectorAll("button.choice"), b => Assert.False(b.HasAttribute("disabled"), $"{b.TextContent} is disabled"));
        Assert.Contains("on", cut.FindAll(".teams > div")[0].QuerySelectorAll("button.choice").First(b => b.TextContent == "DAK").ClassName);
        Assert.Contains("on", cut.FindAll(".teams > div")[1].QuerySelectorAll("button.choice").First(b => b.TextContent == "OKW").ClassName);
    }

    [Fact]
    public void A_person_plays_a_whole_round_against_the_computer()
    {
        var cut = StartAgainstComputer();
        Assert.Contains("Wehrmacht (computer)", cut.Find(".economy").TextContent);
        Assert.Empty(cut.FindAll("button.end-round")); // the match ends rounds itself

        // Setup: three free Riflemen in the Spawn Area (the team going second places first).
        cut.WaitForAssertion(() => Assert.Contains("Place your free starting infantry", Step(cut)), Patience);
        TapHex(cut, 0, 1);
        TapHex(cut, 0, 3);
        TapHex(cut, 0, 5);

        // The Operation: the team going first draws a card and picks the number of turns. When the computer picks, the
        // person only learns short (2–4) or long (3–5).
        cut.WaitForAssertion(() => Assert.True(Step(cut).Contains("You drew an Operations card") || Step(cut).Contains("Your turn 1 of")), Patience);
        if (Step(cut).Contains("You drew an Operations card"))
            Tap(cut, () => cut.FindAll("button.primary").First(b => b.TextContent.StartsWith("Top: ", StringComparison.Ordinal)));
        else
            Assert.Matches("picked the (short|long) Operation", cut.Find(".match-card").TextContent);

        // Turn 1: 3 CP across the team.
        cut.WaitForAssertion(() => Assert.Matches("Your turn 1 of [2-5](–[3-5])?: 3 of 3 CP left", Step(cut)), Patience);
        TapHex(cut, 0, 3);
        TapHex(cut, 2, 3);
        Assert.Contains("1 of 3 CP left", Step(cut));
        TapHex(cut, 0, 5);
        TapHex(cut, 2, 6);
        Assert.Contains("only 1 of this turn's 3 are left", cut.Find(".message").TextContent);

        // The rest of the round: end turns, retreats, the Damage Phase and purchases.
        Button(cut, "End turn 1");
        var buttons = new[] { "End turn 2", "End turn 3", "End turn 4", "End turn 5", "Done retreating", "Continue", "Roll the dice", "Done buying" };
        var deadline = DateTime.UtcNow + Patience;
        while (!cut.Find("h1").TextContent.Contains("Round 2"))
        {
            Assert.True(DateTime.UtcNow < deadline, $"Stuck at: {Step(cut)}");
            cut.InvokeAsync(() => cut.FindAll("button.primary").FirstOrDefault(b => buttons.Contains(b.TextContent.Trim()))?.Click()).GetAwaiter().GetResult();
            Thread.Sleep(20);
        }

        var log = string.Join("\n", cut.FindAll(".log .entries li").Select(l => l.TextContent));
        Assert.Contains("draws an Operations card", log);
        Assert.Contains("That was the last turn: the Operations card shows", log);
        Assert.Contains("Damage phase", log);
        Assert.Contains("Supply:", log);
        Assert.Contains("Round 1 ends", log);
        Assert.DoesNotContain("refused computer move", cut.Markup);
    }

    [Fact]
    public void The_person_picks_damage_targets_and_rolls_after_the_computer_commits()
    {
        var setup = GameSetup.Create(Maps.All[0], Factions.Us, Factions.Wehrmacht);
        var history = new GameHistory(setup);
        var us = setup.Team1.Team;
        var ger = setup.Team2.Team;
        history.Do(new StartMatch(us));
        history.Do(new PlaceUnit(us, "Riflemen", MapLibrary.At(2, 3)));
        history.Do(new PlaceUnit(ger, "Grenadiers", MapLibrary.At(3, 3)));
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

        var session = new BoardSession(history, aiTeams: [ger]);
        var cut = Render<BoardView>(p => p.Add(v => v.S, session));

        Assert.Contains("Damage Phase, step 2", Step(cut));
        Assert.Contains("Riflemen (2,3)", cut.Find(".card.damage").TextContent);
        Button(cut, "Suggest targets");
        Assert.Contains("→ Grenadiers at (3,3)", cut.Find(".card.damage").TextContent);
        Assert.Single(cut.FindAll("line.shot.planned"));
        Assert.Contains("to destroy", cut.Find(".card.damage .forecast").TextContent);

        // Clearing and re-aiming by tapping the unit, then its target.
        cut.Find(".card.damage button.clear").Click();
        Assert.Empty(cut.FindAll("line.shot.planned"));
        TapHex(cut, 2, 3);
        Assert.NotEmpty(cut.FindAll("polygon.aim-target"));
        TapHex(cut, 3, 3);
        Assert.Contains("→ Grenadiers at (3,3)", cut.Find(".card.damage").TextContent);

        Button(cut, "Roll the dice");
        Assert.Empty(cut.FindAll(".card.damage"));
        var damage = history.Log.Single(l => l.Action is ResolveDamage);
        Assert.Contains("Wehrmacht Grenadiers at (3,3)", damage.Text); // the person's shot
        Assert.Contains("US Riflemen at (2,3)", damage.Text);          // the computer's, committed before the roll
    }

    [Fact]
    public void The_person_targets_the_enemy_assaulting_their_unit()
    {
        var setup = GameSetup.Create(Maps.All[0], Factions.Us, Factions.Wehrmacht);
        var history = new GameHistory(setup);
        var us = setup.Team1.Team;
        var ger = setup.Team2.Team;
        history.Do(new StartMatch(us));
        history.Do(new PlaceUnit(us, "Riflemen", MapLibrary.At(2, 3)));
        history.Do(new PlaceUnit(ger, "Grenadiers", MapLibrary.At(3, 3)));
        var grenadiers = history.Game.State.Units.Single(u => u.Team == ger).Id;
        for (var turn = 1; turn <= 4; turn++)
        {
            foreach (var team in new[] { us, ger })
            {
                history.Do(new BeginTurn(team, turn));
                if (team == ger && turn == 1)
                    history.Do(new MoveUnit(grenadiers, MapLibrary.At(2, 3))); // the Grenadiers assault the Riflemen
                history.Do(new EndTurn(team, turn));
            }
        }
        history.Do(new EndRetreats(us));
        history.Do(new EndRetreats(ger));
        Assert.Equal(grenadiers, history.Game.State.AssaulterAt(MapLibrary.At(2, 3))?.Id);

        var session = new BoardSession(history, aiTeams: [ger]);
        var cut = Render<BoardView>(p => p.Add(v => v.S, session));
        Assert.Contains("Damage Phase, step 2", Step(cut));

        // Tapping the Riflemen's hex aims them; tapping it again targets the Grenadiers assaulting them there.
        TapHex(cut, 2, 3);
        TapHex(cut, 2, 3);
        Assert.Contains("→ Grenadiers at (2,3)", cut.Find(".card.damage").TextContent);
        Button(cut, "Roll the dice");
        Assert.Contains("Wehrmacht Grenadiers at (2,3)", history.Log.Single(l => l.Action is ResolveDamage).Text);
    }

    [Fact]
    public void Tapping_the_aimed_unit_s_own_hex_never_shoots_its_own_defenses()
    {
        var setup = GameSetup.Create(Maps.All[0], Factions.Us, Factions.Wehrmacht);
        var history = new GameHistory(setup);
        var us = setup.Team1.Team;
        var ger = setup.Team2.Team;
        history.Do(new StartMatch(us));
        history.Do(new PlaceUnit(us, "Riflemen", MapLibrary.At(2, 3)));
        history.Do(new PlaceUnit(ger, "Grenadiers", MapLibrary.At(3, 3)));
        history.Do(new SetSandbags(MapLibrary.At(2, 3), Model.Hexes.HexDirection.East));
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

        var session = new BoardSession(history, aiTeams: [ger]);
        var cut = Render<BoardView>(p => p.Add(v => v.S, session));
        TapHex(cut, 2, 3);
        TapHex(cut, 2, 3);
        Assert.Empty(session.Plan);
        TapHex(cut, 3, 3);
        Assert.Contains("→ Grenadiers at (3,3)", cut.Find(".card.damage").TextContent);
    }

    [Fact]
    public void Watching_the_computer_only_sandbox_tools_change_the_board()
    {
        var cut = Render<Home>();
        Button(cut, "Watch the computer play itself");
        cut.Find("button.start").Click();
        Button(cut, "Pause");
        var session = cut.FindComponent<BoardView>().Instance.S;
        var deadline = DateTime.UtcNow + Patience;
        while (session.State.Units.Count == 0)
        {
            Assert.True(DateTime.UtcNow < deadline, "The computer placed no unit.");
            Button(cut, "Next ▶");
        }

        var unit = session.State.Units.First(u => u.Hex is not null);
        var (column, row) = MapLibrary.BoardPosition(unit.Hex!.Value);
        TapHex(cut, column, row);
        var to = MapLibrary.BoardPosition(session.Range!.Destinations.First(d => d.Value > 0).Key);
        TapHex(cut, to.Column, to.Row);

        Assert.Contains("The computer plays both sides", cut.Find(".message").TextContent);
        Assert.Equal(unit.Hex, session.State[unit.Id].Hex);
    }

    [Fact]
    public void A_saved_game_against_the_computer_loads_with_the_computer()
    {
        var cut = StartAgainstComputer();
        cut.WaitForAssertion(() => Assert.Contains("Place your free starting infantry", Step(cut)), Patience);
        var json = cut.FindComponent<BoardView>().Instance.S.Record().ToJson();
        Assert.Contains("\"aiTeams\"", json);

        var loaded = Render<Home>();
        loaded.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText(json, "vs-computer.json"));

        Assert.Contains("Wehrmacht (computer)", loaded.Find(".economy").TextContent);
        loaded.WaitForAssertion(() => Assert.Contains("Place your free starting infantry", Step(loaded)), Patience);
    }
}
