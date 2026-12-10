using System.Globalization;
using System.Text;
using CohBoardGame.Model.Content;

/// <summary>
/// The pick study (<c>picks</c>): how much the AI's commander pick is worth. Each trial is one seed (map, hands, dice) of
/// a pairing, played once with both sides picking as usual and then once for each card of each side's hand, that card
/// forced for that side while the other picks as usual. Comparing a side's results with each of its cards (the same
/// seed, so the same dice and hands) shows which card did best, and whether the AI's own pick was that card.
/// </summary>
internal static class PickStudy
{
    /// <summary>One game of a trial: <paramref name="Forced"/> is null for the game where both sides picked as usual.</summary>
    internal sealed record Game(int Trial, string Map, string Left, string Right, string? Forced, string? ForcedFaction,
        IReadOnlyDictionary<string, int> Points, string? Winner, IReadOnlyDictionary<string, string?> Picks, bool Trouble);

    /// <summary>One side of one trial: what each card of its hand scored, and what the AI picked as usual.</summary>
    private sealed record SideTrial(string Map, string Faction, string Opponent, string? Natural,
        IReadOnlyDictionary<string, (double Score, double Margin)> Cards);

    /// <summary>The report: overall pick quality, then each commander's results when forced, overall and per map.</summary>
    public static string Report(IReadOnlyList<Game> games, IReadOnlyDictionary<int, IReadOnlyDictionary<string, IReadOnlyList<string>>> hands)
    {
        var sides = Sides(games, hands).ToList();
        var text = new StringBuilder();
        var troubled = games.Count(g => g.Trouble);
        text.AppendLine(Invariant($"Pick study: {games.Select(g => g.Trial).Distinct().Count()} trials, {games.Count} games, {sides.Count} hands judged{(troubled > 0 ? $", {troubled} games with trouble (crash, refused actions or replay mismatch) left out" : "")}"));
        if (sides.Count == 0)
            return text.ToString();

        // How the AI's own pick did against an average card of the hand (a random pick) and the best one (in hindsight:
        // with one game per card the best is partly luck, so it is an upper bound).
        var chosen = sides.Where(s => s.Natural is not null && s.Cards.ContainsKey(s.Natural)).ToList();
        double Mean(IEnumerable<double> values) => values.DefaultIfEmpty(0).Average();
        text.AppendLine(Invariant($"  the AI's pick:  win {Mean(chosen.Select(s => s.Cards[s.Natural!].Score)):P0}, VP margin {Mean(chosen.Select(s => s.Cards[s.Natural!].Margin)):+0.00;-0.00}"));
        text.AppendLine(Invariant($"  a random pick:  win {Mean(chosen.Select(s => s.Cards.Values.Average(c => c.Score))):P0}, VP margin {Mean(chosen.Select(s => s.Cards.Values.Average(c => c.Margin))):+0.00;-0.00}"));
        text.AppendLine(Invariant($"  the best card:  win {Mean(chosen.Select(s => s.Cards.Values.Max(c => c.Score))):P0}, VP margin {Mean(chosen.Select(s => s.Cards.Values.Max(c => c.Margin))):+0.00;-0.00} (in hindsight)"));
        var agreed = chosen.Sum(s =>
        {
            var best = s.Cards.Values.Max(c => c.Margin);
            var tied = s.Cards.Count(c => c.Value.Margin == best);
            return s.Cards[s.Natural!].Margin == best ? 1.0 / tied : 0;
        });
        text.AppendLine(Invariant($"  the AI picked the best card (by VP margin) in {agreed / Math.Max(1, chosen.Count):P0} of {chosen.Count} hands (a random pick: about 33%)"));
        text.AppendLine(Invariant($"  regret (best minus the AI's pick): {Mean(chosen.Select(s => s.Cards.Values.Max(c => c.Margin) - s.Cards[s.Natural!].Margin)):0.00} VP a game"));

        // Per commander: its results when forced, and its advantage over the other cards of the same hands (same seeds).
        text.AppendLine();
        text.AppendLine("Commanders when forced (advantage: VP margin above the average card of the same hand; picked: how often the AI chose it from a hand):");
        text.AppendLine("  commander                          hands   win  margin  advantage  picked   per map (advantage, hands)");
        var maps = sides.Select(s => s.Map).Distinct().Order().ToList();
        foreach (var commander in sides.SelectMany(s => s.Cards.Keys).Distinct()
                     .OrderByDescending(c => Advantage(sides.Where(s => s.Cards.ContainsKey(c)), c)))
        {
            var with = sides.Where(s => s.Cards.ContainsKey(commander)).ToList();
            var picked = with.Count(s => s.Natural == commander);
            var perMap = string.Join("  ", maps.Select(m => (Map: m, Sides: with.Where(s => s.Map == m).ToList()))
                .Where(p => p.Sides.Count > 0)
                .Select(p => Invariant($"{Short(p.Map)} {Advantage(p.Sides, commander):+0.0;-0.0} ({p.Sides.Count})")));
            text.AppendLine(Invariant($"  {commander,-34} {with.Count,5} {with.Average(s => s.Cards[commander].Score),5:P0} {with.Average(s => s.Cards[commander].Margin),7:+0.0;-0.0} {Advantage(with, commander),10:+0.00;-0.00} {(double)picked / with.Count,7:P0}   {perMap}"));
        }

        text.AppendLine();
        text.AppendLine("By faction (the AI's pick against a random one, VP margin):");
        foreach (var group in chosen.GroupBy(s => s.Faction).OrderBy(g => g.Key))
        {
            text.AppendLine(Invariant($"  {group.Key,-10} {group.Count(),4} hands: AI {group.Average(s => s.Cards[s.Natural!].Margin):+0.00;-0.00}, random {group.Average(s => s.Cards.Values.Average(c => c.Margin)):+0.00;-0.00}, best {group.Average(s => s.Cards.Values.Max(c => c.Margin)):+0.00;-0.00}"));
        }
        return text.ToString();
    }

    private static double Advantage(IEnumerable<SideTrial> sides, string commander) =>
        sides.Select(s => s.Cards[commander].Margin - s.Cards.Values.Average(c => c.Margin)).DefaultIfEmpty(0).Average();

    private static string Short(string map) => string.Concat(map.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => char.ToUpperInvariant(w[0])));

    /// <summary>Every side of every trial whose forced games all finished cleanly, with each card's score from that side's view.</summary>
    private static IEnumerable<SideTrial> Sides(IReadOnlyList<Game> games, IReadOnlyDictionary<int, IReadOnlyDictionary<string, IReadOnlyList<string>>> hands)
    {
        foreach (var trial in games.GroupBy(g => g.Trial))
        {
            var natural = trial.FirstOrDefault(g => g.Forced is null);
            foreach (var (faction, hand) in hands[trial.Key])
            {
                var forced = trial.Where(g => g.ForcedFaction == faction).ToList();
                if (natural is null || natural.Trouble || forced.Count != hand.Count || forced.Any(g => g.Trouble))
                    continue;
                var opponent = natural.Left == faction ? natural.Right : natural.Left;
                var cards = forced.ToDictionary(g => g.Forced!, g => (Score(g, faction), (double)(g.Points[faction] - g.Points[opponent])));
                yield return new SideTrial(natural.Map, faction, opponent, natural.Picks.GetValueOrDefault(faction), cards);
            }
        }
    }

    private static double Score(Game game, string faction) => game.Winner is null ? 0.5 : game.Winner == faction ? 1 : 0;

    private static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
