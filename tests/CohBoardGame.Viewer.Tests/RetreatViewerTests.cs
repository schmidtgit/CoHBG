using AngleSharp.Dom;
using Bunit;
using CohBoardGame.Model;
using CohBoardGame.Model.Content;
using CohBoardGame.Model.Hexes;
using CohBoardGame.Model.Rules;
using CohBoardGame.Model.State;
using CohBoardGame.Model.Units;
using CohBoardGame.Viewer.Pages;

namespace CohBoardGame.Viewer.Tests;

/// <summary>The table companion's retreats: a failed Assault and a building that falls (one hex each, the player taps where).</summary>
public class RetreatViewerTests : BunitContext
{
    public RetreatViewerTests() => JSInterop.Mode = JSRuntimeMode.Loose;

    private IRenderedComponent<Home> StartGame()
    {
        var cut = Render<Home>();
        // Positions are set up by hand: the free board, where sandbox tools are at hand and nothing waits for turns.
        cut.FindAll(".settings label.check").First(l => l.TextContent.Contains("Free board")).QuerySelector("input")!.Change(true);
        cut.FindAll(".teams > div")[0].QuerySelectorAll("button.choice").First(b => b.TextContent == "US").Click();
        cut.FindAll(".teams > div")[1].QuerySelectorAll("button.choice").First(b => b.TextContent == "Wehrmacht").Click();
        cut.Find("button.start").Click();
        return cut;
    }

    private static IElement Hex(IRenderedComponent<Home> cut, int column, int row) =>
        cut.FindAll("polygon.hex").Single(p => p.QuerySelector("title")!.TextContent.StartsWith($"column {column}, row {row} "));

    private static void Button(IRenderedComponent<Home> cut, string text) =>
        cut.FindAll("button").First(b => b.TextContent.Trim() == text).Click();

    private static void Place(IRenderedComponent<Home> cut, string side, string unit, int column, int row)
    {
        Button(cut, "Add unit");
        cut.FindAll("button.team-button").First(b => b.TextContent == side).Click();
        Button(cut, "Free placement");
        cut.FindAll(".picker button").First(b => b.GetAttribute("title")!.StartsWith(unit + " (")).Click();
        Hex(cut, column, row).Click();
    }

    private static string Info(IRenderedComponent<Home> cut) => cut.Find(".info").TextContent;

    /// <summary>The same position in the model alone: Grenadiers on <paramref name="defender"/>, and Riflemen assaulting it from <paramref name="from"/>.</summary>
    private static (GameState State, Unit Grenadiers, Unit? Riflemen) Board(HexCoord defender, HexCoord? from = null)
    {
        var s = new GameState(Maps.AcrossTheDon.Create());
        var gren = s.AddUnit(Wehrmacht.Grenadiers, new PlayerId(2), MapLibrary.Team2, defender);
        if (from is not { } start)
            return (s, gren, null);
        var rifles = s.AddUnit(UsForces.Riflemen, new PlayerId(1), MapLibrary.Team1, start);
        return (s, gren, Movement.Move(s, Movement.RangeOf(s, rifles), defender));
    }

    [Fact]
    public void A_failed_assault_retreats_one_hex_where_the_player_taps()
    {
        var cut = StartGame();
        Place(cut, "Wehrmacht", "Grenadiers", 6, 2);
        Place(cut, "US", "Riflemen", 5, 2);
        Button(cut, "Select");
        Hex(cut, 5, 2).Click();
        Hex(cut, 6, 2).Click(); // assaults
        Assert.Contains("assaults", Info(cut));

        Button(cut, "Failed: retreat…");
        var (state, _, rifles) = Board(MapLibrary.At(6, 2), MapLibrary.At(5, 2));
        var options = Retreat.AfterFailedAssault(state, rifles!);
        Assert.All(options, h => Assert.Equal(1, h.DistanceTo(MapLibrary.At(6, 2))));
        Assert.Equal(options.Count, cut.FindAll("polygon.unload-target").Count);

        Hex(cut, 4, 2).Click(); // two hexes back: not offered
        Assert.Contains("Tap a highlighted hex", Info(cut));
        Hex(cut, 5, 2).Click();
        Assert.Contains("assault failed: retreated to (5,2)", Info(cut));
        Assert.Contains("Riflemen (US)", Hex(cut, 5, 2).QuerySelector("title")!.TextContent);
    }

    [Fact]
    public void A_building_destroyed_by_hand_sends_the_unit_inside_one_hex_out_of_it()
    {
        var cut = StartGame();
        Place(cut, "Wehrmacht", "Grenadiers", 3, 4); // in the barn of (3,4) and (4,5)
        Button(cut, "Select");
        Hex(cut, 3, 4).Click();

        Button(cut, "Destroy building");
        var (state, gren, _) = Board(MapLibrary.At(3, 4));
        var options = Retreat.OutOfBuilding(state, gren);
        Assert.DoesNotContain(MapLibrary.At(4, 5), options);
        Assert.Equal(options.Count, cut.FindAll("polygon.unload-target").Count);
        Assert.Contains("out of the building", Info(cut));

        Hex(cut, 4, 5).Click(); // the barn's other hex: still inside
        Assert.Contains("Tap a highlighted hex", Info(cut));
        var (column, row) = MapLibrary.BoardPosition(options.OrderBy(h => h.R).ThenBy(h => h.Q).First());
        Hex(cut, column, row).Click();

        Assert.Contains("The building at (3,4) was destroyed", Info(cut));
        Assert.Contains($"retreated out of it to ({column},{row})", Info(cut));
        Assert.Contains("DestroyedBuilding", Hex(cut, 3, 4).QuerySelector("title")!.TextContent);
        Assert.Contains("Grenadiers (Wehrmacht)", Hex(cut, column, row).QuerySelector("title")!.TextContent);
    }
}
