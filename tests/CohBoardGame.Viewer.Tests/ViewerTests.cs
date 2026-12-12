using AngleSharp.Dom;
using Bunit;
using CohBoardGame.Model;
using CohBoardGame.Model.Content;
using CohBoardGame.Model.Log;
using CohBoardGame.Model.State;
using CohBoardGame.Viewer.Board;
using CohBoardGame.Viewer.Pages;
using Microsoft.AspNetCore.Components.Forms;

namespace CohBoardGame.Viewer.Tests;

/// <summary>Drives the viewer like a player: setup, placing units, moving, transports and sandbox edits.</summary>
public class ViewerTests : BunitContext
{
    public ViewerTests() => JSInterop.Mode = JSRuntimeMode.Loose; // localStorage and file saving return nothing

    /// <summary>Starts a free board (sandbox): no turns or phases, everything by hand.</summary>
    private IRenderedComponent<Home> StartGame(string team2 = "Wehrmacht", string team1 = "US")
    {
        var cut = Render<Home>();
        cut.FindAll(".settings label.check").First(l => l.TextContent.Contains("Sandbox")).QuerySelector("input")!.Change(true);
        cut.FindAll(".teams > div")[0].QuerySelectorAll("button.choice").First(b => b.TextContent == team1).Click();
        cut.FindAll(".teams > div")[1].QuerySelectorAll("button.choice").First(b => b.TextContent == team2).Click();
        cut.Find("button.start").Click();
        return cut;
    }

    private static IElement Hex(IRenderedComponent<Home> cut, int column, int row) =>
        cut.FindAll("polygon.hex").Single(p => p.QuerySelector("title")!.TextContent.StartsWith($"column {column}, row {row} "));

    private static void Button(IRenderedComponent<Home> cut, string text) =>
        cut.FindAll("button").First(b => b.TextContent.Trim() == text).Click();

    /// <summary>Puts a unit on the table with Free placement (no rules, no cost).</summary>
    private static void Place(IRenderedComponent<Home> cut, string side, string unit, int column, int row, bool buy = false)
    {
        Button(cut, "Add unit");
        cut.FindAll("button.team-button").First(b => b.TextContent == side).Click();
        Button(cut, buy ? "Buy" : "Free placement");
        cut.FindAll(".picker button").First(b => b.GetAttribute("title")!.StartsWith(unit + " (")).Click();
        Hex(cut, column, row).Click();
    }

    /// <summary>Builds the side's next Tier Building from the buy panel, where it heads its tier's units.</summary>
    private static void BuildTier(IRenderedComponent<Home> cut, string side, string building)
    {
        Button(cut, "Add unit");
        cut.FindAll("button.team-button").First(b => b.TextContent == side).Click();
        Button(cut, "Buy");
        cut.FindAll(".picker .tier-head").Single(h => h.TextContent.Contains(building)).QuerySelector("button.build")!.Click();
    }

    /// <summary>The team's side of the header: Tier, commander, stockpile, XP and VP.</summary>
    private static string Economy(IRenderedComponent<Home> cut, int team) =>
        cut.FindAll(".hud-team")[team - 1].TextContent;

    [Fact]
    public void First_round_infantry_are_free_then_units_are_bought_and_tiers_unlocked()
    {
        var cut = StartGame();
        Place(cut, "US", "Riflemen", 0, 1, buy: true);
        Assert.Contains("starting infantry, 2 free left", cut.Find(".info").TextContent);
        Assert.NotEmpty(cut.FindAll("polygon.spawn-target"));

        Place(cut, "US", "Riflemen", 0, 5, buy: false); // free placement does not use a starting spawn
        Place(cut, "US", "Riflemen", 3, 4, buy: true);   // not a spawn hex
        Assert.Contains("cannot spawn", cut.Find(".info").TextContent);

        Button(cut, "End round");
        Assert.Contains("Round 2", cut.Find("h1").TextContent);
        Place(cut, "US", "Riflemen", 0, 3, buy: true);
        Assert.Contains("US bought Riflemen at (0,3)", cut.Find(".info").TextContent);

        Place(cut, "US", "M1 57mm AT Gun", 0, 7, buy: true);
        Assert.Contains("needs the Tier 2 building", cut.Find(".info").TextContent);
        BuildTier(cut, "US", "Company Command Post");
        Assert.Contains("Tier 2", Economy(cut, 1));
        Place(cut, "US", "M1 57mm AT Gun", 0, 7, buy: true);
        Assert.Contains("Stockpile is now negative", cut.Find(".info").TextContent);
        Assert.NotEmpty(cut.FindAll(".hud-team")[0].QuerySelectorAll(".stock.negative"));
    }

    [Fact]
    public void Counters_are_shaped_by_type_and_an_eye_marks_a_spotted_camouflaged_unit()
    {
        var cut = StartGame(team1: "Soviet");
        Place(cut, "Soviet", "Sniper Squad", 3, 4);
        Place(cut, "Soviet", "T-34 Tank", 1, 7);
        Place(cut, "Soviet", "M3A1 Scout Car", 4, 6);
        Assert.Single(cut.FindAll(".unit.infantry circle.body"));
        Assert.Null(Assert.Single(cut.FindAll(".unit.heavy-vehicle rect.body")).GetAttribute("rx")); // sharp corners
        Assert.Equal("8", Assert.Single(cut.FindAll(".unit.light-vehicle rect.body")).GetAttribute("rx"));
        Assert.Empty(cut.FindAll("g.spotted")); // no enemy next to the sniper, nor one that spots camouflage

        Place(cut, "Wehrmacht", "Grenadiers", 4, 3); // next to it: the sniper is spotted
        var eye = Assert.Single(cut.FindAll("g.spotted"));
        Assert.Equal("icons/sight.webp", eye.QuerySelector("image")!.GetAttribute("href"));
    }

    [Fact]
    public void Setup_picks_map_and_factions_then_shows_the_board()
    {
        var cut = StartGame(team2: "US");
        Assert.Equal(137, cut.FindAll("polygon.hex").Count);
        Assert.Contains("US (left) vs US (right)", cut.Find(".matchup").TextContent);
        Assert.Equal(12, cut.FindAll("rect.flag").Count);
    }

    /// <summary>Steps the setup screen's map arrows to the map with this name.</summary>
    private static void PickMap(IRenderedComponent<Home> cut, string name)
    {
        for (var i = 0; i < Maps.All.Count && !cut.Find("h2.map-name").TextContent.StartsWith(name); i++)
            cut.Find("button.map-step.next").Click();
        Assert.StartsWith(name, cut.Find("h2.map-name").TextContent);
    }

    [Fact]
    public void Moro_river_spawns_top_and_bottom()
    {
        var cut = Render<Home>();
        PickMap(cut, "Moro River");
        cut.FindAll(".teams > div")[1].QuerySelector("button.seg.human")!.Click();
        Assert.Contains("spawns top", cut.FindAll(".teams h2")[0].TextContent);
        Assert.Contains("spawns bottom", cut.FindAll(".teams h2")[1].TextContent);
        cut.Find("button.start").Click();

        Assert.Contains("Moro River", cut.Find("h1").TextContent);
        Assert.Contains("US (top) vs Wehrmacht (bottom)", cut.Find(".matchup").TextContent);
        Assert.Equal(137, cut.FindAll("polygon.hex").Count);
        Assert.DoesNotContain(cut.FindAll("label.check"), l => l.TextContent.Contains("Printed map"));
    }

    [Fact]
    public void Trois_ponts_spawns_top_and_bottom()
    {
        var cut = Render<Home>();
        PickMap(cut, "Trois Ponts");
        cut.FindAll(".teams > div")[1].QuerySelector("button.seg.human")!.Click();
        Assert.Contains("spawns top", cut.FindAll(".teams h2")[0].TextContent);
        Assert.Contains("spawns bottom", cut.FindAll(".teams h2")[1].TextContent);
        cut.Find("button.start").Click();

        Assert.Contains("Trois Ponts", cut.Find("h1").TextContent);
        Assert.Contains("US (top) vs Wehrmacht (bottom)", cut.Find(".matchup").TextContent);
        Assert.Equal(138, cut.FindAll("polygon.hex").Count);
        Assert.Equal(12, cut.FindAll("rect.flag").Count);
    }

    [Fact]
    public void Placing_and_selecting_infantry_shows_movement_and_attack_range()
    {
        var cut = StartGame();
        Place(cut, "US", "Riflemen", 2, 3);
        Button(cut, "Select");
        Hex(cut, 2, 3).Click();

        Assert.Single(cut.FindAll(".unit.team-1"));
        Assert.True(cut.FindAll("polygon.move").Count > 10);
        Assert.NotEmpty(cut.FindAll("polygon.threat"));
        // Sight starts off; Both shades what each team sees.
        Assert.Empty(cut.FindAll("polygon.seen"));
        Button(cut, "Both");
        Assert.NotEmpty(cut.FindAll("polygon.seen"));
        Assert.Contains("Riflemen (US)", cut.Find(".info").TextContent);
    }

    [Fact]
    public void Infantry_spawn_into_a_transport_and_can_be_selected_inside_it()
    {
        var cut = StartGame();
        Place(cut, "Wehrmacht", "Kubelwagen", 11, 4);
        Place(cut, "Wehrmacht", "Grenadiers", 11, 4);

        Assert.Single(cut.FindAll(".unit.passenger"));
        Button(cut, "Select");
        Hex(cut, 11, 4).Click(); // the Kubelwagen
        Hex(cut, 11, 4).Click(); // then its passenger
        Assert.Contains("inside the Kubelwagen", cut.Find(".info").TextContent);
        Assert.Contains("cannot be targeted", cut.Find(".info").TextContent);
    }

    [Fact]
    public void Moving_by_the_rules_spends_cp_and_infantry_can_get_into_a_transport()
    {
        var cut = StartGame();
        Place(cut, "US", "Willys Jeep", 2, 3);
        Place(cut, "US", "Riflemen", 1, 3);
        Button(cut, "Select");
        Hex(cut, 1, 3).Click();
        Assert.Single(cut.FindAll("polygon.embark"));

        Hex(cut, 2, 3).Click(); // get in
        Assert.Contains("got into the Willys Jeep", cut.Find(".info").TextContent);
        Assert.Single(cut.FindAll(".unit.passenger"));
    }

    [Fact]
    public void Reposition_moves_a_unit_for_free_and_sandbox_edits_are_marked()
    {
        var cut = StartGame();
        Place(cut, "US", "Riflemen", 2, 3);
        Button(cut, "Reposition");
        Hex(cut, 2, 3).Click();
        Hex(cut, 6, 8).Click();
        Assert.Contains("column 6, row 8", cut.Find(".info").TextContent);
        Assert.Contains("Actions left 3", cut.Find(".info").TextContent);

        cut.FindAll(".sandbox .buttons").First(d => d.TextContent.Contains("Actions left")).QuerySelectorAll("button")[1].Click();
        Assert.Contains("Actions left 4", cut.Find(".info").TextContent);
        cut.FindAll(".sandbox button").First(b => b.TextContent == "+Flame").Click();
        Assert.Contains("adjusted", cut.Find(".sandbox summary").TextContent);

        Button(cut, "Reset to board stats");
        Assert.DoesNotContain("adjusted", cut.Find(".sandbox summary").TextContent);
    }

    [Fact]
    public void British_build_an_emplacement_next_to_a_section_and_okw_convert_a_truck()
    {
        var cut = StartGame(team1: "British", team2: "OKW");

        Place(cut, "British", "Infantry Section", 2, 3);
        Button(cut, "End round"); // the section may build from the next round
        BuildTier(cut, "British", "Platoon Command Post");
        Place(cut, "British", "Mortar Emplacement", 3, 3, buy: true);
        Assert.Contains("bought Mortar Emplacement", cut.Find(".info").TextContent);
        Assert.Single(cut.FindAll(".unit.emplacement"));
        Assert.Equal(6, cut.Find(".unit.emplacement polygon.body").GetAttribute("points")!.Split(' ').Length); // a hexagon

        Place(cut, "OKW", "SWS Supply Truck", 10, 4);
        BuildTier(cut, "OKW", "OKW Battlegroup");
        Assert.Contains("built the OKW Battlegroup", cut.Find(".info").TextContent);
        Assert.Equal(2, cut.FindAll(".unit.emplacement").Count);
        Assert.Contains("Tier 2", Economy(cut, 2));
    }

    [Fact]
    public void Infantry_forced_out_of_a_converted_truck_get_out_where_the_player_taps()
    {
        var cut = StartGame(team2: "OKW");
        Place(cut, "OKW", "SWS Supply Truck", 10, 4);
        Place(cut, "OKW", "Volksgrenadiers", 10, 4); // rides in the truck
        BuildTier(cut, "OKW", "OKW Battlegroup");

        Assert.Contains("must get out", cut.Find(".info").TextContent);
        Assert.NotEmpty(cut.FindAll("polygon.unload-target"));
        Hex(cut, 0, 1).Click(); // too far: ignored
        Assert.Contains("Tap a highlighted hex", cut.Find(".info").TextContent);

        Hex(cut, 10, 6).Click();
        Assert.Contains("built the OKW Battlegroup", cut.Find(".info").TextContent);
        Assert.Empty(cut.FindAll("polygon.unload-target"));
        Assert.Contains("Volksgrenadiers (OKW)", Hex(cut, 10, 6).QuerySelector("title")!.TextContent);
    }

    private static string Info(IRenderedComponent<Home> cut) => cut.Find(".info").TextContent;

    [Fact]
    public void Repositioning_a_set_up_weapon_team_into_a_transport_packs_it_up()
    {
        var cut = StartGame();
        Place(cut, "Wehrmacht", "Kubelwagen", 10, 4);
        Place(cut, "Wehrmacht", "MG42 Team", 10, 6);
        Button(cut, "Select");
        Hex(cut, 10, 6).Click();
        cut.FindAll(".facing-buttons button").First(b => b.GetAttribute("title") == "West").Click();
        Assert.Contains("Set up, facing West", Info(cut));

        Button(cut, "Reposition");
        Hex(cut, 10, 4).Click();
        Assert.Contains("inside the Kubelwagen", Info(cut));
        Assert.Contains("Set up facing", Info(cut)); // packed again
    }

    [Fact]
    public void Restarting_during_a_passenger_choice_cancels_it()
    {
        var cut = StartGame(team1: "British");
        Place(cut, "British", "Universal Carrier", 2, 3);
        Place(cut, "British", "Infantry Section", 2, 3);
        Button(cut, "Select");
        Hex(cut, 2, 3).Click(); // the carrier
        cut.FindAll(".upgrades button").First(b => b.TextContent.StartsWith("+1 Flame")).Click();
        Assert.NotEmpty(cut.FindAll("polygon.unload-target"));

        Button(cut, "Restart game");
        Button(cut, "Yes");
        Assert.Empty(cut.FindAll("polygon.unload-target"));
        Hex(cut, 2, 4).Click(); // no crash, nothing pending
        Assert.Empty(cut.FindAll(".unit"));
    }

    [Fact]
    public void Sandbox_actions_use_up_the_speed_die_and_come_back()
    {
        var cut = StartGame();
        Place(cut, "US", "Willys Jeep", 2, 3);
        Button(cut, "Select");
        Hex(cut, 2, 3).Click();
        var row = () => cut.FindAll(".sandbox .buttons").First(d => d.TextContent.Contains("Actions left"));
        for (var i = 0; i < 5; i++) row().QuerySelectorAll("button")[0].Click();
        Assert.Contains("Actions left 0", row().TextContent);
        row().QuerySelectorAll("button")[1].Click();
        Assert.Contains("Actions left 1", row().TextContent);
    }

    [Fact]
    public void Giving_a_gun_to_an_emplacement_leaves_it_packed_up()
    {
        var cut = StartGame(team2: "OKW");
        Place(cut, "OKW", "SWS Supply Truck", 10, 4);
        BuildTier(cut, "OKW", "OKW Battlegroup");
        Button(cut, "Select");
        Hex(cut, 10, 4).Click();
        cut.FindAll(".sandbox button").First(b => b.TextContent == "+AI").Click();
        Assert.Contains("Set up facing", Info(cut));
        Assert.DoesNotContain("Pack up", Info(cut));
    }

    [Fact]
    public void Purchase_message_shows_what_was_actually_paid()
    {
        var cut = StartGame(team2: "DAK");
        Button(cut, "End round");
        BuildTier(cut, "DAK", "DAK Mechanized Kompanie");
        Place(cut, "DAK", "SdKfz 250 Half-track", 12, 1, buy: true);
        Place(cut, "DAK", "Assault Grenadiers", 12, 1, buy: true); // spawned into the new half-track: 2 Manpower off
        Assert.Contains("bought Assault Grenadiers at", Info(cut));
        Assert.Contains("for 2 Manpower", Info(cut));
    }

    [Fact]
    public void New_game_asks_before_discarding_the_board()
    {
        var cut = StartGame();
        Button(cut, "New game");
        Button(cut, "Yes");
        Assert.NotNull(cut.Find("button.start"));
    }

    private static IReadOnlyList<IElement> LogEntries(IRenderedComponent<Home> cut) => cut.FindAll(".log .entries li");

    [Fact]
    public void Every_change_is_logged_and_stepping_back_undoes_it()
    {
        var cut = StartGame();
        Place(cut, "US", "Riflemen", 2, 3);
        Place(cut, "US", "Riflemen", 0, 5);
        Button(cut, "Barbed wire");
        Hex(cut, 6, 8).Click();
        Assert.Equal(6, LogEntries(cut).Count); // newest first, then the two commander hands dealt at the start, then "Game start"
        Assert.Contains("Barbed wire placed on (6,8)", LogEntries(cut)[0].TextContent);
        Assert.Contains("US placed Riflemen at (2,3)", LogEntries(cut)[2].TextContent);
        Assert.Contains("US was dealt", LogEntries(cut)[4].TextContent);

        Button(cut, "◀ Back");
        Button(cut, "◀ Back");
        Assert.Single(cut.FindAll("g.unit"));
        Assert.Contains("after action 3 of 5", cut.Find(".replay-banner").TextContent);
        Assert.Equal(2, cut.FindAll(".log .entries li.undone").Count);

        LogEntries(cut)[0].Click(); // jump to the latest again
        Assert.Equal(2, cut.FindAll("g.unit").Count);
        Assert.Empty(cut.FindAll(".replay-banner"));

        Button(cut, "◀ Back");
        Place(cut, "Wehrmacht", "Grenadiers", 10, 6); // continues from here, dropping the barbed wire
        Assert.Empty(cut.FindAll(".replay-banner"));
        Assert.Equal(6, LogEntries(cut).Count);
        Assert.Contains("Wehrmacht placed Grenadiers", LogEntries(cut)[0].TextContent);
        Assert.Empty(cut.FindAll("polyline.wire"));
    }

    [Fact]
    public void The_game_is_kept_in_the_browser_and_can_be_continued_after_a_reload()
    {
        var cut = StartGame();
        Place(cut, "US", "Riflemen", 2, 3);
        var saved = JSInterop.Invocations["localStorage.setItem"].Last();
        Assert.Equal(BoardView.AutosaveKey, saved.Arguments[0]);
        var json = (string)saved.Arguments[1]!;
        Assert.Contains("\"type\": \"placeUnit\"", json);

        JSInterop.Setup<string?>("localStorage.getItem", BoardView.AutosaveKey).SetResult(json);
        var reloaded = Render<Home>();
        reloaded.WaitForElement("button.continue").Click();

        Assert.Single(reloaded.FindAll("g.unit"));
        Assert.Contains("Continued the last game. 3 actions replayed.", reloaded.Find(".info").TextContent); // the hands, the unit
        Assert.Equal(4, LogEntries(reloaded).Count);
    }

    [Fact]
    public void Save_file_downloads_the_log()
    {
        var cut = StartGame();
        Place(cut, "US", "Riflemen", 2, 3);
        Button(cut, "Save file");

        var download = JSInterop.Invocations["cohFiles.download"].Single();
        Assert.StartsWith("coh-across-the-don-us-vs-wehrmacht-round1-", (string)download.Arguments[0]!);
        Assert.Contains("US placed Riflemen at (2,3)", (string)download.Arguments[1]!);
    }

    [Fact]
    public void A_loaded_file_replays_as_far_as_it_can_and_says_where_it_stopped()
    {
        var history = new GameHistory(GameSetup.Create(Maps.AcrossTheDon, Factions.Us, Factions.Okw));
        var rifles = history.Do(new PlaceUnit(MapLibrary.Team1, "Riflemen", MapLibrary.At(2, 3))).Unit!.Value;
        var record = history.ToRecord();
        record = record with { Actions = [.. record.Actions, new LoggedAction(1, "a move too far", new MoveUnit(rifles, MapLibrary.At(15, 5)))] };

        var cut = Render<Home>();
        cut.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText(record.ToJson(), "game.json"));

        Assert.Single(cut.FindAll("g.unit"));
        Assert.Contains("Stopped at action 2 of 2", cut.Find(".info").TextContent);
        Assert.Contains("OKW", cut.Find(".matchup").TextContent);
    }

    [Fact]
    public void A_file_that_is_not_a_game_log_is_refused_on_the_setup_screen()
    {
        var cut = Render<Home>();
        cut.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText("{\"hello\": 1}", "notes.json"));
        Assert.Contains("Not a game log", cut.Find(".setup .message").TextContent);
    }

    [Fact]
    public void A_full_game_log_shows_damage_score_and_winner()
    {
        var history = new GameHistory(GameSetup.Create(Maps.AcrossTheDon, Factions.Us, Factions.Wehrmacht));
        var us = MapLibrary.Team1;
        var ger = MapLibrary.Team2;
        history.Do(new StartMatch(us));
        var rifles = history.Do(new PlaceUnit(us, "Riflemen", MapLibrary.At(2, 3))).Unit!.Value;
        var grens = history.Do(new PlaceUnit(ger, "Grenadiers", MapLibrary.At(3, 3))).Unit!.Value;
        history.Do(new AdjustHealth(grens, -3));
        history.Do(new AdjustStockpile(us, Model.Map.ResourceType.Victory, 20));
        history.Do(new ResolveDamage([new Model.Rules.Assignment(rifles, grens)]));
        history.Do(new CollectSupply());

        var cut = Render<Home>();
        cut.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText(history.ToJson(), "ai-game.json"));

        Assert.Contains("VP 21–0 of 21", cut.Find(".matchup").TextContent.Replace("\n", "").Replace("  ", ""));
        Assert.Contains("Game over: US wins", cut.Find(".game-over").TextContent);
        Assert.Contains(LogEntries(cut), e => e.TextContent.Contains("Damage phase: Wehrmacht Grenadiers at (3,3) −1 from Riflemen"));
        // On the board the Riflemen alone; Statistics opens the end-of-game screen.
        Assert.Single(cut.FindAll(".board-wrap g.unit:not(.dead)"));
        Assert.Empty(cut.FindAll(".win-screen"));
        Button(cut, "Statistics");
        Assert.Contains("US wins", cut.Find(".win-screen h2").TextContent);

        Button(cut, "◀ Back");
        Button(cut, "◀ Back");
        Assert.Equal(2, cut.FindAll(".board-wrap g.unit").Count);
        Assert.Empty(cut.FindAll(".game-over"));
        Assert.Empty(cut.FindAll(".win-screen"));
    }

    [Fact]
    public void A_wrench_unit_builds_defenses_by_the_rules()
    {
        var cut = StartGame();
        Place(cut, "US", "Riflemen", 2, 3);
        Button(cut, "Select");
        Hex(cut, 2, 3).Click();

        cut.FindAll(".build-buttons button").First(b => b.TextContent == "Wire").Click();

        Assert.Single(cut.FindAll("polyline.wire"));
        Assert.Contains("US Riflemen built barbed wire at (2,3)", LogEntries(cut)[0].TextContent);
        Assert.Contains("Actions left 2", Info(cut));
    }
}
