namespace CohBoardGame.Ai.Tests;

/// <summary>
/// OKW builds its tiers by converting a supply truck into the Tier Building (FAC-4): which truck, where and when, a
/// rebuild, and buying a truck to convert. DAK Infantry spawned into an SdKfz 250 that spawned the same round cost 2
/// Manpower less (FAC-7): the AI buys the half-track first and the Infantry into it.
/// </summary>
public class OkwDakTests
{
    private static readonly TeamId Us = TestBoard.Us;
    private static readonly TeamId Axis = TestBoard.Ger; // Team 2: Spawn Area on the right (q = 6), the Victory flag at (0, 0)

    private static HexCoord H(int q, int r) => TestBoard.H(q, r);

    /// <summary>The <see cref="TestBoard"/> map, the US against <paramref name="axis"/>, after the starting infantry.</summary>
    private static Game New(Faction axis)
    {
        var b = new MapBuilder("test");
        for (var q = -6; q <= 6; q++)
            for (var r = -6; r <= 6; r++)
                if (new HexCoord(q, r).Length <= 6)
                    b.AddHex(new HexCoord(q, r));
        b.SetSpawnArea(Us, H(-6, 0), H(-6, 1), H(-6, 2), H(-6, 3));
        b.SetSpawnArea(Axis, H(6, -3), H(6, -2), H(6, -1), H(6, 0));
        b.SetControlPoint(H(0, 0), ResourceType.Victory);
        var map = b.Build();
        var game = new Game(GameSetup.Create(new MapEntry("test", "Test", () => map, new ResourceAmounts(6, 6, 6)), Factions.Us, axis));
        foreach (var team in game.Setup.Teams)
            game.UpdateEconomy(team.Team, e => e with { FreeSpawns = 0 });
        return game;
    }

    private static readonly AiWeights Quiet = AiWeights.Default with { Noise = 0 };

    private static IReadOnlyList<(double Score, GameAction Action)> Scores(Game game, AiWeights? w = null) =>
        new PurchasePlanner(w ?? Quiet, new Random(1)).Scores(game, Axis);

    private static IReadOnlyList<(double Score, BuildTier Action)> Conversions(Game game, AiWeights? w = null) =>
        Scores(game, w).Where(s => s.Action is BuildTier { Truck: not null }).Select(s => (s.Score, (BuildTier)s.Action)).ToList();

    [Fact]
    public void Okw_converts_a_safe_truck_short_of_the_front_not_one_under_the_enemy_s_guns_or_one_in_the_spawn_area()
    {
        var game = New(Factions.Okw);
        TestBoard.Add(game, Us, UsForces.Riflemen, H(-1, 0));
        TestBoard.Add(game, Us, UsForces.Riflemen, H(-1, 1));
        TestBoard.Add(game, Us, UsForces.Sherman, H(-2, 1));
        var safe = TestBoard.Add(game, Axis, Okw.SupplyTruck, H(4, -2));
        var exposed = TestBoard.Add(game, Axis, Okw.SupplyTruck, H(0, -1));
        var home = TestBoard.Add(game, Axis, Okw.SupplyTruck, H(6, -1));

        var conversions = Conversions(game);
        double Of(Unit truck) => conversions.Single(c => c.Action.Truck == truck.Id).Score;
        Assert.True(Of(safe) > Of(exposed) && Of(safe) > Of(home), $"safe {Of(safe):F2}, exposed {Of(exposed):F2}, home {Of(home):F2}");

        var next = Assert.IsType<BuildTier>(new PurchasePlanner(Quiet, new Random(1)).Next(game, Axis));
        Assert.Equal(new BuildTier(Axis, 2, safe.Id), next);
    }

    [Fact]
    public void An_empty_truck_is_converted_before_a_loaded_one_whose_passenger_gets_out_where_it_may_retreat()
    {
        var game = New(Factions.Okw);
        var empty = TestBoard.Add(game, Axis, Okw.SupplyTruck, H(3, -1));
        var loaded = TestBoard.Add(game, Axis, Okw.SupplyTruck, H(3, -2)); // as far from the flag: the same site
        var volks = game.State.AddPassenger(Okw.Volksgrenadiers, game.Setup[Axis].Player, Axis, loaded.Id);

        var conversions = Conversions(game);
        var fromEmpty = conversions.Single(c => c.Action.Truck == empty.Id);
        var fromLoaded = conversions.Single(c => c.Action.Truck == loaded.Id);
        Assert.Equal(fromEmpty.Score - Quiet.TierUnload, fromLoaded.Score, 6);
        Assert.Null(fromEmpty.Action.UnloadTo);
        Assert.Contains(fromLoaded.Action.UnloadTo!.Value, Purchasing.UnloadHexes(game.State, volks));

        fromLoaded.Action.Apply(game);
        Assert.Equal(fromLoaded.Action.UnloadTo, game.State[volks.Id].Hex);
        Assert.Contains(game.State.Units, u => u.Profile == Okw.Battlegroup && u.Hex == H(3, -2));
    }

    [Fact]
    public void A_truck_in_the_spawn_area_waits_to_drive_forward_unless_the_new_tier_can_be_used_at_once()
    {
        var game = New(Factions.Okw);
        TestBoard.Add(game, Us, UsForces.Riflemen, H(-4, 1));
        TestBoard.Add(game, Axis, Okw.SupplyTruck, H(6, -1));

        game.UpdateEconomy(Axis, e => e with { Stockpile = game.Setup[Axis].Faction.Building(2).Cost }); // the building, nothing after it
        Assert.Empty(Conversions(game));

        game.UpdateEconomy(Axis, e => e with { Stockpile = new ResourceAmounts(6, 6, 6) }); // a Tier 2 unit can follow at once
        Assert.Single(Conversions(game));
    }

    [Fact]
    public void A_supply_truck_is_worth_more_while_no_truck_on_the_map_could_become_the_next_tier_building()
    {
        var game = New(Factions.Okw);
        TestBoard.Add(game, Us, UsForces.Riflemen, H(-4, 1));
        double Truck(double tierTruck) => Scores(game, Quiet with { TierTruck = tierTruck })
            .Single(s => s.Action is BuyUnit u && u.Unit == Okw.SupplyTruck.Name).Score;

        Assert.True(Truck(Quiet.TierTruck) > 1.1 * Truck(0) + 0.5, $"{Truck(Quiet.TierTruck):F2} vs {Truck(0):F2}");

        TestBoard.Add(game, Axis, Okw.SupplyTruck, H(3, -1)); // one is ready on a good site
        Assert.InRange(Truck(Quiet.TierTruck) / Truck(0), 0.95, 1.05); // only the purchase noise differs
    }

    [Fact]
    public void A_destroyed_battlegroup_is_rebuilt_from_a_truck_and_while_it_stands_the_next_truck_becomes_tier_3()
    {
        var game = New(Factions.Okw);
        game.UpdateEconomy(Axis, e => e with { Tier = 2 }); // Tier 2 is unlocked, its building is gone
        TestBoard.Add(game, Us, UsForces.Riflemen, H(-4, 1));
        var truck = TestBoard.Add(game, Axis, Okw.SupplyTruck, H(3, -1));
        var patient = Quiet with { TierPatience = 10 }; // build where it stands

        Assert.Contains(Conversions(game, patient), c => c.Action == new BuildTier(Axis, 2, truck.Id));

        TestBoard.Add(game, Axis, Okw.Battlegroup, H(4, -1));
        var conversions = Conversions(game, patient);
        Assert.DoesNotContain(conversions, c => c.Action.Tier == 2);
        Assert.Contains(conversions, c => c.Action == new BuildTier(Axis, 3, truck.Id));
    }

    [Fact]
    public void Dak_buys_the_half_track_first_and_spawns_infantry_into_it_for_2_manpower_less()
    {
        var game = New(Factions.Dak);
        game.UpdateEconomy(Axis, e => e with { Tier = 2, Stockpile = new ResourceAmounts(Manpower: 6) }); // 3 + 4 too much, 3 + 2 not
        foreach (var hex in new[] { H(-2, 0), H(-2, 1), H(-3, 2), H(-1, -1) })
            TestBoard.Add(game, Us, UsForces.Riflemen, hex);
        double HalfTrack(double discount) => Scores(game, Quiet with { SpawnDiscount = discount })
            .Single(s => s.Action is BuyUnit u && u.Unit == Dak.SdKfz250.Name).Score;
        Assert.True(HalfTrack(1) > Quiet.PurchaseThreshold && HalfTrack(0) < Quiet.PurchaseThreshold,
            $"{HalfTrack(1):F2} and {HalfTrack(0):F2} against {Quiet.PurchaseThreshold}"); // worth it for the Infantry to follow

        var planner = new PurchasePlanner(Quiet, new Random(1));
        var first = Assert.IsType<BuyUnit>(planner.Next(game, Axis));
        Assert.Equal(Dak.SdKfz250.Name, first.Unit);
        first.Apply(game);

        var second = Assert.IsType<BuyUnit>(planner.Next(game, Axis));
        Assert.Equal(first.Hex, second.Hex);
        Assert.Contains("for 2 Manpower", second.Apply(game).Text);
        Assert.Equal(1, game.EconomyOf(Axis).Stockpile.Manpower);
    }

    [Fact]
    public void Okw_and_dak_play_a_full_game_that_replays_exactly_with_okw_converting_a_truck()
    {
        const int seed = 5;
        var setup = GameSetup.Create(Maps.AcrossTheDon, Factions.Okw, Factions.Dak);
        var match = new Match(setup, new HeuristicAi(AiWeights.ForFaction(Factions.Okw.Name), seed),
            new HeuristicAi(AiWeights.ForFaction(Factions.Dak.Name), seed + 1), diceSeed: seed);

        var result = match.Play();

        Assert.True(result.Problems.Count == 0, string.Join("\n", result.Problems));
        Assert.True(result.Finished, $"no winner after {result.Rounds} rounds");
        Assert.Contains(match.History.Log, l => l.Action is BuildTier { Truck: not null });
        var replay = GameHistory.FromJson(match.History.ToJson(), out var problem);
        Assert.Null(problem);
        Assert.Equal(match.History.Log.Select(l => l.Text), replay.Log.Select(l => l.Text));
    }
}
