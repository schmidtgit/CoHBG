namespace CohBoardGame.Ai.Tests;

/// <summary>
/// Two weaknesses from a played game (the AI as Soviet): its SU-85 sat at its spawn for a whole round, because its
/// threat on flags was measured against Infantry only; and it hoarded Munitions and Fuel while short of Manpower,
/// because spending them was priced at full worth however much it had.
/// </summary>
public class ArmyAndSpendingTests
{
    private static readonly TeamId Ger = MapLibrary.Team1;
    private static readonly TeamId Sov = MapLibrary.Team2;
    private static readonly HexCoord Spawn = MapLibrary.At(12, 5);
    private static readonly HexCoord Forward = MapLibrary.At(10, 4);

    private static Game NewGame() => new(GameSetup.Create(Maps.AcrossTheDon, Factions.Wehrmacht, Factions.Soviet));

    /// <summary>How much moving the SU-85 up from its spawn adds to the Soviet presence on flags.</summary>
    private static double PresenceGain(AiWeights w, bool enemyTanks)
    {
        var game = NewGame();
        var state = game.State;
        var su85 = state.AddUnit(Soviet.Su85, new PlayerId(2), Sov, Spawn, HexDirection.West);
        state.AddUnit(Soviet.Conscripts, new PlayerId(2), Sov, MapLibrary.At(8, 5));
        state.AddUnit(Wehrmacht.Grenadiers, new PlayerId(1), Ger, MapLibrary.At(4, 5));
        state.AddUnit(enemyTanks ? Wehrmacht.PanzerIV : Wehrmacht.Grenadiers, new PlayerId(1), Ger, MapLibrary.At(5, 3), enemyTanks ? HexDirection.East : null);

        double Presence()
        {
            var terms = new Dictionary<string, double>();
            Evaluator.Score(game, Sov, w, breakdown: terms);
            return terms["presence"];
        }

        var before = Presence();
        new MoveUnit(su85.Id, Forward).Apply(game);
        Assert.Equal(Forward, game.State[su85.Id].Hex);
        return Presence() - before;
    }

    [Fact]
    public void A_tank_destroyer_moving_up_counts_for_the_tanks_it_faces()
    {
        var soviet = TestWeights.Soviet;
        var mixed = soviet with { ThreatMix = 1 };

        var againstTanks = PresenceGain(mixed, enemyTanks: true);
        var againstInfantry = PresenceGain(mixed, enemyTanks: false);
        var byInfantryDice = PresenceGain(soviet with { ThreatMix = 0 }, enemyTanks: true);

        Assert.True(againstTanks > 1.5 * againstInfantry, $"{againstTanks:0.00} against tanks, {againstInfantry:0.00} against infantry");
        Assert.True(againstTanks > 1.5 * byInfantryDice, $"{againstTanks:0.00} by the army, {byInfantryDice:0.00} by its dice against infantry");
    }

    /// <summary>
    /// The Soviet economy of the played game in mid-game (12 and 13 VP of 21): next to no Manpower, Fuel and Munitions
    /// piling up.
    /// </summary>
    private static Game ShortOfManpower()
    {
        var game = NewGame();
        var state = game.State;
        state.AddUnit(Soviet.ScoutCar, new PlayerId(2), Sov, MapLibrary.At(8, 5));
        state.AddUnit(Soviet.Conscripts, new PlayerId(2), Sov, MapLibrary.At(8, 3));
        state.AddUnit(Soviet.Conscripts, new PlayerId(2), Sov, MapLibrary.At(9, 6));
        state.AddUnit(Wehrmacht.Grenadiers, new PlayerId(1), Ger, MapLibrary.At(5, 4));
        state.AddUnit(Wehrmacht.Kubelwagen, new PlayerId(1), Ger, MapLibrary.At(6, 6));
        state.AddUnit(Wehrmacht.Mg42Team, new PlayerId(1), Ger, MapLibrary.At(4, 3));
        foreach (var team in game.Setup.Teams)
            game.UpdateEconomy(team.Team, e => e with { FreeSpawns = 0 });
        game.UpdateEconomy(Sov, e => e with { Stockpile = new ResourceAmounts(Manpower: 1, Fuel: 10, Munitions: 18, Victory: 12), Experience = 0 });
        game.UpdateEconomy(Ger, e => e with { Stockpile = e.Stockpile with { Victory = 13 } });
        return game;
    }

    [Fact]
    public void Resources_piling_up_cost_less_to_spend_and_scarce_ones_their_worth()
    {
        var game = ShortOfManpower();
        var soviet = TestWeights.Soviet;

        var prices = ResourcePrices.Of(game, Sov, soviet);

        Assert.Equal(1, prices.Manpower);
        Assert.InRange(prices.Munitions, 0.25, 0.5);
        Assert.True(prices.Fuel < 1);
        Assert.Equal(ResourcePrices.Full, ResourcePrices.Of(game, Sov, soviet with { SurplusPricing = 0 }));
    }

    [Fact]
    public void Short_of_manpower_the_ai_spends_its_spare_munitions()
    {
        var soviet = TestWeights.Soviet;

        var hoarding = new PurchasePlanner(soviet with { SurplusPricing = 0 }, new Random(1)).Next(ShortOfManpower(), Sov);
        var spending = new PurchasePlanner(soviet, new Random(1)).Next(ShortOfManpower(), Sov);

        // At full worth the Munitions stay unspent (it saves, or builds a Tier Building with its Manpower and Fuel).
        Assert.IsNotType<BuyUpgrade>(hoarding);
        var upgrade = Assert.IsType<BuyUpgrade>(spending);
        var game = ShortOfManpower();
        Assert.Equal(UpgradeKind.Munitions, game.State[upgrade.Unit].Profile.Upgrades[upgrade.Slot].Kind);
    }

    [Fact]
    public void A_unit_a_tier_up_is_within_reach_only_with_the_resources_for_its_tier_building_too()
    {
        var faction = Factions.Wehrmacht;
        var unit = faction.Units.First(p => p.Tier == 3);
        Assert.True(PurchasePlanner.WithinReach(faction, 3, default, unit, hasTruck: false)); // unlocked
        Assert.False(PurchasePlanner.WithinReach(faction, 2, unit.Cost + new ResourceAmounts(Fuel: 2), unit, hasTruck: false)); // Tier 3 costs 1 MP + 3 Fuel
        Assert.True(PurchasePlanner.WithinReach(faction, 2, unit.Cost + Factions.Tier3Cost, unit, hasTruck: false));
        Assert.False(PurchasePlanner.WithinReach(faction, 1, unit.Cost + Factions.Tier2Cost + Factions.Tier3Cost, unit, hasTruck: false)); // two tiers up

        // OKW builds its next tier by converting a supply truck: without one, no resources are enough.
        var okw = Factions.Okw;
        var tier3 = okw.Units.First(p => p.Tier == 3);
        Assert.False(PurchasePlanner.WithinReach(okw, 2, tier3.Cost + Factions.Tier3Cost, tier3, hasTruck: false));
        Assert.True(PurchasePlanner.WithinReach(okw, 2, tier3.Cost + Factions.Tier3Cost, tier3, hasTruck: true));
    }
}
