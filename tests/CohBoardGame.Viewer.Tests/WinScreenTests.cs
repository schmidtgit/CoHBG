using Bunit;
using CohBoardGame.Model;
using CohBoardGame.Model.Content;
using CohBoardGame.Model.Log;
using CohBoardGame.Model.Map;
using CohBoardGame.Model.State;
using CohBoardGame.Viewer.Board;

namespace CohBoardGame.Viewer.Tests;

/// <summary>The end of the game: who won, the board as it ended and the match in numbers.</summary>
public class WinScreenTests : BunitContext
{
    public WinScreenTests() => JSInterop.Mode = JSRuntimeMode.Loose;

    [Fact]
    public void The_game_ends_on_a_screen_with_the_winner_the_board_and_the_statistics()
    {
        var setup = GameSetup.Create(Maps.All[0], Factions.Us, Factions.Wehrmacht);
        var history = new GameHistory(setup);
        var (us, ger) = (setup.Team1.Team, setup.Team2.Team);
        history.Do(new StartMatch(us));
        var shooter = history.Do(new PlaceUnit(us, UsForces.Riflemen.Name, MapLibrary.At(2, 5))).Unit!.Value;
        var doomed = history.Do(new PlaceUnit(ger, Wehrmacht.Grenadiers.Name, MapLibrary.At(3, 5))).Unit!.Value;
        history.Do(new PlaceUnit(ger, Wehrmacht.Grenadiers.Name, MapLibrary.At(9, 5)));
        history.Do(new AdjustHealth(doomed, 1 - Wehrmacht.Grenadiers.BaseStats.MaxHealth));
        history.Do(new ResolveDamage([new Model.Rules.Assignment(shooter, doomed)]));
        var session = new BoardSession(history);
        var cut = Render<BoardView>(p => p.Add(v => v.S, session));
        Assert.Empty(cut.FindAll(".win-screen"));

        history.Do(new AdjustStockpile(us, ResourceType.Victory, Game.DefaultVictoryTarget));
        history.Do(new CheckVictory());
        session.Refresh();
        cut.Render();

        // It does not open by itself: Statistics in the header opens it.
        Assert.Empty(cut.FindAll(".win-screen"));
        cut.FindAll(".hud button").First(b => b.TextContent == "Statistics").Click();
        var screen = cut.Find(".win-screen");
        Assert.Contains("team-1", screen.ClassName);
        Assert.Equal("US wins", screen.QuerySelector("h2")!.TextContent);
        // The board as it ended: the two units still on it, the destroyed one gone.
        Assert.Equal(2, screen.QuerySelectorAll(".win-map g.unit").Length);
        Assert.Equal(["1", "0"], Row(screen, "Damage dealt"));
        Assert.Equal(["1", "0"], Row(screen, "· from kills"));
        Assert.Equal(["0", "0"], Row(screen, "· Infantry")); // placed by hand: not fielded in the match
        Assert.Equal(["1", "0"], Row(screen, "Enemy units destroyed"));
        Assert.Equal(["0", "1"], Row(screen, "Units lost"));

        // Back to the board; Statistics in the header brings it back.
        cut.FindAll(".win-screen button").First(b => b.TextContent == "Back to the board").Click();
        Assert.Empty(cut.FindAll(".win-screen"));
        cut.FindAll(".hud button").First(b => b.TextContent == "Statistics").Click();
        Assert.NotNull(cut.Find(".win-screen"));
    }

    private static string[] Row(AngleSharp.Dom.IElement screen, string label) =>
        screen.QuerySelectorAll(".win-stats tr").First(r => r.QuerySelector("th")?.TextContent == label)
            .QuerySelectorAll("td").Select(td => td.TextContent).ToArray();
}
