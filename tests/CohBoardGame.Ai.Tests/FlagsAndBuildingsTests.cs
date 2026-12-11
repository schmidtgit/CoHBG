using static CohBoardGame.Ai.Tests.TestBoard;

namespace CohBoardGame.Ai.Tests;

/// <summary>Flag pull (one flag per squad, pull it can use this round), flag zones, bunkers and shooting buildings down.</summary>
public class FlagsAndBuildingsTests
{
    private static double Term(Game game, TeamId team, string term, AiWeights? w = null, TurnContext? turn = null)
    {
        var breakdown = new Dictionary<string, double>();
        var context = turn is { } t ? new EvalContext(game, team, t, w) : null;
        Evaluator.Score(game, team, w ?? AiWeights.Default, context, breakdown);
        return breakdown.GetValueOrDefault(term);
    }

    /// <summary>A board of two equal flags near the US Spawn Area, X and Y two steps apart, and no other.</summary>
    internal static Game TwoFlags()
    {
        var b = new MapBuilder("two flags");
        for (var q = -6; q <= 6; q++)
            for (var r = -6; r <= 6; r++)
                if (new HexCoord(q, r).Length <= 6)
                    b.AddHex(new HexCoord(q, r));
        b.SetSpawnArea(Us, H(-6, 0), H(-6, 1), H(-6, 2), H(-6, 3));
        b.SetSpawnArea(Ger, H(6, -3), H(6, -2), H(6, -1), H(6, 0));
        b.SetControlPoint(H(-3, 0), ResourceType.Munitions);
        b.SetControlPoint(H(-3, 2), ResourceType.Munitions);
        var map = b.Build();
        return new Game(GameSetup.Create(new MapEntry("two-flags", "Two flags", () => map, new ResourceAmounts(6, 6, 6)), Factions.Us, Factions.Wehrmacht));
    }

    [Fact]
    public void A_squad_on_a_flag_does_not_also_pull_the_flag_next_to_it()
    {
        // Squad A takes X or Y; squad B (3 steps from X, 5 from Y) can only reach X this round. A on X still "pulled" Y
        // from two steps away, so A on X looked as good as A on Y: two squads went for one flag and the other stayed free.
        double Pull(HexCoord a, AiWeights w)
        {
            var game = TwoFlags();
            Add(game, Us, UsForces.Riflemen, a);
            Add(game, Us, UsForces.Riflemen, H(-6, 0));
            return Term(game, Us, "pressure", w);
        }

        var w = AiWeights.Default;
        Assert.True(Pull(H(-3, 2), w) > Pull(H(-3, 0), w));
        var before = w with { SharedFlagPull = 1 };
        Assert.Equal(Pull(H(-3, 2), before), Pull(H(-3, 0), before), 9);
    }

    [Fact]
    public void A_squad_with_no_cp_left_pulls_a_flag_it_cannot_reach_this_round_less()
    {
        double Pull(int cpSpent)
        {
            var game = New();
            var rifles = Add(game, Us, UsForces.Riflemen, H(-1, 0));
            game.State.Put(rifles with { CpSpent = cpSpent });
            return Term(game, Us, "pressure");
        }

        Assert.Equal(AiWeights.Default.LaterPull, Pull(3) / Pull(0), 9);
    }

    [Fact]
    public void The_squad_takes_the_flag_in_reach_rather_than_stopping_next_to_the_victory_flag()
    {
        // Across the Don, round 1: Riflemen on (0,7) can reach the Fuel flag on (3,7) with their 3 CP; (2,5) is a step
        // from the Victory flag on (4,5) but takes nothing this round. With the US weights of the game where it happened
        // (Fuel worth little, a VP much) the step to (2,5) looked better while a pull counted alike whenever it came.
        // The position of that game at the US's second turn (an Operation of 3 or 5 turns): one squad already on (3,9),
        // the Wehrmacht's first on (9,1).
        MoveUnit Step(AiWeights w)
        {
            var game = new Game(GameSetup.Create(Maps.AcrossTheDon, Factions.Us, Factions.Wehrmacht));
            var state = game.State;
            Unit Moved(Unit unit) { state.Put(unit with { CpSpent = 3 }); return unit; }
            Moved(Add(game, Us, UsForces.Riflemen, MapLibrary.At(3, 9)));
            Add(game, Us, UsForces.Riflemen, MapLibrary.At(0, 1));
            Add(game, Us, UsForces.Riflemen, MapLibrary.At(0, 7));
            Moved(Add(game, Ger, Wehrmacht.Grenadiers, MapLibrary.At(9, 1)));
            Add(game, Ger, Wehrmacht.Grenadiers, MapLibrary.At(12, 3));
            Add(game, Ger, Wehrmacht.Grenadiers, MapLibrary.At(12, 9));
            var turn = TurnContext.Guess(2, [3, 5], weGoFirst: true);
            return (MoveUnit)Assert.Single(new ManeuverPlanner(w, new Random(1)).Next(game, Us, cpLeft: 3, new EvalContext(game, Us, turn, w))!);
        }

        var trained = TestWeights.Us with { Noise = 0 };
        Assert.Equal(MapLibrary.At(3, 7), Step(trained).To);
        Assert.NotEqual(MapLibrary.At(3, 7), Step(trained with { LaterPull = 1, SharedFlagPull = 1 }).To);
    }

    [Fact]
    public void Flags_lie_in_our_home_zone_the_enemys_or_between()
    {
        var game = New(b => b.SetControlPoint(H(-4, 1), ResourceType.Fuel).SetControlPoint(H(4, -1), ResourceType.Fuel));
        var knowledge = MapKnowledge.For(game.State.Map);

        Assert.Equal(FlagZone.Home, knowledge.ZoneOf(Us, Ger, H(-4, 1)));
        Assert.Equal(FlagZone.Contested, knowledge.ZoneOf(Us, Ger, H(0, 0)));
        Assert.Equal(FlagZone.Enemy, knowledge.ZoneOf(Us, Ger, H(4, -1)));
        Assert.Equal(FlagZone.Home, knowledge.ZoneOf(Ger, Us, H(4, -1)));
    }

    [Fact]
    public void A_home_flag_counts_by_the_home_flags_weight()
    {
        var game = New(b => b.SetControlPoint(H(-4, 1), ResourceType.Fuel));
        game.State.UpdateHex(H(-4, 1), h => h with { Controller = Us });

        var plain = Term(game, Us, "flags");
        var doubled = Term(game, Us, "flags", AiWeights.Default with { HomeFlags = 2 });
        var enemy = Term(game, Us, "flags", AiWeights.Default with { EnemyFlags = 2, ContestedFlags = 2 });

        Assert.True(plain > 0);
        Assert.Equal(2 * plain, doubled, 9);
        Assert.Equal(plain, enemy, 9);
    }

    [Fact]
    public void Infantry_in_a_bunker_count_its_cover_by_the_bunker_weight()
    {
        double Cover(StructureKind kind, AiWeights w)
        {
            var game = New(b => b.AddBuilding(kind, H(-2, 0)));
            Add(game, Us, UsForces.Riflemen, H(-2, 0));
            Add(game, Ger, Wehrmacht.Grenadiers, H(1, 0));
            return Term(game, Us, "cover", w);
        }

        var w = AiWeights.Default;
        Assert.Equal(Cover(StructureKind.Building, w), Cover(StructureKind.Bunker, w), 9); // starts as a house's
        Assert.Equal(2 * Cover(StructureKind.Bunker, w), Cover(StructureKind.Bunker, w with { BunkerCover = 2 * w.BunkerCover }), 9);
        Assert.Equal(Cover(StructureKind.Building, w), Cover(StructureKind.Building, w with { BunkerCover = 2 * w.BunkerCover }), 9);
    }

    [Fact]
    public void An_empty_building_the_enemy_is_nearer_to_is_shot_down()
    {
        // A Sherman with HE two hexes from an empty house; Grenadiers next to the house, out of the Sherman's range.
        IReadOnlyList<Assignment> Shots(bool ourSquadNextToIt, bool forReal = true)
        {
            var game = New(b => b.AddBuilding(StructureKind.Building, H(2, 0)));
            var state = game.State;
            var sherman = Add(game, Us, UsForces.Sherman, H(0, 1));
            state.Put(sherman with { Stats = sherman.Stats with { Attacks = [new(DamageType.HighExplosive), new(DamageType.HighExplosive)] } });
            Add(game, Ger, Wehrmacht.Grenadiers, H(3, 0));
            if (ourSquadNextToIt)
                Add(game, Us, UsForces.Riflemen, H(1, 0));
            return Targeting.Plan(state, Us, AiWeights.Default, Visibility.SeenByTeam(state, Us), attackDefenses: forReal).Assignments;
        }

        Assert.Contains(Shots(ourSquadNextToIt: false), a => a.Hex == H(2, 0));
        Assert.DoesNotContain(Shots(ourSquadNextToIt: true), a => a.Hex == H(2, 0)); // we are as near: we may want it
        Assert.DoesNotContain(Shots(ourSquadNextToIt: false, forReal: false), a => a.Hex == H(2, 0)); // not in forecasts
    }

    [Fact]
    public void Cp_are_not_spread_in_the_opening_rounds()
    {
        var game = New();
        var rifles = Add(game, Us, UsForces.Riflemen, H(-4, 1));
        game.State.Put(rifles with { CpSpent = 3 });
        var turn = TurnContext.For(1, 4, weGoFirst: true);

        Assert.Equal(0, Term(game, Us, "spread", turn: turn));
        Assert.True(Term(game, Us, "spread", AiWeights.Default with { OpeningRounds = 0 }, turn) < 0);
    }
}

/// <summary>Retreats chosen in the team's turns wait for the final retreat step (owner, 2026-12-11).</summary>
public class PlannedRetreatTests
{
    private static readonly AiWeights Quiet = AiWeights.Default with { Noise = 0 };

    /// <summary>
    /// The two-flag board (Munitions flags on (-3,0) and (-3,2)): our Riflemen on 1 health with no CP left, four
    /// Wehrmacht squads two steps east of (-3,0) that will shoot them.
    /// </summary>
    private static (Game Game, Unit Hurt) Hurt(HexCoord at)
    {
        var game = FlagsAndBuildingsTests.TwoFlags();
        var hurt = Add(game, Us, UsForces.Riflemen, at);
        game.State.Put(hurt with { Health = 1, CpSpent = 3 }); // it has moved: only a retreat gets it away
        foreach (var hex in new[] { H(-1, 0), H(-1, -1), H(0, -1), H(-1, 1) })
            Add(game, Ger, Wehrmacht.Grenadiers, hex);
        return (game, hurt);
    }

    private static List<IReadOnlyList<GameAction>> PlayTurn(ManeuverPlanner planner, Game game)
    {
        var context = new EvalContext(game, Us, TurnContext.For(1, 4, weGoFirst: true), Quiet);
        var steps = new List<IReadOnlyList<GameAction>>();
        var cp = ManeuverPlanner.CpPerTurn;
        while (steps.Count < 6 && planner.Next(game.Clone(), Us, cp, context) is { } step)
        {
            var before = ManeuverPlanner.CpSpent(game, Us);
            foreach (var action in step)
                action.Apply(game);
            cp -= ManeuverPlanner.CpSpent(game, Us) - before;
            steps.Add(step);
        }
        return steps;
    }

    [Fact]
    public void A_hurt_squad_stays_in_its_turn_and_retreats_in_the_final_retreat_step()
    {
        var (game, hurt) = Hurt(H(-2, -1));
        var planner = new ManeuverPlanner(Quiet, new Random(1));

        var steps = PlayTurn(planner, game);

        Assert.DoesNotContain(steps.SelectMany(s => s), a => a is RetreatUnit);
        Assert.Equal(H(-2, -1), game.State[hurt.Id].Hex);
        Assert.Contains(hurt.Id, planner.Retreats.Keys);

        var final = planner.FinalRetreats(game, Us);
        Assert.Contains(final, a => a is RetreatUnit r && r.Unit == hurt.Id);
        Assert.True(game.State[hurt.Id].Has(UnitStatus.Retreating));
    }

    [Fact]
    public void A_squad_that_means_to_retreat_leaves_at_once_when_another_takes_its_hex()
    {
        // The hurt squad on a flag means to retreat; fresh Riflemen two steps behind take the flag, the enemy far off.
        var game = FlagsAndBuildingsTests.TwoFlags();
        var hurt = Add(game, Us, UsForces.Riflemen, H(-3, 0));
        game.State.Put(hurt with { Health = 1, CpSpent = 3 });
        var fresh = Add(game, Us, UsForces.Riflemen, H(-5, 0));
        Add(game, Ger, Wehrmacht.Grenadiers, H(5, -1));
        var planner = new ManeuverPlanner(Quiet, new Random(1));
        planner.PlanRetreat(game, hurt.Id, H(-5, 1));

        var steps = PlayTurn(planner, game);

        var all = steps.SelectMany(s => s).ToList();
        var retreat = all.FindIndex(a => a is RetreatUnit r && r.Unit == hurt.Id);
        var move = all.FindIndex(a => a is MoveUnit m && m.Unit == fresh.Id && m.To == H(-3, 0));
        Assert.True(retreat >= 0 && move > retreat, string.Join(" | ", steps.Select(s => string.Join(";", s))));
        Assert.Equal(H(-3, 0), game.State[fresh.Id].Hex);
    }
}

/// <summary>Training leaves knobs alone that the maps it plays cannot tell apart (bunkers, buildings).</summary>
public class MapFeatureKnobTests
{
    [Fact]
    public void Maps_know_whether_they_have_bunkers_and_buildings()
    {
        Assert.Equal([MapFeature.Buildings], MapFeatures.Of(Maps.AcrossTheDon.Create()));
        Assert.Equal([MapFeature.Buildings, MapFeature.Bunkers], MapFeatures.Of(Maps.Named("no-man-s-land").Create()).Order());
        Assert.Empty(MapFeatures.Of(New().State.Map));
    }

    [Fact]
    public void A_bunker_knob_is_mutated_only_when_bunker_maps_are_played()
    {
        var w = AiWeights.Default;
        var random = new Random(3);
        var withoutBunkers = Enumerable.Range(0, 200).Select(_ => w.Mutate(random, 0.3, share: 1, features: new HashSet<MapFeature> { MapFeature.Buildings })).ToList();
        var withBunkers = Enumerable.Range(0, 200).Select(_ => w.Mutate(random, 0.3, share: 1, features: new HashSet<MapFeature> { MapFeature.Buildings, MapFeature.Bunkers })).ToList();

        Assert.All(withoutBunkers, m => Assert.Equal(w.BunkerCover, m.BunkerCover));
        Assert.Contains(withoutBunkers, m => m.BuildingFall != w.BuildingFall);
        Assert.Contains(withBunkers, m => m.BunkerCover != w.BunkerCover);
        Assert.All(Enumerable.Range(0, 50).Select(_ => w.Mutate(random, 0.3, share: 1, features: new HashSet<MapFeature>())),
            m => Assert.Equal((w.BuildingDamage, w.BuildingFall, w.BuildingDenial, w.BunkerCover), (m.BuildingDamage, m.BuildingFall, m.BuildingDenial, m.BunkerCover)));
    }

    [Fact]
    public void A_change_to_bunker_knobs_can_be_taken_back_alone()
    {
        var champion = AiWeights.Default;
        var candidate = champion with { BunkerCover = 2, BuildingFall = 5, Cover = 1 };

        var kept = candidate.WithKnobsFor(MapFeature.Bunkers, champion);

        Assert.Equal(champion.BunkerCover, kept.BunkerCover);
        Assert.Equal(5, kept.BuildingFall);
        Assert.Equal(1, kept.Cover);
    }
}
