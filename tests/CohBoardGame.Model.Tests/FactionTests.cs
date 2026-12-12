using CohBoardGame.Model.Content;
using CohBoardGame.Model.Log;

namespace CohBoardGame.Model.Tests;

public class AllFactionsTests
{
    public static TheoryData<string> FactionNames() => new(Factions.All.Select(f => f.Name));

    private static Faction Get(string name) => Factions.All.Single(f => f.Name == name);

    [Theory]
    [MemberData(nameof(FactionNames))]
    public void Every_faction_has_three_tiers_and_units_with_distinct_counters(string name)
    {
        var faction = Get(name);
        Assert.Equal([1, 2, 3], faction.Buildings.Select(b => b.Tier));
        Assert.Equal(faction.Units.Count, faction.Units.Select(u => u.ShortName).Distinct().Count());
        Assert.All(faction.Units, u => Assert.Equal(name, u.Faction));
        Assert.All([1, 2, 3], tier => Assert.True(faction.Units.Count(u => u.Tier == tier) >= 3));
    }

    [Theory]
    [MemberData(nameof(FactionNames))]
    public void Every_unit_can_be_placed_and_every_upgrade_option_bought(string name)
    {
        foreach (var profile in Get(name).Units)
        {
            for (var slot = 0; slot < profile.Upgrades.Length; slot++)
            {
                for (var option = 0; option < profile.Upgrades[slot].Options.Length; option++)
                {
                    var s = new GameState(TestData.Hexagon(2).Build());
                    var unit = s.AddUnit(profile, TestData.P1, TestData.Team1, TestData.H(0, 0),
                        profile.Type.HasPermanentFacing() ? HexDirection.East : null);
                    var upgraded = unit.Purchase(slot, option);
                    s.Put(upgraded);
                    Assert.True(upgraded.Health >= 1 && upgraded.Stats.Range >= upgraded.Stats.MinRange - 1);
                }
            }
        }
    }
}

public class NewMechanicsTests
{
    private static Game NewGame(Faction team1, Faction team2) => new(GameSetup.Create(Maps.AcrossTheDon, team1, team2));

    private static readonly TeamId T1 = MapLibrary.Team1;
    private static readonly TeamId T2 = MapLibrary.Team2;

    private static HexCoord SpawnHex(Game game, TeamId team, int index = 0) =>
        game.State.Map.SpawnArea(team).OrderBy(h => h.R).ElementAt(index);

    private static Unit Place(Game game, TeamId team, UnitProfile profile, HexCoord hex, int spawnedInRound = 0)
    {
        var unit = game.State.AddUnit(profile, game.Setup[team].Player, team, hex,
            profile.Type.HasPermanentFacing() ? HexDirection.East : null) with { SpawnedInRound = spawnedInRound };
        game.State.Put(unit);
        return unit;
    }

    [Fact]
    public void British_emplacements_are_built_next_to_infantry_with_a_wrench_one_per_wrench_per_round()
    {
        var game = NewGame(Factions.British, Factions.Wehrmacht);
        game.UpdateEconomy(T1, e => e with { Tier = 2 });
        var section = Place(game, T1, British.InfantrySection, MapLibrary.At(2, 3));
        var vickers = Place(game, T1, British.VickersMg, MapLibrary.At(2, 7)); // no wrench

        var hexes = Purchasing.SpawnHexes(game, T1, British.MortarEmplacement);
        Assert.Equal(6, hexes.Count);
        Assert.All(hexes, h => Assert.Equal(1, h.DistanceTo(section.Hex!.Value)));
        Assert.DoesNotContain(MapLibrary.At(0, 1), hexes); // not in the spawn area

        var mortar = Purchasing.Spawn(game, T1, British.MortarEmplacement, MapLibrary.At(3, 3));
        Assert.True(mortar.Has(UnitStatus.NoFire));
        Assert.Equal(1, game.State[section.Id].ConstructionsThisRound);
        Assert.Empty(Purchasing.SpawnHexes(game, T1, British.BoforsEmplacement)); // wrench used this round
        Assert.Equal([MapLibrary.At(3, 3)], Movement.RangeOf(game.State, game.State[mortar.Id]).Destinations.Keys);

        game.EndRound();
        Assert.NotEmpty(Purchasing.SpawnHexes(game, T1, British.BoforsEmplacement));
    }

    [Fact]
    public void Infantry_cannot_build_in_the_round_they_spawned()
    {
        var game = NewGame(Factions.British, Factions.Wehrmacht);
        game.UpdateEconomy(T1, e => e with { Tier = 2, FreeSpawns = 0 }); // bought, not a starting unit
        Purchasing.Spawn(game, T1, British.InfantrySection, SpawnHex(game, T1));
        Assert.Empty(Purchasing.SpawnHexes(game, T1, British.MortarEmplacement));
    }

    [Fact]
    public void Starting_infantry_may_build_an_emplacement_in_round_1s_supply_phase_even_after_moving()
    {
        // Owner (2026-12-12): the starting Infantry Section moved with all its CP, then builds a Mortar Emplacement.
        var game = NewGame(Factions.British, Factions.Wehrmacht);
        var section = Purchasing.Spawn(game, T1, British.InfantrySection, SpawnHex(game, T1));
        game.State.Put(game.State[section.Id] with { CpSpent = 3 });
        game.UpdateEconomy(T1, e => e with { Tier = 2 });

        Assert.Equal(1, game.Round);
        Assert.NotEmpty(Purchasing.SpawnHexes(game, T1, British.MortarEmplacement));
    }

    [Fact]
    public void Okw_converts_a_supply_truck_into_its_tier_building_which_is_a_spawn_point()
    {
        var game = NewGame(Factions.Us, Factions.Okw);
        var truck = Place(game, T2, Okw.SupplyTruck, MapLibrary.At(8, 5 - 1));
        var pios = game.State.AddPassenger(Okw.Sturmpioneers, game.Setup[T2].Player, T2, truck.Id);

        Assert.Throws<InvalidOperationException>(() => Purchasing.BuildNextTier(game, T2)); // needs a truck
        Assert.Throws<InvalidOperationException>(() => Purchasing.BuildNextTier(game, T2, truck.Id)); // and where the passenger goes
        var exit = MapLibrary.At(9, 3);
        Assert.Contains(exit, Purchasing.UnloadHexes(game.State, pios));
        Purchasing.BuildNextTier(game, T2, truck.Id, unloadTo: exit);

        Assert.Equal(2, game.EconomyOf(T2).Tier);
        Assert.False(game.State.TryGetUnit(truck.Id, out _));
        var battlegroup = game.State.HolderAt(truck.Hex!.Value)!;
        Assert.Equal(Okw.Battlegroup, battlegroup.Profile);
        var unloaded = game.State[pios.Id];
        Assert.True(unloaded.Hex == exit && unloaded.Has(UnitStatus.Retreating));

        // Tier 2 units may spawn next to it, Slowed for their first round.
        var hexes = Purchasing.SpawnHexes(game, T2, Okw.Luchs);
        var next = battlegroup.Hex!.Value.Neighbors().First(hexes.Contains);
        var luchs = Purchasing.Spawn(game, T2, Okw.Luchs, next, HexDirection.West);
        Assert.True(luchs.Has(UnitStatus.Slowed));
        Assert.DoesNotContain(next, Purchasing.SpawnHexes(game, T2, Okw.Obersoldaten).Where(h => h == next)); // tier 3 not here

        // Destroyed: the tier stays, and another truck may rebuild it.
        game.State.Remove(battlegroup.Id);
        Assert.Contains(Factions.Okw.Building(2), Purchasing.RebuildableBuildings(game, T2));
        Assert.True(Purchasing.IsUnlocked(game, T2, Okw.Luchs));
    }

    [Fact]
    public void Sturmpioneers_build_flak_guns_for_4_munitions_each_one_per_wrench_per_round()
    {
        var game = NewGame(Factions.Us, Factions.Okw);
        var pios = Place(game, T2, Okw.Sturmpioneers, MapLibrary.At(8, 4));
        Place(game, T2, Okw.Volksgrenadiers, MapLibrary.At(4, 6)); // no Flak Gun ability
        var hexes = Purchasing.SpawnHexes(game, T2, Okw.FlakGun);
        Assert.All(hexes, h => Assert.Equal(1, h.DistanceTo(pios.Hex!.Value)));

        var before = game.EconomyOf(T2).Stockpile.Munitions;
        Purchasing.Spawn(game, T2, Okw.FlakGun, hexes.First());
        Purchasing.Spawn(game, T2, Okw.FlakGun, Purchasing.SpawnHexes(game, T2, Okw.FlakGun).First());
        Assert.Equal(before - 8, game.EconomyOf(T2).Stockpile.Munitions);
        Assert.Empty(Purchasing.SpawnHexes(game, T2, Okw.FlakGun)); // both wrenches used this round

        game.EndRound();
        Assert.NotEmpty(Purchasing.SpawnHexes(game, T2, Okw.FlakGun)); // and again next round
    }

    [Fact]
    public void Sdkfz_250_makes_infantry_spawned_into_it_cheaper_on_its_first_round()
    {
        var game = NewGame(Factions.Us, Factions.Dak);
        game.UpdateEconomy(T2, e => e with { Tier = 2, FreeSpawns = 0 });
        var halftrack = Purchasing.Spawn(game, T2, Dak.SdKfz250, SpawnHex(game, T2));
        var before = game.EconomyOf(T2).Stockpile;
        Purchasing.Spawn(game, T2, Dak.AssaultGrenadiers, halftrack.Hex!.Value);
        Assert.Equal(before.Manpower - 2, game.EconomyOf(T2).Stockpile.Manpower);
    }

    [Fact]
    public void Sdkfz_250_discount_needs_a_half_track_that_spawned_this_round()
    {
        var game = NewGame(Factions.Us, Factions.Dak);
        game.UpdateEconomy(T2, e => e with { Tier = 2, FreeSpawns = 0 });
        var hex = SpawnHex(game, T2);
        var full = Dak.AssaultGrenadiers.Cost;
        Assert.Equal(full, Purchasing.PriceOf(game, T2, Dak.AssaultGrenadiers, hex)); // no half-track there

        var halftrack = Purchasing.Spawn(game, T2, Dak.SdKfz250, hex);
        Assert.Equal(full - new ResourceAmounts(Manpower: 2), Purchasing.PriceOf(game, T2, Dak.AssaultGrenadiers, hex));
        Assert.Equal(full, Purchasing.PriceOf(game, T2, Dak.AssaultGrenadiers, SpawnHex(game, T2, 1))); // only into the half-track

        game.EndRound();
        Assert.Equal(full, Purchasing.PriceOf(game, T2, Dak.AssaultGrenadiers, halftrack.Hex!.Value)); // a round later: full price
    }

    [Fact]
    public void The_half_track_discount_is_logged_and_replays()
    {
        var history = new GameHistory(GameSetup.Create(Maps.AcrossTheDon, Factions.Us, Factions.Dak));
        var spawn = history.Game.State.Map.SpawnArea(T2).OrderBy(h => h.R).ToList();
        for (var i = 0; i < Game.StartingInfantry; i++)
            history.Do(new BuyUnit(T2, Dak.AssaultGrenadiers.Name, spawn[i])); // the free starting infantry
        history.Do(new SetTier(T2, 2));
        history.Do(new BuyUnit(T2, Dak.SdKfz250.Name, spawn[3]));
        var before = history.Game.EconomyOf(T2).Stockpile;

        var outcome = history.Do(new BuyUnit(T2, Dak.AssaultGrenadiers.Name, spawn[3]));

        Assert.Contains("for 2 Manpower", outcome.Text);
        Assert.Equal(before.Manpower - 2, history.Game.EconomyOf(T2).Stockpile.Manpower);
        var replay = GameHistory.FromJson(history.ToJson(), out var problem);
        Assert.Null(problem);
        Assert.Equal(history.Game.EconomyOf(T2), replay.Game.EconomyOf(T2));
    }

    [Fact]
    public void Mortar_halftrack_upgrade_drops_its_passenger_and_must_set_up()
    {
        var game = NewGame(Factions.Us, Factions.Dak);
        var halftrack = Place(game, T2, Dak.SdKfz250, MapLibrary.At(8, 4));
        var gren = game.State.AddPassenger(Dak.AssaultGrenadiers, game.Setup[T2].Player, T2, halftrack.Id);

        Assert.Equal(gren.Id, Purchasing.PassengerDisplacedBy(game, halftrack.Id, slot: 1)!.Id);
        Assert.Null(Purchasing.PassengerDisplacedBy(game, halftrack.Id, slot: 0));
        Assert.Throws<InvalidOperationException>(() => Purchasing.BuyUpgrade(game, halftrack.Id, slot: 1, unloadTo: MapLibrary.At(0, 0)));

        var exit = MapLibrary.At(7, 4);
        var mortar = Purchasing.BuyUpgrade(game, halftrack.Id, slot: 1, unloadTo: exit);
        Assert.False(mortar.Stats.Has(UnitTraits.Transport));
        Assert.True(mortar.RequiresSetUp && !mortar.IsSetUp);
        Assert.Equal((4, 2), (mortar.Stats.Range, mortar.Stats.MinRange));
        Assert.Equal(exit, game.State[gren.Id].Hex);

        var setUp = WeaponTeams.SetUp(game.State, mortar, HexDirection.West);
        Assert.True(Attacks.CanFire(setUp));
        Assert.Equal([setUp.Hex!.Value], Movement.RangeOf(game.State, setUp).Destinations.Keys);
    }

    [Fact]
    public void The_88_sets_up_like_a_weapon_team_and_its_upgrade_removes_slow()
    {
        var game = NewGame(Factions.Us, Factions.Dak);
        var flak = Place(game, T2, Dak.Flak88, MapLibrary.At(8, 4));
        Assert.True(flak.Has(UnitStatus.NoFire) && flak.RequiresSetUp);
        Assert.Equal(3, CommandPoints.Available(flak)); // 2 CP (Slow) + Speed Die

        var upgraded = Purchasing.BuyUpgrade(game, flak.Id, slot: 1);
        Assert.Equal((4, 0), (upgraded.Stats.MaxHealth, upgraded.Stats.Slow));
    }
}
