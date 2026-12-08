using CohBoardGame.Model.Content;
using CohBoardGame.Model.Log;
using static CohBoardGame.Model.Tests.TestData;

namespace CohBoardGame.Model.Tests;

/// <summary>Retreats (RET), a failed Assault (ASL-5) and a destroyed building (BLD-6), as the owner ruled them.</summary>
public class RetreatTests
{
    private static readonly TeamId Us = MapLibrary.Team1;
    private static readonly TeamId Ger = MapLibrary.Team2;

    /// <summary>A US vs Wehrmacht game on a hexagon of radius 5 around (0,0), changed by <paramref name="map"/>.</summary>
    private static GameHistory NewHistory(Func<MapBuilder, MapBuilder>? map = null)
    {
        var built = (map ?? (b => b))(Hexagon(5)).Build();
        return new GameHistory(GameSetup.Create(new MapEntry("test", "Test", () => built, default), Factions.Us, Factions.Wehrmacht));
    }

    private static Unit Add(GameHistory history, TeamId team, UnitProfile profile, HexCoord hex)
    {
        history.Do(new PlaceUnit(team, profile.Name, hex, profile.Type == UnitType.HeavyVehicle ? HexDirection.West : null));
        return history.Game.State.HolderAt(hex)!;
    }

    private static IEnumerable<HexCoord> Ring(HexCoord center, int radius) =>
        Hexagon(5).Build().Tiles.Select(t => t.Coord).Where(h => h.DistanceTo(center) == radius);

    /// <summary>The Team 1 Spawn Area: the two westernmost columns of the hexagon.</summary>
    private static MapBuilder WithSpawnArea(MapBuilder b) =>
        b.SetSpawnArea(Us, Hexagon(5).Build().Tiles.Select(t => t.Coord).Where(h => h.Q <= -4).ToArray());

    // ------------------------------------------------------------------ failed Assault: one hex

    [Fact]
    public void A_failed_assault_retreats_one_hex_to_an_empty_neighbour_the_player_picks()
    {
        var history = NewHistory();
        Add(history, Ger, Wehrmacht.Grenadiers, H(0, 0));
        var rifles = Add(history, Us, UsForces.Riflemen, H(-1, 0));
        history.Do(new MoveUnit(rifles.Id, H(0, 0)));
        var assaulting = history.Game.State[rifles.Id];

        Assert.Equal(H(0, 0).Neighbors().ToHashSet(), Retreat.AfterFailedAssault(history.Game.State, assaulting));
        Assert.Throws<InvalidOperationException>(() => history.Do(new ResolveAssault(rifles.Id)));          // must choose
        Assert.Throws<InvalidOperationException>(() => history.Do(new ResolveAssault(rifles.Id, H(-2, 0)))); // two hexes back

        var outcome = history.Do(new ResolveAssault(rifles.Id, H(-1, 0)));

        var after = history.Game.State[rifles.Id];
        Assert.Equal((H(-1, 0), true, false), (after.Hex!.Value, after.Has(UnitStatus.Retreating), after.Has(UnitStatus.Assaulting)));
        Assert.Contains("assault failed: retreated to", outcome.Text);
    }

    [Fact]
    public void A_failed_assaulter_with_every_neighbour_taken_goes_to_the_nearest_empty_hexes()
    {
        var history = NewHistory();
        Add(history, Ger, Wehrmacht.Grenadiers, H(0, 0));
        var rifles = Add(history, Us, UsForces.Riflemen, H(-1, 0));
        history.Do(new MoveUnit(rifles.Id, H(0, 0)));
        foreach (var hex in H(0, 0).Neighbors())
            Add(history, Us, UsForces.Riflemen, hex);

        var options = Retreat.AfterFailedAssault(history.Game.State, history.Game.State[rifles.Id]);

        Assert.Equal(Ring(H(0, 0), 2).ToHashSet(), options);
    }

    [Fact]
    public void A_vehicle_whose_assault_failed_also_goes_back_one_hex_but_never_into_a_building()
    {
        var history = NewHistory(b => b.AddBuilding(StructureKind.Building, H(-1, 0)));
        Add(history, Ger, Wehrmacht.Grenadiers, H(0, 0));
        var jeep = Add(history, Us, UsForces.WillysJeep, H(1, 0));
        history.Do(new MoveUnit(jeep.Id, H(0, 0)));

        var options = Retreat.AfterFailedAssault(history.Game.State, history.Game.State[jeep.Id]);

        Assert.Equal(H(0, 0).Neighbors().Where(h => h != H(-1, 0)).ToHashSet(), options);
    }

    // ------------------------------------------------------------------ full retreat: up to six hexes, ends at a Retreat Point

    [Fact]
    public void A_retreat_moves_up_to_six_hexes()
    {
        var history = NewHistory();
        var rifles = Add(history, Us, UsForces.Riflemen, H(5, 0));

        var options = Retreat.Destinations(history.Game.State, rifles);

        Assert.Contains(H(-1, 0), options);       // six hexes
        Assert.DoesNotContain(H(-2, 0), options); // seven
    }

    [Fact]
    public void A_retreat_ends_when_it_reaches_the_spawn_area()
    {
        var history = NewHistory(WithSpawnArea);
        var rifles = Add(history, Us, UsForces.Riflemen, H(-1, 0));

        var options = Retreat.Destinations(history.Game.State, rifles);

        Assert.Contains(H(-2, 0), options);
        Assert.Contains(H(-4, 0), options);                // the first Spawn Area hex on the way
        Assert.DoesNotContain(options, h => h.Q == -5);  // never past it
        Assert.True(Retreat.Points(history.Game.State, Us).Contains(H(-4, 0)));
    }

    [Fact]
    public void A_retreat_passes_through_a_spawn_area_hex_it_cannot_stop_on()
    {
        var history = NewHistory(WithSpawnArea);
        var rifles = Add(history, Us, UsForces.Riflemen, H(-1, 0));
        Add(history, Us, UsForces.Riflemen, H(-4, 0)); // taken

        var options = Retreat.Destinations(history.Game.State, rifles);

        Assert.DoesNotContain(H(-4, 0), options);
        Assert.Contains(H(-5, 0), options);       // through the taken hex
        Assert.Contains(H(-5, 1), options);
        Assert.DoesNotContain(H(-5, 3), options); // only past free Spawn Area hexes
    }

    [Fact]
    public void A_retreat_ends_next_to_an_allied_retreat_point_unit_and_goes_past_it_only_around()
    {
        var history = NewHistory(b => b.AddBuilding(StructureKind.Building, H(1, -1)));
        var rifles = Add(history, Us, UsForces.Riflemen, H(2, 0));
        Assert.Contains(H(-4, 0), Retreat.Destinations(history.Game.State, rifles)); // six hexes straight west

        var major = Add(history, Us, UsForces.Major, H(0, -1));
        var points = Retreat.Points(history.Game.State, Us);
        var options = Retreat.Destinations(history.Game.State, rifles);

        Assert.Equal(new[] { H(1, -2), H(0, -2), H(-1, -1), H(-1, 0), H(0, 0) }.ToHashSet(), points); // not the building
        Assert.Contains(H(0, 0), options);           // stops next to the Major
        Assert.DoesNotContain(H(-4, 0), options);    // the only six-hex way passes him
        Assert.Contains(H(-2, 0), options);          // reached around him
        Assert.Empty(Retreat.Points(history.Game.State, Us, except: major.Id));
    }

    [Fact]
    public void Enemy_and_retreating_retreat_point_units_give_no_retreat_point()
    {
        var history = NewHistory();
        var major = Add(history, Us, UsForces.Major, H(0, -1));
        Assert.Empty(Retreat.Points(history.Game.State, Ger));

        history.Do(new SetStatus(major.Id, UnitStatus.Retreating, true));

        Assert.Empty(Retreat.Points(history.Game.State, Us));
    }

    [Fact]
    public void A_unit_retreats_once_a_round()
    {
        var history = NewHistory();
        var rifles = Add(history, Us, UsForces.Riflemen, H(3, 0));
        history.Do(new RetreatUnit(rifles.Id, H(0, 0)));

        Assert.False(Retreat.CanRetreat(history.Game.State[rifles.Id]));
        var refused = Assert.Throws<InvalidOperationException>(() => history.Do(new RetreatUnit(rifles.Id, H(-3, 0))));
        Assert.Contains("already retreating", refused.Message);

        history.Do(new EndRound());
        history.Do(new RetreatUnit(rifles.Id, H(-3, 0)));
        Assert.Equal(H(-3, 0), history.Game.State[rifles.Id].Hex);
    }

    // ------------------------------------------------------------------ destroyed building: one hex, out of it

    [Fact]
    public void The_unit_in_a_destroyed_building_hex_retreats_one_hex_out_of_the_building()
    {
        var history = NewHistory(b => b.AddBuilding(StructureKind.Building, H(0, 0), H(1, 0)));
        var gren = Add(history, Ger, Wehrmacht.Grenadiers, H(0, 0));

        var options = Retreat.OutOfBuilding(history.Game.State, gren);
        Assert.Equal(H(0, 0).Neighbors().Where(h => h != H(1, 0)).ToHashSet(), options); // not the barn's other hex
        Assert.Throws<InvalidOperationException>(() => history.Do(new DestroyBuilding(H(0, 0))));          // must choose
        Assert.Throws<InvalidOperationException>(() => history.Do(new DestroyBuilding(H(0, 0), H(1, 0)))); // still in it
        Assert.Throws<InvalidOperationException>(() => history.Do(new DestroyBuilding(H(0, 0), H(-2, 0)))); // two hexes

        var outcome = history.Do(new DestroyBuilding(H(0, 0), H(-1, 0)));

        var s = history.Game.State;
        Assert.Equal(StructureKind.DestroyedBuilding, s.StructureAt(H(0, 0)));
        Assert.Equal(StructureKind.Building, s.StructureAt(H(1, 0)));
        Assert.NotEqual(s.BuildingAt(H(0, 0)), s.BuildingAt(H(1, 0))); // a building of its own now
        var after = s[gren.Id];
        Assert.Equal((H(-1, 0), true), (after.Hex!.Value, after.Has(UnitStatus.Retreating)));
        Assert.Contains("destroyed", outcome.Text);
        Assert.Contains("retreated out of it to", outcome.Text);
    }

    [Fact]
    public void A_set_up_weapon_team_packs_up_when_its_building_falls()
    {
        var history = NewHistory(b => b.AddBuilding(StructureKind.Building, H(0, 0)));
        var mg = Add(history, Ger, Wehrmacht.Mg42Team, H(0, 0));
        history.Do(new SetUpUnit(mg.Id, HexDirection.West));
        Assert.True(history.Game.State[mg.Id].IsSetUp);

        history.Do(new DestroyBuilding(H(0, 0), H(1, 0)));

        Assert.Equal((H(1, 0), false, true), (history.Game.State[mg.Id].Hex!.Value, history.Game.State[mg.Id].IsSetUp,
            history.Game.State[mg.Id].Has(UnitStatus.Retreating)));
    }

    [Fact]
    public void Destroying_needs_an_intact_building_and_a_retreat_only_when_someone_is_inside()
    {
        var history = NewHistory(b => b.AddBuilding(StructureKind.Building, H(0, 0)));
        Assert.Throws<InvalidOperationException>(() => history.Do(new DestroyBuilding(H(2, 0))));        // no building
        Assert.Throws<InvalidOperationException>(() => history.Do(new DestroyBuilding(H(0, 0), H(1, 0)))); // nobody inside

        history.Do(new DestroyBuilding(H(0, 0)));

        Assert.Equal(StructureKind.DestroyedBuilding, history.Game.State.StructureAt(H(0, 0)));
        var again = Assert.Throws<InvalidOperationException>(() => history.Do(new DestroyBuilding(H(0, 0))));
        Assert.Contains("already destroyed", again.Message);
    }

    [Fact]
    public void A_unit_with_nowhere_to_go_stays_for_the_player_to_move_by_hand()
    {
        var built = Hexagon(1).AddBuilding(StructureKind.Building, H(0, 0)).Build();
        var history = new GameHistory(GameSetup.Create(new MapEntry("tiny", "Tiny", () => built, default), Factions.Us, Factions.Wehrmacht));
        var gren = Add(history, Ger, Wehrmacht.Grenadiers, H(0, 0));
        foreach (var hex in H(0, 0).Neighbors())
            Add(history, Us, UsForces.Riflemen, hex);

        var outcome = history.Do(new DestroyBuilding(H(0, 0)));

        Assert.Equal(StructureKind.DestroyedBuilding, history.Game.State.StructureAt(H(0, 0)));
        Assert.Equal((H(0, 0), false), (history.Game.State[gren.Id].Hex!.Value, history.Game.State[gren.Id].Has(UnitStatus.Retreating)));
        Assert.Contains("nowhere to retreat", outcome.Text);
    }

    [Fact]
    public void An_assault_on_a_building_that_falls_is_won_once_the_defender_has_retreated()
    {
        var history = NewHistory(b => b.AddBuilding(StructureKind.Building, H(0, 0)));
        var gren = Add(history, Ger, Wehrmacht.Grenadiers, H(0, 0));
        var rifles = Add(history, Us, UsForces.Riflemen, H(-1, 0));
        history.Do(new MoveUnit(rifles.Id, H(0, 0)));

        history.Do(new DestroyBuilding(H(0, 0), H(1, 0)));

        Assert.Equal(H(1, 0), history.Game.State[gren.Id].Hex);
        Assert.True(Movement.AssaultWon(history.Game.State, history.Game.State[rifles.Id]));
        history.Do(new ResolveAssault(rifles.Id));
        Assert.Equal(rifles.Id, history.Game.State.HolderAt(H(0, 0))!.Id);
    }

    [Fact]
    public void A_destroyed_building_and_its_retreat_replay_from_the_saved_log()
    {
        var history = NewHistory(b => b.AddBuilding(StructureKind.Building, H(0, 0)));
        var gren = Add(history, Ger, Wehrmacht.Grenadiers, H(0, 0));
        history.Do(new DestroyBuilding(H(0, 0), H(0, 1)));

        var record = history.ToRecord();
        var replay = new GameHistory(history.Setup);
        foreach (var logged in GameRecord.FromJson(record.ToJson()).Actions)
            replay.Do(logged.Action);

        Assert.Equal(StructureKind.DestroyedBuilding, replay.Game.State.StructureAt(H(0, 0)));
        Assert.Equal(H(0, 1), replay.Game.State[gren.Id].Hex);
    }
}
