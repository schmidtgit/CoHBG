namespace CohBoardGame.Ai.Tests;

/// <summary>Smoke in a match (SMK-2): a step of its own at the beginning of the Damage Phase, and the computer's use of it.</summary>
public class SmokeFlowTests
{
    private static (GameHistory History, TeamId Us, TeamId Ger) NewMatch()
    {
        var setup = GameSetup.Create(Maps.AcrossTheDon, Factions.Us, Factions.Wehrmacht);
        var history = new GameHistory(setup);
        history.Do(new StartMatch(setup.Team1.Team));
        foreach (var team in setup.Teams)
            history.Game.UpdateEconomy(team.Team, e => e with { FreeSpawns = 0 });
        return (history, setup.Team1.Team, setup.Team2.Team);
    }

    /// <summary>Picks the commander and unlocks its first tiers (with the XP and buildings they need), through the log.</summary>
    private static void Command(GameHistory history, TeamId team, Commander commander, int tiers)
    {
        history.Do(new ChooseCommander(team, commander.Name));
        history.Do(new SetTier(team, 3));
        history.Do(new AdjustExperience(team, commander.Tiers.Take(tiers).Sum(t => t.Cost)));
        for (var tier = 1; tier <= tiers; tier++)
            history.Do(new UnlockCommanderTier(team, tier));
    }

    /// <summary>Plays the people's steps (ending each) and the computer's until the given step.</summary>
    private static void PlayUntil(MatchFlow flow, TeamId person, MatchStep until)
    {
        for (var guard = 0; flow.Position.Step != until; guard++)
        {
            Assert.True(guard < 200, $"Stuck at {flow.Position}.");
            var p = flow.Position;
            if (p.Team == person && p.Step == MatchStep.Maneuver && p.Begun)
                flow.CloseTurn(person);
            else if (p.Team == person && p.Step == MatchStep.FinalRetreats)
                flow.CloseRetreats(person);
            else
                Assert.True(flow.Advance(), $"Nothing to do at {p}.");
        }
    }

    [Fact]
    public void A_team_with_smoke_deploys_it_in_a_step_of_its_own_before_the_targets()
    {
        var (history, us, ger) = NewMatch();
        var jeep = history.Do(new PlaceUnit(us, UsForces.WillysJeep.Name, MapLibrary.At(3, 5))).Unit!.Value;
        history.Do(new PlaceUnit(ger, Wehrmacht.Grenadiers.Name, MapLibrary.At(12, 5)));
        Command(history, us, UsCommanders.Armor, 2);
        var flow = new MatchFlow(history, new Dictionary<TeamId, IGameAi> { [ger] = new HeuristicAi(AiWeights.Default, 1) }, diceSeed: 1)
        { DealHands = false };

        history.Do(new BeginTurn(us, 1));
        Assert.Contains("beginning of the Damage Phase", flow.WhyNot(new UseCommanderAbility(us, 2, jeep), us));
        flow.CloseTurn(us);
        PlayUntil(flow, us, MatchStep.Smoke);

        Assert.Equal(us, flow.Position.Team);
        Assert.Null(flow.WhyNot(new UseCommanderAbility(us, 2, jeep), us));
        history.Do(new UseCommanderAbility(us, 2, jeep));
        Assert.True(history.Game.State.IsSmoked(MapLibrary.At(3, 5)));
        Assert.Equal(MatchStep.Damage, flow.Position.Step); // nothing more to smoke: on to the targets
    }

    [Fact]
    public void The_computer_smokes_a_vehicle_the_enemy_would_otherwise_destroy()
    {
        var (history, us, ger) = NewMatch();
        var state = history.Game.State;
        var carHex = MapLibrary.At(3, 5);
        var tankHex = state.Map.Tiles.Select(t => t.Coord).First(h => h.DistanceTo(carHex) == 2 && state.Map[h].Terrain == Terrain.Open
            && state.StructureAt(h) == StructureKind.None && !state.Map[h].PermanentTankTrap && !LineOfSight.IsBlockedByBuildings(state, h, carHex));
        var car = history.Do(new PlaceUnit(ger, Wehrmacht.SdKfz222.Name, carHex)).Unit!.Value;
        history.Do(new PlaceUnit(us, UsForces.Sherman.Name, tankHex));
        Command(history, ger, WehrmachtCommanders.Panzerkorps, 2);
        history.Do(new AdjustStockpile(ger, ResourceType.Munitions, 5));
        var ai = new HeuristicAi(AiWeights.Default, 1);

        Assert.Contains(ai.Smoke(history.Game, ger), a => a is UseCommanderAbility { Unit: var unit } && unit == car);

        // With nothing in reach of the enemy, smoke is not worth its Munitions.
        history.Do(new RemoveUnit(history.Game.State.Units.Single(u => u.Team == us).Id));
        Assert.Empty(ai.Smoke(history.Game, ger));
    }

    [Fact]
    public void The_computer_s_smoke_step_ends_with_its_marker()
    {
        var (history, us, ger) = NewMatch();
        history.Do(new PlaceUnit(ger, Wehrmacht.SdKfz222.Name, MapLibrary.At(3, 5)));
        history.Do(new PlaceUnit(us, UsForces.Riflemen.Name, MapLibrary.At(12, 5)));
        Command(history, ger, WehrmachtCommanders.Panzerkorps, 2);
        history.Do(new AdjustStockpile(ger, ResourceType.Munitions, 5));
        var flow = new MatchFlow(history, new Dictionary<TeamId, IGameAi> { [ger] = new HeuristicAi(AiWeights.Default, 1) }, diceSeed: 1)
        { DealHands = false };

        PlayUntil(flow, us, MatchStep.Damage);

        Assert.Contains(history.Log, l => l.Action is EndSmoke end && end.Team == ger);
        Assert.Empty(flow.Problems);
    }
}
