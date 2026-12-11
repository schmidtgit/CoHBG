using CohBoardGame.Model.Content;
using CohBoardGame.Model.Log;

namespace CohBoardGame.Model.Tests;

public class LogTests
{
    private static readonly TeamId Us = MapLibrary.Team1;
    private static readonly TeamId Ger = MapLibrary.Team2;

    private static GameHistory NewHistory() => new(GameSetup.Create(Maps.AcrossTheDon, Factions.Us, Factions.Wehrmacht));

    private static HexCoord SpawnHex(Game game, TeamId team, int index) =>
        game.State.Map.SpawnArea(team).OrderBy(h => h.R).ThenBy(h => h.Q).ElementAt(index);

    /// <summary>Open, empty hexes away from the spawn areas, for free placement.</summary>
    private static IEnumerable<HexCoord> OpenHexes(Game game) => game.State.Map.Tiles
        .Where(t => t.Terrain == Terrain.Open && t.SpawnArea is null && t.ControlPoint is null && !t.PermanentTankTrap)
        .Select(t => t.Coord)
        .Where(h => game.State.StructureAt(h) == StructureKind.None && !game.State.UnitsOn(h).Any())
        .OrderBy(h => h.R).ThenBy(h => h.Q);

    /// <summary>A short game touching every kind of action.</summary>
    private static GameHistory PlayedGame()
    {
        var h = NewHistory();
        var rifles = h.Do(new BuyUnit(Us, UsForces.Riflemen.Name, SpawnHex(h.Game, Us, 0))).Unit!.Value;
        var mortar = h.Do(new BuyUnit(Us, UsForces.MortarTeam.Name, SpawnHex(h.Game, Us, 1))).Unit!.Value;
        var jeep = h.Do(new BuyUnit(Us, UsForces.WillysJeep.Name, SpawnHex(h.Game, Us, 2), HexDirection.East)).Unit!.Value;

        var step = Movement.RangeOf(h.Game.State, h.Game.State[rifles]).Destinations.First(d => d.Value == 1).Key;
        h.Do(new MoveUnit(rifles, step));
        h.Do(new SetUpUnit(mortar, HexDirection.East));

        var open = OpenHexes(h.Game).ToList();
        var grens = h.Do(new PlaceUnit(Ger, Wehrmacht.Grenadiers.Name, open[0])).Unit!.Value;
        h.Do(new RepositionUnit(grens, open[1]));
        h.Do(new SetBarbedWire(open[2], true));
        h.Do(new SetSandbags(open[3], HexDirection.West));
        h.Do(new SetTankTrap(open[4], true));
        h.Do(new ClearDefenses(open[4]));
        h.Do(new SetFlag(MapLibrary.At(3, 1), Us));
        h.Do(new AdjustHealth(grens, -1));
        h.Do(new AddAttack(grens, DamageType.Flame));
        h.Do(new SetStatus(grens, UnitStatus.Pinned, true));
        h.Do(new AdjustActions(jeep, 2));
        h.Do(new AdjustStockpile(Ger, ResourceType.Fuel, -2));
        h.Do(new AdjustExperience(Us, 3));
        h.Do(new EndRound());
        h.Do(new BuildTier(Us, 2));
        h.Do(new BuyUpgrade(rifles, 0));
        h.Do(new RemoveUnit(jeep));
        return h;
    }

    /// <summary>Everything about the board that a replay must reproduce.</summary>
    private static string Snapshot(Game game)
    {
        var units = game.State.Units.OrderBy(u => u.Id.Value).Select(u =>
            $"{u.Id} {u.Profile.Name} {u.Hex} {u.CarriedBy} {u.Facing} hp{u.Health} {u.Status} cp{u.CpSpent} sd{u.SpeedDiceUsed} " +
            $"[{string.Join(",", u.Stats.Attacks)}] s{u.Stats.Sight} r{u.Stats.Range} up[{string.Join(",", u.PurchasedUpgrades)}]");
        var hexes = game.State.ChangedHexes.OrderBy(p => p.Key.R).ThenBy(p => p.Key.Q).Select(p => $"{p.Key}={p.Value}");
        var economies = game.Setup.Teams.Select(t => game.EconomyOf(t.Team).ToString());
        return string.Join("\n", [$"round {game.Round}", .. units, .. hexes, .. economies]);
    }

    [Fact]
    public void A_saved_game_replays_to_the_same_board()
    {
        var played = PlayedGame();
        var json = played.ToJson();
        Assert.Contains("moved (", json);
        Assert.Contains(") → (", json); // written as is, for people reading the file

        var loaded = GameHistory.FromJson(json, out var problem);

        Assert.Null(problem);
        Assert.Equal(played.Log.Count, loaded.Log.Count);
        Assert.Equal(Snapshot(played.Game), Snapshot(loaded.Game));
        Assert.Equal(played.Log.Select(l => l.Text), loaded.Log.Select(l => l.Text));
        Assert.Equal(json, loaded.ToJson());
    }

    [Fact]
    public void The_file_is_readable_json_with_hexes_as_printed_on_the_board()
    {
        var h = NewHistory();
        var hex = SpawnHex(h.Game, Us, 0);
        h.Do(new BuyUnit(Us, UsForces.Riflemen.Name, hex));
        var (column, row) = MapLibrary.BoardPosition(hex);

        var json = h.ToJson();

        Assert.Contains("\"format\": \"coh-board-game-log\"", json);
        Assert.Contains("\"map\": \"across-the-don\"", json);
        Assert.Contains("\"team1\": \"US\"", json);
        Assert.Contains("\"type\": \"buyUnit\"", json);
        Assert.Contains("\"unit\": \"Riflemen\"", json);
        Assert.Contains($"\"hex\": \"{column},{row}\"", json);
        Assert.Contains($"US placed Riflemen at ({column},{row})", json);
    }

    [Fact]
    public void A_heavy_vehicle_s_move_may_name_its_facing_and_older_saves_without_it_read_the_same()
    {
        var h = NewHistory();
        var tank = h.Do(new PlaceUnit(Us, UsForces.Sherman.Name, OpenHexes(h.Game).First(), HexDirection.East)).Unit!.Value;
        var rifles = h.Do(new PlaceUnit(Us, UsForces.Riflemen.Name, OpenHexes(h.Game).Skip(3).First())).Unit!.Value;
        var range = Movement.RangeOf(h.Game.State, h.Game.State[tank]);
        // A 1 CP step that ends facing another way than the cheapest path to that hex would.
        var (to, facing) = range.Destinations.Where(d => d.Value == 1).Select(d => d.Key)
            .SelectMany(hex => range.FacingsAt(hex).Where(f => f.Value == 1 && f.Key != range.FacingAt(hex)).Select(f => (hex, f.Key)))
            .First();

        var moved = h.Do(new MoveUnit(tank, to, facing));
        Assert.Equal(facing, h.Game.State[tank].Facing);
        Assert.Contains($", facing {facing} (1 CP)", moved.Text);
        // Only a heavy vehicle names its facing.
        var step = Movement.RangeOf(h.Game.State, h.Game.State[rifles]).Destinations.First(d => d.Value == 1).Key;
        Assert.Throws<InvalidOperationException>(() => h.Do(new MoveUnit(rifles, step, HexDirection.East)));

        // A move without a facing is saved without one, as before.
        var json = GameRecord.For(h.Setup, [new LoggedAction(1, "", new MoveUnit(rifles, step))]).ToJson();
        Assert.DoesNotContain("facing", json.Split("\"moveUnit\"")[1].Split('}')[0]);
    }

    [Fact]
    public void Every_kind_of_action_survives_a_round_trip()
    {
        var hex = MapLibrary.At(4, 3);
        GameAction[] actions =
        [
            new EndRound(), new RestartGame(),
            new BuyUnit(Us, "Riflemen", hex, HexDirection.West, new UnitId(4)), new PlaceUnit(Ger, "Grenadiers", hex),
            new MoveUnit(new UnitId(1), hex), new MoveUnit(new UnitId(1), hex, HexDirection.NorthWest), new SetUpUnit(new UnitId(1), HexDirection.SouthEast), new PackUpUnit(new UnitId(1)),
            new RotateUnit(new UnitId(1), -1), new ResolveAssault(new UnitId(1), hex), new ResolveAssault(new UnitId(1)),
            new BuyUpgrade(new UnitId(1), 1, 2, hex), new BuildTier(Ger, 3, new UnitId(7), hex), new RepositionUnit(new UnitId(1), hex),
            new RemoveUnit(new UnitId(1)), new SetBarbedWire(hex, true), new SetTankTrap(hex, false), new SetSandbags(hex, HexDirection.NorthEast),
            new SetSandbags(hex, null), new ClearDefenses(hex), new SetFlag(hex, Ger), new SetFlag(hex, null),
            new DestroyBuilding(hex, MapLibrary.At(4, 4)), new DestroyBuilding(hex), new LeaveBuilding(new UnitId(3), MapLibrary.At(4, 4)), new LeaveBuilding(new UnitId(3)),
            new AdjustHealth(new UnitId(1), -2), new AdjustActions(new UnitId(1), 1), new AdjustSight(new UnitId(1), 1),
            new AdjustRange(new UnitId(1), -1), new AddAttack(new UnitId(1), DamageType.ArmorPiercing), new RemoveAttack(new UnitId(1)),
            new SetStatus(new UnitId(1), UnitStatus.Retreating, false), new ResetStats(new UnitId(1)),
            new AdjustStockpile(Us, ResourceType.Munitions, 5), new AdjustExperience(Ger, -1), new SetTier(Us, 3),
            new StartMatch(Ger, 18), new BeginTurn(Us, 2), new EndTurn(Us, 2), new EndRetreats(Ger), new EndSmoke(Us), new SetSmoke(hex, true), new SetSmoke(hex, false), new ResolveDamage([new Assignment(new UnitId(1), new UnitId(2)),
                new Assignment(new UnitId(3), new UnitId(2), DamageType.ArmorPiercing)], "SFIAPH"),
            new CollectSupply(), new EndPurchases(Ger), new FinishRound(), new FinishRound([new RepairOrder(new UnitId(1), new UnitId(2))]), new RetreatUnit(new UnitId(1), hex),
            new BuildDefenses(new UnitId(1), [new DefensePiece(DefenseKind.BarbedWire), new DefensePiece(DefenseKind.Sandbags, HexDirection.West)]),
            new ToggleCaptureMode(new UnitId(2)), new StartMatch(Us, 21, OperationsDeck: true), new DrawOperation(Us, new OperationCard(3, 5)),
            new PickOperation(Us, OperationSide.Bottom),
            new ChooseCommander(Us, "Elite Vehicle Doctrine"), new UnlockCommanderTier(Us, 2),
            new SpawnCommanderUnit(Us, 4, "Riflemen", hex, HexDirection.East, [1, 0]), new SpawnCommanderUnit(Ger, 2, "Kubelwagen", hex),
            new ToggleProduction(new UnitId(1), ResourceType.Fuel), new ToggleProduction(new UnitId(1)), new MakeEliteVehicle(new UnitId(2)),
            new CommanderHeal(new UnitId(1)), new PantherAdvance(new UnitId(3)), new TradeExperience(Ger, ResourceType.Munitions),
            new ChooseCommander(Ger, "Festung Armor Doctrine", Sandbox: true),
            new SetCommanderHand(Us, ["Airborne Company", "Ranger Company", "Elite Vehicle Doctrine"]),
            new DrawCommanderHand(Ger, ["Spearhead Doctrine", "Festung Armor Doctrine", "Chris's Infantry Doctrine"]),
            new UseCommanderAbility(Us, 4, Hexes: [hex, MapLibrary.At(5, 3)]), new UseCommanderAbility(Us, 2, new UnitId(1)),
            new UseCommanderAbility(Ger, 1, Option: 1),
            new CaptureFlag(hex), new CollectIncome(Ger), new CheckVictory(),
        ];
        var record = GameRecord.For(NewHistory().Setup, actions.Select(a => new LoggedAction(1, "", a)).ToList());

        var read = GameRecord.FromJson(record.ToJson());

        Assert.Equal(record.ToJson(), read.ToJson()); // lists inside actions compare by reference, so compare the text
        Assert.Equal(actions.Select(a => a.GetType()), read.Actions.Select(a => a.Action.GetType()));
        static bool Plain(GameAction a) => a is not ResolveDamage and not BuildDefenses and not SpawnCommanderUnit { Options: not null }
            and not FinishRound { Repairs: not null } and not SetCommanderHand and not DrawCommanderHand and not UseCommanderAbility { Hexes: not null };
        Assert.Equal(actions.Where(Plain), read.Actions.Select(a => a.Action).Where(Plain));
        Assert.Equal([new RepairOrder(new UnitId(1), new UnitId(2))], read.Actions.Select(a => a.Action).OfType<FinishRound>().Last().Repairs);
        var derivedTypes = typeof(GameAction).Assembly.GetTypes().Count(t => t.IsSubclassOf(typeof(GameAction)) && !t.IsAbstract);
        Assert.Equal(derivedTypes, actions.Select(a => a.GetType()).Distinct().Count());
    }

    [Fact]
    public void A_game_against_the_computer_remembers_which_teams_it_plays()
    {
        var h = NewHistory();
        var record = h.ToRecord() with { AiTeams = [Ger] };

        var json = record.ToJson();
        var read = GameRecord.FromJson(json);

        Assert.Contains("\"aiTeams\"", json);
        Assert.Equal([Ger], read.AiTeams);
        Assert.DoesNotContain("aiTeams", h.ToJson()); // a table companion game has none
    }

    [Fact]
    public void An_impossible_action_changes_nothing_and_is_not_logged()
    {
        var h = NewHistory();
        var rifles = h.Do(new BuyUnit(Us, UsForces.Riflemen.Name, SpawnHex(h.Game, Us, 0))).Unit!.Value;
        var before = Snapshot(h.Game);

        Assert.Throws<InvalidOperationException>(() => h.Do(new MoveUnit(rifles, MapLibrary.At(15, 5))));
        Assert.Throws<InvalidOperationException>(() => h.Do(new BuyUnit(Us, "Tiger", SpawnHex(h.Game, Us, 1))));
        Assert.Throws<InvalidOperationException>(() => h.Do(new RemoveUnit(new UnitId(99))));
        Assert.Throws<InvalidOperationException>(() => h.Do(new SetFlag(MapLibrary.At(3, 1), new TeamId(7))));

        Assert.Single(h.Log);
        Assert.Equal(before, Snapshot(h.Game));
    }

    [Fact]
    public void Stepping_back_shows_the_earlier_board_and_a_new_action_discards_the_later_ones()
    {
        var h = NewHistory();
        var first = h.Do(new BuyUnit(Us, UsForces.Riflemen.Name, SpawnHex(h.Game, Us, 0))).Unit!.Value;
        h.Do(new BuyUnit(Us, UsForces.Riflemen.Name, SpawnHex(h.Game, Us, 1)));
        h.Do(new AdjustStockpile(Us, ResourceType.Manpower, 1));

        h.Seek(1);
        Assert.False(h.AtEnd);
        Assert.Single(h.Game.State.Units);
        Assert.Equal(3, h.Log.Count);

        h.Do(new AdjustHealth(first, -1));
        Assert.True(h.AtEnd);
        Assert.Equal(2, h.Log.Count);
        Assert.Equal(3, h.Game.State[first].Health);
        Assert.Equal(6, h.Game.EconomyOf(Us).Stockpile.Manpower);

        h.Seek(0);
        Assert.Empty(h.Game.State.Units);
    }

    [Fact]
    public void A_log_that_no_longer_replays_loads_up_to_the_broken_action()
    {
        var h = NewHistory();
        var rifles = h.Do(new BuyUnit(Us, UsForces.Riflemen.Name, SpawnHex(h.Game, Us, 0))).Unit!.Value;
        h.Do(new AdjustHealth(rifles, -1));
        var record = h.ToRecord();
        var broken = record with { Actions = [record.Actions[0], new LoggedAction(1, "teleport", new MoveUnit(rifles, MapLibrary.At(15, 5))), record.Actions[1]] };

        var loaded = GameHistory.FromRecord(broken, out var problem);

        Assert.Single(loaded.Log);
        Assert.Contains("action 2 of 3", problem);
        Assert.Contains("teleport", problem);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("not json")]
    [InlineData("""{"format":"something-else","version":1,"map":"across-the-don","team1":"US","team2":"OKW","actions":[]}""")]
    [InlineData("""{"format":"coh-board-game-log","version":1,"map":"nowhere","team1":"US","team2":"OKW","actions":[]}""")]
    [InlineData("""{"format":"coh-board-game-log","version":1,"map":"across-the-don","team1":"US","team2":"OKW","actions":[{"round":1,"text":"","action":{"type":"fly"}}]}""")]
    [InlineData("""{"format":"coh-board-game-log","version":1,"map":"across-the-don","team1":"US","team2":"OKW","actions":[{"round":1,"text":"","action":{"type":"moveUnit","unit":1,"to":"x"}}]}""")]
    public void Files_that_are_not_game_logs_are_rejected(string json) =>
        Assert.Throws<InvalidDataException>(() => GameHistory.FromJson(json, out _));

    [Fact]
    public void The_action_type_may_come_after_its_fields_when_edited_by_hand()
    {
        var json = """
            {"format":"coh-board-game-log","version":1,"map":"across-the-don","team1":"US","team2":"OKW",
             "actions":[{"action":{"amount":2,"resource":"Fuel","team":2,"type":"adjustStockpile"}}]}
            """;

        var loaded = GameHistory.FromJson(json, out var problem);

        Assert.Null(problem);
        Assert.Equal(8, loaded.Game.EconomyOf(Ger).Stockpile.Fuel);
        Assert.Equal("OKW Fuel +2 (now 8).", loaded.Log[0].Text);
    }

    [Fact]
    public void Unit_names_are_unique_within_each_faction_so_the_log_can_refer_to_them()
    {
        foreach (var faction in Factions.All)
            Assert.Equal(faction.Units.Count, faction.Units.Select(u => u.Name).Distinct().Count());
    }
}
