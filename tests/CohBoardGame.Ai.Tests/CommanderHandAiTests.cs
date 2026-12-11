namespace CohBoardGame.Ai.Tests;

/// <summary>
/// The AI with commander hands and effect types (CMD-1 to CMD-5): it picks from its hand, values a Table-only tier at
/// nothing, uses the start-of-Maneuver abilities, is dealt only Modelled commanders, and reads the saved weights.
/// </summary>
public class CommanderHandAiTests
{
    private static readonly TeamId Us = TestBoard.Us;
    private static readonly TeamId Ger = TestBoard.Ger;

    private static HexCoord H(int q, int r) => TestBoard.H(q, r);

    private static readonly AiWeights Quiet = AiWeights.Default with { Noise = 0 };

    private static Game New()
    {
        var game = TestBoard.New();
        foreach (var team in game.Setup.Teams)
            game.UpdateEconomy(team.Team, e => e with { FreeSpawns = 0, Experience = 0 });
        return game;
    }

    [Fact]
    public void The_ai_picks_a_random_card_of_its_hand()
    {
        var game = New();
        TestBoard.Add(game, Ger, Wehrmacht.Grenadiers, H(3, 0));
        TestBoard.Add(game, Ger, Wehrmacht.PanzerIV, H(2, 0));
        TestBoard.Add(game, Us, UsForces.Riflemen, H(-2, 0));
        Commanders.InfantryDoctrine.Tiers.ToList(); // the universal ones are not in this hand
        CommanderRules.SetHand(game, Ger, [WehrmachtCommanders.Festung, WehrmachtCommanders.Spearhead, WehrmachtCommanders.EliteTroops], drawn: true);
        game.UpdateEconomy(Ger, e => e with { Experience = 3 });

        var planner = new PurchasePlanner(Quiet, new Random(1));
        var pick = planner.PickCommander(game, Ger);
        var choose = Assert.IsType<ChooseCommander>(planner.Next(game, Ger));

        Assert.Contains(pick, game.State.HandOf(Ger)!.Cards);
        Assert.Contains(game.State.HandOf(Ger)!.Cards, c => c.Name == choose.Commander);
        // A random card of the hand: over a few seeds, every one of them.
        var picks = Enumerable.Range(0, 30).Select(seed => new PurchasePlanner(Quiet, new Random(seed)).PickCommander(game, Ger)).ToHashSet();
        Assert.Equal(game.State.HandOf(Ger)!.Cards.ToHashSet(), picks);
    }

    [Fact]
    public void A_table_only_tier_is_worth_nothing_to_the_ai()
    {
        var game = New();
        TestBoard.Add(game, Us, UsForces.Sherman, H(-2, 0), HexDirection.East);
        TestBoard.Add(game, Us, UsForces.Riflemen, H(-2, 1));
        TestBoard.Add(game, Ger, Wehrmacht.Grenadiers, H(2, 0));
        CommanderRules.Choose(game, Us, UsCommanders.Armor); // a person typed it in for the computer
        game.UpdateEconomy(Us, e => e with { Experience = 3 });
        CommanderRules.Unlock(game, Us, 1);
        game.State.SetCommander(Us, game.State.CommanderOf(Us)! with { FreeUnits = [] });
        game.UpdateEconomy(Us, e => e with { Experience = 10 });

        var scores = new PurchasePlanner(Quiet, new Random(1)).Scores(game, Us);

        var unlock = Assert.Single(scores, s => s.Action is UnlockCommanderTier);
        Assert.Equal(0, unlock.Score); // tier 2, Defensive Smoke: smoke is not in the rules engine
    }

    [Fact]
    public void A_strike_goes_where_an_enemy_cannot_move_away()
    {
        var game = New();
        game.UpdateEconomy(Ger, e => e with { Stockpile = new ResourceAmounts(10, 10, 10) });
        TestBoard.Add(game, Ger, Wehrmacht.Grenadiers, H(3, 0));
        var mortar = TestBoard.Add(game, Us, UsForces.MortarTeam, H(-2, 1));
        game.State.Put(game.State[mortar.Id].With(UnitStatus.NoFire, false) with { Facing = HexDirection.East }); // set up
        TestBoard.Add(game, Us, UsForces.Riflemen, H(-3, -1));
        CommanderRules.Choose(game, Ger, WehrmachtCommanders.Spearhead);
        game.UpdateEconomy(Ger, e => e with { Experience = 9, Tier = 2 });
        for (var tier = 1; tier <= 3; tier++)
            CommanderRules.Unlock(game, Ger, tier);
        game.State.SetCommander(Ger, game.State.CommanderOf(Ger)! with { FreeUnits = [] });

        var use = new PurchasePlanner(Quiet, new Random(1)).OpeningAbility(game, Ger, 3);

        Assert.NotNull(use);
        Assert.Equal(3, use.Tier);
        Assert.Contains(H(-2, 1), use.Hexes!);
        Assert.Null(CommanderRules.WhyCannotUse(game, Ger, use.Tier, use.Unit, use.Hexes, use.Option));
        // The planner opens the turn with it: before any CP is spent.
        var step = new ManeuverPlanner(Quiet, new Random(1)).Next(game, Ger, 3, new EvalContext(game, Ger, TurnContext.For(1, 4, weGoFirst: true), Quiet));
        Assert.IsType<UseCommanderAbility>(Assert.Single(step!));
    }

    [Fact]
    public void A_match_deals_the_computer_a_hand_of_modelled_commanders_and_a_person_enters_theirs()
    {
        var setup = GameSetup.Create(Maps.AcrossTheDon, Factions.Dak, Factions.Us);
        var history = new GameHistory(setup);
        var flow = new MatchFlow(history, new Dictionary<TeamId, IGameAi> { [setup.Team1.Team] = new HeuristicAi(Quiet, 1) }, diceSeed: 5);

        flow.Advance();

        var dealt = Assert.IsType<DrawCommanderHand>(history.Log[^1].Action);
        Assert.Equal(setup.Team1.Team, dealt.Team);
        Assert.All(history.Game.State.HandOf(setup.Team1.Team)!.Cards, c => Assert.True(c.IsModelled));
        Assert.Null(history.Game.State.HandOf(setup.Team2.Team)); // the person enters theirs
        Assert.Null(flow.WhyNot(new SetCommanderHand(setup.Team2.Team, [UsCommanders.Ranger.Name, UsCommanders.Armor.Name, Commanders.InfantryDoctrine.Name]), setup.Team2.Team));
        Assert.NotNull(flow.WhyNot(new SetCommanderHand(setup.Team1.Team, [UsCommanders.Ranger.Name]), setup.Team2.Team));
    }

    [Fact]
    public void Going_prone_counts_towards_the_turn_s_three_cp()
    {
        var setup = GameSetup.Create(Maps.AcrossTheDon, Factions.Us, Factions.Wehrmacht);
        var history = new GameHistory(setup);
        var us = setup.Team1.Team;
        history.Do(new StartMatch(us));
        var rifles = history.Do(new PlaceUnit(us, UsForces.Riflemen.Name, MapLibrary.At(3, 5))).Unit!.Value;
        var other = history.Do(new PlaceUnit(us, UsForces.Riflemen.Name, MapLibrary.At(3, 7))).Unit!.Value;
        history.Do(new ChooseCommander(us, UsCommanders.Ranger.Name));
        history.Do(new AdjustExperience(us, 2));
        history.Do(new UnlockCommanderTier(us, 1));
        history.Do(new UnlockCommanderTier(us, 2));
        history.Do(new AdjustExperience(setup.Team2.Team, 0));
        foreach (var team in setup.Teams)
            history.Game.UpdateEconomy(team.Team, e => e with { FreeSpawns = 0 });
        var flow = new MatchFlow(history, new Dictionary<TeamId, IGameAi>()) { DealHands = false };
        history.Do(new BeginTurn(us, 1));
        Assert.Null(flow.WhyNot(new UseCommanderAbility(us, 2, rifles), us));
        foreach (var step in Movement.RangeOf(history.Game.State, history.Game.State[other]).Destinations.Where(d => d.Value == 3).Take(1))
            history.Do(new MoveUnit(other, step.Key));

        Assert.Equal(3, flow.CpSpentThisTurn(us));
        Assert.Contains("CP", flow.WhyNot(new UseCommanderAbility(us, 2, rifles), us));
    }

    [Fact]
    public void Saved_weights_from_before_the_effect_types_still_load()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "CohBoardGame.slnx")))
            root = root.Parent!;
        var files = Directory.GetFiles(Path.Combine(root.FullName, "all-factions", "weights"), "*.json")
            .Concat(Directory.GetFiles(Path.Combine(root.FullName, "src", "CohBoardGame.Ai", "Weights"), "*.json"))
            .ToList();
        Assert.NotEmpty(files);
        foreach (var file in files)
        {
            var json = File.ReadAllText(file);
            var weights = AiWeights.FromJson(json);
            // Removed knobs are ignored (training rewrites the files, so only older ones still have one); new ones take
            // their defaults.
            if (!json.Contains("\"SmokeValue\""))
                Assert.Equal(AiWeights.Default.SmokeValue, weights.SmokeValue);
            Assert.DoesNotContain("EliteDoctrine", weights.ToJson());
            var older = json.Contains("\"EliteDoctrine\"") ? json : "{\n  \"EliteDoctrine\": 3," + json[(json.IndexOf('{') + 1)..];
            Assert.Equal(weights.ToJson(), AiWeights.FromJson(older).ToJson());
        }
    }
}
