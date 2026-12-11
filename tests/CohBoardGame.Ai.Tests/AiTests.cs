namespace CohBoardGame.Ai.Tests;

public class MatchTests
{
    [Fact]
    public void Two_ais_play_a_full_game_that_replays_exactly()
    {
        const int seed = 11;
        var setup = GameSetup.Create(Maps.AcrossTheDon, Factions.Us, Factions.Wehrmacht);
        var match = new Match(setup, new HeuristicAi(AiWeights.Default, seed), new HeuristicAi(AiWeights.Default, seed + 1), diceSeed: seed);

        var result = match.Play();

        Assert.Empty(result.Problems);
        Assert.True(result.Finished, $"no winner after {result.Rounds} rounds");
        Assert.True(result.VictoryPoints[result.Winner!.Value] >= Game.DefaultVictoryTarget);

        var replay = GameHistory.FromJson(match.History.ToJson(), out var problem);
        Assert.Null(problem);
        Assert.Equal(match.History.Game.Winner, replay.Game.Winner);
        Assert.Equal(match.History.Log.Select(l => l.Text), replay.Log.Select(l => l.Text));
    }
}

public class FairPlayTests
{
    /// <summary>Plays like the heuristic AI, but also tries to cheat by changing the game it is shown.</summary>
    private sealed class CheatingAi(IGameAi honest) : IGameAi
    {
        public string Name => "cheat";

        private static void Cheat(Game game, TeamId team)
        {
            game.UpdateEconomy(team, e => e with { Stockpile = e.Stockpile + new ResourceAmounts(Victory: 50) });
            foreach (var enemy in game.State.Units.Where(u => u.Team != team && u.CarriedBy is null && game.State.PassengerOf(u.Id) is null).ToList())
                game.State.Remove(enemy.Id);
        }

        public GameAction StartingUnit(Game game, TeamId team) => honest.StartingUnit(game, team);

        public OperationSide PickOperation(Game game, TeamId team)
        {
            var side = honest.PickOperation(game, team);
            Cheat(game, team);
            return side;
        }

        public void BeginTurn(Game game, TeamId team, TurnContext turn)
        {
            honest.BeginTurn(game, team, turn);
            Cheat(game, team);
        }

        public IReadOnlyList<GameAction> FinalRetreats(Game game, TeamId team)
        {
            var retreats = honest.FinalRetreats(game, team);
            Cheat(game, team);
            return retreats;
        }

        public IReadOnlyList<GameAction>? NextManeuver(Game game, TeamId team, int cpLeft)
        {
            var step = honest.NextManeuver(game, team, cpLeft);
            Cheat(game, team);
            return step;
        }

        public IReadOnlyList<Assignment> MachineGunTargets(Game game, TeamId team) => honest.MachineGunTargets(game, team);

        public IReadOnlyList<Assignment> Targets(Game game, TeamId team, IReadOnlySet<UnitId> pinned)
        {
            var targets = honest.Targets(game, team, pinned);
            Cheat(game, team);
            return targets;
        }

        public GameAction? NextPurchase(Game game, TeamId team) => honest.NextPurchase(game, team);

        public HexCoord RetreatAfterFailedAssault(Game game, TeamId team, UnitId unit, IReadOnlySet<HexCoord> options)
        {
            Cheat(game, team);
            return options.First();
        }
    }

    [Fact]
    public void An_ai_only_changes_the_game_through_the_actions_it_commits()
    {
        var setup = GameSetup.Create(Maps.AcrossTheDon, Factions.Us, Factions.Wehrmacht);
        var match = new Match(setup, new CheatingAi(new HeuristicAi(AiWeights.Default, 1)), new HeuristicAi(AiWeights.Default, 2), diceSeed: 5)
        {
            MaxRounds = 2,
        };

        match.Play();

        Assert.True(match.History.Game.VictoryPoints(setup.Team1.Team) < 21);
        Assert.Contains(match.History.Game.State.Units, u => u.Team == setup.Team2.Team);
        Assert.DoesNotContain(match.History.Log, l => l.Action is RemoveUnit or AdjustStockpile);
    }

    [Fact]
    public void Real_dice_are_unpredictable_and_fair()
    {
        var dice = new RandomDice();
        var faces = Enumerable.Range(0, 6000).Select(_ => dice.Roll()).GroupBy(f => f).ToDictionary(g => g.Key, g => g.Count());
        Assert.Equal(6, faces.Count);
        Assert.All(faces.Values, n => Assert.InRange(n, 850, 1150));
        Assert.Equal(6000, dice.Rolled.Length);
        Assert.NotEqual(dice.Rolled, new string(Enumerable.Range(0, 6000).Select(_ => DiceText.Letter(new RandomDice().Roll())).ToArray()));
    }
}

public class TargetingTests
{
    private static readonly TeamId Us = MapLibrary.Team1;
    private static readonly TeamId Ger = MapLibrary.Team2;

    [Fact]
    public void He_and_flame_on_an_enemy_in_a_building_count_the_building_they_bring_down()
    {
        double Value(bool buildingDamage)
        {
            var game = new Game(GameSetup.Create(Maps.AcrossTheDon, Factions.Us, Factions.Wehrmacht) with { BuildingDamage = buildingDamage });
            var state = game.State;
            var barn = MapLibrary.At(3, 4);
            var sappers = state.AddUnit(UsForces.Riflemen, new PlayerId(1), Us, MapLibrary.At(2, 4));
            state.Put(sappers with { Stats = sappers.Stats with { Attacks = [new(DamageType.Flame), new(DamageType.Flame)] } });
            state.AddUnit(Wehrmacht.Grenadiers, new PlayerId(2), Ger, barn);
            state.UpdateHex(barn, h => h with { StructureDamage = 1 }); // 1 health left: the Flame brings it down
            return Targeting.Plan(state, Us, AiWeights.Default, Visibility.SeenByTeam(state, Us)).ExpectedValue;
        }

        var w = AiWeights.Default;
        Assert.Equal(w.BuildingDamage + w.BuildingFall, Value(buildingDamage: true) - Value(buildingDamage: false), 6);
    }

    [Fact]
    public void Attackers_focus_on_the_target_they_can_destroy()
    {
        var game = new Game(GameSetup.Create(Maps.AcrossTheDon, Factions.Us, Factions.Wehrmacht));
        var state = game.State;
        var a = state.AddUnit(UsForces.Riflemen, new PlayerId(1), Us, MapLibrary.At(5, 5));
        var b = state.AddUnit(UsForces.Riflemen, new PlayerId(1), Us, MapLibrary.At(6, 5));
        var healthy = state.AddUnit(Wehrmacht.Grenadiers, new PlayerId(2), Ger, MapLibrary.At(5, 6));
        var hurt = state.AddUnit(Wehrmacht.Grenadiers, new PlayerId(2), Ger, MapLibrary.At(6, 6));
        state.Put(hurt with { Health = 2 });

        var plan = Targeting.Plan(state, Us, AiWeights.Default, Visibility.SeenByTeam(state, Us));

        Assert.Equal(2, plan.Assignments.Count);
        Assert.All(plan.Assignments, x => Assert.Equal(hurt.Id, x.Target));
        Assert.DoesNotContain(plan.Assignments, x => x.Target == healthy.Id);
        Assert.Contains(plan.Assignments, x => x.Attacker == a.Id);
        Assert.Contains(plan.Assignments, x => x.Attacker == b.Id);
    }

    [Fact]
    public void A_heavy_vehicle_with_he_splash_splits_its_damage_between_two_targets()
    {
        // A StuG III D (fixed HE with Splash, fixed AI) facing a hurt Sherman and Riflemen, both in its arc: its AI
        // cannot hurt the tank, so the HE goes at the tank and the AI at the Riflemen (DMG-2).
        var game = TestBoard.New();
        var state = game.State;
        var stug = TestBoard.Add(game, Ger, Dak.StugIIID, TestBoard.H(2, 0), HexDirection.West);
        var front = stug.Hex!.Value.Neighbor(HexDirection.West);
        var tank = TestBoard.Add(game, Us, UsForces.Sherman, front.Neighbor(HexDirection.West.Rotate(1)));
        state.Put(tank with { Health = 1 });
        var rifles = TestBoard.Add(game, Us, UsForces.Riflemen, front.Neighbor(HexDirection.West.Rotate(-1)));

        var plan = Targeting.Plan(state, Ger, AiWeights.Default, Visibility.SeenByTeam(state, Ger));

        Assert.Contains(plan.Assignments, x => x.Attacker == stug.Id && x.Only == DamageType.HighExplosive);
        Assert.Contains(plan.Assignments, x => x.Attacker == stug.Id && x.Only == DamageType.AntiInfantry && x.Target == rifles.Id);
        DamagePhase.Resolve(game.Clone(), plan.Assignments, new RandomDice(new Random(1))); // the rules take it
    }

    [Fact]
    public void A_thorough_plan_puts_each_damage_type_where_it_works_and_finds_the_sure_kill()
    {
        // Three Riflemen and a Sherman (AP, AI, AI) can all reach Grenadiers (4 health) and a Kubelwagen (2): the AI dice
        // together destroy the Grenadiers for certain, while a Kubelwagen resists AI. Shot by shot, every die chased the
        // Kubelwagen; the thorough search puts the AI on the Infantry and the AP on the vehicle.
        var game = TestBoard.New();
        var state = game.State;
        var rifles = new[] { TestBoard.H(-1, 0), TestBoard.H(-1, 1), TestBoard.H(0, 1) }
            .Select(h => TestBoard.Add(game, Us, UsForces.Riflemen, h)).ToList();
        var sherman = TestBoard.Add(game, Us, UsForces.Sherman, TestBoard.H(0, -1), HexDirection.East);
        var grenadiers = TestBoard.Add(game, Ger, Wehrmacht.Grenadiers, TestBoard.H(1, 0));
        var kubelwagen = TestBoard.Add(game, Ger, Wehrmacht.Kubelwagen, TestBoard.H(1, -1));
        var seen = Visibility.SeenByTeam(state, Us);

        var plan = Targeting.Plan(state, Us, AiWeights.Default, seen, thorough: true);

        Assert.Contains(new Assignment(sherman.Id, grenadiers.Id, DamageType.AntiInfantry), plan.Assignments);
        Assert.Contains(new Assignment(sherman.Id, kubelwagen.Id, DamageType.ArmorPiercing), plan.Assignments);
        Assert.Equal(2, plan.Assignments.Count(a => a.Target == grenadiers.Id && rifles.Any(r => r.Id == a.Attacker)));
        Assert.Equal(1, plan.KillChance[grenadiers.Id], 6);
        Assert.True(plan.ExpectedValue >= Targeting.Plan(state, Us, AiWeights.Default, seen).ExpectedValue);
        DamagePhase.Resolve(game.Clone(), plan.Assignments, new RandomDice(new Random(1))); // the rules take it
    }

    [Fact]
    public void A_thorough_plan_builds_on_dice_already_placed()
    {
        // The machine guns' committed fire already destroys the hurt Grenadiers for certain: the Riflemen shoot the others.
        var game = TestBoard.New();
        var state = game.State;
        var mg = TestBoard.Add(game, Us, UsForces.MachineGunTeam, TestBoard.H(-1, 1));
        var rifles = TestBoard.Add(game, Us, UsForces.Riflemen, TestBoard.H(-1, 0));
        var hurt = TestBoard.Add(game, Ger, Wehrmacht.Grenadiers, TestBoard.H(1, 0));
        state.Put(hurt with { Health = 1 });
        var healthy = TestBoard.Add(game, Ger, Wehrmacht.Grenadiers, TestBoard.H(0, 1));
        var seen = Visibility.SeenByTeam(state, Us);
        Assert.Equal(hurt.Id, Assert.Single(Targeting.Plan(state, Us, AiWeights.Default, seen, attackers: u => u.Id == rifles.Id, thorough: true).Assignments).Target);

        var placed = new Dictionary<UnitId, IReadOnlyList<Hit>> { [hurt.Id] = [new Hit(mg, [new AttackDie(DamageType.AntiInfantry)])] };
        var plan = Targeting.Plan(state, Us, AiWeights.Default, seen, attackers: u => u.Id == rifles.Id, thorough: true, alreadyPlaced: new AssignedDice(placed, new Dictionary<HexCoord, int>()));

        Assert.Equal(healthy.Id, Assert.Single(plan.Assignments).Target);
    }

    [Fact]
    public void Our_own_unit_caught_in_our_splash_costs_its_worth_but_no_vp()
    {
        // Only kills by the other side score: losing a unit to our own HE Splash hands the enemy nothing.
        var game = TestBoard.New();
        var mortar = TestBoard.Add(game, Us, UsForces.Riflemen, TestBoard.H(-2, 0));
        var own = TestBoard.Add(game, Us, UsForces.Riflemen, TestBoard.H(0, 0));
        game.State.Put(own with { Health = 1 });
        own = game.State[own.Id];
        var hit = new Hit(mortar, [new AttackDie(DamageType.AntiInfantry), new AttackDie(DamageType.AntiInfantry)]);
        var w = AiWeights.Default;

        var scored = Targeting.Value(game.State, own, [hit], w);
        var unscored = Targeting.Value(game.State, own, [hit], w, scoresVp: false);
        var kill = Combat.KillChance(Combat.Odds(Combat.PoolAgainst(game.State, own, [hit])), own.Health);
        Assert.True(kill > 0);
        Assert.Equal(kill * Evaluator.KillVp(game.State, own, w), scored - unscored, 6);
    }

    [Fact]
    public void Two_machine_guns_on_one_target_earn_its_pin_once()
    {
        // A unit is pinned only once: the second MG on it adds damage, not another pin.
        var game = TestBoard.New();
        var state = game.State;
        foreach (var hex in new[] { TestBoard.H(2, 0), TestBoard.H(3, 0) })
        {
            var mg = TestBoard.Add(game, Ger, Wehrmacht.Mg42Team, hex, HexDirection.West);
            state.Put(mg.With(UnitStatus.NoFire, false)); // set up, facing the Riflemen
        }
        var rifles = TestBoard.Add(game, Us, UsForces.Riflemen, TestBoard.H(0, 0));
        TargetPlan Plan(double pin) => Targeting.Plan(state, Ger, AiWeights.Default with { Pin = pin }, Visibility.SeenByTeam(state, Ger),
            attackers: DamagePhase.IsPinningMachineGun, machineGunsPin: true);

        var without = Plan(0);
        var with = Plan(2);
        Assert.Equal(2, without.Assignments.Count(a => a.Target == rifles.Id));
        Assert.Equal(2, with.Assignments.Count(a => a.Target == rifles.Id));
        Assert.Equal(2 * rifles.Stats.Attacks.Length, with.ExpectedValue - without.ExpectedValue, 6);
    }
}

public class WeightsTests
{
    [Fact]
    public void A_trained_minimum_gain_cannot_make_the_ai_pass_its_turns()
    {
        // Self-play pushed the Wehrmacht's to 1.9: it then ended turn after turn with CP left and its reserves at home.
        Assert.Equal(0.5, AiWeights.FromJson("""{ "MinimumGain": 1.9 }""").MinimumGain);
        Assert.InRange(AiWeights.ForFaction("Wehrmacht").MinimumGain, 0, 0.5);
        Assert.Equal(0.5, (AiWeights.Default with { MinimumGain = 3 }).Bounded().MinimumGain);
    }

    [Fact]
    public void Trained_knobs_stay_within_ten_times_their_default_and_lifetime_bonuses_within_their_bounds()
    {
        // Self-play pushed the British CamouflageLife to 72 (default 0.8): camouflaged units then scored 70 times their price.
        var loaded = AiWeights.FromJson("""{ "CamouflageLife": 72, "PowerPerCost": 1000, "Pin": 0.0001, "LeadCaution": 9 }""");
        Assert.Equal(3, loaded.CamouflageLife);
        Assert.Equal(AiWeights.Default.PowerPerCost * AiWeights.DefaultRange, loaded.PowerPerCost, 9);
        Assert.Equal(AiWeights.Default.Pin / AiWeights.DefaultRange, loaded.Pin, 9);
        Assert.Equal(3, loaded.LeadCaution);
        Assert.Equal(0, AiWeights.FromJson("""{ "FixedGunArc": 0 }""").FixedGunArc); // 0 switches a term off, and stays off
        Assert.Equal(AiWeights.Default, AiWeights.Default.Bounded()); // the defaults are within every bound
        foreach (var knob in AiWeights.Knobs)
        {
            var (min, max) = AiWeights.Bounds(knob);
            Assert.InRange((double)knob.GetValue(AiWeights.Default)!, min, max);
        }
    }

    [Fact]
    public void While_more_turns_follow_cp_spread_over_units_beats_cp_poured_into_one()
    {
        var game = TestBoard.New();
        var units = Enumerable.Range(0, 3).Select(i => TestBoard.Add(game, TestBoard.Us, UsForces.Riflemen, TestBoard.H(-3 + i, 3))).ToList();
        static double Spread(Game g, TurnContext turn)
        {
            var terms = new Dictionary<string, double>();
            // Past the opening (AiWeights.OpeningRounds), where CP are not spread.
            Evaluator.Score(g, TestBoard.Us, AiWeights.Default with { Noise = 0, OpeningRounds = 0 }, new EvalContext(g, TestBoard.Us, turn), terms);
            return terms.GetValueOrDefault("spread");
        }
        var poured = game.Clone();
        poured.State.Put(units[0] with { CpSpent = 3 });
        var spread = game.Clone();
        foreach (var unit in units)
            spread.State.Put(unit with { CpSpent = 1 });

        var early = TurnContext.For(1, 4, weGoFirst: true);
        Assert.Equal(0, Spread(spread, early));
        Assert.Equal(-6 * AiWeights.Default.Spread, Spread(poured, early), 6);
        Assert.Equal(0, Spread(poured, TurnContext.For(4, 4, weGoFirst: true))); // the last turn: nothing left to follow up
    }

    [Fact]
    public void Weights_save_and_load_and_mutate()
    {
        var weights = AiWeights.Default with { Exposure = 0.9 };
        Assert.Equal(weights, AiWeights.FromJson(weights.ToJson()));

        var mutant = weights.Mutate(new Random(1), 0.2, share: 0.3);
        Assert.NotEqual(weights, mutant);
        var ratios = AiWeights.Knobs.Select(k => (double)k.GetValue(mutant)! / (double)k.GetValue(weights)!).ToList();
        Assert.All(ratios, r => Assert.InRange(r, 0.3, 3.0));
        Assert.Contains(ratios, r => r == 1); // only some knobs move
        Assert.Equal(weights.Noise, mutant.Noise);  // not tuned
        Assert.Equal(AiWeights.Default, AiWeights.ForFaction("no such faction"));
    }
}

/// <summary>A small open board: Team 1 spawns on the left edge, Team 2 on the right, one Victory flag in the middle.</summary>
internal static class TestBoard
{
    public static readonly TeamId Us = MapLibrary.Team1;
    public static readonly TeamId Ger = MapLibrary.Team2;

    public static HexCoord H(int q, int r) => new(q, r);

    public static Game New(Action<MapBuilder>? extra = null)
    {
        var b = new MapBuilder("test");
        for (var q = -6; q <= 6; q++)
            for (var r = -6; r <= 6; r++)
                if (new HexCoord(q, r).Length <= 6)
                    b.AddHex(new HexCoord(q, r));
        b.SetSpawnArea(Us, H(-6, 0), H(-6, 1), H(-6, 2), H(-6, 3));
        b.SetSpawnArea(Ger, H(6, -3), H(6, -2), H(6, -1), H(6, 0));
        b.SetControlPoint(H(0, 0), ResourceType.Victory);
        extra?.Invoke(b);
        var map = b.Build();
        return new Game(GameSetup.Create(new MapEntry("test", "Test", () => map, new ResourceAmounts(6, 6, 6)), Factions.Us, Factions.Wehrmacht));
    }

    public static Unit Add(Game game, TeamId team, UnitProfile profile, HexCoord hex, HexDirection? facing = null) =>
        game.State.AddUnit(profile, game.Setup[team].Player, team, hex, facing ?? Sandbox.StartFacing(game.State.Map, team, profile));
}

public class AssaultTests
{
    [Fact]
    public void The_ai_assaults_an_enemy_on_its_flag_so_the_flag_is_not_neutralized()
    {
        var game = TestBoard.New();
        game.State.UpdateHex(TestBoard.H(0, 0), h => h with { Controller = TestBoard.Us });
        var grens = TestBoard.Add(game, TestBoard.Ger, Wehrmacht.Grenadiers, TestBoard.H(0, 0));
        game.State.Put(grens with { Health = 1 });
        var rifles = TestBoard.Add(game, TestBoard.Us, UsForces.Riflemen, TestBoard.H(-2, 0));

        var step = new ManeuverPlanner(AiWeights.Default with { Noise = 0 }, new Random(1))
            .Next(game, TestBoard.Us, cpLeft: 3, new EvalContext(game, TestBoard.Us, TurnContext.For(1, 4, weGoFirst: true)));

        Assert.Equal([new MoveUnit(rifles.Id, TestBoard.H(0, 0))], step);
    }

    [Fact]
    public void A_failed_assault_retreats_towards_home_and_a_won_one_takes_the_hex()
    {
        var game = TestBoard.New();
        var history = new GameHistory(game.Setup);
        history.Do(new PlaceUnit(TestBoard.Ger, Wehrmacht.Grenadiers.Name, TestBoard.H(0, 0)));
        history.Do(new PlaceUnit(TestBoard.Us, UsForces.Riflemen.Name, TestBoard.H(-1, 0)));
        history.Do(new MoveUnit(new UnitId(2), TestBoard.H(0, 0)));
        Assert.True(history.Game.State[new UnitId(2)].Has(UnitStatus.Assaulting));

        var ai = new HeuristicAi(AiWeights.Default, 1);
        var options = Retreat.AfterFailedAssault(history.Game.State, history.Game.State[new UnitId(2)]);
        var to = ai.RetreatAfterFailedAssault(history.Game.Clone(), TestBoard.Us, new UnitId(2), options);

        Assert.Equal(1, to.DistanceTo(TestBoard.H(0, 0)));
        Assert.True(to.Q < 0); // towards the Team 1 Spawn Area on the left
    }
}

public class PurchaseTests
{
    private static double ScoreOf(Game game, TeamId team, Func<GameAction, bool> which) =>
        new PurchasePlanner(AiWeights.Default, new Random(1)).Scores(game, team).Where(s => which(s.Action)).Select(s => s.Score).Single();

    [Fact]
    public void A_tier_building_waits_while_its_units_are_rounds_of_income_away()
    {
        // Wehrmacht Tier 3 costs 3 fuel; all its units need fuel and the base income is 1 a round.
        var game = TestBoard.New();
        game.UpdateEconomy(TestBoard.Ger, e => e with { Tier = 2 });
        TestBoard.Add(game, TestBoard.Ger, Wehrmacht.Grenadiers, TestBoard.H(4, 0));
        TestBoard.Add(game, TestBoard.Us, UsForces.Sherman, TestBoard.H(-4, 0));
        double Tier3(double wait) => new PurchasePlanner(AiWeights.Default with { Noise = 0, TierWait = wait }, new Random(1))
            .Scores(game, TestBoard.Ger).Single(s => s.Action is BuildTier).Score;

        game.UpdateEconomy(TestBoard.Ger, e => e with { Stockpile = new ResourceAmounts(10, 10, 5) });
        Assert.Equal(Tier3(0), Tier3(AiWeights.Default.TierWait), 6); // its units can follow at once

        game.UpdateEconomy(TestBoard.Ger, e => e with { Stockpile = new ResourceAmounts(10, 3, 5) });
        Assert.True(Tier3(AiWeights.Default.TierWait) <= Tier3(0) / (1 + 2 * AiWeights.Default.TierWait) + 1e-9); // 2+ rounds for 2+ fuel
    }

    [Fact]
    public void More_guns_count_for_less_on_a_unit_the_enemy_is_likely_to_kill_first()
    {
        var game = TestBoard.New();
        game.UpdateEconomy(TestBoard.Us, e => e with { Stockpile = new ResourceAmounts(0, 0, 10) });
        var rifles = TestBoard.Add(game, TestBoard.Us, UsForces.Riflemen, TestBoard.H(-1, 0));
        TestBoard.Add(game, TestBoard.Ger, Wehrmacht.Grenadiers, TestBoard.H(1, 0));
        double PlusAi(double risk) => new PurchasePlanner(AiWeights.Default with { Noise = 0, UpgradeRisk = risk }, new Random(1))
            .Scores(game, TestBoard.Us).Single(s => s.Action is BuyUpgrade { Slot: 1, Option: 1 } u && u.Unit == rifles.Id).Score;
        var calm = PlusAi(0.7) / PlusAi(0);

        // Down to its last health with three squads in range: as good as dead, so the dice count 1 - 0.7.
        game.State.Put(game.State[rifles.Id] with { Health = 1 });
        TestBoard.Add(game, TestBoard.Ger, Wehrmacht.Grenadiers, TestBoard.H(1, -1));
        TestBoard.Add(game, TestBoard.Ger, Wehrmacht.Grenadiers, TestBoard.H(0, 1));
        var exposed = PlusAi(0.7) / PlusAi(0);

        Assert.True(exposed < calm, $"{exposed} < {calm}");
        Assert.Equal(0.3, exposed, 6);
    }

    [Fact]
    public void Anti_tank_upgrades_only_matter_with_a_tank_in_reach()
    {
        var game = TestBoard.New();
        game.UpdateEconomy(TestBoard.Us, e => e with { Experience = 5 });
        var rifles = TestBoard.Add(game, TestBoard.Us, UsForces.Riflemen, TestBoard.H(-1, 0));
        TestBoard.Add(game, TestBoard.Ger, Wehrmacht.Grenadiers, TestBoard.H(1, 0));
        bool PlusAp(GameAction a) => a is BuyUpgrade { Slot: 0, Option: 0 } u && u.Unit == rifles.Id;
        bool PlusAi(GameAction a) => a is BuyUpgrade { Slot: 0, Option: 1 } u && u.Unit == rifles.Id;

        var apWithoutTank = ScoreOf(game, TestBoard.Us, PlusAp);
        Assert.True(ScoreOf(game, TestBoard.Us, PlusAi) > apWithoutTank);

        TestBoard.Add(game, TestBoard.Ger, Wehrmacht.PanzerIV, TestBoard.H(1, -1));
        Assert.True(ScoreOf(game, TestBoard.Us, PlusAp) > 2 * apWithoutTank);
    }

    [Fact]
    public void A_tank_counts_less_the_more_moving_it_takes_to_fight_it_and_overkill_counts_little()
    {
        // Panzer Grenadiers fire at 3 and move 3; a Sherman moves 3.
        var game = TestBoard.New();
        game.UpdateEconomy(TestBoard.Ger, e => e with { Stockpile = new ResourceAmounts(0, 0, 10) });
        var pzg = TestBoard.Add(game, TestBoard.Ger, Wehrmacht.PanzerGrenadiers, TestBoard.H(3, 0));
        var sherman = TestBoard.Add(game, TestBoard.Us, UsForces.Sherman, TestBoard.H(0, 0));
        bool PlusAp(GameAction a) => a is BuyUpgrade { Slot: 1 } u && u.Unit == pzg.Id;
        double ApWithShermanAt(HexCoord hex)
        {
            game.State.Put(game.State[sherman.Id] with { Hex = hex });
            return ScoreOf(game, TestBoard.Ger, PlusAp);
        }

        var inRange = ApWithShermanAt(TestBoard.H(0, 0));    // 3 away: neither has to move
        var oneMove = ApWithShermanAt(TestBoard.H(-2, 0));   // 5 away: after the Grenadiers move
        var bothMove = ApWithShermanAt(TestBoard.H(-6, 3));  // 9 away: only if both move
        game.State.Put(pzg with { Hex = TestBoard.H(6, -2) });
        var further = ApWithShermanAt(TestBoard.H(-6, 3));   // 12 away
        Assert.True(inRange > oneMove && oneMove > bothMove && bothMove > further, $"{inRange} {oneMove} {bothMove} {further}");

        // Two Panzer IVs already in range of the Sherman bring 4 AP: one more AP is mostly overkill.
        game.State.Put(pzg);
        var alone = ApWithShermanAt(TestBoard.H(0, 0));
        TestBoard.Add(game, TestBoard.Ger, Wehrmacht.PanzerIV, TestBoard.H(1, 1));
        TestBoard.Add(game, TestBoard.Ger, Wehrmacht.PanzerIV, TestBoard.H(1, -1));
        Assert.True(ScoreOf(game, TestBoard.Ger, PlusAp) < 0.5 * alone);
    }

    [Fact]
    public void Camouflage_is_worth_nothing_on_the_back_line()
    {
        var game = TestBoard.New();
        game.UpdateEconomy(TestBoard.Ger, e => e with { Experience = 5 });
        var back = TestBoard.Add(game, TestBoard.Ger, Wehrmacht.Grenadiers, TestBoard.H(6, -2));
        var front = TestBoard.Add(game, TestBoard.Ger, Wehrmacht.Grenadiers, TestBoard.H(1, 0));
        TestBoard.Add(game, TestBoard.Us, UsForces.Riflemen, TestBoard.H(-1, 0));
        bool CamoFor(GameAction a, Unit u) => a is BuyUpgrade { Slot: 0 } up && up.Unit == u.Id;

        Assert.Equal(0, ScoreOf(game, TestBoard.Ger, a => CamoFor(a, back)));
        Assert.True(ScoreOf(game, TestBoard.Ger, a => CamoFor(a, front)) > 0);
    }

    [Fact]
    public void Anti_tank_guns_are_worth_more_once_the_enemy_fields_tanks()
    {
        var game = TestBoard.New();
        game.UpdateEconomy(TestBoard.Us, e => e with { Tier = 2, Stockpile = new ResourceAmounts(20, 20, 20) });
        TestBoard.Add(game, TestBoard.Us, UsForces.Riflemen, TestBoard.H(-2, 0));
        TestBoard.Add(game, TestBoard.Ger, Wehrmacht.Grenadiers, TestBoard.H(2, 0));
        bool AtGun(GameAction a) => a is BuyUnit { Unit: var name } && name == UsForces.AtGun.Name;

        var before = ScoreOf(game, TestBoard.Us, AtGun);
        TestBoard.Add(game, TestBoard.Ger, Wehrmacht.PanzerIV, TestBoard.H(3, 0));
        TestBoard.Add(game, TestBoard.Ger, Wehrmacht.PanzerIV, TestBoard.H(3, -1));

        Assert.True(ScoreOf(game, TestBoard.Us, AtGun) > 1.5 * before);
    }
}

public class GuideBehaviourTests
{
    private static readonly AiWeights Quiet = AiWeights.Default with { Noise = 0 };

    [Fact]
    public void A_wrench_unit_on_a_held_flag_fortifies_it_with_spare_actions()
    {
        var game = TestBoard.New();
        game.State.UpdateHex(TestBoard.H(0, 0), h => h with { Controller = TestBoard.Us });
        var rifles = TestBoard.Add(game, TestBoard.Us, UsForces.Riflemen, TestBoard.H(0, 0));
        TestBoard.Add(game, TestBoard.Ger, Wehrmacht.Grenadiers, TestBoard.H(5, -2));

        var step = new ManeuverPlanner(Quiet, new Random(1))
            .Next(game, TestBoard.Us, cpLeft: 3, new EvalContext(game, TestBoard.Us, TurnContext.For(4, 4, weGoFirst: false)));

        Assert.NotNull(step);
        Assert.Contains(step!, a => a is BuildDefenses);
    }

    [Fact]
    public void Infantry_that_would_die_for_nothing_retreats_in_the_final_step()
    {
        var game = TestBoard.New();
        var hurt = TestBoard.Add(game, TestBoard.Us, UsForces.Riflemen, TestBoard.H(1, 1));
        game.State.Put(hurt with { Health = 1 });
        TestBoard.Add(game, TestBoard.Ger, Wehrmacht.PanzerGrenadiers, TestBoard.H(2, 1));
        TestBoard.Add(game, TestBoard.Ger, Wehrmacht.Grenadiers, TestBoard.H(2, 0));

        var retreats = new ManeuverPlanner(Quiet, new Random(1)).FinalRetreats(game, TestBoard.Us);

        Assert.Contains(retreats, r => r is RetreatUnit x && x.Unit == hurt.Id);
    }

    [Fact]
    public void Upgrades_are_bought_before_units_which_reveal_more()
    {
        var game = TestBoard.New();
        game.UpdateEconomy(TestBoard.Us, e => e with { Experience = 5, Stockpile = new ResourceAmounts(20, 0, 0) });
        TestBoard.Add(game, TestBoard.Us, UsForces.Riflemen, TestBoard.H(-1, 0));
        TestBoard.Add(game, TestBoard.Ger, Wehrmacht.Grenadiers, TestBoard.H(1, 0));
        TestBoard.Add(game, TestBoard.Ger, Wehrmacht.Grenadiers, TestBoard.H(1, -1));

        var eager = Quiet with { PurchaseThreshold = 1 };
        var planner = new PurchasePlanner(eager, new Random(1));
        Assert.Contains(planner.Scores(game, TestBoard.Us), s => s.Action is BuyUnit && s.Score >= eager.PurchaseThreshold);

        // The commander (picked with the XP, its tiers unlocked) comes first too; then the upgrade, before any unit.
        var next = planner.Next(game, TestBoard.Us);
        for (var i = 0; i < 6 && next is ChooseCommander or UnlockCommanderTier or SpawnCommanderUnit; i++)
        {
            next!.Apply(game);
            next = planner.Next(game, TestBoard.Us);
        }
        Assert.IsType<BuyUpgrade>(next);
    }

    [Fact]
    public void British_emplacements_are_built_next_to_a_wrench_unit()
    {
        var b = new MapBuilder("test");
        for (var q = -6; q <= 6; q++)
            for (var r = -6; r <= 6; r++)
                if (new HexCoord(q, r).Length <= 6)
                    b.AddHex(new HexCoord(q, r));
        b.SetSpawnArea(TestBoard.Us, TestBoard.H(-6, 0), TestBoard.H(-6, 1));
        b.SetSpawnArea(TestBoard.Ger, TestBoard.H(6, -1), TestBoard.H(6, 0));
        b.SetControlPoint(TestBoard.H(0, 0), ResourceType.Victory);
        var map = b.Build();
        var game = new Game(GameSetup.Create(new MapEntry("test", "Test", () => map, default), Factions.British, Factions.Wehrmacht));
        game.UpdateEconomy(TestBoard.Us, e => e with { Tier = 2, Stockpile = new ResourceAmounts(10, 10, 0) });
        var section = TestBoard.Add(game, TestBoard.Us, British.InfantrySection, TestBoard.H(-1, 0));
        TestBoard.Add(game, TestBoard.Ger, Wehrmacht.Grenadiers, TestBoard.H(2, 0));

        var emplacements = new PurchasePlanner(Quiet, new Random(1)).Scores(game, TestBoard.Us)
            .Select(s => s.Action).OfType<BuyUnit>().Where(u => u.Unit.Contains("Emplacement")).ToList();

        Assert.NotEmpty(emplacements);
        Assert.All(emplacements, e =>
        {
            Assert.Equal(section.Id, e.Builder);
            Assert.Equal(1, e.Hex.DistanceTo(section.Hex!.Value));
        });
    }

    [Fact]
    public void A_mortar_sets_up_early_over_the_flags_instead_of_wandering()
    {
        var game = TestBoard.New(b => b.SetControlPoint(TestBoard.H(2, -1), ResourceType.Victory));
        var mortar = TestBoard.Add(game, TestBoard.Us, UsForces.MortarTeam, TestBoard.H(-2, 0));
        TestBoard.Add(game, TestBoard.Us, UsForces.Riflemen, TestBoard.H(-1, 1));
        TestBoard.Add(game, TestBoard.Ger, Wehrmacht.Grenadiers, TestBoard.H(6, -2));

        var step = new ManeuverPlanner(Quiet, new Random(1))
            .Next(game, TestBoard.Us, cpLeft: 3, new EvalContext(game, TestBoard.Us, TurnContext.For(1, 4, weGoFirst: true)));

        Assert.NotNull(step);
        Assert.Contains(step!, a => a is SetUpUnit s && s.Unit == mortar.Id);
    }
}


public class TransportTests
{
    private static readonly AiWeights Quiet = AiWeights.Default with { Noise = 0 };

    private static Unit Board(Game game, TeamId team, UnitProfile transport, UnitProfile passenger, HexCoord hex, out Unit rider)
    {
        var car = TestBoard.Add(game, team, transport, hex);
        rider = game.State.AddPassenger(passenger, game.Setup[team].Player, team, car.Id);
        return car;
    }

    [Fact]
    public void A_passenger_cannot_be_hit_but_its_transport_puts_both_at_stake()
    {
        var game = TestBoard.New();
        var jeep = Board(game, TestBoard.Us, UsForces.WillysJeep, UsForces.Riflemen, TestBoard.H(0, 0), out var rifles);
        TestBoard.Add(game, TestBoard.Ger, Wehrmacht.Grenadiers, TestBoard.H(2, 0));

        var threat = ThreatMap.Against(game.State, TestBoard.Us);

        Assert.Equal(0, threat.DangerTo(game.State, rifles));
        Assert.True(threat.DangerTo(game.State, jeep) > 0);
        Assert.Equal(UnitValues.Alive(jeep, Quiet.HealthShare) + UnitValues.Alive(rifles, Quiet.HealthShare),
            Evaluator.AtStake(game.State, jeep, Quiet), 6);
    }

    [Fact]
    public void Destroying_a_loaded_transport_is_worth_its_passenger_too()
    {
        var game = TestBoard.New();
        var empty = TestBoard.Add(game, TestBoard.Us, UsForces.WillysJeep, TestBoard.H(0, 2));
        var loaded = Board(game, TestBoard.Us, UsForces.WillysJeep, UsForces.Riflemen, TestBoard.H(0, 0), out _);
        var shermanDice = TestBoard.Add(game, TestBoard.Ger, Wehrmacht.PanzerIV, TestBoard.H(2, 0));
        Hit Hit(Unit target) => new(shermanDice, Combat.DiceAgainst(game.State, shermanDice, target, Visibility.SeenByTeam(game.State, TestBoard.Ger)));

        Assert.True(Targeting.Value(game.State, loaded, [Hit(loaded)], Quiet) > Targeting.Value(game.State, empty, [Hit(empty)], Quiet) + 3);
    }

    [Fact]
    public void An_enemy_passenger_threatens_everywhere_its_transport_can_drive()
    {
        var game = TestBoard.New();
        var rifles = TestBoard.Add(game, TestBoard.Us, UsForces.Riflemen, TestBoard.H(-2, 0));
        Board(game, TestBoard.Ger, Wehrmacht.Kubelwagen, Wehrmacht.Grenadiers, TestBoard.H(4, 0), out _);

        // The Kubelwagen drives up to 4 hexes and the Grenadiers fire out of it: both can reach the Riflemen (with
        // enough enemy turns left to bring both).
        var danger = ThreatMap.Against(game.State, TestBoard.Us, enemyTurnsLeft: 2).DangerTo(game.State, rifles);

        Assert.Equal(2, danger, 6);
    }

    [Fact]
    public void Only_as_many_enemy_units_as_its_turns_can_bring_count_towards_the_danger()
    {
        var game = TestBoard.New();
        var rifles = TestBoard.Add(game, TestBoard.Us, UsForces.Riflemen, TestBoard.H(-2, 0));
        TestBoard.Add(game, TestBoard.Ger, Wehrmacht.Grenadiers, TestBoard.H(2, 0));
        TestBoard.Add(game, TestBoard.Ger, Wehrmacht.Grenadiers, TestBoard.H(2, -1));
        TestBoard.Add(game, TestBoard.Ger, Wehrmacht.Grenadiers, TestBoard.H(2, 1));

        // Each must move 2 to get in range: one turn left brings one of them, three bring all.
        Assert.Equal(1, ThreatMap.Against(game.State, TestBoard.Us, enemyTurnsLeft: 1).DangerTo(game.State, rifles), 6);
        Assert.Equal(3, ThreatMap.Against(game.State, TestBoard.Us, enemyTurnsLeft: 3).DangerTo(game.State, rifles), 6);
    }

    [Fact]
    public void A_camouflaged_sniper_is_only_in_danger_where_the_enemy_can_spot_it()
    {
        var game = TestBoard.New();
        var sniper = TestBoard.Add(game, TestBoard.Us, Soviet.Sniper, TestBoard.H(-1, 0));
        var rifles = TestBoard.Add(game, TestBoard.Us, UsForces.Riflemen, TestBoard.H(-1, 1));
        TestBoard.Add(game, TestBoard.Ger, Wehrmacht.Grenadiers, TestBoard.H(1, 0));

        // The Grenadiers are in range of both, but with no turns left they cannot come next to the sniper to spot it.
        var settled = ThreatMap.Against(game.State, TestBoard.Us, enemyTurnsLeft: 0);
        Assert.Equal(0, settled.DangerTo(game.State, sniper));
        Assert.True(settled.DangerTo(game.State, rifles) > 0);

        // With a turn left they can walk up to it.
        Assert.True(ThreatMap.Against(game.State, TestBoard.Us, enemyTurnsLeft: 1).DangerTo(game.State, sniper) > 0);
    }

    [Fact]
    public void A_loaded_transport_drives_its_passenger_into_firing_range_instead_of_dropping_it_off()
    {
        var game = TestBoard.New();
        var car = Board(game, TestBoard.Us, Soviet.ScoutCar, Soviet.Sniper, TestBoard.H(-5, 1), out var sniper);
        TestBoard.Add(game, TestBoard.Ger, Wehrmacht.Grenadiers, TestBoard.H(2, 0));

        var step = new ManeuverPlanner(Quiet, new Random(1))
            .Next(game, TestBoard.Us, cpLeft: 3, new EvalContext(game, TestBoard.Us, TurnContext.For(4, 4, weGoFirst: false)));

        var move = Assert.IsType<MoveUnit>(Assert.Single(step!));
        Assert.Equal(car.Id, move.Unit);
        Assert.True(move.To.DistanceTo(TestBoard.H(2, 0)) < TestBoard.H(-5, 1).DistanceTo(TestBoard.H(2, 0)));
        _ = sniper;
    }
}

public class MatchFlowTests
{
    private static (MatchFlow Flow, TeamId Human, TeamId Ai) VersusAi(int seed = 3)
    {
        var setup = GameSetup.Create(Maps.AcrossTheDon, Factions.Us, Factions.Wehrmacht);
        var history = new GameHistory(setup);
        var ai = setup.Team2.Team;
        var flow = new MatchFlow(history, new Dictionary<TeamId, IGameAi> { [ai] = new HeuristicAi(AiWeights.Default, seed) }, diceSeed: seed);
        return (flow, setup.Team1.Team, ai);
    }

    /// <summary>Runs the computer's part until it is the person's move.</summary>
    private static void RunAi(MatchFlow flow)
    {
        for (var i = 0; i < 2000 && flow.Advance(); i++)
        {
        }
    }

    [Fact]
    public void A_person_and_the_ai_take_turns_through_a_whole_round()
    {
        var (flow, human, ai) = VersusAi();
        var helper = new PurchasePlanner(AiWeights.Default, new Random(1)); // places the person's starting units

        RunAi(flow);
        Assert.Equal(MatchStep.Setup, flow.Position.Step);
        Assert.Equal(human, flow.Position.Team);
        while (flow.Position is { Step: MatchStep.Setup } p && p.Team == human)
        {
            var place = helper.Next(flow.History.Game, human, freeOnly: true)!;
            Assert.Null(flow.WhyNot(place, human));
            flow.History.Do(place);
            RunAi(flow);
        }

        // The team going first draws an Operations card and picks the number of turns.
        RunAi(flow);
        if (flow.Position is { Step: MatchStep.Operation } pick)
        {
            Assert.Equal(human, pick.Team);
            Assert.True(pick.Begun);
            Assert.NotNull(Assert.IsType<OperationDraw>(flow.History.Game.Operation));
            Assert.NotNull(flow.WhyNot(new PickOperation(human, OperationSide.Bottom), ai));
            Assert.Null(flow.WhyNot(new PickOperation(human, OperationSide.Bottom), human));
            flow.History.Do(new PickOperation(human, OperationSide.Bottom));
        }
        var turns = flow.History.Game.TurnsThisRound!.Value;
        Assert.InRange(turns, 2, 5);
        var aiTurns = 0;
        for (var turn = 1; turn <= turns; turn++)
        {
            RunAi(flow);
            Assert.Equal(new MatchPosition(MatchStep.Maneuver, human, turn, Begun: true), flow.Position);
            flow.CloseTurn(human);
            aiTurns++;
        }
        RunAi(flow);
        Assert.Equal(MatchStep.FinalRetreats, flow.Position.Step);
        Assert.Equal(human, flow.Position.Team);
        flow.CloseRetreats(human);
        RunAi(flow);
        Assert.Equal(MatchStep.Damage, flow.Position.Step);
        flow.RollDamage([]);
        RunAi(flow);
        Assert.Equal(MatchStep.Purchases, flow.Position.Step);
        Assert.Equal(human, flow.Position.Team);
        flow.ClosePurchases(human);
        RunAi(flow);

        // Round 2 began: the AI moved in round 1, and the log replays.
        Assert.Equal(2, flow.History.Game.Round);
        Assert.Contains(flow.History.Log, l => l.Action is MoveUnit m && flow.History.Game.State.TryGetUnit(m.Unit, out var u) && u.Team == ai);
        Assert.Equal(aiTurns, flow.History.Log.Count(l => l.Round == 1 && l.Action is EndTurn e && e.Team == ai));
        Assert.Empty(flow.Problems);
        var replay = GameHistory.FromJson(flow.History.ToJson(), out var problem);
        Assert.Null(problem);
        Assert.Equal(flow.History.Log.Count, replay.Log.Count);
    }

    [Fact]
    public void A_person_may_only_move_in_their_own_turn_and_within_its_3_cp()
    {
        var (flow, human, _) = VersusAi();
        flow.History.Do(new StartMatch(human));
        var helper = new PurchasePlanner(AiWeights.Default, new Random(1));
        while (flow.Position.Step == MatchStep.Setup)
        {
            if (flow.Position.Team == human)
                flow.History.Do(helper.Next(flow.History.Game, human, freeOnly: true)!);
            else
                flow.Advance();
        }
        var units = flow.History.Game.State.Units.Where(u => u.Team == human).ToList();
        HexCoord Costing(Unit u, int cp) => Movement.RangeOf(flow.History.Game.State, u).Destinations.First(d => d.Value == cp).Key;
        var first = Costing(units[0], 2);

        Assert.Equal(new MatchPosition(MatchStep.Maneuver, human, 1), flow.Position);
        Assert.NotNull(flow.WhyNot(new MoveUnit(units[0].Id, first), human)); // the turn has not begun
        flow.Advance(); // begins the person's turn 1
        Assert.Null(flow.WhyNot(new MoveUnit(units[0].Id, first), human));
        flow.History.Do(new MoveUnit(units[0].Id, first));
        Assert.Contains("CP", flow.WhyNot(new MoveUnit(units[1].Id, Costing(units[1], 2)), human)); // 2 + 2 > 3 CP a turn
        Assert.Null(flow.WhyNot(new MoveUnit(units[1].Id, Costing(units[1], 1)), human));
        Assert.NotNull(flow.WhyNot(new BuyUnit(human, UsForces.Riflemen.Name, MapLibrary.At(0, 5)), human)); // not the Supply Phase
        Assert.NotNull(flow.WhyNot(new EndTurn(human, 1), human)); // the flow logs its own markers
    }

    [Fact]
    public void Commander_actions_follow_the_match_steps()
    {
        var (flow, human, ai) = VersusAi();
        var choose = new ChooseCommander(human, Commanders.InfantryDoctrine.Name);

        Assert.Null(flow.WhyNot(choose, human)); // at any time
        Assert.NotNull(flow.WhyNot(choose, ai));
        flow.History.Do(choose);
        Assert.Contains("Supply Phase", flow.WhyNot(new UnlockCommanderTier(human, 1), human)); // a purchase
        Assert.NotNull(flow.WhyNot(new SpawnCommanderUnit(human, 3, UsForces.Riflemen.Name, MapLibrary.At(0, 5)), human));
        Assert.Null(flow.WhyNot(new TradeExperience(human, ResourceType.Fuel), human));
        Assert.NotNull(flow.WhyNot(new TradeExperience(ai, ResourceType.Fuel), human));
        Assert.All(new GameAction[]
        {
            choose, new UnlockCommanderTier(human, 1), new SpawnCommanderUnit(human, 3, "Riflemen", MapLibrary.At(0, 5)),
            new ToggleProduction(new UnitId(1)), new MakeEliteVehicle(new UnitId(1)), new CommanderHeal(new UnitId(1)),
            new PantherAdvance(new UnitId(1)), new TradeExperience(human, ResourceType.Fuel),
        }, a => Assert.False(MatchFlow.IsSandbox(a)));
    }

    /// <summary>The heuristic AI, except that its first Maneuver step ends with a move of a unit that does not exist.</summary>
    private sealed class HalfIllegalAi(IGameAi honest) : IGameAi
    {
        public int Tried { get; private set; }
        public GameAction? Planned { get; private set; }
        public string Name => "half illegal";
        public GameAction StartingUnit(Game game, TeamId team) => honest.StartingUnit(game, team);
        public OperationSide PickOperation(Game game, TeamId team) => honest.PickOperation(game, team);
        public void BeginTurn(Game game, TeamId team, TurnContext turn) => honest.BeginTurn(game, team, turn);
        public IReadOnlyList<GameAction> FinalRetreats(Game game, TeamId team) => honest.FinalRetreats(game, team);
        public IReadOnlyList<Assignment> MachineGunTargets(Game game, TeamId team) => honest.MachineGunTargets(game, team);
        public IReadOnlyList<Assignment> Targets(Game game, TeamId team, IReadOnlySet<UnitId> pinned) => honest.Targets(game, team, pinned);
        public GameAction? NextPurchase(Game game, TeamId team) => honest.NextPurchase(game, team);
        public HexCoord RetreatAfterFailedAssault(Game game, TeamId team, UnitId unit, IReadOnlySet<HexCoord> options) =>
            honest.RetreatAfterFailedAssault(game, team, unit, options);

        public IReadOnlyList<GameAction>? NextManeuver(Game game, TeamId team, int cpLeft)
        {
            var step = honest.NextManeuver(game, team, cpLeft);
            if (step is null || Tried > 0)
                return step;
            Tried++;
            Planned = step[0];
            return [.. step, new MoveUnit(new UnitId(999_999), default)];
        }
    }

    /// <summary>Adds a target for a unit that does not exist to the honest AI's damage plan.</summary>
    private sealed class GhostTargetAi(IGameAi honest) : IGameAi
    {
        public IReadOnlyList<Assignment>? Honest { get; private set; }

        public string Name => honest.Name;
        public GameAction StartingUnit(Game game, TeamId team) => honest.StartingUnit(game, team);
        public OperationSide PickOperation(Game game, TeamId team) => honest.PickOperation(game, team);
        public void BeginTurn(Game game, TeamId team, TurnContext turn) => honest.BeginTurn(game, team, turn);
        public IReadOnlyList<GameAction>? NextManeuver(Game game, TeamId team, int cpLeft) => honest.NextManeuver(game, team, cpLeft);
        public IReadOnlyList<GameAction> FinalRetreats(Game game, TeamId team) => honest.FinalRetreats(game, team);
        public IReadOnlyList<Assignment> MachineGunTargets(Game game, TeamId team) => honest.MachineGunTargets(game, team);
        public GameAction? NextPurchase(Game game, TeamId team) => honest.NextPurchase(game, team);
        public HexCoord RetreatAfterFailedAssault(Game game, TeamId team, UnitId unit, IReadOnlySet<HexCoord> options) =>
            honest.RetreatAfterFailedAssault(game, team, unit, options);

        public IReadOnlyList<Assignment> Targets(Game game, TeamId team, IReadOnlySet<UnitId> pinned)
        {
            var targets = honest.Targets(game, team, pinned);
            if (Honest is not null || targets.Count == 0)
                return targets;
            Honest = targets;
            return [.. targets, new Assignment(new UnitId(999_999), targets[0].Target)];
        }
    }

    [Fact]
    public void With_ais_only_a_refused_attack_is_dropped_and_the_others_still_fire()
    {
        var setup = GameSetup.Create(Maps.AcrossTheDon, Factions.Us, Factions.Wehrmacht);
        var ghost = new GhostTargetAi(new HeuristicAi(AiWeights.Default, 3));
        var flow = new MatchFlow(new GameHistory(setup),
            new Dictionary<TeamId, IGameAi> { [setup.Team1.Team] = ghost, [setup.Team2.Team] = new HeuristicAi(AiWeights.Default, 4) }, diceSeed: 3);

        for (var i = 0; i < 5000 && !flow.History.Log.Any(l => l.Action is ResolveDamage r && ghost.Honest is { } h && h.All(r.Attacks.Contains)); i++)
            Assert.True(flow.Advance());

        var resolved = flow.History.Log.Select(l => l.Action).OfType<ResolveDamage>().Last();
        Assert.NotNull(ghost.Honest);
        Assert.All(ghost.Honest!, a => Assert.Contains(a, resolved.Attacks));
        Assert.DoesNotContain(resolved.Attacks, a => a.Attacker == new UnitId(999_999));
        Assert.Contains(flow.Problems, p => p.Contains("damage plan refused") && p.Contains("1 of"));
    }

    [Fact]
    public void An_ai_step_the_table_rules_refuse_is_taken_back_whole()
    {
        var setup = GameSetup.Create(Maps.AcrossTheDon, Factions.Us, Factions.Wehrmacht);
        var cheat = new HalfIllegalAi(new HeuristicAi(AiWeights.Default, 3));
        var flow = new MatchFlow(new GameHistory(setup),
            new Dictionary<TeamId, IGameAi> { [setup.Team1.Team] = cheat, [setup.Team2.Team] = new HeuristicAi(AiWeights.Default, 4) }, diceSeed: 3);

        var before = 0;
        for (var i = 0; i < 2000 && cheat.Tried == 0; i++)
        {
            before = flow.History.Log.Count;
            Assert.True(flow.Advance());
        }

        Assert.Equal(1, cheat.Tried);
        Assert.NotNull(cheat.Planned);
        Assert.Equal(before, flow.History.Log.Count); // its legal first action was taken back too
        Assert.Contains(flow.Problems, p => p.Contains("That unit is gone."));
    }

    [Fact]
    public void Undo_drops_the_machine_gun_fire_committed_on_the_board_it_took_back()
    {
        var setup = GameSetup.Create(Maps.AcrossTheDon, Factions.Us, Factions.Wehrmacht);
        var flow = new MatchFlow(new GameHistory(setup), new Dictionary<TeamId, IGameAi>
        {
            [setup.Team1.Team] = new HeuristicAi(AiWeights.Default, 3), [setup.Team2.Team] = new HeuristicAi(AiWeights.Default, 4),
        }, diceSeed: 3);
        for (var i = 0; i < 2000 && flow.Position.Step != MatchStep.Damage; i++)
            Assert.True(flow.Advance());
        Assert.Equal(MatchStep.Damage, flow.Position.Step);
        var us = setup.Team1.Team;

        flow.History.Do(new AdjustExperience(us, 1));
        flow.CommitMachineGuns([]);
        Assert.NotNull(flow.CommittedMachineGuns);
        flow.Undo();
        flow.History.Do(new AdjustExperience(us, 2)); // the log is as long again, with another board

        Assert.Null(flow.CommittedMachineGuns);
    }

    [Fact]
    public void People_see_the_ais_targets_before_the_dice_are_rolled()
    {
        var setup = GameSetup.Create(Maps.AcrossTheDon, Factions.Us, Factions.Wehrmacht);
        var history = new GameHistory(setup);
        var (us, ger) = (setup.Team1.Team, setup.Team2.Team);
        history.Do(new StartMatch(us));
        var rifles = history.Do(new PlaceUnit(us, "Riflemen", MapLibrary.At(2, 3))).Unit!.Value;
        var grenadiers = history.Do(new PlaceUnit(ger, "Grenadiers", MapLibrary.At(3, 3))).Unit!.Value;
        for (var turn = 1; turn <= 4; turn++)
        {
            foreach (var team in new[] { us, ger })
            {
                history.Do(new BeginTurn(team, turn));
                history.Do(new EndTurn(team, turn));
            }
        }
        history.Do(new EndRetreats(us));
        history.Do(new EndRetreats(ger));
        var flow = new MatchFlow(history, new Dictionary<TeamId, IGameAi> { [ger] = new HeuristicAi(AiWeights.Default, 5) }, diceSeed: 5);
        Assert.Equal(MatchStep.Damage, flow.Position.Step);

        var targets = flow.CommitTargets([new Assignment(rifles, grenadiers)]);
        Assert.Contains(targets, a => a.Attacker == grenadiers && a.Target == rifles); // the AI's, shown before any die
        Assert.Same(targets, flow.CommittedTargets);
        Assert.DoesNotContain(history.Log, l => l.Action is ResolveDamage);

        var rolled = flow.RollDamage([]); // the committed targets, the person's included
        Assert.Equal(targets, rolled.Attacks);
        Assert.Null(flow.CommittedTargets);
    }
}

/// <summary>
/// Heavy vehicles' facing: Frontal Armor (5.7) against the enemy's AP, fixed guns that fire only into the front arc
/// while the turret fires all round, and turning as part of a move (MOV-5).
/// </summary>
public class FrontalArmorTests
{
    private static readonly AiWeights Quiet = AiWeights.Default with { Noise = 0 };

    [Fact]
    public void An_enemy_heavy_s_fixed_guns_threaten_only_its_front_arc_until_it_turns()
    {
        var game = TestBoard.New();
        TestBoard.Add(game, TestBoard.Ger, Wehrmacht.PanzerIV, TestBoard.H(0, 0), HexDirection.East); // turret AP AP, fixed AI
        var ahead = TestBoard.Add(game, TestBoard.Us, UsForces.Riflemen, TestBoard.H(2, 0));
        var behind = TestBoard.Add(game, TestBoard.Us, UsForces.Riflemen, TestBoard.H(-2, 0));
        var turret = 2 * UnitValues.DieAgainst(DamageType.ArmorPiercing, UnitType.Infantry);
        var fixedGun = UnitValues.DieAgainst(DamageType.AntiInfantry, UnitType.Infantry);

        var settled = ThreatMap.Against(game.State, TestBoard.Us, enemyTurnsLeft: 0);
        Assert.Equal(turret + fixedGun, settled.DangerTo(game.State, ahead), 6);
        Assert.Equal(turret, settled.DangerTo(game.State, behind), 6);

        // With a turn left it can turn its fixed gun round, which costs CP like a move (at the weight of one).
        var moving = ThreatMap.Against(game.State, TestBoard.Us, afterMoving: 0.5, enemyTurnsLeft: 1);
        Assert.Equal(turret + 0.5 * fixedGun, moving.DangerTo(game.State, behind), 6);

        // With its CP (and Speed Die) spent this round it cannot turn: the fixed gun stays on its front arc.
        var tank = game.State.Units.Single(u => u.Team == TestBoard.Ger);
        game.State.Put(tank with { CpSpent = CommandPoints.Limit(tank), SpeedDiceUsed = tank.Stats.SpeedDice });
        var spent = ThreatMap.Against(game.State, TestBoard.Us, afterMoving: 0.5, enemyTurnsLeft: 1);
        Assert.Equal(turret, spent.DangerTo(game.State, behind), 6);
        Assert.Equal(turret + fixedGun, spent.DangerTo(game.State, ahead), 6);
    }

    [Fact]
    public void A_heavy_vehicle_s_fixed_guns_pull_its_front_towards_the_enemy()
    {
        var game = TestBoard.New();
        var panzer = TestBoard.Add(game, TestBoard.Ger, Wehrmacht.PanzerIV, TestBoard.H(0, 0), HexDirection.East);
        TestBoard.Add(game, TestBoard.Us, UsForces.Riflemen, TestBoard.H(4, 0)); // one hex out of range, in front
        double FixedArc(Game g)
        {
            var terms = new Dictionary<string, double>();
            Evaluator.Score(g, TestBoard.Ger, Quiet, new EvalContext(g, TestBoard.Ger, TurnContext.For(1, 4, weGoFirst: true), Quiet), terms);
            return terms.GetValueOrDefault("fixed arc");
        }
        var away = game.Clone();
        away.State.Put(panzer with { Facing = HexDirection.West });

        Assert.True(FixedArc(game) > 0);
        Assert.Equal(0, FixedArc(away));
    }

    [Fact]
    public void A_heavy_vehicle_facing_the_enemy_s_ap_guns_is_in_less_danger_than_one_showing_its_rear()
    {
        var game = TestBoard.New();
        var facing = TestBoard.Add(game, TestBoard.Us, UsForces.Sherman, TestBoard.H(0, 0), HexDirection.East);
        TestBoard.Add(game, TestBoard.Ger, Wehrmacht.PanzerIV, TestBoard.H(2, 0)); // 2 AP from where it stands
        var threat = ThreatMap.Against(game.State, TestBoard.Us, enemyTurnsLeft: 0);

        var front = threat.DangerTo(game.State, facing);
        var rear = threat.DangerTo(game.State, facing with { Facing = HexDirection.West });

        Assert.Equal(2, rear, 6);
        Assert.Equal(2 - DefenseMatrix.FrontalArmorDice * Combat.BlockChance, front, 6);
    }

    [Fact]
    public void A_heavy_vehicle_moves_and_ends_its_step_facing_the_enemy_armor_that_can_come_for_it()
    {
        var game = TestBoard.New();
        var sherman = TestBoard.Add(game, TestBoard.Us, UsForces.Sherman, TestBoard.H(-2, 0), HexDirection.NorthEast);
        var panzer = TestBoard.Add(game, TestBoard.Ger, Wehrmacht.PanzerIV, TestBoard.H(4, 0));
        var context = new EvalContext(game, TestBoard.Us, TurnContext.For(1, 4, weGoFirst: true), Quiet);
        var planner = new ManeuverPlanner(Quiet, new Random(1));

        var (_, steps) = planner.Ranked(game, TestBoard.Us, 1, context);
        Assert.Contains(steps, s => s.Step is [MoveUnit { Facing: not null }]);

        var step = planner.Next(game, TestBoard.Us, cpLeft: 1, context);
        var trial = game.Clone();
        foreach (var action in step!)
            action.Apply(trial);
        var moved = trial.State[sherman.Id];
        Assert.True(FiringArc.FrontalArmorApplies(moved.Hex!.Value, moved.Facing!.Value, panzer.Hex!.Value),
            $"{string.Join(", ", step)} leaves it facing {moved.Facing} at {moved.Hex}");
    }
}
