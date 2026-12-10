namespace CohBoardGame.Ai.Tests;

/// <summary>
/// The AI with the universal commanders (CMD-5 to CMD-13): picking one, unlocking tiers against XP upgrades, the free
/// units, and each ability (4 CP Infantry, No Fire production, paid healing, Elite Vehicles, the Command Panther and its
/// advance, trading XP).
/// </summary>
public class CommanderAiTests
{
    private static readonly TeamId Us = TestBoard.Us;
    private static readonly TeamId Ger = TestBoard.Ger; // Spawn Area on the right (q = 6), the Victory flag at (0, 0)

    private static HexCoord H(int q, int r) => TestBoard.H(q, r);

    private static readonly AiWeights Quiet = AiWeights.Default with { Noise = 0 };

    /// <summary>The test board after the starting units (none are free any more).</summary>
    private static Game New(Action<MapBuilder>? extra = null)
    {
        var game = TestBoard.New(extra);
        foreach (var team in game.Setup.Teams)
            game.UpdateEconomy(team.Team, e => e with { FreeSpawns = 0, Experience = 0 });
        return game;
    }

    /// <summary>Picks the commander and unlocks its first <paramref name="tiers"/> tiers (with the XP and buildings they need).</summary>
    private static void Command(Game game, TeamId team, Commander commander, int tiers)
    {
        CommanderRules.Choose(game, team, commander);
        game.UpdateEconomy(team, e => e with { Tier = Math.Max(e.Tier, commander.Tiers.Take(tiers).Select(t => t.RequiresBuilding).DefaultIfEmpty(1).Max()) });
        for (var tier = 1; tier <= tiers; tier++)
        {
            game.UpdateEconomy(team, e => e with { Experience = e.Experience + commander.Tier(tier).Cost });
            CommanderRules.Unlock(game, team, tier);
        }
        var placed = game.State.CommanderOf(team)!;
        game.State.SetCommander(team, placed with { FreeUnits = [] }); // free units are tested on their own
    }

    private static GameAction? Purchase(Game game, TeamId team = default, AiWeights? w = null) =>
        new PurchasePlanner(w ?? Quiet, new Random(1)).Next(game, team == default ? Ger : team);

    private static IReadOnlyList<GameAction>? Maneuver(Game game, int cpLeft = 3) =>
        new ManeuverPlanner(Quiet, new Random(1)).Next(game, Ger, cpLeft, new EvalContext(game, Ger, TurnContext.For(1, 4, weGoFirst: true), Quiet));

    // ------------------------------------------------------------------ picking and unlocking

    [Fact]
    public void An_infantry_army_picks_the_infantry_doctrine_once_it_has_the_xp_for_a_first_tier()
    {
        var game = New();
        for (var r = -2; r <= 0; r++)
            TestBoard.Add(game, Ger, Wehrmacht.Grenadiers, H(3, r));
        TestBoard.Add(game, Us, UsForces.Riflemen, H(-3, 1));

        game.UpdateEconomy(Ger, e => e with { Experience = 1 });
        Assert.IsNotType<ChooseCommander>(Purchase(game));

        game.UpdateEconomy(Ger, e => e with { Experience = 2 });
        Assert.Equal(new ChooseCommander(Ger, Commanders.InfantryDoctrine.Name), Purchase(game));
    }

    [Fact]
    public void A_vehicle_army_picks_the_elite_vehicle_doctrine()
    {
        var game = New();
        game.UpdateEconomy(Ger, e => e with { Tier = 3, Experience = 2 });
        TestBoard.Add(game, Ger, Wehrmacht.PanzerIV, H(2, -1));
        TestBoard.Add(game, Ger, Wehrmacht.PanzerIV, H(2, 0));
        TestBoard.Add(game, Ger, Wehrmacht.SdKfz222, H(3, -1));
        TestBoard.Add(game, Us, UsForces.Riflemen, H(-1, 0));
        TestBoard.Add(game, Us, UsForces.Sherman, H(-1, 1));

        Assert.Equal(Commanders.EliteVehicleDoctrine, new PurchasePlanner(Quiet, new Random(1)).PickCommander(game, Ger));
        Assert.Equal(Commanders.InfantryDoctrine,
            new PurchasePlanner(Quiet with { EliteSwap = 0.01, CommanderUnitAccess = 0.01 }, new Random(1)).PickCommander(game, Ger)); // a knob training can turn
    }

    [Fact]
    public void Tiers_unlock_left_to_right_and_their_free_unit_is_placed_at_once()
    {
        var game = New();
        TestBoard.Add(game, Ger, Wehrmacht.Grenadiers, H(2, 0));
        TestBoard.Add(game, Us, UsForces.Riflemen, H(-2, 0));
        Command(game, Ger, Commanders.InfantryDoctrine, 2);
        game.UpdateEconomy(Ger, e => e with { Experience = 4 });

        var unlock = Assert.IsType<UnlockCommanderTier>(Purchase(game));
        Assert.Equal(new UnlockCommanderTier(Ger, 3), unlock);
        unlock.Apply(game);
        Assert.Equal(3, Assert.Single(game.State.CommanderOf(Ger)!.FreeUnits));

        var spawn = Assert.IsType<SpawnCommanderUnit>(Purchase(game));
        Assert.Equal(3, spawn.Tier);
        var before = game.State.Units.Count;
        spawn.Apply(game);
        Assert.Equal(before + 1, game.State.Units.Count);
        Assert.Empty(game.State.CommanderOf(Ger)!.FreeUnits);
        Assert.Equal(new ResourceAmounts(6, 6, 6), game.EconomyOf(Ger).Stockpile); // free
    }

    [Fact]
    public void The_fully_upgraded_free_infantry_picks_its_upgrades()
    {
        var game = New();
        TestBoard.Add(game, Us, UsForces.Riflemen, H(-2, 0));
        Command(game, Ger, Commanders.InfantryDoctrine, 3);
        game.UpdateEconomy(Ger, e => e with { Experience = 4 });
        new UnlockCommanderTier(Ger, 4).Apply(game);

        var spawn = Assert.IsType<SpawnCommanderUnit>(Purchase(game));
        spawn.Apply(game);
        var unit = game.State.Units.Single(u => u.Team == Ger);
        Assert.Equal(unit.Profile.Upgrades.Length, unit.PurchasedUpgrades.Length);
    }

    [Fact]
    public void Xp_upgrades_wait_while_the_team_saves_for_the_next_tier()
    {
        var game = New();
        var grens = TestBoard.Add(game, Ger, Wehrmacht.Grenadiers, H(1, 0));
        TestBoard.Add(game, Us, UsForces.Riflemen, H(-1, 0));
        TestBoard.Add(game, Us, UsForces.Riflemen, H(-1, 1));
        Command(game, Ger, Commanders.InfantryDoctrine, 2);
        game.UpdateEconomy(Ger, e => e with { Experience = 3, Stockpile = default }); // tier 3 costs 4 XP

        // A tier worth more per XP than the camouflage: the camouflage waits (unless saving is switched off).
        var keen = Quiet with { CommanderTier = 5 };
        var camo = new BuyUpgrade(grens.Id, 0); // 2 XP
        Assert.Equal(camo, Purchase(game, w: keen with { CommanderSaving = 1e-6 }));
        Assert.Null(Purchase(game, w: keen));
    }

    // ------------------------------------------------------------------ Infantry Doctrine

    [Fact]
    public void Four_cp_infantry_count_a_fourth_move_and_take_it_in_a_later_turn()
    {
        var game = New();
        var grens = TestBoard.Add(game, Ger, Wehrmacht.Grenadiers, H(4, 0));
        TestBoard.Add(game, Us, UsForces.Riflemen, H(-4, 1));
        Assert.Equal(3, Evaluator.Pace(game.State, game.State[grens.Id]));

        Command(game, Ger, Commanders.InfantryDoctrine, 1);
        Assert.Equal(4, Evaluator.Pace(game.State, game.State[grens.Id]));

        game.State.Put(game.State[grens.Id] with { CpSpent = 3 });
        var (_, steps) = new ManeuverPlanner(Quiet, new Random(1)).Ranked(game, Ger, 3,
            new EvalContext(game, Ger, TurnContext.For(2, 4, weGoFirst: true), Quiet));
        Assert.Contains(steps, s => s.Step is [MoveUnit move] && move.Unit == grens.Id);
    }

    [Fact]
    public void A_squad_on_a_safe_flag_produces_but_one_that_can_fire_does_not()
    {
        var game = New(b => b.SetControlPoint(H(4, -2), ResourceType.Munitions));
        game.State.UpdateHex(H(4, -2), h => h with { Controller = Ger });
        game.State.UpdateHex(H(0, 0), h => h with { Controller = Ger }); // nothing to take elsewhere
        var grens = TestBoard.Add(game, Ger, Wehrmacht.Grenadiers, H(4, -2));
        TestBoard.Add(game, Us, UsForces.Riflemen, H(-5, 2));
        Command(game, Ger, Commanders.InfantryDoctrine, 2);

        Assert.Equal([new ToggleProduction(grens.Id, ResourceType.Munitions)], Maneuver(game));

        var close = TestBoard.Add(game, Us, UsForces.Riflemen, H(3, -1)); // in range of the squad
        game.State.Put(close with { Health = 1 });
        Assert.DoesNotContain(Maneuver(game) ?? [], a => a is ToggleProduction);
    }

    [Fact]
    public void The_evaluator_counts_production_on_a_held_flag()
    {
        var game = New(b => b.SetControlPoint(H(4, -2), ResourceType.Fuel));
        game.State.UpdateHex(H(4, -2), h => h with { Controller = Ger });
        var grens = TestBoard.Add(game, Ger, Wehrmacht.Grenadiers, H(4, -2));
        Command(game, Ger, Commanders.InfantryDoctrine, 2);
        var idle = Evaluator.Score(game, Ger, Quiet);
        new ToggleProduction(grens.Id).Apply(game);
        Assert.True(Evaluator.Score(game, Ger, Quiet) > idle);
    }

    [Fact]
    public void A_hurt_squad_in_danger_is_healed_for_munitions_but_not_one_that_heals_in_the_spawn_area()
    {
        var game = New();
        var front = TestBoard.Add(game, Ger, Wehrmacht.Grenadiers, H(1, 0));
        game.State.Put(front with { Health = 2 });
        var home = TestBoard.Add(game, Ger, Wehrmacht.Grenadiers, H(6, -1));
        game.State.Put(home with { Health = 1 });
        TestBoard.Add(game, Us, UsForces.Riflemen, H(-1, 0));
        Command(game, Ger, Commanders.InfantryDoctrine, 4);

        var scores = new PurchasePlanner(Quiet, new Random(1)).Scores(game, Ger);
        Assert.Contains(scores, s => s.Action == new CommanderHeal(front.Id) && s.Score >= Quiet.PurchaseThreshold);
        Assert.DoesNotContain(scores, s => s.Action == new CommanderHeal(home.Id));
    }

    // ------------------------------------------------------------------ Elite Vehicle Doctrine

    [Fact]
    public void A_vehicle_swaps_speed_for_defense_once_in_position_not_on_its_way()
    {
        var game = New();
        var forward = TestBoard.Add(game, Ger, Wehrmacht.SdKfz222, H(1, 0));
        var behind = TestBoard.Add(game, Ger, Wehrmacht.SdKfz222, H(6, -2));
        TestBoard.Add(game, Us, UsForces.Riflemen, H(-1, 0));
        TestBoard.Add(game, Us, UsForces.AtGun, H(-1, 1));
        Command(game, Ger, Commanders.EliteVehicleDoctrine, 1);

        var scores = new PurchasePlanner(Quiet, new Random(1)).Scores(game, Ger);
        double Of(Unit v) => scores.Single(s => s.Action == new MakeEliteVehicle(v.Id)).Score;
        Assert.True(Of(forward) >= Quiet.PurchaseThreshold, $"forward {Of(forward):F2}");
        Assert.True(Of(behind) < Quiet.PurchaseThreshold, $"behind {Of(behind):F2}");
    }

    [Fact]
    public void The_command_panther_can_be_bought_once_unlocked()
    {
        var game = New();
        TestBoard.Add(game, Us, UsForces.Sherman, H(-2, 0));
        Command(game, Ger, Commanders.EliteVehicleDoctrine, 3);
        game.UpdateEconomy(Ger, e => e with { Stockpile = new ResourceAmounts(10, 10, 10) });

        var scores = new PurchasePlanner(Quiet, new Random(1)).Scores(game, Ger);
        Assert.Contains(scores, s => s.Action is BuyUnit { Unit: "Command Panther" });
        Assert.NotNull(Purchase(game)); // names the Command Panther's profile without throwing
    }

    [Fact]
    public void Panther_advance_lets_the_infantry_next_to_it_take_a_flag_with_no_cp_left()
    {
        var game = New();
        var panther = TestBoard.Add(game, Ger, Commanders.CommandPanther, H(2, 0));
        var grens = TestBoard.Add(game, Ger, Wehrmacht.Grenadiers, H(1, 0));
        TestBoard.Add(game, Us, UsForces.Riflemen, H(-5, 2));
        Command(game, Ger, Commanders.EliteVehicleDoctrine, 4);
        game.State.Put(game.State[grens.Id] with { CpSpent = 3 });
        game.State.Put(game.State[panther.Id] with { CpSpent = 3 });

        Assert.Equal([new PantherAdvance(panther.Id), new MoveUnit(grens.Id, H(0, 0))], Maneuver(game, cpLeft: 0));
    }

    [Fact]
    public void With_every_tier_unlocked_spare_xp_is_traded_for_resources()
    {
        var game = New();
        TestBoard.Add(game, Us, UsForces.Riflemen, H(-2, 0));
        Command(game, Ger, Commanders.InfantryDoctrine, 4);
        game.UpdateEconomy(Ger, e => e with { Experience = 2, Stockpile = default });

        Assert.IsType<TradeExperience>(Purchase(game));
    }
}
