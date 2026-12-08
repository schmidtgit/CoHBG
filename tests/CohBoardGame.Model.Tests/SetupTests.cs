using CohBoardGame.Model.Content;
using static CohBoardGame.Model.Tests.TestData;

namespace CohBoardGame.Model.Tests;

public class SetupTests
{
    [Fact]
    public void A_game_is_a_map_and_a_faction_per_team()
    {
        var setup = GameSetup.Create(Maps.AcrossTheDon, Factions.Us, Factions.Wehrmacht);
        Assert.Equal(Factions.Wehrmacht, setup[MapLibrary.Team2].Faction);
        Assert.Equal(new PlayerId(1), setup[MapLibrary.Team1].Player);
        Assert.Equal(137, setup.NewBoard().Map.Tiles.Count);
        Assert.Equal(["US", "Wehrmacht", "British", "Soviet", "OKW", "DAK"], Factions.All.Select(f => f.Name));
    }

    [Fact]
    public void Hand_adjusted_stats_are_detected_and_can_be_restored()
    {
        var s = new GameState(Hexagon(2).Build());
        var rifles = s.AddUnit(UsForces.Riflemen, P1, Team1, H(0, 0)).Purchase(0, 0);
        Assert.False(rifles.IsAdjusted());

        var boosted = rifles with { Stats = rifles.Stats with { Range = 3, Attacks = rifles.Stats.Attacks.Add(new AttackDie(DamageType.Flame)) } };
        Assert.True(boosted.IsAdjusted());
        Assert.True(boosted.BoardStats().SameAs(rifles.Stats));
        Assert.Equal(2, boosted.BoardStats().Attacks.Length); // AI + the bought AP
    }
}
