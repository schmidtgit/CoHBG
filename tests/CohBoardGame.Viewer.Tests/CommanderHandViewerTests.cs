using AngleSharp.Dom;
using Bunit;
using CohBoardGame.Model;
using CohBoardGame.Model.Content;
using CohBoardGame.Model.Log;
using CohBoardGame.Model.State;
using CohBoardGame.Viewer.Board;

namespace CohBoardGame.Viewer.Tests;

/// <summary>The commander hand in the viewer: entering the cards drawn from the physical deck, and Table-only tiers (CMD-1, CMD-3).</summary>
public class CommanderHandViewerTests : BunitContext
{
    public CommanderHandViewerTests() => JSInterop.Mode = JSRuntimeMode.Loose;

    private static IElement CommanderOf(IRenderedComponent<BoardView> cut, int team) => cut.FindAll(".commanders .team-commander")[team - 1];

    private static IElement Button(IElement scope, string text) =>
        scope.QuerySelectorAll("button").First(b => b.TextContent.Trim() == text);

    [Fact]
    public void A_player_enters_the_hand_they_drew_and_picks_from_it()
    {
        var setup = GameSetup.Create(Maps.All[0], Factions.Us, Factions.Wehrmacht);
        var history = new GameHistory(setup);
        var cut = Render<BoardView>(p => p.Add(v => v.S, new BoardSession(history)));

        var selects = CommanderOf(cut, 1).QuerySelectorAll(".hand-entry select");
        Assert.Equal(3, selects.Length);
        Assert.Contains(selects[0].QuerySelectorAll("option"), o => o.TextContent == UsCommanders.Ranger.Name);
        Assert.DoesNotContain(selects[0].QuerySelectorAll("option"), o => o.TextContent == WehrmachtCommanders.Festung.Name);
        Assert.True(Button(CommanderOf(cut, 1), "Set hand").HasAttribute("disabled"));

        var cards = new[] { UsCommanders.Ranger, UsCommanders.Armor, Commanders.EliteVehicleDoctrine };
        for (var i = 0; i < cards.Length; i++)
            CommanderOf(cut, 1).QuerySelectorAll(".hand-entry select")[i].Change(cards[i].Name);
        Button(CommanderOf(cut, 1), "Set hand").Click();

        Assert.Equal(cards, history.Game.State.HandOf(setup.Team1.Team)!.Cards);
        Assert.Contains("US drew Ranger Company, Armor Company, Elite Vehicle Doctrine", string.Join("\n", cut.FindAll(".log .entries li").Select(l => l.TextContent)));
        Assert.Empty(CommanderOf(cut, 1).QuerySelectorAll(".hand-entry select"));
        var choices = CommanderOf(cut, 1).QuerySelectorAll("button").Where(b => b.TextContent.StartsWith("Choose")).Select(b => b.TextContent.Trim()).ToList();
        Assert.Equal(cards.Select(c => $"Choose {c.Name}"), choices);

        Button(CommanderOf(cut, 1), $"Choose {UsCommanders.Ranger.Name}").Click();
        Assert.True(history.Game.State.CommanderOf(setup.Team1.Team)!.Is(UsCommanders.Ranger));

        // The other team draws with the tool.
        Button(CommanderOf(cut, 2), "Draw for me").Click();
        var drawn = history.Game.State.HandOf(setup.Team2.Team)!;
        Assert.True(drawn.Drawn);
        Assert.All(drawn.Cards, c => Assert.Contains(c, Commanders.DeckFor(Factions.Wehrmacht)));
    }

    [Fact]
    public void Against_the_computer_its_hand_is_dealt_and_can_be_read_and_the_person_draws_or_types_theirs()
    {
        var setup = GameSetup.Create(Maps.All[0], Factions.Us, Factions.Wehrmacht);
        var (me, ai) = (setup.Team1.Team, setup.Team2.Team);
        var history = new GameHistory(setup);
        var session = new BoardSession(history, aiTeams: [ai]);
        for (var i = 0; i < 4 && history.Game.State.HandOf(ai) is null; i++)
            session.Flow!.Advance();
        var cut = Render<BoardView>(p => p.Add(v => v.S, session));

        Assert.Null(history.Game.State.HandOf(me)); // the person draws ("Draw for me") or types the cards in
        Assert.Equal(3, CommanderOf(cut, 1).QuerySelectorAll(".hand-entry select").Length);
        Button(CommanderOf(cut, 1), "Draw for me").Click();
        var mine = history.Game.State.HandOf(me)!;
        Assert.Equal(mine.Cards.Select(c => $"Choose {c.Name}"),
            CommanderOf(cut, 1).QuerySelectorAll("button").Select(b => b.TextContent.Trim()).Where(t => t.StartsWith("Choose")));

        var theirs = history.Game.State.HandOf(ai)!;
        Assert.All(theirs.Cards, c => Assert.True(c.IsModelled));
        Assert.Equal(theirs.Cards.Select(c => c.Name),
            CommanderOf(cut, 2).QuerySelectorAll("details.commander-option summary").Select(x => x.TextContent.Split(':')[0].Split(" · ")[0]));
        Assert.Equal(12, CommanderOf(cut, 2).QuerySelectorAll(".tiers li").Length); // every tier of the three cards
        Assert.DoesNotContain(CommanderOf(cut, 2).QuerySelectorAll("button"), b => b.TextContent.StartsWith("Choose"));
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
