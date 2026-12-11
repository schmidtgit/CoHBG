using AngleSharp.Dom;
using Bunit;
using CohBoardGame.Model;
using CohBoardGame.Model.Content;
using CohBoardGame.Model.Hexes;
using CohBoardGame.Model.Log;
using CohBoardGame.Model.State;
using CohBoardGame.Model.Units;
using CohBoardGame.Viewer.Board;
using CohBoardGame.Viewer.Pages;
using Microsoft.AspNetCore.Components.Forms;

namespace CohBoardGame.Viewer.Tests;

/// <summary>A person against the computer: the match runs the rulebook's round and the person plays their steps.</summary>
public class VersusComputerTests : BunitContext
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);

    public VersusComputerTests() => JSInterop.Mode = JSRuntimeMode.Loose;

    private static IElement Hex<T>(IRenderedComponent<T> cut, int column, int row) where T : Microsoft.AspNetCore.Components.IComponent =>
        cut.FindAll("polygon.hex").Single(p => p.QuerySelector("title")!.TextContent.StartsWith($"column {column}, row {row} "));

    /// <summary>Finds and clicks in one go on the renderer's thread: the computer's moves re-render the page in between.</summary>
    private static void Tap<T>(IRenderedComponent<T> cut, Func<IElement> find) where T : Microsoft.AspNetCore.Components.IComponent =>
        cut.InvokeAsync(() => find().Click()).GetAwaiter().GetResult();

    private static void TapHex<T>(IRenderedComponent<T> cut, int column, int row) where T : Microsoft.AspNetCore.Components.IComponent =>
        Tap(cut, () => Hex(cut, column, row));

    private static void Button<T>(IRenderedComponent<T> cut, string text) where T : Microsoft.AspNetCore.Components.IComponent =>
        Tap(cut, () => cut.FindAll("button").First(b => b.TextContent.Trim() == text));

    private static string Step<T>(IRenderedComponent<T> cut) where T : Microsoft.AspNetCore.Components.IComponent =>
        cut.FindAll(".hud-center").FirstOrDefault()?.GetAttribute("title") ?? ""; // the step in full, the header's tooltip

    private IRenderedComponent<Home> StartAgainstComputer()
    {
        var cut = Render<Home>(); // a person (team 1) against the computer (team 2) is the default
        cut.Find("button.start").Click();
        cut.FindComponent<BoardView>().Instance.ComputerPause = TimeSpan.Zero; // no pause to follow the computer's steps
        return cut;
    }

    [Fact]
    public void The_computer_plays_every_faction_including_okw_and_dak()
    {
        var cut = Render<Home>();
        cut.FindAll(".teams > div")[1].QuerySelectorAll("button.choice").First(b => b.TextContent == "OKW").Click();
        cut.FindAll(".teams > div")[0].QuerySelector("button.seg.computer")!.Click();
        cut.FindAll(".teams > div")[0].QuerySelectorAll("button.choice").First(b => b.TextContent == "DAK").Click();

        foreach (var team in cut.FindAll(".teams > div"))
            Assert.All(team.QuerySelectorAll("button.choice"), b => Assert.False(b.HasAttribute("disabled"), $"{b.TextContent} is disabled"));
        Assert.Contains("on", cut.FindAll(".teams > div")[0].QuerySelectorAll("button.choice").First(b => b.TextContent == "DAK").ClassName);
        Assert.Contains("on", cut.FindAll(".teams > div")[1].QuerySelectorAll("button.choice").First(b => b.TextContent == "OKW").ClassName);
    }

    [Fact]
    public void A_person_plays_a_whole_round_against_the_computer()
    {
        var cut = StartAgainstComputer();
        Assert.Contains("Wehrmacht (computer)", cut.Find(".commanders").TextContent);
        Assert.Empty(cut.FindAll("button.end-round")); // the match ends rounds itself

        // Setup: three free Riflemen in the Spawn Area (the team going second places first).
        cut.WaitForAssertion(() => Assert.Contains("Place your free starting infantry", Step(cut)), Patience);
        TapHex(cut, 0, 1);
        TapHex(cut, 0, 3);
        TapHex(cut, 0, 5);

        // The Operation: the team going first draws a card and picks the number of turns. When the computer picks, the
        // person only learns short (2–4) or long (3–5).
        cut.WaitForAssertion(() => Assert.True(Step(cut).Contains("You drew an Operations card") || Step(cut).Contains("Your turn 1 of")), Patience);
        if (Step(cut).Contains("You drew an Operations card"))
            Tap(cut, () => cut.FindAll("button.primary").First(b => b.TextContent.StartsWith("Top: ", StringComparison.Ordinal)));
        else
            Assert.Matches(@"picked the (short|long) Operation \([2-5]–[3-5] turns\)\.", cut.Find(".match-card .operation").TextContent);

        // Turn 1: 3 CP across the team.
        cut.WaitForAssertion(() => Assert.Matches("Your turn 1 of [2-5](–[3-5])?: 3 of 3 CP left", Step(cut)), Patience);
        TapHex(cut, 0, 3);
        TapHex(cut, 2, 3);
        Assert.Contains("1 of 3 CP left", Step(cut));
        TapHex(cut, 0, 5);
        TapHex(cut, 2, 6);
        Assert.Contains("only 1 of this turn's 3 are left", cut.Find(".message").TextContent);

        // The rest of the round: end turns, retreats, the Damage Phase and purchases.
        Button(cut, "End turn 1");
        var buttons = new[] { "End turn 2", "End turn 3", "End turn 4", "End turn 5", "Done retreating", "Next", "Done buying" };
        var deadline = DateTime.UtcNow + Patience;
        while (!cut.Find("h1").TextContent.Contains("Round 2"))
        {
            Assert.True(DateTime.UtcNow < deadline, $"Stuck at: {Step(cut)}");
            cut.InvokeAsync(() => cut.FindAll("button.primary").FirstOrDefault(b => buttons.Contains(b.TextContent.Trim()))?.Click()).GetAwaiter().GetResult();
            Thread.Sleep(20);
        }

        var log = string.Join("\n", cut.FindAll(".log .entries li").Select(l => l.TextContent));
        Assert.Contains("draws an Operations card", log);
        Assert.Contains("That was the last turn: the Operations card shows", log);
        Assert.Contains("Damage phase", log);
        Assert.Contains("Supply:", log);
        Assert.Contains("Round 1 ends", log);
        Assert.DoesNotContain("refused computer move", cut.Markup);
    }

    [Fact]
    public void The_person_picks_damage_targets_and_rolls_after_the_computer_commits()
    {
        var setup = GameSetup.Create(Maps.All[0], Factions.Us, Factions.Wehrmacht);
        var history = new GameHistory(setup);
        var us = setup.Team1.Team;
        var ger = setup.Team2.Team;
        history.Do(new StartMatch(us));
        history.Do(new PlaceUnit(us, "Riflemen", MapLibrary.At(2, 3)));
        history.Do(new PlaceUnit(ger, "Grenadiers", MapLibrary.At(3, 3)));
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

        var session = new BoardSession(history, aiTeams: [ger]);
        var cut = Render<BoardView>(p => p.Add(v => v.S, session));

        Assert.Contains("Damage Phase, step 2", Step(cut));
        Assert.Contains("Riflemen (2,3)", cut.Find(".card.damage").TextContent);
        Button(cut, "Suggest targets");
        Assert.Contains("→ Grenadiers at (3,3)", cut.Find(".card.damage").TextContent);
        Assert.Single(cut.FindAll("line.shot.planned"));
        Assert.Contains("to destroy", cut.Find(".card.damage .forecast").TextContent);
        // The dice placed on the Grenadiers, as on the table: an icon per attack die and the defense dice they roll.
        var placed = Assert.Single(cut.FindAll("g.dice-tray.placed"));
        Assert.NotEmpty(placed.QuerySelectorAll("image"));
        Assert.StartsWith("Dice placed on it:", placed.QuerySelector("title")!.TextContent);

        // Clearing and re-aiming by tapping the unit, then its target.
        cut.Find(".card.damage button.clear").Click();
        Assert.Empty(cut.FindAll("line.shot.planned"));
        TapHex(cut, 2, 3);
        Assert.NotEmpty(cut.FindAll("polygon.aim-target"));
        TapHex(cut, 3, 3);
        Assert.Contains("→ Grenadiers at (3,3)", cut.Find(".card.damage").TextContent);

        // Next locks the targets in; the computer then shows its own, in its colour, with its dice next to the Riflemen.
        Button(cut, "Next");
        Assert.DoesNotContain(history.Log, l => l.Action is ResolveDamage);
        Assert.Contains("targets in", cut.Find(".card.damage h2").TextContent);
        Assert.Contains("The computer's targets: Grenadiers → Riflemen at (2,3)", cut.Find(".message").TextContent);
        Assert.Single(cut.FindAll("line.shot.revealed.team-1"));
        Assert.Single(cut.FindAll("line.shot.revealed.team-2"));
        Assert.Equal(2, cut.FindAll("g.dice-tray.placed").Count);
        Assert.Empty(cut.FindAll(".card.damage .gun")); // nothing to re-aim now

        Button(cut, "Next");
        Assert.Empty(cut.FindAll(".card.damage"));
        var damage = history.Log.Single(l => l.Action is ResolveDamage);
        // After the roll, each unit hit that survived shows the damage it took and the defense dice that blocked.
        var standing = history.Game.State.Units.Count(u => u.Hex is not null);
        Assert.Equal(standing, cut.FindAll("g.dice-tray.rolled").Count);
        Assert.All(cut.FindAll("g.dice-tray.rolled title"), t => Assert.StartsWith("Took ", t.TextContent));
        Assert.Contains("Wehrmacht Grenadiers at (3,3)", damage.Text); // the person's shot
        Assert.Contains("US Riflemen at (2,3)", damage.Text);          // the computer's, committed before the roll
    }

    [Fact]
    public void A_heavy_vehicle_aims_its_turret_and_its_fixed_guns_apart()
    {
        // The person plays the Wehrmacht: a Panzer IV (turret AP, fixed AI) facing one Riflemen, another behind it.
        var at = MapLibrary.At(3, 3);
        var front = at.Neighbor(HexDirection.West);
        var behind = at.Neighbor(HexDirection.East);
        var (history, us, ger) = ToDamage((h, us, ger) =>
        {
            h.Do(new PlaceUnit(ger, "Panzer IV", at, HexDirection.West));
            h.Do(new PlaceUnit(us, "Riflemen", front));
            h.Do(new PlaceUnit(us, "Riflemen", behind));
        }, _ => { });
        var session = new BoardSession(history, aiTeams: [us]);
        var cut = Render<BoardView>(p => p.Add(v => v.S, session));
        void TapAt(HexCoord hex)
        {
            var (column, row) = MapLibrary.BoardPosition(hex);
            TapHex(cut, column, row);
        }

        // On the board its fixed die is framed; the list has its turret AP and its fixed AI apart.
        Assert.Single(cut.FindAll("g.unit rect.die-fixed"));
        var guns = cut.FindAll(".card.damage button.gun");
        Assert.Equal(2, guns.Count);
        Assert.Contains("turret", guns[0].TextContent);
        Assert.Contains("fixed · front arc", guns[1].TextContent);
        Assert.Single(guns[1].QuerySelectorAll("img.fixed"));

        // The turret reaches both Riflemen; the fixed AI only the ones in front, and its arc is shaded.
        Tap(cut, () => cut.FindAll(".card.damage button.gun")[0]);
        Assert.Equal(2, cut.FindAll("polygon.aim-target").Count);
        Assert.Empty(cut.FindAll("polygon.aim-arc"));
        Assert.Single(cut.FindAll("g.unit image.die.idle")); // its AI die fades while the AP is aimed
        Tap(cut, () => cut.FindAll(".card.damage button.gun")[1]);
        Assert.Single(cut.FindAll("polygon.aim-target"));
        Assert.NotEmpty(cut.FindAll("polygon.aim-arc"));
        Assert.Contains("fixed: only into the shaded front arc", cut.Find(".message").TextContent);

        // Each damage type at a different unit: the AP at the Riflemen behind, then (aimed next) the AI at the front.
        Tap(cut, () => cut.FindAll(".card.damage button.gun")[0]);
        TapAt(behind);
        Assert.Contains("Tap a highlighted hex for the Panzer IV", cut.Find(".message").TextContent);
        TapAt(front);
        Assert.Equal(2, cut.FindAll("line.shot.planned").Count);
        Button(cut, "Next");
        Button(cut, "Next");
        var resolve = (ResolveDamage)history.Log.Single(l => l.Action is ResolveDamage).Action;
        var split = resolve.Attacks.Where(a => a.Only is not null).ToList();
        Assert.Equal(2, split.Count);
        Assert.Contains(split, a => a.Only == DamageType.ArmorPiercing);
        Assert.Contains(split, a => a.Only == DamageType.AntiInfantry);
        Assert.NotEqual(split[0].Target, split[1].Target);
    }

    [Fact]
    public void Kill_odds_show_as_a_dot_next_to_the_dice_placed_on_a_unit()
    {
        // Riflemen next to hurt Grenadiers (1 health) and healthy ones.
        var (history, _, ger) = ToDamage((h, us, ger) =>
        {
            h.Do(new PlaceUnit(us, "Riflemen", MapLibrary.At(2, 3)));
            var hurt = h.Do(new PlaceUnit(ger, "Grenadiers", MapLibrary.At(3, 3))).Unit!.Value;
            h.Do(new AdjustHealth(hurt, -3));
            h.Do(new PlaceUnit(ger, "Grenadiers", MapLibrary.At(2, 2)));
        }, _ => { });
        var session = new BoardSession(history, aiTeams: [ger]);
        var cut = Render<BoardView>(p => p.Add(v => v.S, session));
        Assert.Contains("Damage Phase, step 2", Step(cut));
        Assert.Empty(cut.FindAll("g.kill-dot")); // no dice placed yet

        // Aimed but not placed: still nothing (only damage assigned counts).
        TapHex(cut, 2, 3);
        Assert.Equal(2, cut.FindAll("polygon.aim-target").Count);
        Assert.Empty(cut.FindAll("g.kill-dot"));

        // Placed: a dot by the Grenadiers' dice, coloured by the chance, which hovering shows and the card agrees with.
        TapHex(cut, 3, 3);
        var dot = Assert.Single(cut.FindAll("g.kill-dot"));
        var kill = session.Kills().Single().Kill;
        Assert.Equal(session.Forecast().Single().KillChance, kill, 9);
        var expected = kill >= 1 - 1e-9 ? "certain" : kill >= 2 / 3.0 ? "probable" : kill >= 1 / 3.0 ? "likely" : "unlikely";
        Assert.Contains(expected, dot.ClassName);
        Assert.Equal(expected == "certain" ? 1 : 0, dot.QuerySelectorAll("path.cross").Length);
        Assert.Equal($"{Math.Round(kill * 100):0}%", dot.QuerySelector(".kill-tip text")!.TextContent);
        Assert.Contains("chance the dice placed on it destroy the Grenadiers", dot.GetAttribute("aria-label"));
        // Inside the tray of the dice placed on it, at its right end.
        static double At(AngleSharp.Dom.IElement e, string name) => double.Parse(e.GetAttribute(name)!, System.Globalization.CultureInfo.InvariantCulture);
        var tray = cut.Find("g.dice-tray.placed rect");
        var spot = dot.QuerySelector("circle.hit-area")!;
        Assert.InRange(At(spot, "cx"), At(tray, "x") + At(tray, "width") / 2, At(tray, "x") + At(tray, "width"));
        Assert.InRange(At(spot, "cy"), At(tray, "y"), At(tray, "y") + At(tray, "height"));

        // The help can be turned off (it is on by default).
        cut.Find("label.odds-toggle input").Change(false);
        Assert.Empty(cut.FindAll("g.kill-dot"));
        cut.Find("label.odds-toggle input").Change(true);
        Assert.Single(cut.FindAll("g.kill-dot"));

        // The computer's shots at the Riflemen (4 health) cannot destroy them: a green dot.
        Button(cut, "Next");
        Assert.NotEmpty(cut.FindAll("line.shot.revealed.team-2"));
        Assert.Equal(2, cut.FindAll("g.kill-dot").Count);
        var safe = Assert.Single(cut.FindAll("g.kill-dot.survives"));
        Assert.Equal("0%", safe.QuerySelector(".kill-tip text")!.TextContent);
        Assert.Contains("Riflemen", safe.GetAttribute("aria-label"));
    }

    [Fact]
    public void A_sure_kill_shows_a_red_cross()
    {
        // Riflemen on Grenadiers with 1 health in the open: no cover, no defense dice, so their AI destroys them whatever
        // is rolled.
        var (history, _, ger) = ToDamage((h, us, ger) =>
        {
            h.Do(new PlaceUnit(us, "Riflemen", MapLibrary.At(2, 3)));
            var hurt = h.Do(new PlaceUnit(ger, "Grenadiers", MapLibrary.At(3, 3))).Unit!.Value;
            h.Do(new AdjustHealth(hurt, -3));
        }, _ => { });
        var session = new BoardSession(history, aiTeams: [ger]);
        var cut = Render<BoardView>(p => p.Add(v => v.S, session));
        TapHex(cut, 2, 3);
        TapHex(cut, 3, 3);

        var kill = session.Kills().Single().Kill;
        var dot = Assert.Single(cut.FindAll("g.kill-dot"));
        Assert.True(kill >= 1 - 1e-9, $"expected a sure kill, got {kill}");
        Assert.Contains("certain", dot.ClassName);
        // Two strokes through the dot's spot (a path of plain numbers: Razor leaves "M@F(…)" unrendered).
        var cross = dot.QuerySelector("path.cross")!.GetAttribute("d")!;
        Assert.Matches(@"^M[\d.]+ [\d.]+ L[\d.]+ [\d.]+ M[\d.]+ [\d.]+ L[\d.]+ [\d.]+$", cross);
        Assert.Equal("100%", dot.QuerySelector(".kill-tip text")!.TextContent);
    }

    [Fact]
    public void He_splash_puts_its_dice_on_every_unit_the_blast_hits()
    {
        // A Major shells Grenadiers three hexes away, spotted by Riflemen next to them. The blast also hits those
        // Riflemen and a Kubelwagen next to the Grenadiers, but not camouflaged Grenadiers nobody is next to.
        var center = MapLibrary.At(5, 3);
        var riflesAt = center.Neighbor(HexDirection.West);
        var majorAt = riflesAt.Neighbor(HexDirection.West).Neighbor(HexDirection.West);
        var kubAt = center.Neighbor(HexDirection.NorthEast);
        var camoAt = center.Neighbor(HexDirection.East);
        UnitId camo = default, kub = default, rifles = default, grens = default;
        var (history, us, ger) = ToDamage((h, us, ger) =>
        {
            h.Do(new PlaceUnit(us, "Major", majorAt));
            rifles = h.Do(new PlaceUnit(us, "Riflemen", riflesAt)).Unit!.Value;
            grens = h.Do(new PlaceUnit(ger, "Grenadiers", center)).Unit!.Value;
            kub = h.Do(new PlaceUnit(ger, "Kubelwagen", kubAt)).Unit!.Value;
            camo = h.Do(new PlaceUnit(ger, "Grenadiers", camoAt)).Unit!.Value;
            h.Do(new BuyUpgrade(camo, 0)); // Camouflage
        }, _ => { });
        var state = history.Game.State;
        var seen = Model.Rules.Visibility.SeenByTeam(state, us);
        Assert.True(state[camo].Stats.Has(UnitTraits.Camouflage));
        Assert.True(seen.Contains(camoAt) && !Model.Rules.Combat.IsSpotted(state, state[camo], us, seen));
        Assert.True(Model.Rules.Combat.IsSpotted(state, state[kub], us, seen));

        var session = new BoardSession(history, aiTeams: [ger]);
        var cut = Render<BoardView>(p => p.Add(v => v.S, session));
        void TapAt(HexCoord hex)
        {
            var (column, row) = MapLibrary.BoardPosition(hex);
            TapHex(cut, column, row);
        }
        TapAt(majorAt);
        Assert.Contains("Major", cut.Find(".message").TextContent);
        TapAt(center);

        // Its HE dice next to everything in the blast it can see: the target, the Kubelwagen, its own Riflemen.
        var trays = cut.FindAll("g.dice-tray.placed");
        Assert.Equal(3, trays.Count);
        Assert.All(trays, t => Assert.StartsWith("Dice placed on it: 2 HE.", t.QuerySelector("title")!.TextContent));
        var hit = session.PlacedDice().Select(d => d.Unit).ToHashSet();
        Assert.Contains(kub, hit);
        Assert.Contains(rifles, hit);
        Assert.DoesNotContain(camo, hit);
        // The blast is outlined: the centre and the six hexes around it.
        Assert.Equal(7, cut.FindAll("polygon.splash-area").Count);
        // A kill-odds dot by each tray, the own Riflemen's included; none on the camouflaged Grenadiers.
        var dots = cut.FindAll("g.kill-dot").ToDictionary(d => d.GetAttribute("aria-label")!.Split(" destroy the ")[1]);
        Assert.Equal(3, dots.Count);
        // Riflemen and Grenadiers (4 health): only two crits destroy them (1 in 36), a yellow dot.
        Assert.Contains("unlikely", dots["Riflemen"].ClassName);
        Assert.Equal("3%", dots["Riflemen"].QuerySelector(".kill-tip text")!.TextContent);
        Assert.Contains("unlikely", dots["Grenadiers"].ClassName);
        Assert.Equal(new[] { rifles, grens, kub }.Select(u => u.Value).Order(), session.Kills().Select(k => k.Unit.Value).Order());
    }

    [Fact]
    public void A_shell_that_could_only_hit_an_unspotted_enemy_is_nothing_to_shoot_at()
    {
        // The Major could drop its HE next to camouflaged Grenadiers, but nobody has spotted them, so the blast would
        // not hit them (DFN-8): the step passes by itself.
        var center = MapLibrary.At(5, 3);
        var (history, _, ger) = ToDamage((h, us, ger) =>
        {
            h.Do(new PlaceUnit(us, "Major", center.Neighbor(HexDirection.West).Neighbor(HexDirection.West).Neighbor(HexDirection.West)));
            var camo = h.Do(new PlaceUnit(ger, "Grenadiers", center)).Unit!.Value;
            h.Do(new BuyUpgrade(camo, 0)); // Camouflage
        }, _ => { });

        var session = new BoardSession(history, aiTeams: [ger]);
        var cut = Render<BoardView>(p => p.Add(v => v.S, session));

        Assert.Contains("None of your units had anything to shoot at", cut.Find(".message").TextContent);
    }

    [Fact]
    public void A_unit_cannot_target_an_enemy_immune_to_its_damage()
    {
        // DMG-7: the Riflemen's AI can't hurt a Panzer IV, so it is no target for them (the Grenadiers are): its hex shows
        // a blocked pointer while they are aimed, and a tap there does nothing (no message either).
        var (history, _, ger) = ToDamage((h, us, ger) =>
        {
            h.Do(new PlaceUnit(us, "Riflemen", MapLibrary.At(2, 3)));
            h.Do(new PlaceUnit(ger, "Panzer IV", MapLibrary.At(3, 3), HexDirection.West));
            h.Do(new PlaceUnit(ger, "Grenadiers", MapLibrary.At(2, 2)));
        }, _ => { });
        var session = new BoardSession(history, aiTeams: [ger]);
        var cut = Render<BoardView>(p => p.Add(v => v.S, session));

        Assert.DoesNotContain("blocked", Hex(cut, 3, 3).ClassName); // nothing aimed yet
        TapHex(cut, 2, 3);
        Assert.Single(cut.FindAll("polygon.aim-target"));
        Assert.Contains("blocked", Hex(cut, 3, 3).ClassName);
        Assert.DoesNotContain("blocked", Hex(cut, 2, 2).ClassName); // the Grenadiers
        Assert.DoesNotContain("blocked", Hex(cut, 2, 3).ClassName); // the Riflemen themselves
        string Messages() => string.Join("|", cut.FindAll(".message").Select(m => m.TextContent));
        var message = Messages();
        TapHex(cut, 3, 3);
        Assert.Equal(message, Messages());
        Assert.Empty(session.PlacedShots());
        Assert.NotNull(session.Aiming); // still aimed
    }

    [Fact]
    public void A_unit_with_nothing_it_can_hit_is_greyed_out_in_the_list()
    {
        // The first Riflemen have only a Panzer IV in reach (immune to their AI: DMG-7); the second have Grenadiers.
        var (history, _, ger) = ToDamage((h, us, ger) =>
        {
            h.Do(new PlaceUnit(us, "Riflemen", MapLibrary.At(2, 3)));
            h.Do(new PlaceUnit(ger, "Panzer IV", MapLibrary.At(3, 3), HexDirection.West));
            h.Do(new PlaceUnit(us, "Riflemen", MapLibrary.At(7, 3)));
            h.Do(new PlaceUnit(ger, "Grenadiers", MapLibrary.At(8, 3)));
        }, _ => { });
        var session = new BoardSession(history, aiTeams: [ger]);
        var cut = Render<BoardView>(p => p.Add(v => v.S, session));

        var rows = cut.FindAll(".card.damage li");
        var stuck = rows.Single(r => r.TextContent.Contains("Riflemen (2,3)"));
        var free = rows.Single(r => r.TextContent.Contains("Riflemen (7,3)"));
        Assert.Contains("idle", stuck.ClassName);
        Assert.True(stuck.QuerySelector("button.gun")!.HasAttribute("disabled"));
        Assert.Contains("nothing in reach", stuck.TextContent);
        Assert.DoesNotContain("idle", free.ClassName ?? "");
        Assert.False(free.QuerySelector("button.gun")!.HasAttribute("disabled"));
    }

    [Fact]
    public void Suggested_targets_fill_in_the_units_without_one_on_top_of_the_persons_picks()
    {
        // Two Riflemen can reach hurt Grenadiers (1 health) and healthy ones. The person sends the first at the hurt ones,
        // a sure kill; Suggest keeps that and sends the second at the healthy ones rather than at a unit already dead.
        var first = MapLibrary.At(2, 3);
        var hurtAt = MapLibrary.At(3, 3);
        var healthyAt = MapLibrary.At(2, 2);
        var secondAt = Enum.GetValues<HexDirection>().Select(hurtAt.Neighbor).First(h => h != first && h.DistanceTo(healthyAt) == 1);
        UnitId rifles1 = default, rifles2 = default, hurt = default, healthy = default;
        var (history, _, ger) = ToDamage((h, us, ger) =>
        {
            rifles1 = h.Do(new PlaceUnit(us, "Riflemen", first)).Unit!.Value;
            rifles2 = h.Do(new PlaceUnit(us, "Riflemen", secondAt)).Unit!.Value;
            hurt = h.Do(new PlaceUnit(ger, "Grenadiers", hurtAt)).Unit!.Value;
            h.Do(new AdjustHealth(hurt, -3));
            healthy = h.Do(new PlaceUnit(ger, "Grenadiers", healthyAt)).Unit!.Value;
        }, _ => { });
        var session = new BoardSession(history, aiTeams: [ger]);
        var cut = Render<BoardView>(p => p.Add(v => v.S, session));

        TapHex(cut, 2, 3);
        TapHex(cut, 3, 3);
        Assert.Equal(1.0, session.Kills().Single(k => k.Unit == hurt).Kill, 9);
        Button(cut, "Suggest targets");

        var shots = session.PlacedShots();
        Assert.Contains(new Model.Rules.Assignment(rifles1, hurt), shots);
        Assert.Contains(new Model.Rules.Assignment(rifles2, healthy), shots);
        Assert.Equal(2, shots.Count);

        // With every unit given a target, Suggest leaves them all.
        Button(cut, "Suggest targets");
        Assert.Equal(shots, session.PlacedShots());
        Assert.Contains("Every unit already has a target", cut.Find(".message").TextContent);
    }

    [Fact]
    public void A_damage_step_with_nothing_to_shoot_at_rolls_by_itself()
    {
        var (history, _, ger) = ToDamage((h, us, ger) =>
        {
            h.Do(new PlaceUnit(us, "Riflemen", MapLibrary.At(0, 1)));
            h.Do(new PlaceUnit(ger, "Grenadiers", MapLibrary.At(12, 1)));
        }, _ => { });

        var session = new BoardSession(history, aiTeams: [ger]);
        var cut = Render<BoardView>(p => p.Add(v => v.S, session));

        Assert.Single(history.Log, l => l.Action is ResolveDamage);
        Assert.Empty(cut.FindAll(".card.damage"));
        Assert.Contains("None of your units had anything to shoot at", cut.Find(".message").TextContent);
    }

    [Fact]
    public void The_person_targets_the_enemy_assaulting_their_unit()
    {
        var setup = GameSetup.Create(Maps.All[0], Factions.Us, Factions.Wehrmacht);
        var history = new GameHistory(setup);
        var us = setup.Team1.Team;
        var ger = setup.Team2.Team;
        history.Do(new StartMatch(us));
        history.Do(new PlaceUnit(us, "Riflemen", MapLibrary.At(2, 3)));
        history.Do(new PlaceUnit(ger, "Grenadiers", MapLibrary.At(3, 3)));
        var grenadiers = history.Game.State.Units.Single(u => u.Team == ger).Id;
        for (var turn = 1; turn <= 4; turn++)
        {
            foreach (var team in new[] { us, ger })
            {
                history.Do(new BeginTurn(team, turn));
                if (team == ger && turn == 1)
                    history.Do(new MoveUnit(grenadiers, MapLibrary.At(2, 3))); // the Grenadiers assault the Riflemen
                history.Do(new EndTurn(team, turn));
            }
        }
        history.Do(new EndRetreats(us));
        history.Do(new EndRetreats(ger));
        Assert.Equal(grenadiers, history.Game.State.AssaulterAt(MapLibrary.At(2, 3))?.Id);

        var session = new BoardSession(history, aiTeams: [ger]);
        var cut = Render<BoardView>(p => p.Add(v => v.S, session));
        Assert.Contains("Damage Phase, step 2", Step(cut));

        // Tapping the Riflemen's hex aims them; tapping it again targets the Grenadiers assaulting them there.
        TapHex(cut, 2, 3);
        TapHex(cut, 2, 3);
        Assert.Contains("→ Grenadiers at (2,3)", cut.Find(".card.damage").TextContent);
        Button(cut, "Next");
        Button(cut, "Next");
        Assert.Contains("Wehrmacht Grenadiers at (2,3)", history.Log.Single(l => l.Action is ResolveDamage).Text);
    }

    /// <summary>A match at the Damage Phase (US the person, Wehrmacht the computer), after <paramref name="maneuver"/> ran in US's turn 1.</summary>
    private static (GameHistory History, TeamId Us, TeamId Ger) ToDamage(Action<GameHistory, TeamId, TeamId> place, Action<GameHistory> maneuver)
    {
        var setup = GameSetup.Create(Maps.All[0], Factions.Us, Factions.Wehrmacht);
        var history = new GameHistory(setup);
        var (us, ger) = (setup.Team1.Team, setup.Team2.Team);
        history.Do(new StartMatch(us));
        place(history, us, ger);
        for (var turn = 1; turn <= 4; turn++)
        {
            foreach (var team in new[] { us, ger })
            {
                history.Do(new BeginTurn(team, turn));
                if (team == us && turn == 1)
                    maneuver(history);
                history.Do(new EndTurn(team, turn));
            }
        }
        history.Do(new EndRetreats(us));
        history.Do(new EndRetreats(ger));
        return (history, us, ger);
    }

    [Fact]
    public void The_person_shoots_an_empty_building_down()
    {
        UnitId rifles = default;
        var (history, _, ger) = ToDamage((h, us, ger) =>
        {
            rifles = h.Do(new PlaceUnit(us, "Riflemen", MapLibrary.At(2, 4))).Unit!.Value;
            h.Do(new AddAttack(rifles, DamageType.Flame));
            h.Do(new AddAttack(rifles, DamageType.Flame));
            h.Do(new PlaceUnit(ger, "Grenadiers", MapLibrary.At(10, 3)));
        }, _ => { });
        var session = new BoardSession(history, aiTeams: [ger]);
        var cut = Render<BoardView>(p => p.Add(v => v.S, session));
        // The barn at (3,4)+(4,5): a pip per point of health on each hex.
        Assert.Equal(2, cut.FindAll("g.building-health")[0].QuerySelectorAll("rect.pip:not(.lost)").Length);

        TapHex(cut, 2, 4);
        TapHex(cut, 3, 4);
        Assert.Contains("→ the building at (3,4)", cut.Find(".card.damage").TextContent);
        Button(cut, "Next");
        Button(cut, "Next");

        Assert.Contains("The building at (3,4) took 2 damage and fell.", history.Log.Single(l => l.Action is ResolveDamage).Text);
        Assert.Equal(Model.Map.StructureKind.DestroyedBuilding, history.Game.State.StructureAt(MapLibrary.At(3, 4)));
    }

    [Fact]
    public void The_persons_unit_retreats_out_of_the_building_the_computer_brings_down()
    {
        UnitId rifles = default;
        var (history, _, ger) = ToDamage((h, us, ger) =>
        {
            rifles = h.Do(new PlaceUnit(us, "Riflemen", MapLibrary.At(3, 4))).Unit!.Value;
            var grens = h.Do(new PlaceUnit(ger, "Grenadiers", MapLibrary.At(2, 4))).Unit!.Value;
            h.Do(new AddAttack(grens, DamageType.Flame));
            h.Do(new AddAttack(grens, DamageType.Flame));
        }, _ => { });
        var session = new BoardSession(history, aiTeams: [ger]);
        var cut = Render<BoardView>(p => p.Add(v => v.S, session));
        Button(cut, "Next");
        Button(cut, "Next");

        // The Grenadiers' Flame brought the barn hex down: the Riflemen must leave it, and the person picks where.
        Assert.Equal(Ai.MatchStep.LeaveBuilding, session.Flow!.Position.Step);
        Assert.Contains("retreats out of it", Step(cut));
        var exits = Model.Rules.Retreat.OutOfBuilding(history.Game.State, history.Game.State[rifles]);
        var (column, row) = MapLibrary.BoardPosition(exits.OrderBy(h => h.R).ThenBy(h => h.Q).First());
        TapHex(cut, column, row);

        var left = history.Game.State[rifles];
        Assert.Equal(MapLibrary.At(column, row), left.Hex);
        Assert.True(left.Has(UnitStatus.Retreating));
        Assert.Contains(history.Log, l => l.Action is LeaveBuilding);
    }

    [Fact]
    public void The_person_shoots_the_wire_of_the_hex_their_unit_assaults()
    {
        UnitId rifles = default;
        var (history, _, ger) = ToDamage((h, us, ger) =>
        {
            rifles = h.Do(new PlaceUnit(us, "Riflemen", MapLibrary.At(2, 3))).Unit!.Value;
            h.Do(new PlaceUnit(ger, "Grenadiers", MapLibrary.At(10, 3)));
            h.Do(new SetBarbedWire(MapLibrary.At(3, 3), true));
        }, h => h.Do(new MoveUnit(rifles, MapLibrary.At(3, 3)))); // an Assault on the wire
        Assert.Equal(rifles, history.Game.State.AssaulterAt(MapLibrary.At(3, 3))?.Id);

        var session = new BoardSession(history, aiTeams: [ger]);
        var cut = Render<BoardView>(p => p.Add(v => v.S, session));
        Assert.Contains("Damage Phase, step 2", Step(cut));

        // Tapping the Riflemen's hex aims them; tapping it again shoots the wire they assault (winning the hex once it is gone).
        TapHex(cut, 3, 3);
        TapHex(cut, 3, 3);
        Assert.Contains("→ defenses at (3,3)", cut.Find(".card.damage").TextContent);
        Button(cut, "Next");
        Button(cut, "Next");
        var damage = (ResolveDamage)history.Log.Single(l => l.Action is ResolveDamage).Action;
        Assert.Contains(damage.Attacks, a => a.Attacker == rifles && a.Hex == MapLibrary.At(3, 3));
    }

    [Fact]
    public void A_failed_assault_marks_the_unit_that_falls_back_and_offers_one_hex()
    {
        UnitId rifles = default;
        var (history, _, ger) = ToDamage((h, us, ger) =>
        {
            rifles = h.Do(new PlaceUnit(us, "Riflemen", MapLibrary.At(2, 3))).Unit!.Value;
            h.Do(new PlaceUnit(ger, "Grenadiers", MapLibrary.At(3, 3)));
        }, h => h.Do(new MoveUnit(rifles, MapLibrary.At(3, 3))));
        history.Do(new ResolveDamage([])); // no shots: the Grenadiers stand, the assault fails

        var session = new BoardSession(history, aiTeams: [ger]);
        var cut = Render<BoardView>(p => p.Add(v => v.S, session));

        // The Riflemen, not the Grenadiers they share the hex with, are marked, with an arrow to each hex one step back.
        var marked = cut.Find("g.unit.must-retreat");
        Assert.Equal(UsForces.Riflemen.ShortName, marked.QuerySelector("text.code")!.TextContent);
        Assert.Contains("Retreats", cut.Find(".retreat-callout").TextContent);
        var options = Model.Rules.Retreat.AfterFailedAssault(history.Game.State, history.Game.State[rifles]);
        Assert.All(options, h => Assert.Equal(1, h.DistanceTo(MapLibrary.At(3, 3))));
        Assert.Equal(options.Count, cut.FindAll("polygon.unload-target").Count);
        Assert.Equal(options.Count, cut.FindAll("line.fall-back").Count);
        Assert.Contains("Riflemen's assault on (3,3) failed", cut.Find("header.hud").TextContent);

        TapHex(cut, 2, 3);
        Assert.Contains("assault failed: retreated to (2,3)", history.Log[^1].Text);
        Assert.Empty(cut.FindAll("g.unit.must-retreat"));
    }

    [Fact]
    public void A_unit_may_shoot_the_defenses_on_its_own_hex()
    {
        var setup = GameSetup.Create(Maps.All[0], Factions.Us, Factions.Wehrmacht);
        var history = new GameHistory(setup);
        var us = setup.Team1.Team;
        var ger = setup.Team2.Team;
        history.Do(new StartMatch(us));
        history.Do(new PlaceUnit(us, "Riflemen", MapLibrary.At(2, 3)));
        history.Do(new PlaceUnit(ger, "Grenadiers", MapLibrary.At(3, 3)));
        history.Do(new SetSandbags(MapLibrary.At(2, 3), Model.Hexes.HexDirection.East));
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

        // DEF-5 (owner): any unit may target the defenses on a hex, its own included. Tapping the Riflemen aims them;
        // their own hex, with its sandbags, is then a target like any other.
        var session = new BoardSession(history, aiTeams: [ger]);
        var cut = Render<BoardView>(p => p.Add(v => v.S, session));
        TapHex(cut, 2, 3);
        Assert.Contains(MapLibrary.At(2, 3), session.AimTargets);
        Assert.DoesNotContain("blocked", Hex(cut, 2, 3).ClassName);
        TapHex(cut, 2, 3);
        Assert.Contains("→ defenses at (2,3)", cut.Find(".card.damage").TextContent);

        // Changed their mind: the Grenadiers instead.
        Tap(cut, () => cut.Find(".card.damage button.gun"));
        TapHex(cut, 3, 3);
        Assert.Contains("→ Grenadiers at (3,3)", cut.Find(".card.damage").TextContent);
    }

    [Fact]
    public void The_person_picks_where_each_wrench_goes_and_next_ends_the_round()
    {
        UnitId rifles = default, tank1 = default, tank2 = default;
        var (history, us, ger) = ToDamage((h, us, ger) =>
        {
            var state = h.Game.State;
            var at = MapLibrary.At(6, 4);
            var near = state.Map.Neighbors(at)
                .Where(n => Model.Rules.Sandbox.PlacementProblem(state, n, UnitType.HeavyVehicle) is null && state.Map[n].SpawnArea is null
                    && at.DirectionTo(n) is { } d && !state.Map.IsImpassable(at, d))
                .Take(2).ToList();
            rifles = h.Do(new PlaceUnit(us, "Riflemen", at)).Unit!.Value; // 1 Wrench, between two damaged tanks
            tank1 = h.Do(new PlaceUnit(us, UsForces.Sherman.Name, near[0], Model.Hexes.HexDirection.East)).Unit!.Value;
            tank2 = h.Do(new PlaceUnit(us, UsForces.Sherman.Name, near[1], Model.Hexes.HexDirection.East)).Unit!.Value;
            h.Do(new AdjustHealth(tank1, -2));
            h.Do(new AdjustHealth(tank2, -1));
            h.Do(new PlaceUnit(ger, "Grenadiers", MapLibrary.At(10, 3)));
        }, _ => { });
        history.Do(new ResolveDamage([]));
        var flow = new Ai.MatchFlow(history, new Dictionary<TeamId, Ai.IGameAi> { [ger] = new Ai.HeuristicAi(Ai.AiWeights.Default, 1) }, diceSeed: 1);
        for (var i = 0; i < 200 && flow.Position.Step != Ai.MatchStep.Repairs; i++)
        {
            if (flow.Position is { Step: Ai.MatchStep.Purchases } p && p.Team == us)
                flow.ClosePurchases(us);
            else
                Assert.True(flow.Advance(), $"stuck at {flow.Position}");
        }

        var session = new BoardSession(history, aiTeams: [ger]);
        var cut = Render<BoardView>(p => p.Add(v => v.S, session));
        Assert.Contains("Repairs:", Step(cut));
        var pick = cut.Find(".card.repairs select");
        Assert.Equal(3, pick.QuerySelectorAll("option").Length); // not used, or one of the two tanks
        Assert.Single(cut.FindAll(".repair-callout")); // filled in with a suggestion

        // Not the suggestion, whichever it was: the less damaged tank.
        cut.InvokeAsync(() => cut.Find(".card.repairs select").Change(tank2.Value.ToString(System.Globalization.CultureInfo.InvariantCulture))).GetAwaiter().GetResult();
        Assert.Contains("+1", cut.Find(".repair-callout").TextContent);
        var before = history.Game.State[tank2].Health;
        Button(cut, "Next");

        var finish = history.Log.Select(l => l.Action).OfType<FinishRound>().Single();
        Assert.Equal([new Model.Rules.RepairOrder(rifles, tank2)], finish.Repairs!.Where(r => r.Mechanic == rifles));
        Assert.Equal(before + 1, history.GameAt(history.Log.ToList().FindIndex(l => l.Action is FinishRound) + 1).State[tank2].Health);
        Assert.True(history.Game.Round >= 2);
        _ = tank1;
    }

    [Fact]
    public void Undo_takes_back_a_purchase_with_the_computers_pick_after_it()
    {
        UnitId rifles = default;
        var (history, us, ger) = ToDamage((h, us, ger) =>
        {
            rifles = h.Do(new PlaceUnit(us, "Riflemen", MapLibrary.At(0, 1))).Unit!.Value;
            h.Do(new PlaceUnit(ger, "Grenadiers", MapLibrary.At(12, 1)));
        }, _ => { });
        history.Do(new ResolveDamage([]));
        var flow = new Ai.MatchFlow(history, new Dictionary<TeamId, Ai.IGameAi> { [ger] = new Ai.HeuristicAi(Ai.AiWeights.Default, 1) }, diceSeed: 1);
        for (var i = 0; i < 200 && !(flow.Position.Step == Ai.MatchStep.Purchases && flow.Position.Team == us); i++)
            Assert.True(flow.Advance(), $"stuck at {flow.Position}");

        history.Do(new AdjustStockpile(us, Model.Map.ResourceType.Munitions, 10));
        var buy = new BuyUpgrade(rifles, 1, 1);
        history.Do(buy);
        var bought = history.Log.Count;
        for (var i = 0; i < 50 && flow.Position.Step == Ai.MatchStep.Purchases && flow.Position.Team == ger; i++)
            Assert.True(flow.Advance());
        Assert.True(history.Log.Count > bought, "The computer made no pick.");

        // The computer picked at once; Undo still takes back the purchase, and its pick with it.
        Assert.Equal(buy, flow.Undoable?.Action);
        flow.Undo();
        Assert.Equal(bought - 1, history.Log.Count);
        Assert.Equal(Ai.MatchStep.Purchases, flow.Position.Step);
        Assert.Equal(us, flow.Position.Team);
    }

    [Fact]
    public void Watching_the_computer_only_sandbox_tools_change_the_board()
    {
        var cut = Render<Home>();
        cut.FindAll(".teams > div")[0].QuerySelector("button.seg.computer")!.Click();
        cut.Find("button.start").Click();
        Assert.DoesNotContain(cut.FindAll("button"), b => b.TextContent.Trim() is "Watch" or "Fast" or "Pause");
        var session = cut.FindComponent<BoardView>().Instance.S;
        var deadline = DateTime.UtcNow + Patience;
        // Each Next, in the header's button row, plays one of the computer's moves; in between it waits.
        while (session.State.Units.Count == 0)
        {
            Assert.True(DateTime.UtcNow < deadline, "The computer placed no unit.");
            cut.WaitForAssertion(() => Assert.False(cut.Find(".hud .hud-actions button.next-step").HasAttribute("disabled")), Patience);
            Button(cut, "Next ▶");
        }
        cut.WaitForAssertion(() => Assert.False(cut.Find(".hud .hud-actions button.next-step").HasAttribute("disabled")), Patience);
        var logged = session.Log.Count;
        Thread.Sleep(300);
        Assert.Equal(logged, session.Log.Count);

        var unit = session.State.Units.First(u => u.Hex is not null);
        var (column, row) = MapLibrary.BoardPosition(unit.Hex!.Value);
        TapHex(cut, column, row);
        var to = MapLibrary.BoardPosition(session.Range!.Destinations.First(d => d.Value > 0).Key);
        TapHex(cut, to.Column, to.Row);

        Assert.Contains("The computer plays both sides", cut.Find(".message").TextContent);
        Assert.Equal(unit.Hex, session.State[unit.Id].Hex);
    }

    [Fact]
    public void A_saved_game_against_the_computer_loads_with_the_computer()
    {
        var cut = StartAgainstComputer();
        cut.WaitForAssertion(() => Assert.Contains("Place your free starting infantry", Step(cut)), Patience);
        var json = cut.FindComponent<BoardView>().Instance.S.Record().ToJson();
        Assert.Contains("\"aiTeams\"", json);

        var loaded = Render<Home>();
        loaded.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText(json, "vs-computer.json"));

        Assert.Contains("Wehrmacht (computer)", loaded.Find(".commanders").TextContent);
        loaded.WaitForAssertion(() => Assert.Contains("Place your free starting infantry", Step(loaded)), Patience);
    }
}
