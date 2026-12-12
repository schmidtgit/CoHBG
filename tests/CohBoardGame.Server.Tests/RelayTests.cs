using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using CohBoardGame.Server;
using Microsoft.AspNetCore.Mvc.Testing;

namespace CohBoardGame.Server.Tests;

/// <summary>The relay: seats, the sequence numbers and the lock, versions, waiting for news, and games kept on disk.</summary>
public sealed class RelayTests : IDisposable
{
    private readonly string _storage = Path.Combine(Path.GetTempPath(), "coh-relay-tests", Guid.NewGuid().ToString("N"));
    private readonly WebApplicationFactory<GameStore> _relay;

    public RelayTests() => _relay = Start();

    private WebApplicationFactory<GameStore> Start() =>
        new WebApplicationFactory<GameStore>().WithWebHostBuilder(b => b.UseSetting("Relay:StoragePath", _storage));

    public void Dispose()
    {
        _relay.Dispose();
        if (Directory.Exists(_storage))
            Directory.Delete(_storage, recursive: true);
    }

    private static HttpClient As(WebApplicationFactory<GameStore> relay, Guid player)
    {
        var client = relay.CreateClient();
        client.DefaultRequestHeaders.Add("X-Player", player.ToString());
        return client;
    }

    private static async Task<JsonNode> Json(HttpResponseMessage response) => JsonNode.Parse(await response.Content.ReadAsStringAsync())!;

    private static async Task<string> Create(HttpClient host, string version = "1.abc")
    {
        var response = await host.PostAsJsonAsync("games", new { version, header = new { map = "across-the-don", host = 1 } });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var game = await Json(response);
        Assert.Equal(1, (int)game["you"]!);
        return (string)game["id"]!;
    }

    private static Task<HttpResponseMessage> Append(HttpClient player, string id, int seq, int next, object data, string version = "1.abc") =>
        player.PostAsJsonAsync($"games/{id}/entries", new { seq, @lock = next, version, data });

    [Fact]
    public async Task The_creator_has_seat_1_the_link_gives_seat_2_and_a_third_player_is_turned_away()
    {
        var (hostId, guestId) = (Guid.NewGuid(), Guid.NewGuid());
        var host = As(_relay, hostId);
        var id = await Create(host);
        Assert.Matches("^[A-Za-z0-9_-]{16}$", id);

        var guest = As(_relay, guestId);
        var joined = await Json(await guest.PostAsJsonAsync($"games/{id}/join", new { version = "1.abc" }));
        Assert.Equal(2, (int)joined["you"]!);
        Assert.Equal("across-the-don", (string)joined["header"]!["map"]!);
        Assert.Equal([true, true], joined["seated"]!.AsArray().Select(s => (bool)s!));

        // Joining again (a reload, the link clicked twice) finds the same seat.
        Assert.Equal(1, (int)(await Json(await host.PostAsJsonAsync($"games/{id}/join", new { version = "1.abc" })))["you"]!);
        Assert.Equal(2, (int)(await Json(await guest.PostAsJsonAsync($"games/{id}/join", new { version = "1.abc" })))["you"]!);

        var third = await As(_relay, Guid.NewGuid()).PostAsJsonAsync($"games/{id}/join", new { version = "1.abc" });
        Assert.Equal(HttpStatusCode.Conflict, third.StatusCode);
        Assert.Equal("full", (string)(await Json(third))["error"]!);

        Assert.Equal(HttpStatusCode.NotFound, (await guest.PostAsJsonAsync("games/AAAAAAAAAAAAAAAA/join", new { version = "1.abc" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await guest.GetAsync("games/..%2F..%2Fetc")).StatusCode);
        var anonymous = await _relay.CreateClient().PostAsJsonAsync("games", new { version = "1", header = new { } });
        Assert.Equal(HttpStatusCode.BadRequest, anonymous.StatusCode);
    }

    [Fact]
    public async Task Only_the_next_entry_is_taken_and_only_from_the_player_the_lock_names()
    {
        var host = As(_relay, Guid.NewGuid());
        var guest = As(_relay, Guid.NewGuid());
        var id = await Create(host);
        await guest.PostAsJsonAsync($"games/{id}/join", new { version = "1.abc" });

        Assert.Equal(HttpStatusCode.OK, (await Append(host, id, 0, 2, new { from = 0, actions = new[] { "a" } })).StatusCode);
        // Sent again (the reply got lost): taken as it is.
        Assert.Equal(HttpStatusCode.OK, (await Append(host, id, 0, 2, new { from = 0, actions = new[] { "a" } })).StatusCode);

        var stale = await Append(guest, id, 0, 1, new { from = 0, actions = new[] { "b" } });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        var problem = await Json(stale);
        Assert.Equal("conflict", (string)problem["error"]!);
        Assert.Equal(1, (int)problem["count"]!);

        var locked = await Append(host, id, 1, 2, new { from = 1, actions = new[] { "c" } });
        Assert.Equal(HttpStatusCode.Conflict, locked.StatusCode);
        Assert.Equal("locked", (string)(await Json(locked))["error"]!);

        Assert.Equal(HttpStatusCode.OK, (await Append(guest, id, 1, 0, new { from = 1, actions = new[] { "b" } })).StatusCode);
        // Lock 0: either player may write; the sequence number decides who was first.
        Assert.Equal(HttpStatusCode.OK, (await Append(host, id, 2, 0, new { commit = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Append(guest, id, 2, 0, new { commit = "y" })).StatusCode);

        var outsider = await Append(As(_relay, Guid.NewGuid()), id, 3, 0, new { });
        Assert.Equal(HttpStatusCode.Forbidden, outsider.StatusCode);

        var game = await Json(await guest.GetAsync($"games/{id}?after=1"));
        Assert.Equal(3, (int)game["count"]!);
        Assert.Equal([1, 2], game["entries"]!.AsArray().Select(e => (int)e!["seq"]!));
        Assert.Equal([2, 1], game["entries"]!.AsArray().Select(e => (int)e!["seat"]!));
        Assert.Equal("x", (string)game["entries"]![1]!["data"]!["commit"]!);
    }

    [Fact]
    public async Task Joining_with_another_version_makes_it_the_games_and_the_other_version_is_refused()
    {
        var host = As(_relay, Guid.NewGuid());
        var guest = As(_relay, Guid.NewGuid());
        var id = await Create(host, "1.old");
        await guest.PostAsJsonAsync($"games/{id}/join", new { version = "1.new" });

        var refused = await Append(host, id, 0, 0, new { }, "1.old");
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        var problem = await Json(refused);
        Assert.Equal("version", (string)problem["error"]!);
        Assert.Equal("1.new", (string)problem["version"]!);
        Assert.Equal(HttpStatusCode.OK, (await Append(guest, id, 0, 0, new { }, "1.new")).StatusCode);
    }

    [Fact]
    public async Task A_poll_waits_until_the_other_player_writes()
    {
        var host = As(_relay, Guid.NewGuid());
        var guest = As(_relay, Guid.NewGuid());
        var id = await Create(host);
        var joined = await Json(await guest.PostAsJsonAsync($"games/{id}/join", new { version = "1.abc" }));

        var waiting = host.GetAsync($"games/{id}?after=0&wait=20&stamp={(int)joined["stamp"]!}");
        await Task.Delay(200);
        Assert.False(waiting.IsCompleted);
        await Append(guest, id, 0, 1, new { from = 0, actions = Array.Empty<string>() });
        var game = await Json(await waiting.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Single(game["entries"]!.AsArray());

        // With nothing new, it gives up after the wait (here 1 second) and says so with no entries.
        var quiet = await Json(await host.GetAsync($"games/{id}?after=1&wait=1&stamp={(int)game["stamp"]!}"));
        Assert.Empty(quiet["entries"]!.AsArray());
    }

    [Fact]
    public async Task Games_are_kept_on_disk_and_read_back_by_a_new_relay()
    {
        var (hostId, guestId) = (Guid.NewGuid(), Guid.NewGuid());
        var id = await Create(As(_relay, hostId));
        await As(_relay, guestId).PostAsJsonAsync($"games/{id}/join", new { version = "1.abc" });
        await Append(As(_relay, hostId), id, 0, 2, new { from = 0, actions = new[] { "a" } });

        using var restarted = Start();
        var game = await Json(await As(restarted, guestId).GetAsync($"games/{id}"));
        Assert.Equal(2, (int)game["you"]!);
        Assert.Equal(2, (int)game["lock"]!);
        Assert.Equal("a", (string)game["entries"]![0]!["data"]!["actions"]![0]!);
        Assert.Equal(HttpStatusCode.OK, (await Append(As(restarted, guestId), id, 1, 1, new { from = 1, actions = Array.Empty<string>() })).StatusCode);
    }

    [Fact]
    public async Task A_replay_is_kept_and_a_viewer_on_another_domain_may_ask()
    {
        var client = _relay.CreateClient();
        var saved = await client.PostAsJsonAsync("replays", new { version = "1.abc", replay = new { format = "coh-board-game-log", actions = Array.Empty<int>() } });
        Assert.Equal(HttpStatusCode.NoContent, saved.StatusCode);
        var file = Assert.Single(Directory.GetFiles(Path.Combine(_storage, "replays"), "*.json", SearchOption.AllDirectories));
        Assert.Contains("coh-board-game-log", await File.ReadAllTextAsync(file));

        using var preflight = new HttpRequestMessage(HttpMethod.Options, "games");
        preflight.Headers.Add("Origin", "https://viewer.example");
        preflight.Headers.Add("Access-Control-Request-Method", "POST");
        preflight.Headers.Add("Access-Control-Request-Headers", "content-type,x-player");
        var answer = await client.SendAsync(preflight);
        Assert.Equal("*", answer.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.Contains("x-player", string.Join(",", answer.Headers.GetValues("Access-Control-Allow-Headers")), StringComparison.OrdinalIgnoreCase);
    }
}
