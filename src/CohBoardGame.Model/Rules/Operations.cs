using CohBoardGame.Model.State;

namespace CohBoardGame.Model.Rules;

/// <summary>
/// Which option of an Operations card the first team picks: the top one (2–4 turns, "short") or the bottom one (3–5
/// turns, "long"). The other team sees only which.
/// </summary>
public enum OperationSide
{
    Top,
    Bottom,
}

/// <summary>One Operations card (rulebook 4.0.1): the Maneuver turns of its top option (2–4) and of its bottom option (3–5).</summary>
public readonly record struct OperationCard(int Top, int Bottom)
{
    public int Turns(OperationSide side) => side == OperationSide.Top ? Top : Bottom;

    public override string ToString() => $"top {Top} / bottom {Bottom}";
}

/// <summary>This round's Operations card: drawn by the team going first, which then picks a side (null until it has).</summary>
public sealed record OperationDraw(TeamId Team, OperationCard Card, OperationSide? Side = null)
{
    /// <summary>Maneuver turns each team gets this round, once a side is picked.</summary>
    public int? Turns => Side is { } side ? Card.Turns(side) : null;
}

/// <summary>
/// The Operations Deck (Full Game Rules, rulebook 4.0.1, FLOW-4). At the start of each Maneuver Phase the team going
/// first draws the top card, looks at it and picks its top option (2–4 turns) or its bottom one (3–5 turns); the other
/// team is told only which side. Each team then gets that many turns of 3 CP. The card is revealed when the turns are
/// over and discarded face up, so the discard pile is public. The rulebook does not list the cards: the 14 below are
/// from the strategy guide ("Initiative"). When every card has been used, the discard pile is shuffled into a new deck
/// (UNVERIFIED: the rulebook does not say; games rarely last 14 rounds).
/// </summary>
public static class Operations
{
    /// <summary>Turns per round in the First Game Rules, which play without the Operations Deck.</summary>
    public const int FirstGameTurns = 4;

    /// <summary>The fewest and most turns an option of each side can give.</summary>
    public static (int Min, int Max) Range(OperationSide side) => side == OperationSide.Top ? (2, 4) : (3, 5);

    /// <summary>The 14 cards: (top, bottom).</summary>
    public static IReadOnlyList<OperationCard> Deck { get; } =
    [
        new(4, 5), new(4, 5),
        new(3, 5), new(3, 5),
        new(2, 5),
        new(4, 3), new(4, 3), new(4, 3),
        new(3, 4), new(3, 4), new(3, 4),
        new(2, 4), new(2, 4),
        new(2, 3),
    ];

    /// <summary>The deck less the given cards (each removes one copy).</summary>
    private static List<OperationCard> Without(IEnumerable<OperationCard> gone)
    {
        var cards = Deck.ToList();
        foreach (var card in gone)
            cards.Remove(card);
        return cards;
    }

    /// <summary>
    /// The cards the next draw could be: the deck less the discard pile and the card in play; when that leaves none, the
    /// discard pile has been shuffled back in (the whole deck less the card in play).
    /// </summary>
    public static IReadOnlyList<OperationCard> DrawPile(Game game)
    {
        var inPlay = game.Operation is { } op ? [op.Card] : Array.Empty<OperationCard>();
        var pile = Without(game.OperationsDiscard.Concat(inPlay));
        return pile.Count > 0 ? pile : Without(inPlay);
    }

    /// <summary>
    /// The number of turns this round could have, as far as <paramref name="team"/> knows: exactly, for the team that
    /// picked the Operation (and in the First Game Rules); otherwise the picked side's number on every card that team
    /// has not seen (the deck less the face-up discard pile), each card as likely as the next, so a number can be listed
    /// more than once. Empty while the Operation is still to be drawn or picked.
    /// </summary>
    public static IReadOnlyList<int> TurnsKnownTo(Game game, TeamId team)
    {
        if (!game.UsesOperations)
            return [FirstGameTurns];
        if (game.Operation is not { Side: { } side } op)
            return [];
        if (op.Team == team)
            return [op.Card.Turns(side)];
        var unseen = Without(game.OperationsDiscard);
        if (unseen.Count == 0)
            unseen = Deck.ToList(); // reshuffled since: any card could be in play
        return unseen.Select(c => c.Turns(side)).ToList();
    }

    /// <summary>
    /// The fewest and most turns this round can have as far as <paramref name="team"/> knows, once its turn
    /// <paramref name="turn"/> has come (fewer are ruled out then); null while the Operation is still to be picked.
    /// </summary>
    public static (int Min, int Max)? KnownRange(Game game, TeamId team, int turn = 0)
    {
        var possible = TurnsKnownTo(game, team).Where(t => t >= turn).ToList();
        return possible.Count == 0 ? null : (possible.Min(), possible.Max());
    }

    /// <summary>"3", or "3–4" when the team does not know which.</summary>
    public static string KnownText(Game game, TeamId team, int turn = 0) =>
        KnownRange(game, team, turn) is { } r ? (r.Min == r.Max ? $"{r.Min}" : $"{r.Min}–{r.Max}") : "?";
}
