using CohBoardGame.Model.Content;
using CohBoardGame.Model.Log;
using static CohBoardGame.Model.Tests.TestData;

namespace CohBoardGame.Model.Tests;

public class CombatOddsTests
{
    [Fact]
    public void Unopposed_direct_damage_always_lands()
    {
        var odds = Combat.Odds(new DefensePool(Flame: 0, Direct: 3, HeDice: 0, HeResisted: false, ResistedDirect: 0, StaticDice: 0));
        Assert.Equal(1, odds[3], 6);
    }

    [Fact]
    public void A_resisted_die_is_blocked_two_times_in_three()
    {
        var odds = Combat.Odds(new DefensePool(0, Direct: 1, 0, false, ResistedDirect: 1, 0));
        Assert.Equal(2.0 / 3, odds[0], 6);
        Assert.Equal(1.0 / 3, odds[1], 6);
    }

    [Fact]
    public void An_he_die_misses_hits_or_crits()
    {
        var odds = Combat.Odds(new DefensePool(0, 0, HeDice: 1, false, 0, 0));
        Assert.Equal([2.0 / 6, 3.0 / 6, 1.0 / 6], odds.Select(p => Math.Round(p, 6)).ToArray(), (a, b) => Math.Abs(a - b) < 1e-6);
    }

    [Fact]
    public void Flame_ignores_defense()
    {
        var odds = Combat.Odds(new DefensePool(Flame: 2, 0, 0, false, 0, StaticDice: 3));
        Assert.Equal(1, odds[2], 6);
        Assert.Equal(1, odds.Sum(), 6);
    }

    [Fact]
    public void Rolls_use_the_dice_in_order_he_first_then_defense()
    {
        // HE crit (H) = 2, plus 1 direct = 3 to block; two static dice: S fails, A blocks.
        var pool = new DefensePool(0, Direct: 1, HeDice: 1, false, 0, StaticDice: 2);
        var roll = Combat.Roll(pool, new RecordedDice("HSA"));
        Assert.Equal(new DamageRoll(Damage: 2, Blocked: 1, DefenseDice: 2, HeDamage: 2), roll);
    }

    [Fact]
    public void Dice_letters_round_trip()
    {
        foreach (var face in DamageDie.Faces)
            Assert.Equal(face, DiceText.Face(DiceText.Letter(face)));
        Assert.Throws<FormatException>(() => DiceText.Face('x'));
    }
}

public class DamagePhaseTests
{
    private static readonly TeamId Us = MapLibrary.Team1;
    private static readonly TeamId Ger = MapLibrary.Team2;

    private static Game NewGame(Func<MapBuilder, MapBuilder>? map = null)
    {
        var built = (map ?? (b => b))(Hexagon(5)).Build();
        return new Game(GameSetup.Create(new MapEntry("test", "Test", () => built, default), Factions.Us, Factions.Wehrmacht));
    }

    private static Unit Add(Game game, TeamId team, UnitProfile profile, HexCoord hex, HexDirection? facing = null) =>
        game.State.AddUnit(profile, game.Setup[team].Player, team, hex, facing);

    private static Unit SetUp(Game game, Unit unit, HexDirection facing)
    {
        var set = unit.With(UnitStatus.NoFire, false) with { Facing = facing };
        game.State.Put(set);
        return set;
    }

    private static IReadOnlySet<HexCoord> Seen(Game game, TeamId team) => Visibility.SeenByTeam(game.State, team);

    [Fact]
    public void Every_die_a_unit_places_counts_even_when_its_dice_are_alike()
    {
        // An AT Gun's two AP dice destroy a Kubelwagen (2 health, no resistance to AP, no defense dice), and a Sherman's
        // two AI dice, aimed on their own, destroy Grenadiers with 2 health in the open: nothing is rolled.
        var game = NewGame();
        var at = SetUp(game, Add(game, Us, UsForces.AtGun, H(0, 0)), HexDirection.East);
        var kubelwagen = Add(game, Ger, Wehrmacht.Kubelwagen, H(1, 0));
        var sherman = Add(game, Us, UsForces.Sherman, H(0, 1), HexDirection.East);
        var grens = Add(game, Ger, Wehrmacht.Grenadiers, H(1, 1));
        game.State.Put(grens with { Health = 2 });

        var report = DamagePhase.Resolve(game, [
            new Assignment(at.Id, kubelwagen.Id),
            new Assignment(sherman.Id, grens.Id, DamageType.AntiInfantry),
        ], new RecordedDice(""));

        Assert.Equal(2, report.Targets.Single(t => t.Target.Id == kubelwagen.Id).Pool.Direct);
        Assert.Equal(2, report.Targets.Single(t => t.Target.Id == grens.Id).Pool.Direct);
        Assert.Equal(2, report.Destroyed.Count);
    }

    [Fact]
    public void A_target_immune_to_all_the_dice_cannot_be_targeted()
    {
        // DMG-7: Riflemen (AI only) can't shoot a Panzer IV, nor a Sherman aiming only its AI; the Sherman's whole pool
        // can (its AP hurts), its AI dice going along and doing nothing.
        var game = NewGame();
        var riflemen = Add(game, Us, UsForces.Riflemen, H(0, 0));
        var sherman = Add(game, Us, UsForces.Sherman, H(0, 1), HexDirection.East);
        var panzer = Add(game, Ger, Wehrmacht.PanzerIV, H(1, 0), HexDirection.West);
        var seen = Seen(game, Us);

        Assert.Empty(Combat.DiceAgainst(game.State, riflemen, panzer, seen));
        Assert.True(Combat.IsImmune(game.State, riflemen, panzer, seen));
        Assert.Empty(Combat.DiceAgainst(game.State, sherman, panzer, seen, DamageType.AntiInfantry));
        Assert.Equal(3, Combat.DiceAgainst(game.State, sherman, panzer, seen).Count);
        Assert.False(Combat.IsImmune(game.State, sherman, panzer, seen));

        var refused = Assert.Throws<InvalidOperationException>(() =>
            DamagePhase.Resolve(game.Clone(), [new Assignment(riflemen.Id, panzer.Id)], new RecordedDice("")));
        Assert.Contains("immune", refused.Message);
        Assert.Throws<InvalidOperationException>(() =>
            DamagePhase.Resolve(game.Clone(), [new Assignment(sherman.Id, panzer.Id, DamageType.AntiInfantry)], new RecordedDice("")));
    }

    [Fact]
    public void Infantry_get_their_best_cover_but_none_while_assaulting()
    {
        var game = NewGame(b => b.SetCover(H(1, 0), CoverLevel.Heavy, HexDirection.West));
        var rifles = Add(game, Us, UsForces.Riflemen, H(0, 0));
        var grens = Add(game, Ger, Wehrmacht.Grenadiers, H(1, 0));
        var dice = Combat.DiceAgainst(game.State, rifles, grens, Seen(game, Us));

        Assert.Equal(2, Combat.PoolAgainst(game.State, grens, [new Hit(rifles, dice)]).StaticDice);
        Assert.Equal(0, Combat.PoolAgainst(game.State, grens.With(UnitStatus.Assaulting, true), [new Hit(rifles, dice)]).StaticDice);
    }

    [Fact]
    public void Frontal_armor_only_counts_against_ap_from_the_front()
    {
        var game = NewGame();
        var tank = Add(game, Ger, Wehrmacht.PanzerIV, H(0, 0), HexDirection.East);
        var front = SetUp(game, Add(game, Us, UsForces.AtGun, H(2, 0)), HexDirection.West);
        var behind = SetUp(game, Add(game, Us, UsForces.AtGun, H(-2, 0)), HexDirection.East);

        var fromFront = Combat.PoolAgainst(game.State, tank, [new Hit(front, Combat.DiceAgainst(game.State, front, tank, Seen(game, Us)))]);
        var fromBehind = Combat.PoolAgainst(game.State, tank, [new Hit(behind, Combat.DiceAgainst(game.State, behind, tank, Seen(game, Us)))]);

        Assert.Equal(2, fromFront.StaticDice);
        Assert.Equal(0, fromBehind.StaticDice);
        Assert.Equal(2, fromBehind.Direct);
    }

    [Fact]
    public void Weapon_teams_fire_only_when_set_up_and_into_their_arc()
    {
        var game = NewGame();
        var target = Add(game, Ger, Wehrmacht.Grenadiers, H(2, 0));
        var gun = Add(game, Us, UsForces.MachineGunTeam, H(0, 0));
        Assert.Empty(Combat.DiceAgainst(game.State, gun, target, Seen(game, Us)));

        gun = SetUp(game, gun, HexDirection.West);
        Assert.Empty(Combat.DiceAgainst(game.State, gun, target, Seen(game, Us)));

        gun = SetUp(game, gun, HexDirection.East);
        Assert.Single(Combat.DiceAgainst(game.State, gun, target, Seen(game, Us)));
    }

    [Fact]
    public void A_destroyed_unit_scores_vp_for_the_killer_and_xp_for_its_owner()
    {
        var game = NewGame();
        var rifles = Add(game, Us, UsForces.Riflemen, H(0, 0));
        var grens = Add(game, Ger, Wehrmacht.Grenadiers, H(1, 0));
        game.State.Put(grens with { Health = 1 });

        var report = DamagePhase.Resolve(game, [new Assignment(rifles.Id, grens.Id)], new RecordedDice(""));

        Assert.Single(report.Destroyed);
        Assert.False(game.State.TryGetUnit(grens.Id, out _));
        Assert.Equal(1, game.VictoryPoints(Us));
        Assert.Equal(2, game.EconomyOf(Us).Experience);  // 1 per phase + 1 for the unit damaged
        Assert.Equal(2, game.EconomyOf(Ger).Experience); // 1 per phase + 1 for the unit lost
    }

    [Fact]
    public void Damage_is_simultaneous()
    {
        var game = NewGame();
        var rifles = Add(game, Us, UsForces.Riflemen, H(0, 0));
        var grens = Add(game, Ger, Wehrmacht.Grenadiers, H(1, 0));
        game.State.Put(rifles with { Health = 1 });
        game.State.Put(grens with { Health = 1 });

        var report = DamagePhase.Resolve(game, [new Assignment(rifles.Id, grens.Id), new Assignment(grens.Id, rifles.Id)], new RecordedDice(""));

        Assert.Equal(2, report.Destroyed.Count);
        Assert.Equal((1, 1), (game.VictoryPoints(Us), game.VictoryPoints(Ger)));
    }

    [Fact]
    public void Machine_guns_pin_first_and_pinned_infantry_cannot_fire()
    {
        var game = NewGame();
        var mg = SetUp(game, Add(game, Ger, Wehrmacht.Mg42Team, H(2, 0)), HexDirection.West);
        var rifles = Add(game, Us, UsForces.Riflemen, H(0, 0));
        var other = Add(game, Ger, Wehrmacht.Grenadiers, H(1, 0));
        var mgShot = new Assignment(mg.Id, rifles.Id);

        Assert.Contains(rifles.Id, DamagePhase.Pins(game.State, [mgShot]));
        Assert.Throws<InvalidOperationException>(() =>
            DamagePhase.Resolve(game.Clone(), [mgShot, new Assignment(rifles.Id, other.Id)], new RecordedDice("")));

        var report = DamagePhase.Resolve(game, [mgShot], new RecordedDice(""));
        Assert.True(report.Targets.Single().Pinned);
        Assert.True(game.State[rifles.Id].Has(UnitStatus.Pinned));
    }

    [Fact]
    public void Only_heavy_vehicles_split_their_damage()
    {
        var game = NewGame();
        var tank = Add(game, Us, UsForces.Sherman, H(0, 0), HexDirection.East);
        var rifles = Add(game, Us, UsForces.Riflemen, H(0, 1));
        var grens = Add(game, Ger, Wehrmacht.Grenadiers, H(1, 0));
        var car = Add(game, Ger, Wehrmacht.SdKfz222, H(1, 1));

        DamagePhase.Resolve(game.Clone(), [
            new Assignment(tank.Id, car.Id, DamageType.ArmorPiercing),
            new Assignment(tank.Id, grens.Id, DamageType.AntiInfantry)], new RandomDice(new Random(1)));
        Assert.Throws<InvalidOperationException>(() => DamagePhase.Resolve(game.Clone(), [
            new Assignment(rifles.Id, car.Id), new Assignment(rifles.Id, grens.Id)], new RecordedDice("")));
    }

    [Fact]
    public void A_heavy_vehicle_with_he_splash_shells_with_its_he_and_aims_its_other_dice_elsewhere()
    {
        var game = NewGame();
        var stug = Add(game, Ger, Dak.StugIIID, H(0, 0), HexDirection.East); // fixed HE (splash) and fixed AI
        var left = Add(game, Us, UsForces.Riflemen, H(2, -1));
        var right = Add(game, Us, UsForces.Riflemen, H(1, 1));
        game.State.UpdateHex(H(1, 0), h => h with { BarbedWire = true });

        // The HE shells the Riflemen on the left (and the hexes around them); the AI goes to the other Riflemen.
        var split = DamagePhase.Resolve(game.Clone(), [
            new Assignment(stug.Id, left.Id, DamageType.HighExplosive),
            new Assignment(stug.Id, right.Id, DamageType.AntiInfantry)], new RandomDice(new Random(1)));
        Assert.Contains(split.Targets, t => t.Target.Id == left.Id && t.Splashed);
        Assert.Contains(split.Targets, t => t.Target.Id == right.Id && !t.Splashed);

        // Its AI aimed at a hex shoots the wire there: it is not a second HE Splash (which would hit both Riflemen).
        var wire = DamagePhase.Resolve(game.Clone(), [new Assignment(stug.Id, Only: DamageType.AntiInfantry, Hex: H(1, 0))], new RandomDice(new Random(1)));
        Assert.Empty(wire.Targets);
    }

    [Fact]
    public void Flags_are_neutralized_in_the_damage_phase_and_captured_in_supply()
    {
        var flag = H(1, 0);
        var game = NewGame(b => b.SetControlPoint(flag, ResourceType.Victory));
        game.State.UpdateHex(flag, h => h with { Controller = Ger });
        Add(game, Us, UsForces.Riflemen, flag);

        var report = DamagePhase.Resolve(game, [], new RecordedDice(""));
        Assert.Equal([flag], report.Neutralized);
        Assert.Null(game.State.FlagAt(flag));

        game.CollectSupply();
        Assert.Equal(Us, game.State.FlagAt(flag));
        Assert.Equal(1, game.VictoryPoints(Us)); // the flag's income is collected right after
    }

    [Fact]
    public void Pinned_infantry_do_not_capture()
    {
        var flag = H(1, 0);
        var game = NewGame(b => b.SetControlPoint(flag, ResourceType.Manpower));
        var rifles = Add(game, Us, UsForces.Riflemen, flag);
        game.State.Put(rifles.With(UnitStatus.Pinned, true));

        game.CollectSupply();
        Assert.Null(game.State.FlagAt(flag));
    }

    [Fact]
    public void The_game_ends_at_the_victory_target_with_three_vp_for_the_most_victory_flags()
    {
        var flag = H(1, 0);
        var game = NewGame(b => b.SetControlPoint(flag, ResourceType.Victory));
        game.StartMatch(Ger, victoryTarget: 21);
        game.State.UpdateHex(flag, h => h with { Controller = Us });
        game.UpdateEconomy(Us, e => e with { Stockpile = e.Stockpile + new ResourceAmounts(Victory: 19) });
        game.UpdateEconomy(Ger, e => e with { Stockpile = e.Stockpile + new ResourceAmounts(Victory: 23) });

        var report = game.CollectSupply();

        Assert.Equal(Us, report.VictoryFlagBonus);
        Assert.Equal(19 + 1 + 3, game.VictoryPoints(Us));
        Assert.Equal(Ger, game.Winner); // 23 vs 23: the team that went first wins the tie
    }

    [Fact]
    public void Overwatch_hits_infantry_for_each_hex_it_enters_in_the_arc()
    {
        var game = NewGame();
        var mg = SetUp(game, Add(game, Ger, Wehrmacht.Mg42Team, H(3, 0)), HexDirection.West);
        var rifles = Add(game, Us, UsForces.Riflemen, H(0, 0));
        var history = new GameHistory(game.Setup);
        // Replay the same board through actions so the move is logged.
        history.Do(new PlaceUnit(Ger, Wehrmacht.Mg42Team.Name, mg.Hex!.Value));
        history.Do(new PlaceUnit(Us, UsForces.Riflemen.Name, rifles.Hex!.Value));
        history.Do(new AdjustActions(new UnitId(1), 1));
        history.Do(new SetUpUnit(new UnitId(1), HexDirection.West));

        var outcome = history.Do(new MoveUnit(new UnitId(2), H(2, 0)));

        Assert.Equal(UsForces.Riflemen.BaseStats.MaxHealth - 2, history.Game.State[new UnitId(2)].Health);
        Assert.Contains("Overwatch: 2 damage", outcome.Text);
    }

    [Fact]
    public void Retreating_moves_for_free_and_packs_up_weapon_teams()
    {
        var game = NewGame();
        var mortar = SetUp(game, Add(game, Us, UsForces.MortarTeam, H(0, 0)), HexDirection.East);

        new RetreatUnit(mortar.Id, H(-3, 0)).Apply(game);

        var after = game.State[mortar.Id];
        Assert.Equal((H(-3, 0), true, true, 0), (after.Hex!.Value, after.Has(UnitStatus.Retreating), after.Has(UnitStatus.NoFire), after.CpSpent));
        Assert.False(Combat.CanAttack(after));
    }

    [Fact]
    public void Vehicles_are_limited_per_kind_two_of_each_tier_3_three_of_each_other()
    {
        var game = new Game(GameSetup.Create(Maps.AcrossTheDon, Factions.Us, Factions.Wehrmacht));
        game.UpdateEconomy(Us, e => e with { Tier = 3, Stockpile = new ResourceAmounts(50, 50, 50) });
        var spawns = game.State.Map.SpawnArea(Us).ToList();
        Purchasing.Spawn(game, Us, UsForces.Sherman, spawns[0], HexDirection.East);
        Purchasing.Spawn(game, Us, UsForces.Sherman, spawns[1], HexDirection.East);

        Assert.False(Purchasing.WithinLimits(game, Us, UsForces.Sherman));
        Assert.Throws<InvalidOperationException>(() => Purchasing.Spawn(game, Us, UsForces.Sherman, spawns[2], HexDirection.East));
        Purchasing.Spawn(game, Us, UsForces.Wolverine, spawns[2], HexDirection.East); // another kind: its own limit
        Purchasing.Spawn(game, Us, UsForces.Riflemen, spawns[3]); // infantry are unlimited

        var elsewhere = game.State.Map.Tiles.Where(t => t.Terrain == Terrain.Open && t.SpawnArea is null && !t.PermanentTankTrap
            && t.Structure == StructureKind.None).Select(t => t.Coord).Take(3).ToList();
        foreach (var hex in elsewhere)
            Sandbox.Place(game, Us, UsForces.WillysJeep, hex); // placed by hand, still counted
        Assert.Throws<InvalidOperationException>(() => Purchasing.Spawn(game, Us, UsForces.WillysJeep, spawns[4]));
        Assert.True(Purchasing.WithinLimits(game, Us, UsForces.Greyhound));
    }

    // ------------------------------------------------------------------------------------------ HE Splash

    /// <summary>A Major (2 indirect HE with Splash) with a Riflemen spotter next to two Grenadiers.</summary>
    private static (Game Game, Unit Major, Unit Rifles, Unit Near, Unit Far) SplashScene()
    {
        var game = NewGame();
        var major = Add(game, Us, UsForces.Major, H(0, 0));
        var rifles = Add(game, Us, UsForces.Riflemen, H(2, 0));
        var near = Add(game, Ger, Wehrmacht.Grenadiers, H(3, 0));
        var far = Add(game, Ger, Wehrmacht.Grenadiers, H(3, -1));
        return (game, major, rifles, near, far);
    }

    [Fact]
    public void He_splash_is_rolled_once_and_hits_everything_around_the_target_friends_included()
    {
        var (game, major, rifles, near, far) = SplashScene();

        // Two HE crits (H H) = 4 damage to every unit in the area; nobody there has defense dice.
        var report = DamagePhase.Resolve(game, [new Assignment(major.Id, near.Id)], new RecordedDice("HH"));

        Assert.Equal(3, report.Destroyed.Count);
        Assert.All(report.Targets, t => Assert.Equal(4, t.Roll.Damage));
        Assert.Equal(2, game.VictoryPoints(Us));  // the two Grenadiers
        Assert.Equal(0, game.VictoryPoints(Ger)); // the Riflemen fell to their own side's splash: no VP
        Assert.Equal(1 + 2 + 1, game.EconomyOf(Us).Experience);  // phase + 2 enemies hit + 1 unit lost
        Assert.Equal(1 + 2, game.EconomyOf(Ger).Experience);
    }

    [Fact]
    public void He_splash_can_shell_an_empty_hex()
    {
        var (game, major, rifles, near, far) = SplashScene();
        game.State.Remove(near.Id);

        var report = DamagePhase.Resolve(game, [new Assignment(major.Id, Hex: H(3, 0))], new RecordedDice("SS"));

        Assert.Equal(new[] { rifles.Id, far.Id }.OrderBy(i => i.Value), report.Targets.Select(t => t.Target.Id).OrderBy(i => i.Value));
        Assert.All(report.Targets, t => Assert.Equal(0, t.Roll.Damage)); // two misses
    }

    [Fact]
    public void Only_he_splash_can_target_a_hex_and_an_assignment_has_one_target()
    {
        var (game, major, rifles, near, _) = SplashScene();

        Assert.Throws<InvalidOperationException>(() => DamagePhase.Resolve(game.Clone(), [new Assignment(rifles.Id, Hex: H(3, 0))], new RecordedDice("")));
        Assert.Throws<InvalidOperationException>(() => DamagePhase.Resolve(game.Clone(), [new Assignment(major.Id, near.Id, Hex: H(3, 0))], new RecordedDice("HH")));
        Assert.Throws<InvalidOperationException>(() => DamagePhase.Resolve(game.Clone(), [new Assignment(major.Id, Hex: H(5, 0))], new RecordedDice("HH"))); // unseen
    }

    [Fact]
    public void He_splash_ignores_cover_lines_and_friendly_buildings()
    {
        var game = NewGame(b => b.SetCover(H(3, 0), CoverLevel.Heavy, HexDirection.West).AddBuilding(StructureKind.Building, H(2, 0)));
        var major = Add(game, Us, UsForces.Major, H(0, 0));
        var inside = Add(game, Us, UsForces.Riflemen, H(2, 0));
        var behindCover = Add(game, Ger, Wehrmacht.Grenadiers, H(3, 0));
        var he = Combat.DiceAt(game.State, major, H(3, 0));

        Assert.Equal(0, Combat.PoolAgainst(game.State, behindCover, [new Hit(major, he, Splash: true)]).StaticDice);
        Assert.Equal(2, Combat.PoolAgainst(game.State, behindCover, [new Hit(major, he)]).StaticDice);
        Assert.Equal(0, Combat.PoolAgainst(game.State, inside, [new Hit(major, he, Splash: true)]).StaticDice);
    }

    [Fact]
    public void Heroic_sacrifice_units_give_no_vp()
    {
        var game = NewGame();
        var rifles = Add(game, Us, UsForces.Riflemen, H(0, 0));
        var hero = Add(game, Ger, Wehrmacht.Grenadiers, H(1, 0));
        game.State.Put(hero with { Health = 1, Stats = hero.Stats with { Traits = hero.Stats.Traits | UnitTraits.HeroicSacrifice } });

        DamagePhase.Resolve(game, [new Assignment(rifles.Id, hero.Id)], new RecordedDice(""));

        Assert.Equal(0, game.VictoryPoints(Us));
        Assert.Equal(1 + 1, game.EconomyOf(Ger).Experience); // its owner still gets the XP
    }

    // ------------------------------------------------------------------------------------------ battlefield defenses

    [Fact]
    public void A_wrench_unit_builds_defenses_on_its_hex_for_one_action()
    {
        var game = NewGame(b => b.AddBuilding(StructureKind.Building, H(-2, 0)));
        var rifles = Add(game, Us, UsForces.Riflemen, H(0, 0));

        new BuildDefenses(rifles.Id, [new DefensePiece(DefenseKind.BarbedWire)]).Apply(game);
        new BuildDefenses(rifles.Id, [new DefensePiece(DefenseKind.Sandbags, HexDirection.East)]).Apply(game);
        new BuildDefenses(rifles.Id, [new DefensePiece(DefenseKind.Sandbags, HexDirection.West)]).Apply(game);

        var hex = game.State.HexAt(H(0, 0));
        Assert.True(hex.BarbedWire);
        Assert.Equal(Defenses.SandbagSides(HexDirection.East) | Defenses.SandbagSides(HexDirection.West), hex.Sandbags);
        Assert.Equal(3, game.State[rifles.Id].CpSpent);
        Assert.Throws<InvalidOperationException>(() => new BuildDefenses(rifles.Id, [new DefensePiece(DefenseKind.TankTrap)]).Apply(game)); // no CP left

        var inside = Add(game, Us, UsForces.Riflemen, H(-2, 0));
        Assert.NotNull(Defenses.WhyCannotBuild(game.State, inside)); // not in buildings
        var grens = Add(game, Ger, Wehrmacht.Grenadiers, H(2, 2));
        game.State.Put(grens with { Stats = grens.Stats with { Wrenches = 1 } });
        Assert.Throws<InvalidOperationException>(() => new BuildDefenses(grens.Id, [new DefensePiece(DefenseKind.BarbedWire), new DefensePiece(DefenseKind.TankTrap)]).Apply(game)); // one per wrench
    }

    [Fact]
    public void Two_damage_on_a_hex_removes_its_defenses_one_does_nothing()
    {
        var game = NewGame();
        var rifles = Add(game, Us, UsForces.Riflemen, H(0, 0));
        var tank = Add(game, Us, UsForces.Sherman, H(0, 1), HexDirection.East);
        var grens = Add(game, Ger, Wehrmacht.Grenadiers, H(1, 0));
        game.State.UpdateHex(H(1, 0), h => h with { BarbedWire = true, Sandbags = Defenses.SandbagSides(HexDirection.West) });
        game.State.UpdateHex(H(1, 1), h => h with { TankTrap = true });

        // One AI die on the Grenadiers: the defenses stay.
        var one = DamagePhase.Resolve(game.Clone(), [new Assignment(rifles.Id, grens.Id)], new RandomDice(new Random(1)));
        Assert.Empty(one.DefensesDestroyed);

        // Three dice on the Grenadiers' hex, and two straight on the empty tank trap hex: both cleared, no XP for the hex.
        var sapper = Add(game, Us, UsForces.Riflemen, H(1, 2));
        var report = DamagePhase.Resolve(game, [new Assignment(rifles.Id, grens.Id), new Assignment(tank.Id, grens.Id, DamageType.AntiInfantry),
            new Assignment(tank.Id, Hex: H(1, 1), Only: DamageType.ArmorPiercing), new Assignment(sapper.Id, Hex: H(1, 1))], new RandomDice(new Random(1)));
        Assert.Equal([H(1, 0), H(1, 1)], report.DefensesDestroyed);
        Assert.False(game.State.HexAt(H(1, 0)).HasBattlefieldDefenses);
        Assert.False(game.State.HexAt(H(1, 1)).HasBattlefieldDefenses);
        Assert.Equal(2, report.Experience[Us]); // the phase + the Grenadiers, nothing for the tank trap
    }

    [Fact]
    public void Only_defended_hexes_can_be_shot_without_a_unit_and_assaults_win_once_the_wire_is_gone()
    {
        var game = NewGame();
        var rifles = Add(game, Us, UsForces.Riflemen, H(0, 0));
        var other = Add(game, Us, UsForces.Riflemen, H(0, 1));
        Assert.Throws<InvalidOperationException>(() => DamagePhase.Resolve(game.Clone(), [new Assignment(rifles.Id, Hex: H(1, 0))], new RecordedDice("")));

        game.State.UpdateHex(H(1, 0), h => h with { BarbedWire = true });
        game.State.Put(rifles.With(UnitStatus.Assaulting, true) with { Hex = H(1, 0) }); // assaulting the wire
        Assert.False(Movement.AssaultWon(game.State, game.State[rifles.Id]));

        var report = DamagePhase.Resolve(game, [new Assignment(other.Id, Hex: H(1, 0)), new Assignment(rifles.Id, Hex: H(1, 0))], new RecordedDice(""));
        Assert.Equal([H(1, 0)], report.DefensesDestroyed);
        Assert.Single(report.AssaultsWon);
        Assert.False(game.State[rifles.Id].Has(UnitStatus.Assaulting));
    }

    [Fact]
    public void A_t70_switches_to_capturing_and_stops_firing()
    {
        var flag = H(1, 0);
        var game = new Game(GameSetup.Create(new MapEntry("test", "Test", () => Hexagon(5).SetControlPoint(flag, ResourceType.Fuel).Build(), default),
            Factions.Soviet, Factions.Wehrmacht));
        var t70 = Add(game, Us, Soviet.T70, flag, HexDirection.East);
        Assert.False(Flags.CanCapture(t70, game.Round));

        new ToggleCaptureMode(t70.Id).Apply(game);
        t70 = game.State[t70.Id];
        Assert.True(Flags.CanCapture(t70, game.Round));
        Assert.False(Combat.CanAttack(t70));
        game.CollectSupply();
        Assert.Equal(Us, game.State.FlagAt(flag));
    }
}
