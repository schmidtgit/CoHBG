using CohBoardGame.Model.Content;

namespace CohBoardGame.Model.Tests;

public class EconomyTests
{
    private static readonly TeamId Us = MapLibrary.Team1;
    private static readonly TeamId Ger = MapLibrary.Team2;

    private static Game NewGame() => new(GameSetup.Create(Maps.AcrossTheDon, Factions.Us, Factions.Wehrmacht));

    private static HexCoord SpawnHex(Game game, TeamId team, int index = 0) =>
        game.State.Map.SpawnArea(team).OrderBy(h => h.R).ElementAt(index);

    [Fact]
    public void Each_team_starts_on_tier_1_with_the_map_stockpile_and_three_free_infantry()
    {
        var game = NewGame();
        var e = game.EconomyOf(Us);
        Assert.Equal((1, 3, 0), (e.Tier, e.FreeSpawns, e.Experience));
        Assert.Equal(new ResourceAmounts(Manpower: 6, Fuel: 6, Munitions: 6), e.Stockpile);
        Assert.Equal(Game.BaseIncome, game.Income(Us));
    }

    [Fact]
    public void Starting_infantry_are_free_tier_1_infantry_spawned_in_the_spawn_area()
    {
        var game = NewGame();
        Purchasing.Spawn(game, Us, UsForces.Riflemen, SpawnHex(game, Us, 0));
        Purchasing.Spawn(game, Us, UsForces.MortarTeam, SpawnHex(game, Us, 1));
        Assert.Equal(1, game.EconomyOf(Us).FreeSpawns);
        Assert.Equal(new ResourceAmounts(Manpower: 6, Fuel: 6, Munitions: 6), game.EconomyOf(Us).Stockpile);

        // Not infantry: paid even in the first round.
        Purchasing.Spawn(game, Us, UsForces.WillysJeep, SpawnHex(game, Us, 2));
        Assert.Equal(new ResourceAmounts(Manpower: 4, Fuel: 5, Munitions: 6), game.EconomyOf(Us).Stockpile);

        Assert.Throws<InvalidOperationException>(() => Purchasing.Spawn(game, Us, UsForces.Riflemen, MapLibrary.At(5, 5)));
        Assert.Throws<InvalidOperationException>(() => Purchasing.Spawn(game, Us, UsForces.AtGun, SpawnHex(game, Us, 3)));
        Assert.Throws<InvalidOperationException>(() => Purchasing.Spawn(game, Us, Wehrmacht.Grenadiers, SpawnHex(game, Us, 3)));
    }

    [Fact]
    public void Ending_the_round_collects_income_and_ends_free_spawns_after_which_units_cost()
    {
        var game = NewGame();
        game.State.UpdateHex(MapLibrary.At(3, 1), h => h with { Controller = Us }); // 2 Munitions flag
        game.EndRound();

        var e = game.EconomyOf(Us);
        Assert.Equal(2, game.Round);
        Assert.Equal(0, e.FreeSpawns);
        Assert.Equal(new ResourceAmounts(Manpower: 7, Fuel: 7, Munitions: 9), e.Stockpile);

        Purchasing.Spawn(game, Us, UsForces.Riflemen, SpawnHex(game, Us));
        Purchasing.Spawn(game, Us, UsForces.Riflemen, SpawnHex(game, Us, 1)); // goes negative: allowed
        Assert.Equal(-1, game.EconomyOf(Us).Stockpile.Manpower);
        Assert.True(game.EconomyOf(Us).Stockpile.IsNegative);
    }

    [Fact]
    public void Tier_buildings_are_bought_in_order_and_unlock_their_units()
    {
        var game = NewGame();
        Assert.Equal("Company Command Post", Purchasing.NextBuilding(game, Us)!.Name);
        Purchasing.BuildNextTier(game, Us);
        Assert.Equal(new ResourceAmounts(Manpower: 5, Fuel: 4, Munitions: 6), game.EconomyOf(Us).Stockpile);
        Assert.True(Purchasing.IsUnlocked(game, Us, UsForces.AtGun));
        Assert.False(Purchasing.IsUnlocked(game, Us, UsForces.Sherman));

        Purchasing.BuildNextTier(game, Us);
        Assert.Equal(3, game.EconomyOf(Us).Tier);
        Assert.Null(Purchasing.NextBuilding(game, Us));
        Assert.Throws<InvalidOperationException>(() => Purchasing.BuildNextTier(game, Us));
    }

    [Fact]
    public void Tier_buildings_cost_the_same_for_every_faction()
    {
        Assert.All(Factions.All, f =>
        {
            Assert.Equal(new ResourceAmounts(Manpower: 1, Fuel: 2), f.Building(2).Cost);
            Assert.Equal(new ResourceAmounts(Manpower: 1, Fuel: 3), f.Building(3).Cost);
        });
    }

    [Fact]
    public void Upgrades_cost_xp_or_munitions()
    {
        var game = NewGame();
        var rifles = Purchasing.Spawn(game, Us, UsForces.Riflemen, SpawnHex(game, Us));
        Purchasing.BuyUpgrade(game, rifles.Id, slot: 0, option: 1); // XP 2: +AI
        Purchasing.BuyUpgrade(game, rifles.Id, slot: 1, option: 0); // Munitions 3: +AP
        Assert.Equal(-2, game.EconomyOf(Us).Experience);
        Assert.Equal(3, game.EconomyOf(Us).Stockpile.Munitions);
        Assert.Equal(3, game.State[rifles.Id].Stats.Attacks.Length);
    }

    [Fact]
    public void Only_one_major_at_a_time_and_a_veteran_major_is_a_spawn_point_with_slow()
    {
        var game = NewGame();
        game.UpdateEconomy(Us, e => e with { Tier = 3 });
        var major = Purchasing.Spawn(game, Us, UsForces.Major, SpawnHex(game, Us));
        Assert.Throws<InvalidOperationException>(() => Purchasing.Spawn(game, Us, UsForces.Major, SpawnHex(game, Us, 1)));

        var forward = MapLibrary.At(6, 8);
        game.State.Put(game.State[major.Id] with { Hex = forward });
        Assert.DoesNotContain(MapLibrary.At(7, 8), Purchasing.SpawnHexes(game, Us, UsForces.Riflemen));
        Purchasing.BuyUpgrade(game, major.Id, slot: 0); // spawn point
        Assert.Contains(MapLibrary.At(7, 8), Purchasing.SpawnHexes(game, Us, UsForces.Riflemen));
        Assert.DoesNotContain(MapLibrary.At(7, 8), Purchasing.SpawnHexes(game, Us, UsForces.WillysJeep));

        var spawned = Purchasing.Spawn(game, Us, UsForces.Riflemen, MapLibrary.At(7, 8));
        Assert.Equal(2, CommandPoints.Available(spawned));
        game.EndRound(); // bought in this round's Supply Phase: Slow applies to the next round
        Assert.Equal(2, CommandPoints.Available(game.State[spawned.Id]));
        game.EndRound();
        Assert.Equal(3, CommandPoints.Available(game.State[spawned.Id]));
    }

    [Fact]
    public void Infantry_can_spawn_into_an_empty_own_transport_in_the_spawn_area()
    {
        var game = NewGame();
        var kubel = Purchasing.Spawn(game, Ger, Wehrmacht.Kubelwagen, SpawnHex(game, Ger), HexDirection.West);
        var gren = Purchasing.Spawn(game, Ger, Wehrmacht.Grenadiers, kubel.Hex!.Value);
        Assert.Equal(kubel.Id, gren.CarriedBy);
        Assert.Equal(2, game.EconomyOf(Ger).FreeSpawns);
    }
}
