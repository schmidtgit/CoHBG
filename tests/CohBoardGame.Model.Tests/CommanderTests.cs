using CohBoardGame.Model.Content;
using CohBoardGame.Model.Log;
using static CohBoardGame.Model.Tests.TestData;

namespace CohBoardGame.Model.Tests;

/// <summary>Universal commanders: docs/RULES.md CMD-5 to CMD-13.</summary>
public class CommanderTests
{
    private static readonly TeamId Us = MapLibrary.Team1;
    private static readonly TeamId Ger = MapLibrary.Team2;
    private static readonly HexCoord MunitionsFlag = MapLibrary.At(3, 1); // Across the Don: 2 Munitions

    private static Game NewGame() => new(GameSetup.Create(Maps.AcrossTheDon, Factions.Us, Factions.Wehrmacht));

    private static HexCoord SpawnHex(Game game, TeamId team, int index = 0) =>
        game.State.Map.SpawnArea(team).OrderBy(h => h.R).ThenBy(h => h.Q).ElementAt(index);

    private static Unit Add(Game game, TeamId team, UnitProfile profile, HexCoord hex, HexDirection? facing = null) =>
        game.State.AddUnit(profile, game.Setup[team].Player, team, hex, facing);

    private static int Munitions(Game game, TeamId team) => game.EconomyOf(team).Stockpile.Munitions;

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
    }

    // ------------------------------------------------------------------ picking and unlocking (CMD-1, CMD-2, CMD-5)

    [Fact]
    public void A_team_picks_one_commander_and_cannot_switch()
    {
        var game = NewGame();
        Assert.Null(game.State.CommanderOf(Us));

        CommanderRules.Choose(game, Us, Commanders.InfantryDoctrine);

        Assert.True(game.State.CommanderOf(Us)!.Is(Commanders.InfantryDoctrine));
        Assert.Null(game.State.CommanderOf(Ger));
        Assert.Throws<InvalidOperationException>(() => CommanderRules.Choose(game, Us, Commanders.EliteVehicleDoctrine));
        Assert.Throws<InvalidOperationException>(() => CommanderRules.Choose(game, Us, Commanders.InfantryDoctrine));
        CommanderRules.Choose(game, Ger, Commanders.InfantryDoctrine); // both teams may pick the same one
    }

    [Fact]
    public void The_sandbox_switches_the_commander_and_the_new_one_starts_with_no_tier()
    {
        var game = NewGame();
        var history = new Model.Log.GameHistory(game.Setup);
        history.Do(new Model.Log.ChooseCommander(Us, Commanders.InfantryDoctrine.Name));
        history.Do(new Model.Log.AdjustExperience(Us, 2));
        history.Do(new Model.Log.UnlockCommanderTier(Us, 1));
        Assert.Equal(1, history.Game.State.CommanderOf(Us)!.Unlocked);

        var outcome = history.Do(new Model.Log.ChooseCommander(Us, Commanders.EliteVehicleDoctrine.Name, Sandbox: true));

        Assert.Contains("switched from Chris's Infantry Doctrine to Elite Vehicle Doctrine (sandbox)", outcome.Text);
        Assert.True(history.Game.State.CommanderOf(Us)!.Is(Commanders.EliteVehicleDoctrine));
        Assert.Equal(0, history.Game.State.CommanderOf(Us)!.Unlocked);
        Assert.Throws<InvalidOperationException>(() => history.Do(new Model.Log.ChooseCommander(Us, Commanders.EliteVehicleDoctrine.Name, Sandbox: true)));
    }

    [Fact]
    public void Tiers_unlock_left_to_right_for_xp_even_into_negative()
    {
        var game = NewGame();
        Assert.Equal("Choose a commander first.", CommanderRules.WhyCannotUnlock(game, Us));
        CommanderRules.Choose(game, Us, Commanders.InfantryDoctrine);
        game.UpdateEconomy(Us, e => e with { Experience = 3 });

        Assert.Throws<InvalidOperationException>(() => CommanderRules.Unlock(game, Us, 2));
        CommanderRules.Unlock(game, Us, 1);
        Assert.Equal(1, game.EconomyOf(Us).Experience);
        CommanderRules.Unlock(game, Us, 2);
        Assert.Equal(0, game.EconomyOf(Us).Experience);
        CommanderRules.Unlock(game, Us, 3); // P-1: prices may take the stockpile negative
        Assert.Equal(-4, game.EconomyOf(Us).Experience);
        Assert.Equal(3, game.State.CommanderOf(Us)!.Unlocked);
    }

    [Fact]
    public void Elite_vehicle_tiers_need_their_tier_building()
    {
        var game = NewGame();
        CommanderRules.Choose(game, Us, Commanders.EliteVehicleDoctrine);
        game.UpdateEconomy(Us, e => e with { Experience = 20 });
        CommanderRules.Unlock(game, Us, 1);

        Assert.Contains("Tier 2", CommanderRules.WhyCannotUnlock(game, Us));
        Assert.Throws<InvalidOperationException>(() => CommanderRules.Unlock(game, Us, 2));
        Purchasing.BuildNextTier(game, Us);
        CommanderRules.Unlock(game, Us, 2);
        Assert.Contains("Tier 3", CommanderRules.WhyCannotUnlock(game, Us));
        Purchasing.BuildNextTier(game, Us);
        CommanderRules.Unlock(game, Us, 3);
        CommanderRules.Unlock(game, Us, 4);
        Assert.True(game.State.CommanderOf(Us)!.IsComplete);
        Assert.Contains("Every tier", CommanderRules.WhyCannotUnlock(game, Us));
    }

    [Fact]
    public void A_full_commander_trades_2_xp_for_1_resource()
    {
        var game = NewGame();
        Command(game, Us, Commanders.InfantryDoctrine, 3);
        game.UpdateEconomy(Us, e => e with { Experience = 10 });
        Assert.Throws<InvalidOperationException>(() => CommanderRules.TradeExperience(game, Us, ResourceType.Fuel));

        Command(game, Ger, Commanders.InfantryDoctrine, 4);
        game.UpdateEconomy(Ger, e => e with { Experience = 3 });
        var fuel = game.EconomyOf(Ger).Stockpile.Fuel;
        CommanderRules.TradeExperience(game, Ger, ResourceType.Fuel);
        Assert.Equal((1, fuel + 1), (game.EconomyOf(Ger).Experience, game.EconomyOf(Ger).Stockpile.Fuel));
        Assert.Throws<InvalidOperationException>(() => CommanderRules.TradeExperience(game, Ger, ResourceType.Fuel));
        Assert.Throws<InvalidOperationException>(() => CommanderRules.TradeExperience(game, Ger, ResourceType.Victory));
    }

    // ------------------------------------------------------------------ Infantry Doctrine

    [Fact]
    public void Infantry_doctrine_tier_1_lets_infantry_take_4_cp_a_round()
    {
        var game = NewGame();
        var before = Add(game, Us, UsForces.Riflemen, MapLibrary.At(3, 5));
        var jeep = Add(game, Us, UsForces.WillysJeep, MapLibrary.At(4, 5), HexDirection.East);
        var enemy = Add(game, Ger, Wehrmacht.Grenadiers, MapLibrary.At(9, 5));
        Assert.Equal(3, CommandPoints.Limit(before));

        Command(game, Us, Commanders.InfantryDoctrine, 1);
        var after = Add(game, Us, UsForces.Riflemen, MapLibrary.At(3, 6));

        Assert.Equal(4, CommandPoints.Limit(game.State[before.Id])); // units already in play get it
        Assert.Equal(4, CommandPoints.Limit(after));                 // and units spawned later
        Assert.Equal(3, CommandPoints.Limit(game.State[jeep.Id]));   // only infantry
        Assert.Equal(3, CommandPoints.Limit(game.State[enemy.Id]));  // only the own team
        Assert.Equal(3, CommandPoints.Limit(game.State[after.Id].With(UnitStatus.Slowed, true)));

        var spent = CommandPoints.Spend(game.State[before.Id], 4);
        Assert.Equal(0, CommandPoints.Available(spent));
    }

    [Fact]
    public void Infantry_doctrine_tier_3_adds_a_defense_die_only_in_cover()
    {
        var built = Hexagon(5).SetCover(H(1, 0), CoverLevel.Heavy, HexDirection.West).Build();
        var game = new Game(GameSetup.Create(new MapEntry("test", "Test", () => built, default), Factions.Us, Factions.Wehrmacht));
        var grens = Add(game, Ger, Wehrmacht.Grenadiers, H(0, 0));
        var inCover = Add(game, Us, UsForces.Riflemen, H(1, 0));
        var open = Add(game, Us, UsForces.Riflemen, H(-1, 0));
        int Statics(Unit target) =>
            Combat.PoolAgainst(game.State, game.State[target.Id], [new Hit(grens, Combat.DiceAgainst(game.State, grens, game.State[target.Id], Visibility.SeenByTeam(game.State, Ger)))]).StaticDice;
        Assert.Equal((2, 0), (Statics(inCover), Statics(open)));

        Command(game, Us, Commanders.InfantryDoctrine, 3);

        Assert.Equal((3, 0), (Statics(inCover), Statics(open)));
        Assert.Equal(0, Combat.PoolAgainst(game.State, game.State[inCover.Id].With(UnitStatus.Assaulting, true),
            [new Hit(grens, Combat.DiceAgainst(game.State, grens, game.State[inCover.Id], Visibility.SeenByTeam(game.State, Ger)))]).StaticDice);
    }

    [Fact]
    public void Infantry_doctrine_tier_2_trades_firing_for_production_on_an_own_point()
    {
        var game = NewGame();
        var rifles = Add(game, Us, UsForces.Riflemen, MunitionsFlag);
        var elsewhere = Add(game, Us, UsForces.Riflemen, MapLibrary.At(3, 5));
        new SetFlag(MunitionsFlag, Us).Apply(game);
        var income = game.Income(Us);
        Assert.NotNull(CommanderRules.WhyCannotToggleProduction(game.State, rifles));

        Command(game, Us, Commanders.InfantryDoctrine, 2);
        Assert.Throws<InvalidOperationException>(() => CommanderRules.ToggleProduction(game.State, elsewhere.Id));
        var producing = CommanderRules.ToggleProduction(game.State, rifles.Id);

        Assert.Equal(ResourceType.Munitions, producing.Production);
        Assert.Equal(1, producing.CpSpent);
        Assert.False(Attacks.CanFire(producing));
        Assert.Equal(income + new ResourceAmounts(Munitions: 1), game.Income(Us));

        new SetFlag(MunitionsFlag, Ger).Apply(game); // the point is lost: no production
        Assert.Equal(game.Income(Us), game.Income(Us) - CommanderRules.Production(game.State, Us));
        new SetFlag(MunitionsFlag, Us).Apply(game);

        var stopped = CommanderRules.ToggleProduction(game.State, rifles.Id);
        Assert.Null(stopped.Production);
        Assert.Equal(2, stopped.CpSpent);
        Assert.True(Attacks.CanFire(stopped));
        Assert.Equal(income, game.Income(Us));
    }

    [Fact]
    public void Infantry_doctrine_free_units_are_placed_for_nothing()
    {
        var game = NewGame();
        game.UpdateEconomy(Us, e => e with { FreeSpawns = 0 });
        Command(game, Us, Commanders.InfantryDoctrine, 3);
        var economy = game.EconomyOf(Us);
        Assert.Equal(new[] { 3 }, game.State.CommanderOf(Us)!.FreeUnits.ToArray());
        Assert.DoesNotContain(UsForces.WillysJeep, CommanderRules.FreeUnitChoices(game, Us, 3));
        Assert.DoesNotContain(UsForces.Major, CommanderRules.FreeUnitChoices(game, Us, 3)); // Tier 3 not built
        Assert.Throws<InvalidOperationException>(() => CommanderRules.SpawnFreeUnit(game, Us, 3, UsForces.WillysJeep, SpawnHex(game, Us)));

        var rifles = CommanderRules.SpawnFreeUnit(game, Us, 3, UsForces.Riflemen, SpawnHex(game, Us));

        Assert.Equal(economy, game.EconomyOf(Us));
        Assert.True(rifles.PurchasedUpgrades.IsEmpty);
        Assert.Empty(game.State.CommanderOf(Us)!.FreeUnits);
        Assert.Throws<InvalidOperationException>(() => CommanderRules.SpawnFreeUnit(game, Us, 3, UsForces.Riflemen, SpawnHex(game, Us, 1)));

        game.UpdateEconomy(Us, e => e with { Experience = 4 });
        CommanderRules.Unlock(game, Us, 4);
        var upgraded = CommanderRules.SpawnFreeUnit(game, Us, 4, UsForces.Riflemen, SpawnHex(game, Us, 1), options: [1, 0]);

        Assert.Equal(new[] { new PurchasedUpgrade(0, 1), new PurchasedUpgrade(1, 0) }, upgraded.PurchasedUpgrades.ToArray());
        Assert.False(upgraded.IsAdjusted());
        Assert.Equal(economy with { Experience = 0 }, game.EconomyOf(Us));
    }

    [Fact]
    public void Paid_healing_costs_2_munitions_for_1_health()
    {
        var game = NewGame();
        var rifles = Add(game, Us, UsForces.Riflemen, MapLibrary.At(3, 5));
        game.State.Put(rifles with { Health = 2 });
        Assert.Contains("tier 4", CommanderRules.WhyCannotHeal(game.State, game.State[rifles.Id]));
        Command(game, Us, Commanders.InfantryDoctrine, 4);
        var munitions = Munitions(game, Us);

        var healed = CommanderRules.Heal(game, rifles.Id);

        Assert.Equal(3, healed.Health);
        Assert.Equal(munitions - 2, Munitions(game, Us));
        CommanderRules.Heal(game, rifles.Id);
        Assert.Throws<InvalidOperationException>(() => CommanderRules.Heal(game, rifles.Id)); // full health
        var jeep = Add(game, Us, UsForces.WillysJeep, MapLibrary.At(4, 5), HexDirection.East);
        game.State.Put(jeep with { Health = 1 });
        Assert.NotNull(CommanderRules.WhyCannotHeal(game.State, game.State[jeep.Id])); // vehicles need the Elite Vehicle Doctrine

        // Owner: a Retreating unit may be healed too, and heals 2 for the same price.
        var retreating = Add(game, Us, UsForces.Riflemen, MapLibrary.At(3, 7));
        game.State.Put(retreating.With(UnitStatus.Retreating, true) with { Health = 1 });
        munitions = Munitions(game, Us);
        Assert.Equal(3, CommanderRules.Heal(game, retreating.Id).Health);
        Assert.Equal(munitions - 2, Munitions(game, Us));
    }

    // ------------------------------------------------------------------ Elite Vehicle Doctrine

    [Fact]
    public void An_elite_vehicle_trades_its_speed_dice_for_a_defense_die_for_good()
    {
        var game = NewGame();
        game.UpdateEconomy(Us, e => e with { Tier = 3 });
        var wolverine = Add(game, Us, UsForces.Wolverine, MapLibrary.At(3, 5), HexDirection.East);
        var rifles = Add(game, Us, UsForces.Riflemen, MapLibrary.At(3, 6));
        Assert.NotNull(CommanderRules.WhyCannotMakeElite(game.State, wolverine));
        Command(game, Us, Commanders.EliteVehicleDoctrine, 1);
        Assert.NotNull(CommanderRules.WhyCannotMakeElite(game.State, rifles));
        var panther = Add(game, Us, Commanders.CommandPanther, MapLibrary.At(5, 5), HexDirection.East);
        Assert.Contains("Speed Die", CommanderRules.WhyCannotMakeElite(game.State, panther)); // owner: it must have one

        var elite = CommanderRules.MakeElite(game.State, wolverine.Id);

        Assert.Equal((0, wolverine.Stats.DefenseDice + 1), (elite.Stats.SpeedDice, elite.Stats.DefenseDice));
        Assert.Equal(0, CommandPoints.SpeedDiceLeft(elite));
        Assert.False(elite.IsAdjusted()); // not shown as a hand adjustment
        Assert.Throws<InvalidOperationException>(() => CommanderRules.MakeElite(game.State, wolverine.Id));

        var upgraded = Purchasing.BuyUpgrade(game, wolverine.Id, 1); // Munitions: Speed
        Assert.Equal(0, upgraded.Stats.SpeedDice);
        Assert.False(upgraded.IsAdjusted());
    }

    [Fact]
    public void Elite_vehicle_doctrine_repairs_for_munitions_and_gives_a_free_tier_1_or_2_vehicle()
    {
        var game = NewGame();
        game.UpdateEconomy(Us, e => e with { FreeSpawns = 0 });
        Command(game, Us, Commanders.EliteVehicleDoctrine, 2);
        var economy = game.EconomyOf(Us);
        Assert.Equal(new[] { 2 }, game.State.CommanderOf(Us)!.FreeUnits.ToArray());
        Assert.Throws<InvalidOperationException>(() => CommanderRules.SpawnFreeUnit(game, Us, 2, UsForces.Riflemen, SpawnHex(game, Us)));

        var greyhound = CommanderRules.SpawnFreeUnit(game, Us, 2, UsForces.Greyhound, SpawnHex(game, Us), HexDirection.East);
        Assert.Equal(economy, game.EconomyOf(Us));

        game.State.Put(greyhound with { Health = 1 });
        var repaired = CommanderRules.Heal(game, greyhound.Id);
        Assert.Equal(2, repaired.Health);
        Assert.Equal(economy.Stockpile.Munitions - 2, Munitions(game, Us));
        var rifles = Add(game, Us, UsForces.Riflemen, MapLibrary.At(3, 6));
        game.State.Put(rifles with { Health = 1 });
        Assert.NotNull(CommanderRules.WhyCannotHeal(game.State, game.State[rifles.Id])); // infantry need the Infantry Doctrine
    }

    [Fact]
    public void The_command_panther_comes_with_tier_3_and_only_one_may_be_in_play()
    {
        var history = new GameHistory(GameSetup.Create(Maps.AcrossTheDon, Factions.Us, Factions.Wehrmacht));
        var game = history.Game;
        game.UpdateEconomy(Us, e => e with { Tier = 3, Stockpile = new ResourceAmounts(20, 20, 20) });
        var buy = new BuyUnit(Us, Commanders.CommandPanther.Name, SpawnHex(game, Us), HexDirection.East);
        Assert.Throws<InvalidOperationException>(() => history.Do(buy));

        history.Do(new ChooseCommander(Us, Commanders.EliteVehicleDoctrine.Name));
        history.Do(new AdjustExperience(Us, 11));
        for (var tier = 1; tier <= 3; tier++)
            history.Do(new UnlockCommanderTier(Us, tier));
        var panther = history.Do(buy).Unit!.Value;

        Assert.Equal(Commanders.CommandPanther, history.Game.State[panther].Profile);
        Assert.Equal(new ResourceAmounts(17, 15, 20), history.Game.EconomyOf(Us).Stockpile);
        Assert.Throws<InvalidOperationException>(() => history.Do(buy with { Hex = SpawnHex(history.Game, Us, 1) }));
        Assert.Throws<InvalidOperationException>(() => history.Do(new BuyUnit(Ger, Commanders.CommandPanther.Name, SpawnHex(history.Game, Ger))));
    }

    [Fact]
    public void The_panther_advance_gives_it_and_the_infantry_next_to_it_a_speed_die_this_round()
    {
        var game = NewGame();
        game.UpdateEconomy(Us, e => e with { Tier = 3 });
        Command(game, Us, Commanders.EliteVehicleDoctrine, 3);
        var panther = Add(game, Us, Commanders.CommandPanther, MapLibrary.At(4, 5), HexDirection.East);
        var next = Add(game, Us, UsForces.Riflemen, MapLibrary.At(5, 5));
        var far = Add(game, Us, UsForces.Riflemen, MapLibrary.At(7, 5));
        var enemy = Add(game, Ger, Wehrmacht.Grenadiers, MapLibrary.At(4, 6));
        Assert.Contains("tier 4", CommanderRules.WhyCannotAdvance(game.State, panther));
        game.UpdateEconomy(Us, e => e with { Experience = 1 });
        CommanderRules.Unlock(game, Us, 4);
        Assert.NotNull(CommanderRules.WhyCannotAdvance(game.State, next));
        Assert.Contains("first CP", CommanderRules.WhyCannotAdvance(game.State, game.State[panther.Id])); // owner: once activated
        new RotateUnit(panther.Id, 1).Apply(game); // its first CP
        var munitions = Munitions(game, Us);

        var group = CommanderRules.Advance(game, panther.Id);

        Assert.Equal([panther.Id, next.Id], group.Select(u => u.Id));
        Assert.Equal(munitions - 2, Munitions(game, Us));
        Assert.Equal((1, 1, 0, 0), (CommandPoints.SpeedDiceLeft(game.State[panther.Id]), CommandPoints.SpeedDiceLeft(game.State[next.Id]),
            CommandPoints.SpeedDiceLeft(game.State[far.Id]), CommandPoints.SpeedDiceLeft(game.State[enemy.Id])));
        Assert.Throws<InvalidOperationException>(() => CommanderRules.Advance(game, panther.Id)); // once per round

        var step = Movement.RangeOf(game.State, game.State[next.Id]).Destinations.First(d => d.Value == 1).Key;
        new MoveUnit(next.Id, step).Apply(game);
        Assert.Equal((0, 0), (game.State[next.Id].CpSpent, CommandPoints.SpeedDiceLeft(game.State[next.Id]))); // the move was free

        game.EndRound();
        Assert.Equal(0, game.State[panther.Id].GrantedSpeedDice);
        new RotateUnit(panther.Id, 1).Apply(game);
        Assert.Null(CommanderRules.WhyCannotAdvance(game.State, game.State[panther.Id]));
    }

    // ------------------------------------------------------------------ logged actions

    [Fact]
    public void Commander_actions_are_logged_and_replay_from_a_saved_game()
    {
        var h = new GameHistory(GameSetup.Create(Maps.AcrossTheDon, Factions.Us, Factions.Wehrmacht));
        var rifles = h.Do(new BuyUnit(Us, UsForces.Riflemen.Name, SpawnHex(h.Game, Us, 0))).Unit!.Value;
        h.Do(new SetFlag(MunitionsFlag, Us));
        h.Do(new RepositionUnit(rifles, MunitionsFlag));
        h.Do(new ChooseCommander(Us, Commanders.InfantryDoctrine.Name));
        h.Do(new AdjustExperience(Us, 14));
        for (var tier = 1; tier <= 4; tier++)
            h.Do(new UnlockCommanderTier(Us, tier));
        h.Do(new ToggleProduction(rifles));
        h.Do(new AdjustHealth(rifles, -1));
        h.Do(new CommanderHeal(rifles));
        var free = h.Do(new SpawnCommanderUnit(Us, 3, UsForces.Riflemen.Name, SpawnHex(h.Game, Us, 1))).Unit!.Value;
        h.Do(new SpawnCommanderUnit(Us, 4, UsForces.Riflemen.Name, SpawnHex(h.Game, Us, 2), Options: [1, 1]));
        h.Do(new TradeExperience(Us, ResourceType.Fuel));
        h.Do(new ChooseCommander(Ger, Commanders.EliteVehicleDoctrine.Name));
        h.Do(new AdjustExperience(Ger, 2));
        h.Do(new UnlockCommanderTier(Ger, 1));
        var kubel = h.Do(new PlaceUnit(Ger, Wehrmacht.Kubelwagen.Name, SpawnHex(h.Game, Ger, 0), HexDirection.West)).Unit!.Value;
        h.Do(new MakeEliteVehicle(kubel));

        var json = h.ToJson();
        foreach (var name in new[] { "chooseCommander", "unlockCommanderTier", "spawnCommanderUnit", "toggleProduction", "eliteVehicle", "commanderHeal", "tradeExperience" })
            Assert.Contains($"\"{name}\"", json);
        var loaded = GameHistory.FromJson(json, out var problem);

        Assert.Null(problem);
        Assert.Equal(h.Log.Select(l => l.Text), loaded.Log.Select(l => l.Text));
        Assert.Equal(Describe(h.Game), Describe(loaded.Game));
        Assert.Equal(4, loaded.Game.State.CommanderOf(Us)!.Unlocked);
        Assert.True(loaded.Game.State[free].Has(CommanderBonus.FourCp | CommanderBonus.CoverDefense));
        Assert.True(loaded.Game.State[kubel].Has(CommanderBonus.EliteArmor));

        // Undo takes the commander back too.
        h.Seek(h.Log.Count - 5);
        Assert.Null(h.Game.State.CommanderOf(Ger));
    }

    [Fact]
    public void Refused_commander_actions_leave_the_game_unchanged()
    {
        var h = new GameHistory(GameSetup.Create(Maps.AcrossTheDon, Factions.Us, Factions.Wehrmacht));
        Assert.Throws<InvalidOperationException>(() => h.Do(new ChooseCommander(Us, "Nobody's Doctrine")));
        Assert.Throws<InvalidOperationException>(() => h.Do(new UnlockCommanderTier(Us, 1)));
        h.Do(new ChooseCommander(Us, Commanders.EliteVehicleDoctrine.Name));
        Assert.Throws<InvalidOperationException>(() => h.Do(new UnlockCommanderTier(Us, 2)));
        Assert.Throws<InvalidOperationException>(() => h.Do(new SpawnCommanderUnit(Us, 2, UsForces.Greyhound.Name, SpawnHex(h.Game, Us))));
        Assert.Throws<InvalidOperationException>(() => h.Do(new TradeExperience(Us, ResourceType.Manpower)));

        Assert.Single(h.Log);
        Assert.Equal(0, h.Game.State.CommanderOf(Us)!.Unlocked);
        Assert.Equal(0, h.Game.EconomyOf(Us).Experience);
    }

    /// <summary>The board and economy, including what commanders change.</summary>
    private static string Describe(Game game)
    {
        var units = game.State.Units.OrderBy(u => u.Id.Value).Select(u =>
            $"{u.Id} {u.Profile.Name} {u.Hex} {u.CarriedBy} {u.Facing} hp{u.Health} {u.Status} cp{u.CpSpent} sd{u.SpeedDiceUsed}+{u.GrantedSpeedDice} " +
            $"{u.Bonuses} {u.Production} d{u.Stats.DefenseDice} s{u.Stats.SpeedDice} up[{string.Join(",", u.PurchasedUpgrades)}]");
        var commanders = game.Setup.Teams.Select(t => game.State.CommanderOf(t.Team) is { } c
            ? $"{c.Commander.Name} {c.Unlocked} [{string.Join(",", c.FreeUnits)}]"
            : "none");
        var economies = game.Setup.Teams.Select(t => game.EconomyOf(t.Team).ToString());
        return string.Join("\n", [.. units, .. commanders, .. economies]);
    }

    [Fact]
    public void Without_core_commanders_only_the_universal_ones_are_dealt_and_the_choice_is_logged()
    {
        var history = new GameHistory(GameSetup.Create(Maps.AcrossTheDon, Factions.Us, Factions.Wehrmacht));
        history.Do(new StartMatch(Us, CoreCommanders: false));
        Assert.False(history.Game.CoreCommanders);
        Assert.Equal(Commanders.Universal, CommanderRules.Available(history.Game, Us));

        var json = history.ToJson();
        Assert.Contains("\"coreCommanders\": false", json);
        Assert.False(GameHistory.FromJson(json, out _).Game.CoreCommanders);

        history.Do(new ChooseCommander(Us, Commanders.InfantryDoctrine.Name));
        Assert.True(history.Game.State.CommanderOf(Us)!.Is(Commanders.InfantryDoctrine));
    }

    [Fact]
    public void Without_core_commanders_hands_and_picks_come_from_the_universal_ones_and_the_sandbox_takes_any()
    {
        var history = new GameHistory(GameSetup.Create(Maps.AcrossTheDon, Factions.Us, Factions.Wehrmacht));
        history.Do(new StartMatch(Us, CoreCommanders: false));
        var game = history.Game;

        Assert.Equal(Commanders.Universal.ToHashSet(), CommanderRules.Deal(Factions.Us, new Random(1), modelledOnly: true, core: false).ToHashSet());
        Assert.Throws<InvalidOperationException>(() => CommanderRules.SetHand(game, Us, [UsCommanders.Ranger, Commanders.InfantryDoctrine], drawn: true));
        Assert.Contains("only the universal", Assert.Throws<InvalidOperationException>(() => CommanderRules.Choose(game, Us, UsCommanders.Ranger)).Message);
        Assert.True(CommanderRules.Choose(game, Us, UsCommanders.Ranger, sandbox: true).Is(UsCommanders.Ranger));
    }

    [Fact]
    public void A_match_saved_before_the_core_commander_setting_deals_them()
    {
        var history = new GameHistory(GameSetup.Create(Maps.AcrossTheDon, Factions.Us, Factions.Wehrmacht));
        history.Do(new StartMatch(Us));
        var json = history.ToJson();
        Assert.Contains("\"coreCommanders\": true", json);

        var old = GameHistory.FromJson(json.Replace(",\n      \"coreCommanders\": true", "").Replace("\"coreCommanders\": true,", ""), out var problem);
        Assert.Null(problem);
        Assert.True(old.Game.CoreCommanders);
    }
}
