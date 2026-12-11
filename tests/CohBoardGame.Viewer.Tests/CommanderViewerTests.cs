using AngleSharp.Dom;
using Bunit;
using CohBoardGame.Model;
using CohBoardGame.Model.Content;
using CohBoardGame.Model.Hexes;
using CohBoardGame.Model.Log;
using CohBoardGame.Model.Map;
using CohBoardGame.Model.Rules;
using CohBoardGame.Model.State;
using CohBoardGame.Model.Units;
using CohBoardGame.Viewer.Board;

namespace CohBoardGame.Viewer.Tests;

/// <summary>
/// The universal commanders in the viewer: picking one, unlocking tiers, placing free units and using each ability, in
/// the right phase of a match (and at any time on a free board).
/// </summary>
public class CommanderViewerTests : BunitContext
{
    public CommanderViewerTests() => JSInterop.Mode = JSRuntimeMode.Loose;

    private static IElement Hex(IRenderedComponent<BoardView> cut, HexCoord hex)
    {
        var (column, row) = MapLibrary.BoardPosition(hex);
        return cut.FindAll("polygon.hex").Single(p => p.QuerySelector("title")!.TextContent.StartsWith($"column {column}, row {row} "));
    }

    private static IElement Button(IElement scope, string text) =>
        scope.QuerySelectorAll("button").First(b => b.TextContent.Trim() == text);

    private static IElement Button(IRenderedComponent<BoardView> cut, string text) =>
        cut.FindAll("button").First(b => b.TextContent.Trim() == text);

    private static bool Disabled(IElement button) => button.HasAttribute("disabled");

    /// <summary>The Commanders card's part for a team (Team 1 first).</summary>
    private static IElement CommanderOf(IRenderedComponent<BoardView> cut, int team) => cut.FindAll(".commanders .team-commander")[team - 1];

    private static string LogText(IRenderedComponent<BoardView> cut) => string.Join("\n", cut.FindAll(".log .entries li").Select(l => l.TextContent));

    private static string Banner(IRenderedComponent<BoardView> cut) => cut.Find(".turn-banner").TextContent.Replace('\u00a0', ' ');

    /// <summary>A match at the table (US first, four turns), started, with the starting infantry placed: US's turn 1.</summary>
    private static (GameHistory History, TeamId Us, TeamId Ger) NewMatch()
    {
        var setup = GameSetup.Create(Maps.All[0], Factions.Us, Factions.Wehrmacht);
        var history = new GameHistory(setup);
        var (us, ger) = (setup.Team1.Team, setup.Team2.Team);
        history.Do(new StartMatch(us));
        foreach (var (team, infantry) in new[] { (ger, Wehrmacht.Grenadiers), (us, UsForces.Riflemen) })
        {
            while (history.Game.EconomyOf(team).FreeSpawns > 0)
                history.Do(new BuyUnit(team, infantry.Name, Purchasing.SpawnHexes(history.Game, team, infantry).First()));
        }
        return (history, us, ger);
    }

    /// <summary>Plays every Maneuver turn without moving and an empty Damage Phase: the Supply Phase comes next.</summary>
    private static void ToSupply(GameHistory history, TeamId us, TeamId ger)
    {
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
        history.Do(new ResolveDamage([]));
    }

    [Fact]
    public void A_commander_is_picked_any_time_and_its_tiers_unlocked_on_the_team_s_purchase_pick()
    {
        var (history, us, ger) = NewMatch();
        history.Do(new AdjustExperience(us, 3));
        var session = new BoardSession(history, table: true);
        var cut = Render<BoardView>(p => p.Add(v => v.S, session));

        // In US's Maneuver turn: picking is allowed, unlocking is not (a purchase).
        Assert.Contains("US · turn 1 of 4", Banner(cut));
        Assert.Contains("no commander yet", CommanderOf(cut, 1).TextContent);
        Button(CommanderOf(cut, 1), $"Choose {Commanders.InfantryDoctrine.Name}").Click();
        Assert.Contains(Commanders.InfantryDoctrine.Name, CommanderOf(cut, 1).TextContent);
        Assert.Contains("chose Chris's Infantry Doctrine", LogText(cut));
        Assert.DoesNotContain(CommanderOf(cut, 1).QuerySelectorAll("button"), b => b.TextContent.StartsWith("Choose"));
        var unlock = Button(CommanderOf(cut, 1), "Unlock tier 1: Chris's Infantry Doctrine (2 XP)");
        Assert.True(Disabled(unlock));
        Assert.Contains("Supply Phase", unlock.GetAttribute("title"));

        // Undo takes the pick back.
        Button(cut, "↶ Undo").Click();
        Assert.Contains("no commander yet", CommanderOf(cut, 1).TextContent);

        // The Supply Phase: US's pick.
        var match = new GameHistory(history.Setup);
        foreach (var logged in history.Log.Take(history.Position))
            match.Do(logged.Action);
        match.Do(new ChooseCommander(us, Commanders.InfantryDoctrine.Name));
        ToSupply(match, us, ger);
        session = new BoardSession(match, table: true);
        cut = Render<BoardView>(p => p.Add(v => v.S, session));
        Assert.Contains("US · buys", Banner(cut));
        unlock = Button(CommanderOf(cut, 1), "Unlock tier 1: Chris's Infantry Doctrine (2 XP)");
        Assert.False(Disabled(unlock));
        unlock.Click();
        Assert.Contains("unlocked Chris's Infantry Doctrine tier 1", LogText(cut));
        Assert.Contains("✓ Chris's Infantry Doctrine", CommanderOf(cut, 1).TextContent);
        Assert.Contains("Wehrmacht · buys", Banner(cut)); // it was US's pick
        Assert.True(Disabled(Button(CommanderOf(cut, 1), "Unlock tier 2: Quartermasters (1 XP)"))); // not US's pick now
    }

    [Fact]
    public void A_free_unit_is_placed_on_a_highlighted_spawn_hex_and_the_command_panther_is_in_the_buy_menu()
    {
        var (history, us, ger) = NewMatch();
        history.Do(new ChooseCommander(us, Commanders.EliteVehicleDoctrine.Name));
        history.Do(new SetTier(us, 3));
        history.Do(new AdjustExperience(us, 6));
        history.Do(new UnlockCommanderTier(us, 1));
        ToSupply(history, us, ger);
        var session = new BoardSession(history, table: true);
        var cut = Render<BoardView>(p => p.Add(v => v.S, session));

        Button(CommanderOf(cut, 1), "Unlock tier 2: Crew Self Repair (4 XP)").Click();
        Assert.Contains("Free unit (tier 2)", CommanderOf(cut, 1).TextContent);
        Assert.NotNull(session.PlacingFree);
        Assert.Contains("Free", cut.Find(".free-unit h2").TextContent);
        var spawns = cut.FindAll("polygon.spawn-target");
        Assert.NotEmpty(spawns);

        var target = session.SpawnTargets.First();
        Hex(cut, target).Click();
        Assert.Null(session.PlacingFree);
        Assert.Contains(session.State.Units, u => u.Team == us && u.Hex == target && u.Type.IsVehicle());
        Assert.Contains("placed a free", LogText(cut));
        Assert.DoesNotContain("Free unit (tier 2)", CommanderOf(cut, 1).TextContent);

        // Tier 3 opens the Command Panther: it shows in the buy menu (after the Wehrmacht's pick, it is US's again).
        Button(cut, "Done buying").Click(); // the Wehrmacht is done
        history.Do(new AdjustExperience(us, 5));
        cut.Render();
        Button(CommanderOf(cut, 1), "Unlock tier 3: Panther Command Tank (5 XP)").Click();
        Assert.Contains(Commanders.CommandPanther, session.CommanderUnits(us));
        Button(cut, "Buy unit").Click();
        Assert.Contains(cut.FindAll(".picker button"), b => b.GetAttribute("title")!.StartsWith("Command Panther ("));
    }

    [Fact]
    public void Production_is_toggled_in_the_team_s_maneuver_turn_and_counts_at_the_supply_phase()
    {
        var (history, us, ger) = NewMatch();
        var flag = history.Game.State.Map.ControlPoints
            .First(t => t.ControlPoint!.Income.Manpower > 0 && history.Game.State.FlagAt(t.Coord) is null).Coord;
        history.Do(new PlaceUnit(us, UsForces.Riflemen.Name, flag));
        history.Do(new SetFlag(flag, us));
        history.Do(new ChooseCommander(us, Commanders.InfantryDoctrine.Name));
        history.Do(new AdjustExperience(us, 3));
        history.Do(new UnlockCommanderTier(us, 1));
        history.Do(new UnlockCommanderTier(us, 2));
        var session = new BoardSession(history, table: true);
        var cut = Render<BoardView>(p => p.Add(v => v.S, session));
        var rifles = session.State.Units.Single(u => u.Hex == flag);
        var income = session.Income(us).Manpower;

        Hex(cut, flag).Click();
        Assert.Equal(rifles.Id, session.Selected?.Id);
        var produce = Button(cut, "+1 Manpower (1 action)");
        Assert.False(Disabled(produce));
        produce.Click();
        Assert.Equal(ResourceType.Manpower, session.State[rifles.Id].Production);
        Assert.Equal(income + 1, session.Income(us).Manpower);
        Assert.Contains("Producing +1 Manpower", cut.Find(".commander-ability").TextContent);
        Assert.NotEmpty(cut.FindAll("g.producing"));
        Assert.Contains("2 of 3 CP left", Banner(cut));

        // In the Wehrmacht's turn the US squad cannot drop the die.
        Button(cut, "End turn 1").Click();
        Hex(cut, flag).Click();
        var drop = Button(cut, "Drop the die (1 action)");
        Assert.True(Disabled(drop));
        Assert.Contains("turn", drop.GetAttribute("title"));
    }

    [Fact]
    public void On_a_free_board_every_ability_is_a_button_on_the_selected_unit()
    {
        var setup = GameSetup.Create(Maps.All[0], Factions.Us, Factions.Wehrmacht);
        var history = new GameHistory(setup);
        var (us, ger) = (setup.Team1.Team, setup.Team2.Team);
        var open = history.Game.State.Map.Tiles
            .Where(t => t.Terrain == Terrain.Open && t.Structure == StructureKind.None && t.ControlPoint is null && !t.PermanentTankTrap && t.SpawnArea is null)
            .Select(t => t.Coord).ToHashSet();
        var pair = open.OrderBy(h => h.R).ThenBy(h => h.Q).Skip(30).First(h => open.Contains(h.Neighbor(HexDirection.West)));
        history.Do(new PlaceUnit(us, UsForces.Riflemen.Name, open.OrderBy(h => h.R).ThenBy(h => h.Q).First()));
        history.Do(new PlaceUnit(ger, Commanders.CommandPanther.Name, pair));
        history.Do(new PlaceUnit(ger, Wehrmacht.Grenadiers.Name, pair.Neighbor(HexDirection.West)));
        history.Do(new PlaceUnit(ger, Wehrmacht.SdKfz222.Name, open.OrderBy(h => h.R).ThenBy(h => h.Q).Last()));
        var session = new BoardSession(history);
        var cut = Render<BoardView>(p => p.Add(v => v.S, session));

        // Pick (the free board's dropdown), unlock everything (the free board allows it at any time), trade XP.
        CommanderOf(cut, 1).QuerySelector("select.commander-pick")!.Change(Commanders.InfantryDoctrine.Name);
        CommanderOf(cut, 2).QuerySelector("select.commander-pick")!.Change(Commanders.EliteVehicleDoctrine.Name);
        history.Do(new AdjustExperience(us, 13));
        history.Do(new AdjustExperience(ger, 14));
        history.Do(new SetTier(ger, 3));
        cut.Render();
        foreach (var tier in Commanders.InfantryDoctrine.Tiers)
            Button(CommanderOf(cut, 1), $"Unlock tier {tier.Number}: {tier.Name} ({tier.Cost} XP)").Click();
        foreach (var tier in Commanders.EliteVehicleDoctrine.Tiers)
            Button(CommanderOf(cut, 2), $"Unlock tier {tier.Number}: {tier.Name} ({tier.Cost} XP)").Click();
        Assert.Equal(4, session.CommanderOf(us)!.Unlocked);
        Assert.Equal(4, session.CommanderOf(ger)!.Unlocked);
        if (session.PlacingFree is not null)
            Button(cut, "Cancel").Click();
        var xp = session.EconomyOf(us).Experience;
        Button(CommanderOf(cut, 1), "Fuel").Click();
        Assert.Equal(xp - 2, session.EconomyOf(us).Experience);

        // Paid healing.
        var rifles = session.State.Units.Single(u => u.Team == us && u.Profile == UsForces.Riflemen);
        history.Do(new AdjustHealth(rifles.Id, -2));
        session.Select(rifles.Id);
        cut.Render();
        Button(cut, "Heal +1 (2 Munitions)").Click();
        Assert.Equal(rifles.Stats.MaxHealth - 1, session.State[rifles.Id].Health);

        // Elite Vehicle.
        var scout = session.State.Units.Single(u => u.Profile == Wehrmacht.SdKfz222);
        session.Select(scout.Id);
        cut.Render();
        Button(cut, "Speed Dice → +1 Defense").Click();
        Assert.True(session.State[scout.Id].Has(CommanderBonus.EliteArmor));
        Assert.Contains("★ Elite Vehicle", cut.Find(".info").TextContent);

        // Panther Advance: the Panther and the Grenadiers next to it get a Speed Die.
        var panther = session.State.Units.Single(u => u.Profile == Commanders.CommandPanther);
        session.Select(panther.Id);
        cut.Render();
        Assert.Contains("1 infantry next to it", cut.Find(".info").TextContent);
        Assert.True(Disabled(Button(cut, "Advance (2 Munitions)"))); // only once it is activated (owner)
        history.Do(new RotateUnit(panther.Id, 1)); // its first CP
        cut.Render();
        Button(cut, "Advance (2 Munitions)").Click();
        Assert.All(session.State.Units.Where(u => u.Team == ger && u.Profile != Wehrmacht.SdKfz222), u => Assert.Equal(1, u.GrantedSpeedDice));
        Assert.True(Disabled(Button(cut, "Advance (2 Munitions)"))); // once a round
    }
}
