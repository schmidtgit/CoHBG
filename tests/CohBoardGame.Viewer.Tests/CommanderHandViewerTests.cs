using AngleSharp.Dom;
using Bunit;
using CohBoardGame.Model;
using CohBoardGame.Model.Content;
using CohBoardGame.Model.Log;
using CohBoardGame.Model.State;
using CohBoardGame.Viewer.Board;
using CohBoardGame.Viewer.Pages;

namespace CohBoardGame.Viewer.Tests;

/// <summary>Commanders in the viewer: picked when a game starts, set by hand in the sandbox, and Table-only tiers (CMD-1, CMD-3).</summary>
public class CommanderHandViewerTests : BunitContext
{
    public CommanderHandViewerTests() => JSInterop.Mode = JSRuntimeMode.Loose;

    private static IElement CommanderOf(IRenderedComponent<BoardView> cut, int team) => cut.FindAll(".commanders .team-commander")[team - 1];

    private static IElement Button(IElement scope, string text) =>
        scope.QuerySelectorAll("button").First(b => b.TextContent.Trim() == text);

    private static BoardSession Start(IRenderedComponent<Home> cut, bool sandbox)
    {
        if (sandbox)
            cut.FindAll(".settings label.check").First(l => l.TextContent.Contains("Sandbox")).QuerySelector("input")!.Change(true);
        cut.Find("button.start").Click();
        return cut.FindComponent<BoardView>().Instance.S;
    }

    private static IElement CommanderOf(IRenderedComponent<Home> cut, int team) => cut.FindAll(".commanders .team-commander")[team - 1];

    [Fact]
    public void A_new_game_picks_each_team_s_commander_and_the_sandbox_sets_any_card_of_the_faction()
    {
        var cut = Render<Home>();
        var session = Start(cut, sandbox: true);
        var (us, ger) = (session.Team1, session.Team2);

        // Picked at random from each faction's deck, before anything else, and shown in the header.
        var mine = session.CommanderOf(us)!.Commander;
        Assert.Contains(mine, Commanders.DeckFor(Factions.Us));
        Assert.Contains(session.CommanderOf(ger)!.Commander, Commanders.DeckFor(Factions.Wehrmacht));
        Assert.All(session.Log.Take(2), l => Assert.IsType<ChooseCommander>(l.Action));
        Assert.Null(session.HandOf(us));
        Assert.Contains(mine.Name, cut.FindAll(".hud-team")[0].TextContent);
        Assert.Empty(cut.FindAll(".hand-entry"));

        // The sandbox's dropdown: every card of the faction's deck, the current one selected.
        var pick = CommanderOf(cut, 1).QuerySelector("select.commander-pick")!;
        Assert.Equal(Commanders.DeckFor(Factions.Us).Select(c => c.Name), pick.QuerySelectorAll("option").Select(o => o.GetAttribute("value")));
        Assert.Equal(mine.Name, pick.QuerySelector("option[selected]")!.GetAttribute("value"));

        // Switching starts the new commander with no tier unlocked.
        session.AdjustExperience(us, 5);
        session.UnlockCommanderTier(us);
        Assert.Equal(1, session.CommanderOf(us)!.Unlocked);
        var other = Commanders.DeckFor(Factions.Us).First(c => c != mine);
        CommanderOf(cut, 1).QuerySelector("select.commander-pick")!.Change(other.Name);
        Assert.True(session.CommanderOf(us)!.Is(other));
        Assert.Equal(0, session.CommanderOf(us)!.Unlocked);
        Assert.Contains($"US switched from {mine.Name} to {other.Name} (sandbox)", cut.Find(".info").TextContent);
        Assert.Contains(other.Name, cut.FindAll(".hud-team")[0].TextContent);

        // Restarting wipes the board and picks again.
        cut.FindAll("button").First(b => b.TextContent.Trim() == "Restart game").Click();
        cut.FindAll("button").First(b => b.TextContent.Trim() == "Yes").Click();
        Assert.NotNull(session.CommanderOf(us));
        Assert.NotNull(session.CommanderOf(ger));
        Assert.Equal(0, session.CommanderOf(us)!.Unlocked);
    }

    [Fact]
    public void Against_the_computer_both_start_with_a_commander_the_computer_s_fully_modelled()
    {
        var cut = Render<Home>();
        var session = Start(cut, sandbox: false);
        var (me, ai) = (session.Team1, session.Team2);

        Assert.Equal([me, ai], session.Log.Take(2).Select(l => ((ChooseCommander)l.Action).Team));
        Assert.True(session.CommanderOf(ai)!.Commander.IsModelled);
        Assert.Null(session.HandOf(ai)); // the computer is dealt no hand: it has its commander
        Assert.Empty(CommanderOf(cut, 1).QuerySelectorAll("select.commander-pick")); // only with Sandbox tools
        Assert.DoesNotContain(cut.FindAll(".commanders button"), b => b.TextContent.StartsWith("Choose"));

        // Sandbox tools set either team's commander, the computer's too.
        cut.FindAll("label.check").First(l => l.TextContent.Contains("Sandbox tools")).QuerySelector("input")!.Change(true);
        var other = Commanders.DeckFor(Factions.Wehrmacht).First(c => !session.CommanderOf(ai)!.Is(c));
        CommanderOf(cut, 2).QuerySelector("select.commander-pick")!.Change(other.Name);
        Assert.True(session.CommanderOf(ai)!.Is(other));
    }

    [Fact]
    public void A_game_saved_without_commanders_still_picks_one_of_the_hand()
    {
        var setup = GameSetup.Create(Maps.All[0], Factions.Us, Factions.Wehrmacht);
        var history = new GameHistory(setup);
        history.Do(new StartMatch(setup.Team1.Team));
        var cards = new[] { UsCommanders.Ranger, UsCommanders.Armor, Commanders.EliteVehicleDoctrine };
        history.Do(new SetCommanderHand(setup.Team1.Team, [.. cards.Select(c => c.Name)]));
        var cut = Render<BoardView>(p => p.Add(v => v.S, new BoardSession(history, table: true)));

        var choices = CommanderOf(cut, 1).QuerySelectorAll("button").Where(b => b.TextContent.StartsWith("Choose")).Select(b => b.TextContent.Trim());
        Assert.Equal(cards.Select(c => $"Choose {c.Name}"), choices);
        Button(CommanderOf(cut, 1), $"Choose {UsCommanders.Ranger.Name}").Click();
        Assert.True(history.Game.State.CommanderOf(setup.Team1.Team)!.Is(UsCommanders.Ranger));
        Assert.Contains("Picked from: Ranger Company, Armor Company, Elite Vehicle Doctrine", CommanderOf(cut, 1).TextContent);
    }

    [Fact]
    public void A_table_only_tier_says_so_and_points_to_adjust()
    {
        var setup = GameSetup.Create(Maps.All[0], Factions.British, Factions.Wehrmacht);
        var history = new GameHistory(setup);
        history.Do(new ChooseCommander(setup.Team1.Team, BritishCommanders.AdvancedEmplacements.Name));
        var cut = Render<BoardView>(p => p.Add(v => v.S, new BoardSession(history)));

        var tiers = CommanderOf(cut, 1).QuerySelectorAll(".tiers li");
        Assert.Equal(4, tiers.Length);
        var choice = Assert.Single(tiers[0].QuerySelectorAll(".tier-table-only"));
        Assert.Contains("Adjust (sandbox)", choice.TextContent);
        Assert.Contains("spend 1 Munitions to gain +1 Defense die", tiers[0].TextContent);
        Assert.Empty(tiers[1].QuerySelectorAll(".tier-table-only"));
        Assert.Empty(tiers[2].QuerySelectorAll(".tier-table-only")); // its smoke is in the rules engine (SMK-2)
    }

    [Fact]
    public void A_line_strike_is_aimed_at_its_centre_and_turned_by_tapping_it_again()
    {
        var setup = GameSetup.Create(Maps.AcrossTheDon, Factions.Dak, Factions.Us);
        var team = setup.Team1.Team;
        var history = new GameHistory(setup);
        history.Do(new ChooseCommander(team, DakCommanders.ArmoredAirpower.Name));
        history.Game.UpdateEconomy(team, e => e with { Tier = 3 });
        history.Do(new AdjustExperience(team, 6));
        for (var tier = 1; tier <= 3; tier++)
            history.Do(new UnlockCommanderTier(team, tier));
        var session = new BoardSession(history);
        var cut = Render<BoardView>(p => p.Add(v => v.S, session));

        session.UseAbility(team, 3);
        cut.Render();
        Assert.True(cut.FindAll(".card button").First(b => b.TextContent.Trim() == "Strike").HasAttribute("disabled"));
        var center = MapLibrary.At(6, 5);
        session.Click(center);
        cut.Render();
        var first = session.Aimed!.Hexes.ToHashSet();
        Assert.Equal(3, first.Count);
        Assert.Contains(center, first);
        Assert.Equal(3, cut.FindAll("polygon.strike-aim").Count);

        session.Click(center); // turns the line
        var turned = session.Aimed!.Hexes.ToHashSet();
        Assert.Contains(center, turned);
        Assert.False(turned.SetEquals(first));

        cut.Render();
        cut.FindAll(".card button").First(b => b.TextContent.Trim() == "Strike").Click();
        Assert.Null(session.Aimed);
        Assert.Equal(turned, history.Game.State.Strikes.Select(s => s.Hex).ToHashSet());
        Assert.Equal(3, cut.FindAll("polygon.strike-pending").Count);
    }
}
