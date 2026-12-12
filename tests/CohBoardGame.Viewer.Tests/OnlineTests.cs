using Bunit;
using CohBoardGame.Ai;
using CohBoardGame.Model;
using CohBoardGame.Model.Content;
using CohBoardGame.Model.Log;
using CohBoardGame.Model.Map;
using CohBoardGame.Model.Rules;
using CohBoardGame.Model.State;
using CohBoardGame.Server;
using CohBoardGame.Viewer.Board;
using CohBoardGame.Viewer.Online;
using CohBoardGame.Viewer.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace CohBoardGame.Viewer.Tests;

/// <summary>
/// Games over the internet: two browsers (two bUnit contexts, each with its own player id) play through an in-process
/// relay. The board waits for the other player's moves, and both logs end up the same.
/// </summary>
public sealed class OnlineTests : BunitContext
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);
    private readonly string _storage = Path.Combine(Path.GetTempPath(), "coh-online-tests", Guid.NewGuid().ToString("N"));
    private readonly WebApplicationFactory<GameStore> _relay;
    private readonly List<BunitContext> _browsers = [];
    private readonly Guid _host = Guid.NewGuid();

    public OnlineTests()
    {
        _relay = new WebApplicationFactory<GameStore>().WithWebHostBuilder(b => b.UseSetting("Relay:StoragePath", _storage));
        Player(this, _host);
    }

    protected override void Dispose(bool disposing)
    {
        foreach (var browser in _browsers)
            browser.Dispose();
        base.Dispose(disposing);
        _relay.Dispose();
        if (Directory.Exists(_storage))
            Directory.Delete(_storage, recursive: true);
    }

    private RelaySettings Relay => new() { Url = "http://localhost/", Http = () => _relay.CreateClient() };

    private void Player(BunitContext browser, Guid id)
    {
        browser.JSInterop.Mode = JSRuntimeMode.Loose;
        browser.JSInterop.Setup<string?>("cohOnline.player", _ => true).SetResult(id.ToString());
        browser.Services.AddSingleton(Relay);
    }

    /// <summary>Another browser, opening the game's link.</summary>
    private IRenderedComponent<Home> Open(Guid player, string game)
    {
        var browser = new BunitContext();
        _browsers.Add(browser);
        Player(browser, player);
        browser.Services.GetRequiredService<NavigationManager>().NavigateTo($"?join={game}");
        return browser.Render<Home>();
    }

    private static BoardSession Board(IRenderedComponent<Home> cut) => cut.FindComponent<BoardView>().Instance.S;

    /// <summary>Does something on a browser's board, as its page would, and draws the page (which sends what changed).</summary>
    private static void Act(IRenderedComponent<Home> cut, Action<BoardSession> action)
    {
        cut.InvokeAsync(() => action(Board(cut))).GetAwaiter().GetResult();
        cut.Render();
    }

    /// <summary>Waits until both boards have everything: nothing left to send, the same entries.</summary>
    private static void InStep(IRenderedComponent<Home> a, IRenderedComponent<Home> b)
    {
        var until = DateTime.UtcNow + Patience;
        while (Behind(a, b) is { } why)
        {
            if (DateTime.UtcNow > until)
                Assert.Fail(why);
            Thread.Sleep(20);
        }
    }

    /// <summary>Why the two boards are not in step yet (null: they are), read where each page changes its board.</summary>
    private static string? Behind(IRenderedComponent<Home> a, IRenderedComponent<Home> b)
    {
        string Check(IRenderedComponent<Home> cut) => cut.InvokeAsync(() =>
        {
            var board = Board(cut);
            var connection = cut.FindComponent<BoardView>().Instance.Connection!;
            return board.OnlineProblem ?? connection.Problem
                ?? (board.HasOutgoing ? "it has moves to send" : null)
                ?? $"{board.SyncedEntries}/{board.Log.Count}";
        }).GetAwaiter().GetResult();
        var (x, y) = (Check(a), Check(b));
        return x == y && x.Contains('/') ? null : $"Not in step: {x} against {y}.";
    }

    /// <summary>The host invites a player for team 2 (no Operations Deck), and that player opens the link.</summary>
    private (IRenderedComponent<Home> Host, IRenderedComponent<Home> Guest, string Game) StartGame()
    {
        var host = Render<Home>();
        host.FindAll(".teams > div")[1].QuerySelector("button.seg.invite")!.Click();
        Assert.Contains("invited player", host.FindAll(".teams > div")[1].QuerySelector("h2")!.TextContent);
        Assert.Contains("you", host.FindAll(".teams > div")[0].QuerySelector("h2")!.TextContent);
        Assert.Contains("on", host.FindAll(".teams > div")[0].QuerySelector("button.seg.human")!.ClassName);
        host.FindAll(".settings label.check").First(l => l.TextContent.Contains("Operations Deck")).QuerySelector("input")!.Change(false);
        Assert.Equal("Play online", host.Find("button.start").TextContent);
        host.Find("button.start").Click();
        host.WaitForAssertion(() => Assert.NotEmpty(host.FindComponents<BoardView>()), Patience);

        var connection = host.FindComponent<BoardView>().Instance.Connection!;
        var link = host.Find(".invite-link input").GetAttribute("value")!;
        Assert.Equal($"http://localhost/?join={connection.GameId}", link);
        Assert.Contains("waiting for your opponent to join", host.Find(".online-card").TextContent);
        Assert.Equal(Board(host).Setup.Team1.Team, Board(host).Online!.Team);

        var guest = Open(Guid.NewGuid(), connection.GameId);
        guest.WaitForAssertion(() => Assert.NotEmpty(guest.FindComponents<BoardView>()), Patience);
        Assert.Equal(Board(guest).Setup.Team2.Team, Board(guest).Online!.Team);
        Assert.Contains("You joined the game: you play Wehrmacht against US", guest.Markup);
        host.WaitForAssertion(() => Assert.Contains("Wehrmacht is connected", host.Find(".online-card").TextContent), Patience);
        Assert.Empty(host.FindAll(".invite-link"));
        return (host, guest, connection.GameId);
    }

    [Fact]
    public void Two_browsers_play_a_round_in_turn_and_their_logs_are_the_same()
    {
        var (host, guest, game) = StartGame();
        InStep(host, guest);
        var browsers = new[] { host, guest };
        Assert.Equal(Board(host).Log.Select(l => l.Text), Board(guest).Log.Select(l => l.Text));
        Assert.Contains(Board(host).Log, l => l.Action is DrawCommanderHand);

        var undone = false;
        var refused = false;
        for (var step = 0; step < 100 && Board(host).Game.Round < 2; step++)
        {
            InStep(host, guest);
            var position = Board(host).Position!.Value;
            Assert.Equal(position, Board(guest).Position);
            if (position.Step is MatchStep.Damage or MatchStep.Repairs)
            {
                // Both lock in their choices (no unit has anything to shoot at here: they lock in nothing by themselves).
                foreach (var browser in browsers.Where(b => !Board(b).WaitingForOpponent))
                    Act(browser, s => { if (s.RepairStep) s.FinishRepairs(); else s.Fire(); });
                continue;
            }
            var writer = Board(host).Writer!.Value;
            Assert.Equal(writer, Board(guest).Writer);
            var (mover, other) = Board(host).Online!.Team == writer ? (host, guest) : (guest, host);

            // The other browser waits: its moves are refused, and its header says whose move it is.
            if (!refused)
            {
                var waiting = Board(other);
                var count = waiting.Log.Count;
                Act(other, s => s.ChooseCommander(s.Online!.Team, s.HandOf(s.Online!.Team)!.Cards[0]));
                Assert.Contains("move: wait for it", waiting.Message);
                Assert.Equal(count, waiting.Log.Count);
                Assert.Contains("(opponent)", other.Find(".hud .whose").TextContent);
                refused = true;
            }

            switch (position.Step)
            {
                case MatchStep.Setup:
                    Act(mover, s => s.Click(s.SpawnTargets.First()));
                    break;
                case MatchStep.Maneuver when !undone:
                {
                    // A move reaches the other board; Undo takes it back there too.
                    var before = Board(mover).Log.Count;
                    Act(mover, s =>
                    {
                        var unit = s.State.Units.First(u => u.Team == writer && u.Hex is not null && Movement.RangeOf(s.State, u).Destinations.Count > 0);
                        s.Select(unit.Id);
                        s.Click(s.Range!.Destinations.First(d => d.Value > 0).Key);
                    });
                    Assert.Equal(before + 1, Board(mover).Log.Count);
                    InStep(host, guest);
                    Assert.Equal(before + 1, Board(other).Log.Count);
                    Assert.IsType<MoveUnit>(Board(other).Log[^1].Action);
                    Assert.Null(Board(other).Undoable);
                    Assert.NotNull(Board(mover).Undoable);
                    Act(mover, s => s.Undo());
                    InStep(host, guest);
                    Assert.Equal(before, Board(other).Log.Count);
                    undone = true;
                    break;
                }
                case MatchStep.Maneuver or MatchStep.FinalRetreats or MatchStep.Smoke or MatchStep.Purchases:
                    Act(mover, s => s.EndHumanStep());
                    break;
                default:
                    Assert.Fail($"Unexpected step {position}.");
                    break;
            }
        }

        InStep(host, guest);
        Assert.True(undone);
        Assert.Equal(2, Board(host).Game.Round);
        Assert.Equal(Board(host).Log.Select(l => l.Text), Board(guest).Log.Select(l => l.Text));
        Assert.Single(Board(host).Log, l => l.Action is ResolveDamage);
        Assert.Single(Board(host).Log, l => l.Action is FinishRound);

        // A reload (or the link opened again) brings the host back to the same game; a third player is turned away.
        var back = Open(_host, game);
        back.WaitForAssertion(() => Assert.NotEmpty(back.FindComponents<BoardView>()), Patience);
        Assert.Equal(Board(host).Log.Select(l => l.Text), Board(back).Log.Select(l => l.Text));
        Assert.Equal(Board(host).Online, Board(back).Online);
        Assert.Contains("Back in the game", back.Markup);

        var third = Open(Guid.NewGuid(), game);
        third.WaitForAssertion(() => Assert.Contains("already has two players", third.Find(".message").TextContent), Patience);
        Assert.Empty(third.FindComponents<BoardView>());
    }

    [Fact]
    public void The_damage_phase_waits_for_both_teams_targets_and_the_dice_are_rolled_once()
    {
        var (host, guest, _) = StartGame();
        InStep(host, guest);

        Act(host, s => s.SandboxTools = true);
        var us = Board(host).Setup.Team1.Team;
        var ger = Board(host).Setup.Team2.Team;
        PlayToDamage(host, guest, us, ger);
        Assert.Equal(MatchStep.Damage, Board(host).Position!.Value.Step);
        Assert.Equal(MatchStep.Damage, Board(guest).Position!.Value.Step);
        Assert.Null(Board(host).Writer);

        // Both teams' targets are locked in without the other seeing them; the browser whose came last rolls.
        Act(host, s => s.SuggestTargets());
        Assert.NotEmpty(Board(host).Plan);
        Act(host, s => s.Fire());
        Assert.True(Board(host).WaitingForOpponent);
        host.WaitForAssertion(() => Assert.Contains("Waiting for Wehrmacht", host.Find(".hud").TextContent), Patience);
        InStep(host, guest);
        Assert.False(Board(guest).WaitingForOpponent);
        Assert.Empty(Board(guest).Plan); // the host's targets are not on the guest's board
        Assert.Equal(MatchStep.Damage, Board(guest).Position!.Value.Step);

        Act(guest, s => s.SuggestTargets());
        Act(guest, s => s.Fire());
        InStep(host, guest);
        Assert.NotEqual(MatchStep.Damage, Board(host).Position!.Value.Step);
        Assert.Equal(Board(host).Log.Select(l => l.Text), Board(guest).Log.Select(l => l.Text));
        var log = Board(host).Log.ToList();
        var roll = Assert.Single(log, l => l.Action is ResolveDamage);
        var before = Board(host).History.GameAt(log.IndexOf(roll));
        Assert.Equal([us, ger], ((ResolveDamage)roll.Action).Attacks.Select(a => before.State[a.Attacker].Team).Distinct().OrderBy(t => t.Value));
    }

    /// <summary>
    /// Plays to the Damage Phase, the host placing a grenadier next to its own starting units by hand (Sandbox tools, on
    /// its own move) so both teams have a target.
    /// </summary>
    private static void PlayToDamage(IRenderedComponent<Home> host, IRenderedComponent<Home> guest, TeamId us, TeamId ger)
    {
        var placed = false;
        for (var step = 0; step < 60 && Board(host).Position is { Step: not MatchStep.Damage }; step++)
        {
            InStep(host, guest);
            var position = Board(host).Position!.Value;
            if (position.Step == MatchStep.Damage)
                break;
            var writer = Board(host).Writer!.Value;
            var mover = Board(host).Online!.Team == writer ? host : guest;
            switch (position.Step)
            {
                case MatchStep.Setup:
                    Act(mover, s => s.Click(s.SpawnTargets.First()));
                    break;
                case MatchStep.Maneuver when writer == us && !placed:
                    Act(host, s =>
                    {
                        // A grenadier next to one of the US starting units: then both teams have something to shoot at.
                        s.Tool = Tool.Add;
                        s.BuyMode = false;
                        s.AddTeam = ger;
                        s.PlaceProfile = Wehrmacht.Grenadiers;
                        var count = s.Log.Count;
                        foreach (var hex in s.State.Units.Where(u => u.Team == us && u.Hex is not null).SelectMany(u => u.Hex!.Value.Neighbors()).Distinct())
                        {
                            if (s.State.Map.Contains(hex) && s.UnitsAt(hex).Count == 0)
                                s.Click(hex);
                            if (s.Log.Count > count)
                                break;
                        }
                        Assert.IsType<PlaceUnit>(s.Log[^1].Action);
                        s.Tool = Tool.Select;
                    });
                    placed = true;
                    break;
                default:
                    Act(mover, s => s.EndHumanStep());
                    break;
            }
        }
        InStep(host, guest);
    }

    [Fact]
    public void A_game_on_this_device_that_ends_goes_to_the_game_server_and_a_server_out_of_reach_changes_nothing()
    {
        var setup = GameSetup.Create(Maps.All[0], Factions.Us, Factions.Wehrmacht);
        var history = new GameHistory(setup);
        history.Do(new StartMatch(setup.Team1.Team));
        var session = new BoardSession(history, table: true);
        var cut = Render<BoardView>(p => p.Add(v => v.S, session).Add(v => v.Relay, Relay));
        history.Do(new AdjustStockpile(setup.Team1.Team, ResourceType.Victory, Game.DefaultVictoryTarget));
        history.Do(new CheckVictory());
        session.Refresh();
        cut.Render();

        var replays = Path.Combine(_storage, "replays");
        var until = DateTime.UtcNow + Patience;
        while (!Directory.Exists(replays) || Directory.GetFiles(replays, "*.json", SearchOption.AllDirectories).Length == 0)
        {
            Assert.True(DateTime.UtcNow < until, "The finished game did not reach the game server.");
            Thread.Sleep(20);
        }
        var file = Assert.Single(Directory.GetFiles(replays, "*.json", SearchOption.AllDirectories));
        Assert.Contains("coh-board-game-log", File.ReadAllText(file));
        Assert.Contains(GameVersion.Current, File.ReadAllText(file));
        cut.Render();
        Thread.Sleep(200);
        Assert.Single(Directory.GetFiles(replays, "*.json", SearchOption.AllDirectories)); // sent once

        // Nowhere to send it: nothing is said, and the board goes on.
        var lost = new GameHistory(setup);
        lost.Do(new StartMatch(setup.Team1.Team));
        var other = new BoardSession(lost, table: true);
        var offline = new RelaySettings { Url = "http://127.0.0.1:9/", Http = () => new HttpClient { BaseAddress = new Uri("http://127.0.0.1:9/") } };
        var quiet = Render<BoardView>(p => p.Add(v => v.S, other).Add(v => v.Relay, offline));
        lost.Do(new AdjustStockpile(setup.Team1.Team, ResourceType.Victory, Game.DefaultVictoryTarget));
        lost.Do(new CheckVictory());
        other.Refresh();
        quiet.Render();
        Assert.True(other.Game.IsOver);
        Assert.DoesNotContain("game server", quiet.Markup);
    }
}
