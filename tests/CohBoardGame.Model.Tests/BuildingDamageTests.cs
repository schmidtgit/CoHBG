using CohBoardGame.Model.Content;
using CohBoardGame.Model.Log;
using static CohBoardGame.Model.Tests.TestData;

namespace CohBoardGame.Model.Tests;

/// <summary>Building damage (BLD-4 to BLD-6) and bunkers (BLD-8).</summary>
public class BuildingDamageTests
{
    private static readonly TeamId Us = MapLibrary.Team1;
    private static readonly TeamId Ger = MapLibrary.Team2;

    /// <summary>Infantry with an HE die and a Flame die (no set-up, range 2).</summary>
    private static readonly UnitProfile Sappers = new()
    {
        Name = "Sappers", Type = UnitType.Infantry,
        BaseStats = new UnitStats { MaxHealth = 4, Range = 2, Attacks = [new(DamageType.HighExplosive), new(DamageType.Flame)] },
    };

    /// <summary>Infantry whose one HE die shells with HE Splash.</summary>
    private static readonly UnitProfile Grenadiers = new()
    {
        Name = "Splash Grenadiers", Type = UnitType.Infantry,
        BaseStats = new UnitStats { MaxHealth = 4, Range = 3, Attacks = [new(DamageType.HighExplosive)], Traits = UnitTraits.HeSplash },
    };

    private static readonly HexCoord House = H(1, 0);
    private static readonly HexCoord Bunker = H(1, 1);

    private static Game NewGame(bool buildingDamage = true)
    {
        var map = Hexagon(5).AddBuilding(StructureKind.Building, House).AddBuilding(StructureKind.Bunker, Bunker).Build();
        return new Game(GameSetup.Create(new MapEntry("test", "Test", () => map, default), Factions.Us, Factions.Wehrmacht)
            with { BuildingDamage = buildingDamage });
    }

    private static Unit Add(Game game, TeamId team, UnitProfile profile, HexCoord hex) =>
        game.State.AddUnit(profile, game.Setup[team].Player, team, hex);

    private static IReadOnlySet<HexCoord> Seen(Game game, TeamId team) => Visibility.SeenByTeam(game.State, team);

    [Fact]
    public void A_building_has_2_health_and_a_bunker_4()
    {
        var game = NewGame();
        Assert.Equal(2, Buildings.HealthLeft(game.State, House));
        Assert.Equal(4, Buildings.HealthLeft(game.State, Bunker));
        Assert.Null(Buildings.HealthLeft(game.State, H(0, 0)));
    }

    [Fact]
    public void He_and_flame_on_a_unit_inside_hit_the_building_whatever_its_defense_rolls()
    {
        var game = NewGame();
        var sappers = Add(game, Us, Sappers, H(-1, 0));
        var rifles = Add(game, Ger, Riflemen, House);

        // HE rolls 1 (I); the Riflemen's 3 building cover dice all block (HHH): they take only the Flame. The building
        // takes the HE and the Flame: 2, and falls.
        var report = DamagePhase.Resolve(game, [new Assignment(sappers.Id, rifles.Id)], new RecordedDice("IHHH"));

        Assert.Equal(1, report.Targets.Single().Roll.Damage);
        var hit = Assert.Single(report.BuildingsHit);
        Assert.Equal((House, 2, 0, true), (hit.Hex, hit.Damage, hit.HealthLeft, hit.Destroyed));
        Assert.Equal(rifles.Id, hit.MustLeave!.Id);
        Assert.Equal(StructureKind.DestroyedBuilding, game.State.StructureAt(House));
        Assert.True(game.State[rifles.Id].Has(UnitStatus.MustLeaveBuilding));
    }

    [Fact]
    public void Ai_and_ap_do_not_damage_buildings()
    {
        var game = NewGame();
        var rifles = Add(game, Us, Riflemen, H(-1, 0));
        var target = Add(game, Ger, Riflemen, House);

        var report = DamagePhase.Resolve(game, [new Assignment(rifles.Id, target.Id)], new RecordedDice("SSS"));

        Assert.Empty(report.BuildingsHit);
        Assert.Equal(2, Buildings.HealthLeft(game.State, House));
    }

    [Fact]
    public void A_visible_building_can_be_shot_directly_unless_an_enemy_the_team_can_target_is_inside()
    {
        var game = NewGame();
        var sappers = Add(game, Us, Sappers, H(-1, 0));
        var rifles = Add(game, Us, Riflemen, H(-2, 0));
        Assert.NotEmpty(Buildings.DiceAt(game.State, sappers, House, Seen(game, Us)));
        Assert.Empty(Buildings.DiceAt(game.State, rifles, House, Seen(game, Us))); // AI only: no damage to a building

        // HE rolls 1 (I), plus the Flame: 2.
        var report = DamagePhase.Resolve(game.Clone(), [new Assignment(sappers.Id, Hex: House)], new RecordedDice("I"));
        Assert.True(Assert.Single(report.BuildingsHit).Destroyed);

        Add(game, Ger, Riflemen, House);
        Assert.Empty(Buildings.DiceAt(game.State, sappers, House, Seen(game, Us)));
        Assert.Throws<InvalidOperationException>(() =>
            DamagePhase.Resolve(game.Clone(), [new Assignment(sappers.Id, Hex: House)], new RecordedDice("I")));
    }

    [Fact]
    public void He_splash_hits_every_building_in_its_area_once()
    {
        var game = NewGame();
        var shells = Add(game, Us, Grenadiers, H(-2, 0));

        // Shelling (0,0): the house at (1,0) is next to it. The die rolls 2 (H).
        var report = DamagePhase.Resolve(game, [new Assignment(shells.Id, Hex: H(0, 0))], new RecordedDice("H"));

        var hit = Assert.Single(report.BuildingsHit, b => b.Hex == House);
        Assert.Equal(2, hit.Damage);
        Assert.True(hit.Destroyed);
    }

    [Fact]
    public void The_unit_in_a_fallen_building_retreats_out_of_it_and_the_hex_gives_destroyed_building_cover()
    {
        var game = NewGame();
        var sappers = Add(game, Us, Sappers, H(-1, 0));
        var rifles = Add(game, Ger, Riflemen, House);
        new ResolveDamage([new Assignment(sappers.Id, rifles.Id)], "IHHH").Apply(game);
        Assert.Throws<InvalidOperationException>(() => new LeaveBuilding(rifles.Id).Apply(game)); // it has somewhere to go

        var to = Retreat.OutOfBuilding(game.State, game.State[rifles.Id]).First();
        new LeaveBuilding(rifles.Id, to).Apply(game);

        var left = game.State[rifles.Id];
        Assert.Equal(to, left.Hex);
        Assert.True(left.Has(UnitStatus.Retreating));
        Assert.False(left.Has(UnitStatus.MustLeaveBuilding));
        Assert.Equal(StructureKind.DestroyedBuilding.CoverDice(), game.State.StructureAt(House).CoverDice());
        Assert.Null(Buildings.HealthLeft(game.State, House)); // a destroyed building takes no more damage
    }

    [Fact]
    public void Infantry_in_a_bunker_add_an_ap_die_against_units_outside_until_it_falls()
    {
        var game = NewGame();
        var inside = Add(game, Us, Riflemen, Bunker);
        var outside = Add(game, Ger, Riflemen, H(2, 1));

        var dice = Combat.DiceAgainst(game.State, inside, outside, Seen(game, Us));
        Assert.Equal([DamageType.AntiInfantry, DamageType.ArmorPiercing], dice.Select(d => d.Type));

        // An enemy assaulting the bunker is inside it: no bonus against it.
        var assaulter = Add(game, Ger, Riflemen, H(1, 2));
        game.State.Put(game.State[assaulter.Id].With(UnitStatus.Assaulting, true) with { Hex = Bunker });
        Assert.Equal([DamageType.AntiInfantry], Combat.DiceAgainst(game.State, inside, game.State[assaulter.Id], Seen(game, Us)).Select(d => d.Type));

        Buildings.Destroy(game.State, Bunker, Retreat.OutOfBuilding(game.State, inside).First());
        var gone = Add(game, Us, Riflemen, Bunker);
        Assert.Equal([DamageType.AntiInfantry], Combat.DiceAgainst(game.State, gone, outside, Seen(game, Us)).Select(d => d.Type));
    }

    [Fact]
    public void A_game_saved_before_building_damage_replays_without_it()
    {
        var game = NewGame(buildingDamage: false);
        var sappers = Add(game, Us, Sappers, H(-1, 0));
        var rifles = Add(game, Ger, Riflemen, House);

        var report = DamagePhase.Resolve(game, [new Assignment(sappers.Id, rifles.Id)], new RecordedDice("IHHH"));

        Assert.Empty(report.BuildingsHit);
        Assert.Equal(StructureKind.Building, game.State.StructureAt(House));
    }

    [Fact]
    public void New_logs_are_format_2_and_format_1_logs_load_without_building_damage()
    {
        var history = new GameHistory(GameSetup.Create(Maps.AcrossTheDon, Factions.Us, Factions.Wehrmacht));
        var record = history.ToRecord();
        Assert.Equal(2, record.Version);
        Assert.True(record.ToSetup().BuildingDamage);
        Assert.False((record with { Version = 1 }).ToSetup().BuildingDamage);
        Assert.Equal(1, GameRecord.For((record with { Version = 1 }).ToSetup(), []).Version);
    }
}
