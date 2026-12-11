using Bunit;
using CohBoardGame.Model.Content;
using CohBoardGame.Model.Log;
using CohBoardGame.Viewer.Board;
using CohBoardGame.Viewer.Pages;

namespace CohBoardGame.Viewer.Tests;

/// <summary>The start page: the map drawn from its data, the teams with who plays them, the settings, Play and Load.</summary>
public class SetupScreenTests : BunitContext
{
    public SetupScreenTests() => JSInterop.Mode = JSRuntimeMode.Loose;

    private static void Check(IRenderedComponent<Home> cut, string setting, bool on) =>
        cut.FindAll(".settings label.check").First(l => l.TextContent.Contains(setting)).QuerySelector("input")!.Change(on);

    private static AngleSharp.Dom.IElement Team(IRenderedComponent<Home> cut, int team) => cut.FindAll(".teams > div")[team - 1];

    [Fact]
    public void A_person_plays_team_1_against_the_computer_by_default()
    {
        var cut = Render<Home>();
        Assert.Contains("on", Team(cut, 1).QuerySelector("button.seg.human")!.ClassName);
        Assert.Contains("on", Team(cut, 2).QuerySelector("button.seg.computer")!.ClassName);
        Assert.Contains("computer", Team(cut, 2).QuerySelector("h2")!.TextContent);
        Assert.Equal("icons/icon-us.webp", Team(cut, 1).QuerySelector("img.crest-big")!.GetAttribute("src"));

        cut.Find("button.start").Click();
        var session = cut.FindComponent<BoardView>().Instance.S;
        Assert.Equal([session.Setup.Team2.Team], session.AiTeams);
        Assert.Equal(session.Setup.Team1.Team, session.Human);
    }

    [Fact]
    public void The_map_is_drawn_from_its_data_without_the_printed_image_and_the_arrows_step_through_the_maps()
    {
        var cut = Render<Home>();
        Assert.Equal(137, cut.FindAll("svg.map-preview polygon.hex").Count);
        Assert.Equal(12, cut.FindAll("svg.map-preview rect.flag").Count);
        Assert.Empty(cut.FindAll("svg.map-preview image"));
        Assert.DoesNotContain("flags ·", cut.Find(".map-pick").TextContent); // the spawn sides are on the team cards

        // The maps by file name: the next after Across the Don, and back past it to the last (Trois Ponts).
        cut.Find("button.map-step.next").Click();
        Assert.Contains("on", cut.FindAll("button.choice.map").Single(b => b.TextContent == Maps.All[1].Name).ClassName);
        cut.Find("button.map-step.prev").Click();
        cut.Find("button.map-step.prev").Click();
        Assert.Equal("Trois Ponts", Maps.All[^1].Name);
        Assert.Contains("on", cut.FindAll("button.choice.map").Single(b => b.TextContent == "Trois Ponts").ClassName);
        Assert.Equal(138, cut.FindAll("svg.map-preview polygon.hex").Count);
        Assert.Contains("spawns top", Team(cut, 1).QuerySelector("h2")!.TextContent);
    }

    [Fact]
    public void Core_commanders_off_is_logged_with_the_match()
    {
        var cut = Render<Home>();
        Team(cut, 2).QuerySelector("button.seg.human")!.Click();
        Check(cut, "Core Commanders", false);
        cut.Find("button.start").Click();

        var session = cut.FindComponent<BoardView>().Instance.S;
        var start = session.History.Log.Select(l => l.Action).OfType<StartMatch>().Single();
        Assert.False(start.CoreCommanders);
        Assert.True(start.OperationsDeck);
        Assert.False(session.Game.CoreCommanders);
        Assert.All(session.Setup.Teams, t => Assert.Equal(Commanders.Universal, session.HandOf(t.Team)!.Cards.OrderBy(c => Commanders.Universal.ToList().IndexOf(c))));
    }

    [Fact]
    public void The_sandbox_has_no_computer_player()
    {
        var cut = Render<Home>();
        Check(cut, "Sandbox", true);
        Assert.True(Team(cut, 2).QuerySelector("button.seg.computer")!.HasAttribute("disabled"));
        Assert.Contains("on", Team(cut, 2).QuerySelector("button.seg.human")!.ClassName);
        cut.Find("button.start").Click();

        var session = cut.FindComponent<BoardView>().Instance.S;
        Assert.Empty(session.AiTeams);
        Assert.Null(session.Flow);
    }
}
