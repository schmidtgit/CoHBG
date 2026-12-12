using System.Text.Json;
using Microsoft.Extensions.Options;

namespace CohBoardGame.Server;

/// <summary>
/// The relay's HTTP API (docs/MULTIPLAYER.md). It trusts the players and knows nothing of the game: it keeps each game's
/// entries in order, lets a player write only the next entry (<c>seq</c>) and only while the lock allows them, and
/// tells a waiting player as soon as something is new.
/// </summary>
public static class RelayEndpoints
{
    /// <summary>The protocol this relay speaks; a viewer checks it.</summary>
    public const int Protocol = 1;

    public const string PlayerHeader = "X-Player";

    private const int MaxHeaderBytes = 64 * 1024;
    private const int MaxEntryBytes = 512 * 1024;
    private const int MaxEntries = 50_000;
    private const int MaxReplayBytes = 8 * 1024 * 1024;

    public sealed record CreateRequest(string? Version, JsonElement Header);
    public sealed record JoinRequest(string? Version);
    public sealed record AppendRequest(int Seq, int Lock, string? Version, JsonElement Data);
    public sealed record ReplayRequest(string? Version, JsonElement Replay);
    public sealed record EntryView(int Seq, int Seat, JsonElement Data);

    /// <param name="You">The asking player's seat (1 or 2), or null.</param>
    /// <param name="Seated">Whether each seat is taken.</param>
    /// <param name="Idle">Seconds since each seat's player was last heard from (null: never).</param>
    /// <param name="Count">How many entries the game has; <paramref name="Entries"/> are those after the ones asked for.</param>
    public sealed record GameView(string Id, string Version, JsonElement Header, int? You, bool[] Seated, double?[] Idle, int Lock, int Stamp,
        int Count, IReadOnlyList<EntryView> Entries);

    public sealed record Problem(string Error, string Message, int? Count = null, int? Lock = null, string? Version = null);

    public static void MapRelay(this WebApplication app)
    {
        app.MapGet("/", () => Results.Ok(new { name = "coh-relay", protocol = Protocol }));
        app.MapPost("/games", Create).RequireRateLimiting("create");
        app.MapPost("/games/{id}/join", Join);
        app.MapGet("/games/{id}", Read);
        app.MapPost("/games/{id}/entries", Append);
        app.MapPost("/replays", SaveReplay).RequireRateLimiting("create");
    }

    private static Guid? Player(HttpContext http) =>
        Guid.TryParse(http.Request.Headers[PlayerHeader].ToString(), out var id) && id != Guid.Empty ? id : null;

    private static bool ValidVersion(string? version) => version is { Length: > 0 and <= 64 } && version.All(c => c is > ' ' and < '\u007f');

    private static IResult Fail(int status, string error, string message, Room? room = null) =>
        Results.Json(new Problem(error, message, room?.Entries.Count, room?.Lock, room?.Version), GameStore.Json, statusCode: status);

    private static IResult NoPlayer() => Fail(400, "player", $"Send your player id (a GUID) in the {PlayerHeader} header.");

    private static void Seen(Room room, int seat)
    {
        if (seat > 0)
            room.Seen[seat - 1] = DateTime.UtcNow;
    }

    private static GameView View(Room room, int seat, int after)
    {
        var now = DateTime.UtcNow;
        return new GameView(room.Id, room.Version, room.Header, seat > 0 ? seat : null,
            [room.Players[0] is not null, room.Players[1] is not null],
            [.. room.Seen.Select(s => s is { } at ? (double?)Math.Round((now - at).TotalSeconds, 1) : null)],
            room.Lock, room.Stamp, room.Entries.Count,
            [.. room.Entries.Skip(Math.Max(0, after)).Select(e => new EntryView(e.Seq, e.Seat, e.Data))]);
    }

    /// <summary>Creates a game: the creator takes seat 1.</summary>
    private static async Task<IResult> Create(HttpContext http, CreateRequest body, GameStore store)
    {
        if (Player(http) is not { } player)
            return NoPlayer();
        if (!ValidVersion(body.Version))
            return Fail(400, "version", "Say which version of the game you play (1 to 64 printable characters).");
        if (body.Header.ValueKind != JsonValueKind.Object || body.Header.GetRawText().Length > MaxHeaderBytes)
            return Fail(400, "header", $"The header must be a JSON object of at most {MaxHeaderBytes} bytes.");
        var room = await store.CreateAsync(player, body.Version!, body.Header);
        return Results.Json(View(room, 1, 0), GameStore.Json, statusCode: 201);
    }

    /// <summary>
    /// Takes the free seat, or finds the player's own (reconnecting). The version the player plays becomes the game's:
    /// after the viewer is updated, whoever still has the old one is refused until they reload it.
    /// </summary>
    private static async Task<IResult> Join(HttpContext http, string id, JoinRequest body, GameStore store)
    {
        if (Player(http) is not { } player)
            return NoPlayer();
        if (!ValidVersion(body.Version))
            return Fail(400, "version", "Say which version of the game you play (1 to 64 printable characters).");
        if (await store.GetAsync(id) is not { } room)
            return Fail(404, "not-found", "There is no such game.");
        await room.Gate.WaitAsync();
        try
        {
            var seat = room.SeatOf(player);
            var changed = false;
            if (seat == 0)
            {
                var free = Array.IndexOf(room.Players, null);
                if (free < 0)
                    return Fail(409, "full", "This game already has two players.", room);
                seat = free + 1;
                await GameStore.AppendAsync(room, new GameStore.Record("seat", DateTime.UtcNow) { Seat = seat, Player = player });
                room.Players[free] = player;
                changed = true;
            }
            if (room.Version != body.Version)
            {
                await GameStore.AppendAsync(room, new GameStore.Record("version", DateTime.UtcNow) { Version = body.Version });
                room.Version = body.Version!;
                changed = true;
            }
            Seen(room, seat);
            if (changed)
                room.Signal();
            return Results.Json(View(room, seat, 0), GameStore.Json);
        }
        finally
        {
            room.Gate.Release();
        }
    }

    /// <summary>
    /// The game with its entries after the first <paramref name="after"/>. With <paramref name="wait"/> (seconds), waits
    /// until there is an entry after those, or the game's stamp moves from <paramref name="stamp"/> (a seat taken, the
    /// version changed).
    /// </summary>
    private static async Task<IResult> Read(HttpContext http, string id, GameStore store, IOptions<RelayOptions> options,
        int after = 0, int? stamp = null, int wait = 0)
    {
        if (await store.GetAsync(id) is not { } room)
            return Fail(404, "not-found", "There is no such game.");
        var seat = Player(http) is { } player ? room.SeatOf(player) : 0;
        Seen(room, seat);
        http.Response.Headers.CacheControl = "no-store";
        var until = DateTime.UtcNow + TimeSpan.FromSeconds(Math.Clamp(wait, 0, options.Value.MaxWaitSeconds));
        Interlocked.Increment(ref room.Waiting);
        try
        {
            while (room.Entries.Count <= after && (stamp is null || stamp == room.Stamp) && DateTime.UtcNow < until)
            {
                var changed = room.Changed;
                if (room.Entries.Count > after || (stamp is not null && stamp != room.Stamp))
                    break;
                var left = until - DateTime.UtcNow;
                if (left <= TimeSpan.Zero)
                    break;
                try
                {
                    await changed.WaitAsync(left, http.RequestAborted);
                }
                catch (TimeoutException)
                {
                    break;
                }
                catch (OperationCanceledException)
                {
                    return Results.Empty;
                }
            }
        }
        finally
        {
            Interlocked.Decrement(ref room.Waiting);
        }
        Seen(room, seat);
        await room.Gate.WaitAsync();
        try
        {
            return Results.Json(View(room, seat, after), GameStore.Json);
        }
        finally
        {
            room.Gate.Release();
        }
    }

    /// <summary>
    /// Appends the entry at <c>seq</c> (the number of entries the player has seen) if that is the next one, the player has
    /// a seat, plays the game's version and the lock lets them write; <c>lock</c> is who may write after it. Sending the
    /// same entry again (a reply that got lost) is fine.
    /// </summary>
    private static async Task<IResult> Append(HttpContext http, string id, AppendRequest body, GameStore store)
    {
        if (Player(http) is not { } player)
            return NoPlayer();
        if (body.Lock is < 0 or > 2)
            return Fail(400, "lock", "The lock is 0 (either player), 1 or 2.");
        if (body.Data.ValueKind == JsonValueKind.Undefined || body.Data.GetRawText().Length > MaxEntryBytes)
            return Fail(400, "data", $"An entry is JSON of at most {MaxEntryBytes} bytes.");
        if (await store.GetAsync(id) is not { } room)
            return Fail(404, "not-found", "There is no such game.");
        await room.Gate.WaitAsync();
        try
        {
            var seat = room.SeatOf(player);
            if (seat == 0)
                return Fail(403, "not-seated", "You are not a player of this game.", room);
            Seen(room, seat);
            if (body.Version != room.Version)
                return Fail(409, "version", "The game is played with another version of the game: reload the page.", room);
            if (body.Seq < room.Entries.Count && room.Entries[body.Seq] is var sent && sent.Seat == seat && JsonElement.DeepEquals(sent.Data, body.Data))
                return Results.Json(new { seq = body.Seq, count = room.Entries.Count }, GameStore.Json);
            if (body.Seq != room.Entries.Count)
                return Fail(409, "conflict", "There are entries you have not seen yet.", room);
            if (room.Lock != 0 && room.Lock != seat)
                return Fail(409, "locked", "It is the other player's move.", room);
            if (room.Entries.Count >= MaxEntries)
                return Fail(409, "too-long", "This game has too many entries.", room);
            var now = DateTime.UtcNow;
            var data = body.Data.Clone();
            await GameStore.AppendAsync(room, new GameStore.Record("entry", now) { Seq = body.Seq, Seat = seat, Lock = body.Lock, Data = data });
            room.Entries.Add(new Entry(body.Seq, seat, body.Lock, now, data));
            room.Lock = body.Lock;
            room.Signal();
            return Results.Json(new { seq = body.Seq, count = room.Entries.Count }, GameStore.Json);
        }
        finally
        {
            room.Gate.Release();
        }
    }

    /// <summary>Keeps a finished single-player game (the viewer sends it in the background and ignores any failure).</summary>
    private static async Task<IResult> SaveReplay(ReplayRequest body, GameStore store)
    {
        if (!ValidVersion(body.Version))
            return Fail(400, "version", "Say which version of the game you play (1 to 64 printable characters).");
        if (body.Replay.ValueKind != JsonValueKind.Object || body.Replay.GetRawText().Length > MaxReplayBytes)
            return Fail(400, "replay", $"A replay is a JSON object of at most {MaxReplayBytes} bytes.");
        await store.SaveReplayAsync(body.Version!, body.Replay);
        return Results.NoContent();
    }
}
