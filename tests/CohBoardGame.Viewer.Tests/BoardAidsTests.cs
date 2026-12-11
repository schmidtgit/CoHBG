using AngleSharp.Dom;
using Bunit;
using CohBoardGame.Model;
using CohBoardGame.Model.Content;
using CohBoardGame.Model.Hexes;
using CohBoardGame.Model.Log;
using CohBoardGame.Model.State;
using CohBoardGame.Viewer.Board;
using CohBoardGame.Viewer.Pages;

namespace CohBoardGame.Viewer.Tests;

/// <summary>
/// What the board shows to help a player: both stockpiles in the banner, moves the turn's CP can (and cannot) pay
/// for, free Speed Die moves, arrows for the latest moves, and the unit list when buying.
/// </summary>
public class BoardAidsTests : BunitContext
{
    public BoardAidsTests() => JSInterop.Mode = JSRuntimeMode.Loose;

    private static IElement Hex<T>(IRenderedComponent<T> cut, HexCoord hex) where T : Microsoft.AspNetCore.Components.IComponent
    {
        var (column, row) = MapLibrary.BoardPosition(hex);
        return cut.FindAll("polygon.hex").Single(p => p.QuerySelector("title")!.TextContent.StartsWith($"column {column}, row {row} "));
    }

    private static void Button<T>(IRenderedComponent<T> cut, string text) where T : Microsoft.AspNetCore.Components.IComponent =>
        cut.FindAll("button").First(b => b.TextContent.Trim() == text).Click();

    /// <summary>The cost labels of the hexes the selected unit can move to, by CSS class ("" for normal).</summary>
    private static List<(string Label, string Class)> Costs(IRenderedComponent<BoardView> cut) =>
        cut.FindAll("text.cost").Select(t => (t.TextContent, t.ClassList.Contains("later") ? "later" : t.ClassList.Contains("free") ? "free" : "")).ToList();

    [Fact]
    public void The_banner_shows_stockpiles_moves_show_the_turn_s_cp_and_the_latest_moves_get_arrows()
    {
        var setup = GameSetup.Create(Maps.All[0], Factions.Us, Factions.Wehrmacht);
        var history = new GameHistory(setup);
        var (us, ger) = (setup.Team1.Team, setup.Team2.Team);
        history.Do(new StartMatch(us));
        history.Do(new PlaceUnit(us, "Riflemen", MapLibrary.At(2, 3)));
        history.Do(new PlaceUnit(us, "Riflemen", MapLibrary.At(2, 5)));
        history.Do(new PlaceUnit(ger, "Kubelwagen", MapLibrary.At(10, 3)));
        history.Do(new BeginTurn(us, 1));
        var session = new BoardSession(history, table: true);
        var cut = Render<BoardView>(p => p.Add(v => v.S, session));

        // The header: team 1 on the left, the phase in the middle, team 2 on the right, each with its crest and stockpile.
        var header = cut.Find("header.hud.turn-banner");
        var parts = header.Children.Select(c => c.ClassName ?? "").ToList();
        Assert.Equal(3, parts.Count);
        Assert.Contains("team-1", parts[0]);
        Assert.Contains("hud-center", parts[1]);
        Assert.Contains("team-2", parts[2]);
        var left = header.QuerySelector(".hud-team.team-1")!;
        Assert.Contains("US", left.TextContent);
        Assert.Contains("XP", left.TextContent);
        Assert.Contains("VP", left.TextContent);
        Assert.Equal("icons/icon-us.webp", left.QuerySelector("img.crest")!.GetAttribute("src"));
        Assert.Contains("Wehrmacht", header.QuerySelector(".hud-team.team-2")!.TextContent);
        Assert.Contains("Maneuver", header.QuerySelector(".hud-center .phase.on")!.TextContent);

        // With 3 CP left, every hex the Riflemen can reach is in reach this turn.
        Hex(cut, MapLibrary.At(2, 3)).Click();
        Assert.Contains(("3", ""), Costs(cut));
        Assert.DoesNotContain(Costs(cut), c => c.Class == "later");

        // Two CP spent: the other Riflemen still have 3 CP, but the turn only 1, so 2- and 3-hex moves are faded.
        var two = session.Range!.Destinations.First(d => d.Value == 2).Key;
        Hex(cut, two).Click();
        Assert.Single(cut.FindAll("g.trail.now"));
        Hex(cut, MapLibrary.At(2, 5)).Click();
        Assert.Contains(("1", ""), Costs(cut));
        Assert.Contains(("2", "later"), Costs(cut));
        Assert.Contains(("3", "later"), Costs(cut));
        Assert.Contains("Your turn has 1 CP left", cut.Find(".info").TextContent);

        // The first Riflemen go one hex further: one arrow from where they started this turn.
        Hex(cut, two).Click();
        var further = session.Range!.Destinations.First(d => d.Value == 1 && d.Key != MapLibrary.At(2, 3)).Key;
        Hex(cut, further).Click();
        Assert.Single(cut.FindAll("g.trail.now"));
        Assert.Equal(MapLibrary.At(2, 3), session.Trails.Single().Path[0]);
        Assert.Equal(further, session.Trails.Single().Path[^1]);

        // Wehrmacht's turn: the Kubelwagen's first hex is a free Speed Die; the US move from earlier in the round is faint.
        Button(cut, "End turn 1");
        Assert.Contains("Wehrmacht · turn 1", cut.Find(".turn-banner").TextContent.Replace('\u00a0', ' '));
        Assert.Single(cut.FindAll("g.trail.earlier"));
        Assert.Empty(cut.FindAll("g.trail.now"));
        Hex(cut, MapLibrary.At(10, 3)).Click();
        Assert.Contains(("⚡", "free"), Costs(cut));
        Assert.Contains(("⚡+1", ""), Costs(cut));
        Hex(cut, session.Range!.Destinations.First(d => d.Value == 1).Key).Click();
        Assert.Single(cut.FindAll("g.trail.now"));

        // US's turn 2: both moves of the round stay on the board, faint.
        Button(cut, "End turn 1");
        Assert.Equal(2, cut.FindAll("g.trail.earlier").Count);
        Assert.Empty(cut.FindAll("g.trail.now"));

        // The arrows can be switched off.
        cut.FindAll("label.check").First(l => l.TextContent.Contains("Round history")).QuerySelector("input")!.Change(false);
        Assert.Empty(cut.FindAll("g.trail"));
    }

    [Fact]
    public void Buying_lists_each_unit_s_price_and_stats_and_back_leaves_it()
    {
        var cut = Render<Home>();
        cut.FindAll(".settings label.check").First(l => l.TextContent.Contains("Sandbox")).QuerySelector("input")!.Change(true);
        cut.Find("button.start").Click();
        Button(cut, "Add unit");

        var riflemen = cut.FindAll(".picker .unit-choice").First(b => b.QuerySelector(".choice-name")!.TextContent.Contains("Riflemen"));
        var stats = riflemen.QuerySelector(".choice-stats")!;
        Assert.NotNull(stats.QuerySelector("img[src='icons/health-infantry.webp']"));
        Assert.NotEmpty(stats.QuerySelectorAll("img[src='icons/damage-infantry.webp']"));
        Assert.NotNull(stats.QuerySelector($"img[src='icons/range-{UsForces.Riflemen.BaseStats.Range}.webp']"));
        Assert.NotNull(riflemen.QuerySelector(".choice-cost"));
        Assert.Contains("has", cut.Find(".buy-head").TextContent);

        cut.Find(".buy-head button.back").Click();
        Assert.Empty(cut.FindAll(".picker"));
        Assert.Contains("on", cut.FindAll(".tools button").First(b => b.TextContent.Trim() == "Select").ClassName);
    }

    [Fact]
    public void Units_show_health_in_their_type_s_heart_a_die_icon_per_attack_and_whether_they_are_set_up()
    {
        var setup = GameSetup.Create(Maps.All[0], Factions.Us, Factions.Wehrmacht);
        var history = new GameHistory(setup);
        var (us, ger) = (setup.Team1.Team, setup.Team2.Team);
        history.Do(new PlaceUnit(us, UsForces.Riflemen.Name, MapLibrary.At(2, 3)));
        history.Do(new PlaceUnit(ger, Wehrmacht.Mg42Team.Name, MapLibrary.At(10, 3)));
        history.Do(new PlaceUnit(ger, Wehrmacht.PanzerIV.Name, MapLibrary.At(10, 5), HexDirection.West));
        var session = new BoardSession(history);
        var cut = Render<BoardView>(p => p.Add(v => v.S, session));

        IElement UnitOf(Model.Units.UnitProfile profile) =>
            cut.FindAll("g.unit").Single(g => g.QuerySelector("text.code")!.TextContent == profile.ShortName);

        var rifles = UnitOf(UsForces.Riflemen);
        Assert.Equal("icons/health-infantry.webp", rifles.QuerySelector("g.hp image")!.GetAttribute("href"));
        Assert.Equal(UsForces.Riflemen.BaseStats.MaxHealth.ToString(), rifles.QuerySelector("g.hp text")!.TextContent);
        Assert.Equal(UsForces.Riflemen.BaseStats.Attacks.Length, rifles.QuerySelectorAll("g.dice image").Length);

        var tank = UnitOf(Wehrmacht.PanzerIV);
        Assert.Equal("icons/health-heavy.webp", tank.QuerySelector("g.hp image")!.GetAttribute("href"));
        Assert.NotEmpty(tank.QuerySelectorAll("g.dice image[href='icons/damage-armor.webp']"));

        // Range is drawn when it is more than the usual 2 (the Panzer IV's 3; not the Riflemen's 2).
        Assert.Empty(rifles.QuerySelectorAll("g.reach"));
        Assert.Equal($"icons/range-{Wehrmacht.PanzerIV.BaseStats.Range}.webp", tank.QuerySelector("g.reach image")!.GetAttribute("href"));

        // A machine gun placed packed shows "not ready"; set up, "ready".
        Assert.NotNull(UnitOf(Wehrmacht.Mg42Team).QuerySelector("g.badge image[href='icons/not-ready.webp']"));
        var mg = session.State.Units.Single(u => u.Profile == Wehrmacht.Mg42Team);
        history.Do(new SetUpUnit(mg.Id, HexDirection.West));
        session.Refresh();
        cut.Render();
        Assert.NotNull(UnitOf(Wehrmacht.Mg42Team).QuerySelector("g.badge image[href='icons/ready.webp']"));
    }

    [Fact]
    public void With_every_commander_tier_unlocked_the_header_trades_2_xp_for_a_resource()
    {
        var setup = GameSetup.Create(Maps.All[0], Factions.Us, Factions.Wehrmacht);
        var history = new GameHistory(setup);
        var (us, ger) = (setup.Team1.Team, setup.Team2.Team);
        history.Do(new ChooseCommander(us, Commanders.InfantryDoctrine.Name));
        history.Do(new AdjustExperience(us, 15));
        foreach (var tier in Commanders.InfantryDoctrine.Tiers)
            history.Do(new UnlockCommanderTier(us, tier.Number));
        var session = new BoardSession(history);
        var cut = Render<BoardView>(p => p.Add(v => v.S, session));

        Assert.Empty(cut.FindAll(".hud-team.team-2 .trade"));
        var xp = session.EconomyOf(us).Experience;
        var fuel = session.EconomyOf(us).Stockpile.Fuel;
        cut.Find(".hud-team.team-1 .trade button[title='Trade 2 XP for 1 Fuel']").Click();

        Assert.Equal(xp - 2, session.EconomyOf(us).Experience);
        Assert.Equal(fuel + 1, session.EconomyOf(us).Stockpile.Fuel);
        Assert.Contains("traded 2 XP for 1 Fuel", string.Join("\n", cut.FindAll(".log .entries li").Select(l => l.TextContent)));
    }

    [Fact]
    public void Infantry_in_a_bunker_carry_its_ap_die_where_the_spotted_eye_goes()
    {
        var bunker = MapLibrary.At(2, 2);
        var map = new Model.Map.MapBuilder("Bunker test").AddRectangle(5, 5).AddBuilding(Model.Map.StructureKind.Bunker, bunker).Build();
        var setup = GameSetup.Create(new MapEntry("bunker-test", "Bunker test", () => map, default), Factions.Us, Factions.Wehrmacht);
        var history = new GameHistory(setup);
        history.Do(new PlaceUnit(setup.Team1.Team, UsForces.Riflemen.Name, bunker));
        history.Do(new PlaceUnit(setup.Team2.Team, Wehrmacht.Grenadiers.Name, MapLibrary.At(4, 2)));
        var cut = Render<BoardView>(p => p.Add(v => v.S, new BoardSession(history)));

        var die = cut.Find("g.bunker-die");
        Assert.Equal("icons/damage-armor.webp", die.QuerySelector("image")!.GetAttribute("href"));
        Assert.Contains("+1 AP die against units outside it", die.QuerySelector("title")!.TextContent);
        Assert.Single(cut.FindAll("g.bunker-die")); // only the Riflemen inside
    }

    [Fact]
    public void Close_range_firepower_shows_the_close_combat_icon_under_the_unit()
    {
        var setup = GameSetup.Create(Maps.All[0], Factions.Okw, Factions.Wehrmacht);
        var history = new GameHistory(setup);
        history.Do(new PlaceUnit(setup.Team1.Team, Okw.Sturmpioneers.Name, MapLibrary.At(2, 5)));
        var cut = Render<BoardView>(p => p.Add(v => v.S, new BoardSession(history)));

        // An AI die, then the Close Range Firepower die (AI at range 1): the close combat icon, not a second AI.
        var dice = cut.FindAll("g.unit .dice image").Select(i => i.GetAttribute("href")).ToList();
        Assert.Equal(["icons/damage-infantry.webp", "icons/damage-assault.webp"], dice);
        Assert.Contains("close range (AI, range 1 and Assaults)", cut.Find("g.unit .dice title").TextContent);
    }

    [Fact]
    public void A_unit_destroyed_and_an_assault_that_failed_are_marked_like_the_moves_earlier_turns_faint()
    {
        var setup = GameSetup.Create(Maps.All[0], Factions.Us, Factions.Wehrmacht);
        var history = new GameHistory(setup);
        var (us, ger) = (setup.Team1.Team, setup.Team2.Team);
        var (from, target) = (MapLibrary.At(2, 3), MapLibrary.At(3, 3));
        history.Do(new StartMatch(us));
        var rifles = history.Do(new PlaceUnit(us, UsForces.Riflemen.Name, from)).Unit!.Value;
        var shooter = history.Do(new PlaceUnit(us, UsForces.Riflemen.Name, MapLibrary.At(2, 5))).Unit!.Value;
        history.Do(new PlaceUnit(ger, Wehrmacht.Grenadiers.Name, target));
        var doomed = history.Do(new PlaceUnit(ger, Wehrmacht.Grenadiers.Name, MapLibrary.At(3, 5))).Unit!.Value;
        history.Do(new AdjustHealth(doomed, 1 - Wehrmacht.Grenadiers.BaseStats.MaxHealth));
        history.Do(new BeginTurn(us, 1));
        history.Do(new MoveUnit(rifles, target));
        history.Do(new ResolveDamage([new Model.Rules.Assignment(shooter, doomed)]));
        history.Do(new EndTurn(us, 1));
        history.Do(new BeginTurn(ger, 1));
        history.Do(new ResolveAssault(rifles, from));
        var session = new BoardSession(history);
        var cut = Render<BoardView>(p => p.Add(v => v.S, session));

        // The Grenadiers destroyed in an earlier turn: their counter stays on their hex, faded, under a red cross.
        var loss = Assert.Single(session.Losses);
        Assert.Equal((doomed, MapLibrary.At(3, 5), false), (loss.Unit.Id, loss.Hex, loss.ThisTurn));
        var mark = cut.Find("g.unit.dead");
        Assert.Contains("team-2", mark.ClassName);
        Assert.Contains("earlier", mark.ClassName);
        Assert.Equal(Wehrmacht.Grenadiers.ShortName, mark.QuerySelector("text.code")!.TextContent);
        Assert.NotNull(mark.QuerySelector("path.dead-cross"));
        Assert.Contains("Grenadiers (Wehrmacht) destroyed here in the Damage Phase", Hex(cut, MapLibrary.At(3, 5)).QuerySelector("title")!.TextContent);

        // The Riflemen's assault failed this turn: a bold struck-through assault, named on the hex they assaulted.
        var failed = Assert.Single(session.FailedAssaults);
        Assert.Equal((target, from, true), (failed.Target, failed.RetreatTo, failed.ThisTurn));
        Assert.Contains("now", cut.Find("g.failed-assault.team-1").ClassName);
        Assert.Contains("assault on (3,3) failed in the Damage Phase: fell back to (2,3)", Hex(cut, target).QuerySelector("title")!.TextContent);

        // Removing a unit by hand is not a loss. The Round history switch hides the moves and the failed assault; the
        // destroyed unit stays until the round ends.
        history.Do(new RemoveUnit(shooter));
        session.Refresh();
        cut.Render();
        Assert.Single(session.Losses);
        cut.FindAll("label.check").First(l => l.TextContent.Contains("Round history")).QuerySelector("input")!.Change(false);
        Assert.Single(cut.FindAll("g.unit.dead"));
        Assert.Empty(cut.FindAll("g.failed-assault"));
    }

    [Fact]
    public void Buying_shows_units_with_a_limit_and_a_unit_at_its_limit_cannot_be_placed()
    {
        var setup = GameSetup.Create(Maps.All[0], Factions.Us, Factions.Wehrmacht);
        var history = new GameHistory(setup);
        var us = setup.Team1.Team;
        history.Do(new SetTier(us, 3));
        history.Do(new PlaceUnit(us, UsForces.Major.Name, MapLibrary.At(2, 3)));
        var session = new BoardSession(history);
        var cut = Render<BoardView>(p => p.Add(v => v.S, session));
        Button(cut, "Add unit");
        Button(cut, "Buy");

        IElement Choice(string name) => cut.FindAll(".picker .unit-choice").First(b => b.QuerySelector(".choice-name")!.TextContent.Contains(name));
        Assert.Equal("1/1", Choice("Major").QuerySelector(".in-play")!.TextContent);
        Assert.Contains("full", Choice("Major").ClassName);
        Assert.Equal("0/2", Choice("Sherman").QuerySelector(".in-play")!.TextContent); // a Tier 3 vehicle: 2 at a time
        Assert.Null(Choice("Riflemen").QuerySelector(".in-play"));                    // infantry: no limit

        Choice("Major").Click();
        Assert.Empty(cut.FindAll("polygon.spawn-target"));
        Assert.Contains("only 1 may be in play at a time", cut.Find(".controls").TextContent);
    }

    [Fact]
    public void Only_a_special_upgrade_earns_the_veteran_chevrons()
    {
        var setup = GameSetup.Create(Maps.All[0], Factions.Us, Factions.Wehrmacht);
        var history = new GameHistory(setup);
        var us = setup.Team1.Team;
        var rifles = history.Do(new PlaceUnit(us, "Riflemen", MapLibrary.At(0, 1))).Unit!.Value;
        var major = history.Do(new PlaceUnit(us, "Major", MapLibrary.At(0, 3))).Unit!.Value;
        history.Do(new BuyUpgrade(rifles, 0, 0)); // XP: +1 AP, a plain stat
        history.Do(new BuyUpgrade(rifles, 1, 1)); // Munitions: +1 AI
        history.Do(new BuyUpgrade(major, 1));     // Munitions: +2 Sight, spots Camo
        var cut = Render<BoardView>(p => p.Add(v => v.S, new BoardSession(history)));
        Assert.DoesNotContain(cut.FindAll("g.badge title"), t => t.TextContent.StartsWith("Special upgrade"));

        history.Do(new BuyUpgrade(major, 0)); // XP: the Major's spawn point, printed with veteran chevrons
        cut.Render();
        var badge = Assert.Single(cut.FindAll("g.badge"), b => b.QuerySelector("title")!.TextContent.StartsWith("Special upgrade"));
        Assert.Contains("Spawn point", badge.TextContent);
        Assert.Equal("icons/veteran.webp", badge.QuerySelector("image")!.GetAttribute("href"));
    }

    [Fact]
    public void Attack_dice_are_sorted_and_defense_dice_show_as_a_badge()
    {
        var setup = GameSetup.Create(Maps.All[0], Factions.Us, Factions.Wehrmacht);
        var history = new GameHistory(setup);
        var ger = setup.Team2.Team;
        var car = history.Do(new PlaceUnit(ger, "SdKfz 222", MapLibrary.At(12, 3))).Unit!.Value; // printed AP, AI
        var cut = Render<BoardView>(p => p.Add(v => v.S, new BoardSession(history)));
        Assert.Equal(["icons/damage-infantry.webp", "icons/damage-armor.webp"],
            cut.FindAll("g.dice image.die").Select(i => i.GetAttribute("href")));
        Assert.DoesNotContain(cut.FindAll("g.badge image"), i => i.GetAttribute("href") == "icons/defence.webp");

        history.Do(new BuyUpgrade(car, 1, 1)); // Munitions: a Defense die
        cut.Render();
        var badge = Assert.Single(cut.FindAll("g.badge"), b => b.QuerySelector("image")!.GetAttribute("href") == "icons/defence.webp");
        Assert.Contains("1 defense die", badge.TextContent);
    }
}
