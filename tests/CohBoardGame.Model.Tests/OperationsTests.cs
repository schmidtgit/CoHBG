using CohBoardGame.Model.Content;
using CohBoardGame.Model.Log;

namespace CohBoardGame.Model.Tests;

/// <summary>The Operations Deck (Full Game Rules, FLOW-4): each round's number of turns.</summary>
public class OperationsTests
{
    private static readonly TeamId Us = MapLibrary.Team1;
    private static readonly TeamId Ger = MapLibrary.Team2;

    private static GameHistory Match(bool operations = true)
    {
        var h = new GameHistory(GameSetup.Create(Maps.AcrossTheDon, Factions.Us, Factions.Wehrmacht));
        h.Do(new StartMatch(Us, OperationsDeck: operations));
        return h;
    }

    [Fact]
    public void The_deck_has_the_14_cards_of_the_strategy_guide()
    {
        var deck = Operations.Deck;

        Assert.Equal(14, deck.Count);
        Assert.All(deck, c => Assert.InRange(c.Top, 2, 4));
        Assert.All(deck, c => Assert.InRange(c.Bottom, 3, 5));
        // Cards showing each number (either side): 2 on 4 cards, 3 on 9, 4 on 10, 5 on 5.
        Assert.Equal([4, 9, 10, 5], new[] { 2, 3, 4, 5 }.Select(n => deck.Count(c => c.Top == n || c.Bottom == n)));
        Assert.Equal(5, deck.Count(c => c.Bottom == 5));
        Assert.Equal(3, deck.Count(c => c == new OperationCard(3, 4)));
    }

    [Fact]
    public void The_team_going_first_draws_and_picks_and_the_other_only_learns_the_side()
    {
        var h = Match();
        Assert.Null(h.Game.TurnsThisRound);
        Assert.Throws<InvalidOperationException>(() => h.Do(new DrawOperation(Ger, new OperationCard(3, 5))));
        Assert.Throws<InvalidOperationException>(() => h.Do(new PickOperation(Us, OperationSide.Top)));

        var draw = h.Do(new DrawOperation(Us, new OperationCard(3, 5)));
        Assert.DoesNotContain("3", draw.Text.Replace("Round 1", "")); // the log line does not show the card
        Assert.Throws<InvalidOperationException>(() => h.Do(new DrawOperation(Us, new OperationCard(4, 5))));
        Assert.Throws<InvalidOperationException>(() => h.Do(new PickOperation(Ger, OperationSide.Top)));
        Assert.Null(h.Game.TurnsThisRound);

        var pick = h.Do(new PickOperation(Us, OperationSide.Bottom));
        Assert.Equal("US picks the long Operation (3–5 turns).", pick.Text);
        Assert.Equal(5, h.Game.TurnsThisRound);
        Assert.Throws<InvalidOperationException>(() => h.Do(new PickOperation(Us, OperationSide.Top)));

        // The picker knows; the other team knows the bottom numbers of every card it has not seen.
        Assert.Equal([5], Operations.TurnsKnownTo(h.Game, Us));
        var guess = Operations.TurnsKnownTo(h.Game, Ger);
        Assert.Equal(14, guess.Count);
        Assert.Equal((3, 5), Operations.KnownRange(h.Game, Ger));
        Assert.Equal((4, 5), Operations.KnownRange(h.Game, Ger, turn: 4)); // its 4th turn came: 3 is ruled out
        Assert.Equal("4–5", Operations.KnownText(h.Game, Ger, turn: 4));
        Assert.Equal("5", Operations.KnownText(h.Game, Us, turn: 1));
    }

    [Fact]
    public void The_last_turn_reveals_the_card_and_the_round_discards_it()
    {
        var h = Match();
        h.Do(new DrawOperation(Us, new OperationCard(2, 4)));
        h.Do(new PickOperation(Us, OperationSide.Top));

        Assert.DoesNotContain("last turn", h.Do(new EndTurn(Ger, 1)).Text);
        Assert.Contains("last turn: the Operations card shows 2 turns (top) and 4 (bottom)", h.Do(new EndTurn(Ger, 2)).Text);
        h.Do(new FinishRound());

        Assert.Null(h.Game.Operation);
        Assert.Equal([new OperationCard(2, 4)], h.Game.OperationsDiscard);
        Assert.Equal(13, Operations.DrawPile(h.Game).Count);
        Assert.Throws<InvalidOperationException>(() => h.Do(new DrawOperation(Us, new OperationCard(2, 4)))); // round 2: the Wehrmacht draws
        h.Do(new DrawOperation(Ger, new OperationCard(2, 4))); // the second copy
        Assert.Throws<InvalidOperationException>(() => h.Game.Clone().DrawOperation(Ger, new OperationCard(2, 3)));
    }

    [Fact]
    public void A_used_up_deck_is_shuffled_again()
    {
        var h = Match();
        foreach (var card in Operations.Deck)
        {
            h.Do(new DrawOperation(h.Game.FirstThisRound, card));
            h.Do(new PickOperation(h.Game.FirstThisRound, OperationSide.Top));
            h.Do(new FinishRound());
        }
        Assert.Equal(14, h.Game.OperationsDiscard.Count);
        Assert.Equal(14, Operations.DrawPile(h.Game).Count);

        h.Do(new DrawOperation(h.Game.FirstThisRound, new OperationCard(2, 3)));
        Assert.Empty(h.Game.OperationsDiscard);
        Assert.Equal(13, Operations.DrawPile(h.Game).Count);
    }

    [Fact]
    public void Without_the_deck_every_round_has_four_turns()
    {
        var h = Match(operations: false);

        Assert.Equal(4, h.Game.TurnsThisRound);
        Assert.Equal([4], Operations.TurnsKnownTo(h.Game, Ger));
        Assert.Throws<InvalidOperationException>(() => h.Do(new DrawOperation(Us, new OperationCard(3, 5))));

        // Logs from before the deck read as First Game Rules matches.
        var json = System.Text.RegularExpressions.Regex.Replace(h.ToJson(), ",\\s*\"operationsDeck\": false", "");
        Assert.DoesNotContain("operationsDeck", json);
        Assert.Equal(4, GameHistory.FromJson(json, out _).Game.TurnsThisRound);
    }

    [Fact]
    public void A_replay_draws_the_same_cards()
    {
        var h = Match();
        h.Do(new DrawOperation(Us, new OperationCard(4, 3)));
        h.Do(new PickOperation(Us, OperationSide.Top));

        var replay = GameHistory.FromJson(h.ToJson(), out var problem);

        Assert.Null(problem);
        Assert.Equal(h.Game.Operation, replay.Game.Operation);
        Assert.Equal(4, replay.Game.TurnsThisRound);
        Assert.Equal(h.Game.Operation, h.Game.Clone().Operation);
    }
}
