namespace CohBoardGame.Ai.Tests;

public class MatchStatisticsTests
{
    [Fact]
    public void A_full_game_adds_up_both_ways()
    {
        const int seed = 7;
        var setup = GameSetup.Create(Maps.AcrossTheDon, Factions.Us, Factions.Wehrmacht);
        var match = new Match(setup, new HeuristicAi(AiWeights.Default, seed), new HeuristicAi(AiWeights.Default, seed + 1), diceSeed: seed);
        match.Play();
        var history = match.History;

        // Worked out from the saved game alone.
        var stats = MatchStatistics.Of(GameHistory.FromJson(history.ToJson(), out _));

        var end = history.Game;
        Assert.Equal(end.Winner, stats.Winner);
        Assert.Equal(history.Log[^1].Round, stats.Rounds);
        foreach (var team in setup.Teams.Select(t => t.Team))
        {
            var (mine, theirs) = (stats[team], stats[end.Other(team)]);
            // What one side dealt the other took.
            Assert.Equal(mine.DamageDealt, theirs.DamageTaken);
            Assert.Equal(mine.UnitsDestroyed, theirs.UnitsLost);
            // The stockpile at the end is the start, plus what came in, less what went out.
            var start = setup.Map.StartingStockpile;
            var stock = end.EconomyOf(team).Stockpile;
            Assert.Equal(stock.Manpower, start.Manpower + mine.Earned.Manpower - mine.Spent.Manpower);
            Assert.Equal(stock.Fuel, start.Fuel + mine.Earned.Fuel - mine.Spent.Fuel);
            Assert.Equal(stock.Munitions, start.Munitions + mine.Earned.Munitions - mine.Spent.Munitions);
            Assert.Equal(end.EconomyOf(team).Experience, mine.ExperienceEarned - mine.ExperienceSpent);
            // Every unit fielded is still in play or was lost.
            Assert.Equal(end.State.Units.Count(u => u.Team == team), mine.UnitsFielded - mine.UnitsLost);
            Assert.Equal(stats.Rounds, mine.VictoryByRound.Count);
            Assert.Equal(end.VictoryPoints(team), mine.VictoryByRound[^1]);
            Assert.Equal(end.VictoryPoints(team), mine.VictoryPoints);
            Assert.True(mine.UnitsFielded >= 3);
            Assert.Equal(mine.UnitsFielded, mine.FieldedByType.Values.Sum());
            Assert.True(mine.FieldedByType[UnitType.Infantry] >= 3);
            // Every VP came from flags, kills or the end-of-game bonus.
            Assert.Equal(mine.VictoryPoints, mine.VictoryFromFlags + mine.VictoryFromKills + mine.VictoryBonus + mine.VictoryOther);
            Assert.Equal(0, mine.VictoryOther);
            Assert.True(mine.VictoryFromKills <= theirs.UnitsLost); // a kill earns 1 VP (none for a Heroic Sacrifice)
            Assert.True(mine.Spent.Manpower > 0);
        }
        Assert.Contains(stats.Teams, t => t.DicePlaced > 0 && t.DamageDealt > 0 && t.FlagsCaptured > 0);
    }

    [Fact]
    public void A_damage_phase_counts_the_dice_placed_and_what_they_did_but_not_hand_adjustments()
    {
        var setup = GameSetup.Create(Maps.AcrossTheDon, Factions.Us, Factions.Wehrmacht);
        var history = new GameHistory(setup);
        var (us, ger) = (setup.Team1.Team, setup.Team2.Team);
        history.Do(new StartMatch(us));
        var shooter = history.Do(new PlaceUnit(us, UsForces.Riflemen.Name, MapLibrary.At(2, 5))).Unit!.Value;
        var doomed = history.Do(new PlaceUnit(ger, Wehrmacht.Grenadiers.Name, MapLibrary.At(3, 5))).Unit!.Value;
        history.Do(new AdjustHealth(doomed, 1 - Wehrmacht.Grenadiers.BaseStats.MaxHealth));
        history.Do(new AdjustStockpile(us, ResourceType.Fuel, 5));
        history.Do(new ResolveDamage([new Assignment(shooter, doomed)]));

        var stats = MatchStatistics.Of(history);

        var (usStats, gerStats) = (stats[us], stats[ger]);
        Assert.Equal(UsForces.Riflemen.BaseStats.Attacks.Length, usStats.DicePlaced);
        Assert.Equal((1, 1), (usStats.DamageDealt, usStats.UnitsDestroyed));
        Assert.Equal((1, 0, 0), (usStats.VictoryFromKills, usStats.VictoryFromFlags, usStats.VictoryBonus));
        Assert.Equal((1, 1), (gerStats.DamageTaken, gerStats.UnitsLost));
        // Placing units, setting health and adding Fuel by hand are not the match.
        Assert.Equal((0, 0), (usStats.UnitsFielded, gerStats.UnitsFielded));
        Assert.Equal(0, usStats.Earned.Fuel);
        Assert.Equal(0, gerStats.DamageDealt);
    }
}
