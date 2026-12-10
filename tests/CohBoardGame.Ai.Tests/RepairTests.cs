namespace CohBoardGame.Ai.Tests;

/// <summary>SUP-12: the AI's repairs, its value for engineers next to damaged vehicles, and the match's Repairs step.</summary>
public class RepairTests
{
    private static readonly TeamId Ger = MapLibrary.Team1;
    private static readonly TeamId Us = MapLibrary.Team2;

    private static Game NewGame() => new(GameSetup.Create(Maps.AcrossTheDon, Factions.Wehrmacht, Factions.Us));

    private static Unit Damaged(GameState state, TeamId team, UnitProfile profile, HexCoord hex, int damage)
    {
        var unit = state.AddUnit(profile, new PlayerId(team.Value), team, hex, HexDirection.East);
        unit = unit with { Health = unit.Health - damage };
        state.Put(unit);
        return unit;
    }

    [Fact]
    public void The_ai_repairs_the_unit_where_health_is_worth_the_most()
    {
        var state = NewGame().State;
        var grenadiers = state.AddUnit(Wehrmacht.Grenadiers, new PlayerId(1), Ger, MapLibrary.At(5, 5)); // 1 Wrench
        var panzer = Damaged(state, Ger, Wehrmacht.PanzerIV, MapLibrary.At(5, 4), damage: 1);
        Damaged(state, Ger, Wehrmacht.Kubelwagen, MapLibrary.At(6, 5), damage: 1);

        var orders = RepairPlanner.Plan(state, Ger, AiWeights.Default);

        Assert.Equal([new RepairOrder(grenadiers.Id, panzer.Id)], orders);
    }

    [Fact]
    public void Two_wrenches_go_where_they_bring_back_the_most()
    {
        var state = NewGame().State;
        var pios = state.AddUnit(Okw.Sturmpioneers, new PlayerId(1), Ger, MapLibrary.At(5, 5)); // 2 Wrenches
        var panzer = Damaged(state, Ger, Wehrmacht.PanzerIV, MapLibrary.At(5, 4), damage: 2);
        var kubel = Damaged(state, Ger, Wehrmacht.Kubelwagen, MapLibrary.At(6, 5), damage: 1);

        var orders = RepairPlanner.Plan(state, Ger, AiWeights.Default);

        Assert.Equal(2, orders.Count);
        Assert.All(orders, o => Assert.Equal(pios.Id, o.Mechanic));
        Assert.Contains(orders, o => o.Target == panzer.Id);
        Supply.ReinforceAndRepair(state.Clone(), orders); // the rules take them
        _ = kubel;
    }

    [Fact]
    public void An_engineer_next_to_a_damaged_vehicle_counts_for_the_repair_to_come()
    {
        var game = NewGame();
        var state = game.State;
        var panzer = Damaged(state, Ger, Wehrmacht.PanzerIV, MapLibrary.At(5, 4), damage: 2);
        var grenadiers = state.AddUnit(Wehrmacht.Grenadiers, new PlayerId(1), Ger, MapLibrary.At(8, 2));
        Assert.Equal(0, RepairPlanner.Value(state, Ger, AiWeights.Default));

        double Repair()
        {
            var terms = new Dictionary<string, double>();
            Evaluator.Score(game, Ger, AiWeights.Default, breakdown: terms);
            return terms.GetValueOrDefault("repair");
        }
        var apart = Repair();
        state.Put(state[grenadiers.Id] with { Hex = MapLibrary.At(5, 5) });
        Assert.True(RepairPlanner.Value(state, Ger, AiWeights.Default) > 0);
        Assert.True(Repair() > apart);
        _ = panzer;
    }

    // ------------------------------------------------------------------ the match's Repairs step

    private static void RunAi(MatchFlow flow)
    {
        for (var i = 0; i < 2000 && flow.Advance(); i++)
        {
        }
    }

    /// <summary>A hex with no unit within two hexes, outside the Spawn Areas, and two neighbours not across a red line.</summary>
    private static (HexCoord Hex, HexCoord A, HexCoord B) Quiet(GameState state, IReadOnlySet<HexCoord> taken)
    {
        bool Free(HexCoord h) => state.Map.Contains(h) && state.Map[h].SpawnArea is null && !taken.Contains(h)
            && Sandbox.PlacementProblem(state, h, UnitType.HeavyVehicle) is null && Sandbox.PlacementProblem(state, h, UnitType.Infantry) is null
            && h.Within(2).All(n => !state.Units.Any(u => u.Hex == n) && !taken.Contains(n));
        foreach (var tile in state.Map.Tiles.OrderBy(t => t.Coord.R).ThenBy(t => t.Coord.Q))
        {
            var hex = tile.Coord;
            if (!Free(hex))
                continue;
            var near = state.Map.Neighbors(hex).Where(n => Free(n) && hex.DirectionTo(n) is { } d && !state.Map.IsImpassable(hex, d)).Take(2).ToList();
            if (near.Count == 2)
                return (hex, near[0], near[1]);
        }
        throw new InvalidOperationException("No quiet corner on the map.");
    }

    [Fact]
    public void People_choose_their_repairs_and_the_computer_makes_its_own_as_the_round_ends()
    {
        var setup = GameSetup.Create(Maps.AcrossTheDon, Factions.Us, Factions.Wehrmacht);
        var human = setup.Team1.Team;
        var ai = setup.Team2.Team;
        var flow = new MatchFlow(new GameHistory(setup), new Dictionary<TeamId, IGameAi> { [ai] = new HeuristicAi(AiWeights.Default, 3) }, diceSeed: 3);
        var helper = new PurchasePlanner(AiWeights.Default, new Random(1));

        RunAi(flow);
        while (flow.Position is { Step: MatchStep.Setup } p && p.Team == human)
        {
            flow.History.Do(helper.Next(flow.History.Game, human, freeOnly: true)!);
            RunAi(flow);
        }
        RunAi(flow);
        if (flow.Position is { Step: MatchStep.Operation })
            flow.History.Do(new PickOperation(human, OperationSide.Top));
        for (var turn = 1; turn <= flow.History.Game.TurnsThisRound!.Value; turn++)
        {
            RunAi(flow);
            flow.CloseTurn(human);
        }
        RunAi(flow);
        flow.CloseRetreats(human);
        RunAi(flow);
        flow.RollDamage([]);
        RunAi(flow);
        Assert.Equal(MatchStep.Purchases, flow.Position.Step);
        Assert.Equal(human, flow.Position.Team);

        // Set the table by hand: the person's engineer between two damaged tanks, the computer's between two cars.
        var state = flow.History.Game.State;
        var (mine, sherman1, sherman2) = Quiet(state, new HashSet<HexCoord>());
        var (theirs, kubel, car) = Quiet(state, new HashSet<HexCoord>(mine.Within(3)));
        UnitId Place(TeamId team, string unit, HexCoord hex, int damage)
        {
            flow.History.Do(new PlaceUnit(team, unit, hex, HexDirection.East));
            var placed = flow.History.Game.State.Units.First(u => u.Hex == hex && u.Profile.Name == unit);
            if (damage > 0)
                flow.History.Do(new AdjustHealth(placed.Id, -damage));
            return placed.Id;
        }
        var engineer = Place(human, UsForces.Riflemen.Name, mine, 0);
        var tank1 = Place(human, UsForces.Sherman.Name, sherman1, 2);
        var tank2 = Place(human, UsForces.Sherman.Name, sherman2, 1);
        var grenadiers = Place(ai, Wehrmacht.Grenadiers.Name, theirs, 0);
        Place(ai, Wehrmacht.Kubelwagen.Name, kubel, 1);
        Place(ai, Wehrmacht.SdKfz222.Name, car, 1);

        flow.ClosePurchases(human);
        RunAi(flow);
        Assert.Equal(MatchStep.Repairs, flow.Position.Step);
        Assert.False(flow.CanAdvance);
        Assert.False(flow.Advance());
        Assert.Throws<InvalidOperationException>(() => flow.CloseRepairs([new RepairOrder(grenadiers, kubelId())]));
        Assert.Throws<InvalidOperationException>(() => flow.CloseRepairs([new RepairOrder(engineer, tank1), new RepairOrder(engineer, tank2)]));

        // Not the most damaged: the person's pick stands.
        var health2 = flow.History.Game.State[tank2].Health;
        flow.CloseRepairs([new RepairOrder(engineer, tank2)]);

        var game = flow.History.Game;
        Assert.Equal(2, game.Round);
        Assert.Equal(health2 + 1, game.State[tank2].Health);
        var finish = Assert.IsType<FinishRound>(flow.History.Log[^1].Action);
        Assert.Contains(new RepairOrder(engineer, tank2), finish.Repairs!);
        Assert.Contains(finish.Repairs!, r => r.Mechanic == grenadiers);
        Assert.Empty(flow.Problems);
        var replay = GameHistory.FromJson(flow.History.ToJson(), out var problem);
        Assert.Null(problem);
        Assert.Equal(game.State[tank2].Health, replay.Game.State[tank2].Health);

        UnitId kubelId() => flow.History.Game.State.Units.First(u => u.Hex == kubel).Id;
    }

    [Fact]
    public void One_wrench_next_to_one_damaged_unit_is_no_choice()
    {
        var state = NewGame().State;
        var (hex, a, _) = Quiet(state, new HashSet<HexCoord>());
        var grenadiers = state.AddUnit(Wehrmacht.Grenadiers, new PlayerId(1), Ger, hex);
        var panzer = Damaged(state, Ger, Wehrmacht.PanzerIV, a, damage: 1);

        Assert.False(Supply.HasRepairChoice(state, Ger));
        Assert.Equal([new RepairOrder(grenadiers.Id, panzer.Id)], Supply.AutoRepairs(state, Ger));
    }
}
