using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;

namespace CohBoardGame.Server;

public sealed class RelayOptions
{
    /// <summary>Where games and replays are kept (relative paths are under the content root).</summary>
    public string StoragePath { get; set; } = "data";

    /// <summary>Origins the viewer is served from; "*" (or none): any.</summary>
    public string[] AllowedOrigins { get; set; } = ["*"];

    /// <summary>The longest a poll waits for something new.</summary>
    public int MaxWaitSeconds { get; set; } = 30;
}

/// <summary>One entry of a game's log: opaque data from the seat that wrote it, and who may write next.</summary>
public sealed record Entry(int Seq, int Seat, int Lock, DateTime At, JsonElement Data);

/// <summary>
/// A game in memory: its two seats (players' ids), the version it is played with, the creator's header and the
/// entries. Every change is appended to its file first. <see cref="Gate"/> serialises changes.
/// </summary>
public sealed class Room
{
    private TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public required string Id { get; init; }
    public required string File { get; init; }
    public required JsonElement Header { get; init; }
    public required DateTime Created { get; init; }
    public string Version { get; set; } = "";
    public Guid?[] Players { get; } = new Guid?[2];
    public DateTime?[] Seen { get; } = new DateTime?[2];

    /// <summary>The seat that may write next (1 or 2), or 0: either.</summary>
    public int Lock { get; set; }

    public List<Entry> Entries { get; } = [];

    /// <summary>Goes up with every change (an entry, a seat taken, the version): a poll waits until it moves.</summary>
    public int Stamp { get; private set; }

    public SemaphoreSlim Gate { get; } = new(1, 1);
    public DateTime Touched { get; set; } = DateTime.UtcNow;
    public int Waiting;

    public Task Changed => _changed.Task;

    /// <summary>The seat of a player (1 or 2), or 0 if they have none.</summary>
    public int SeatOf(Guid player) => Players[0] == player ? 1 : Players[1] == player ? 2 : 0;

    public void Signal()
    {
        Stamp++;
        var old = _changed;
        _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        old.TrySetResult();
    }
}

/// <summary>
/// Keeps games as one JSON-lines file each (<c>games/{id}.jsonl</c>: the game, then each seat taken, version change and
/// entry, in order) and finished single-player games under <c>replays/</c>, forever. Games are loaded on first use and
/// dropped from memory when nobody has used them for a while.
/// </summary>
public sealed partial class GameStore(IOptions<RelayOptions> options, IHostEnvironment environment, ILogger<GameStore> log) : BackgroundService
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly ConcurrentDictionary<string, Lazy<Task<Room?>>> _rooms = new();
    private readonly string _root = Path.GetFullPath(Path.Combine(environment.ContentRootPath, options.Value.StoragePath));

    private string GamesDir => Path.Combine(_root, "games");

    [GeneratedRegex("^[A-Za-z0-9_-]{16}$")]
    public static partial Regex GameId();

    public static string NewId()
    {
        Span<byte> bytes = stackalloc byte[12];
        RandomNumberGenerator.Fill(bytes);
        return Convert.ToBase64String(bytes).Replace('+', '-').Replace('/', '_');
    }

    public async Task<Room> CreateAsync(Guid player, string version, JsonElement header)
    {
        Directory.CreateDirectory(GamesDir);
        while (true)
        {
            var id = NewId();
            var file = Path.Combine(GamesDir, id + ".jsonl");
            var now = DateTime.UtcNow;
            var room = new Room { Id = id, File = file, Header = header.Clone(), Created = now, Version = version };
            room.Players[0] = player;
            room.Seen[0] = now;
            try
            {
                await using var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
                await using var writer = new StreamWriter(stream);
                await writer.WriteLineAsync(Line(new Record("game", now) { Id = id, Version = version, Header = room.Header }));
                await writer.WriteLineAsync(Line(new Record("seat", now) { Seat = 1, Player = player }));
            }
            catch (IOException) when (System.IO.File.Exists(file))
            {
                continue; // that id is taken: draw another
            }
            _rooms[id] = new Lazy<Task<Room?>>(Task.FromResult<Room?>(room));
            return room;
        }
    }

    /// <summary>The game, loaded from its file if it is not in memory; null if there is no such game.</summary>
    public async Task<Room?> GetAsync(string id)
    {
        if (!GameId().IsMatch(id))
            return null;
        var lazy = _rooms.GetOrAdd(id, key => new Lazy<Task<Room?>>(() => LoadAsync(key)));
        var room = await lazy.Value;
        if (room is null)
            _rooms.TryRemove(new KeyValuePair<string, Lazy<Task<Room?>>>(id, lazy));
        else
            room.Touched = DateTime.UtcNow;
        return room;
    }

    private async Task<Room?> LoadAsync(string id)
    {
        var file = Path.Combine(GamesDir, id + ".jsonl");
        if (!System.IO.File.Exists(file))
            return null;
        Room? room = null;
        foreach (var line in await System.IO.File.ReadAllLinesAsync(file))
        {
            if (string.IsNullOrWhiteSpace(line))
                continue;
            Record record;
            try
            {
                record = JsonSerializer.Deserialize<Record>(line, Json)!;
            }
            catch (JsonException e)
            {
                log.LogWarning("Skipped a line of {File} that does not read: {Problem}", file, e.Message);
                continue; // a line cut short by a crash
            }
            switch (record.Kind)
            {
                case "game":
                    room = new Room { Id = id, File = file, Header = record.Header ?? default, Created = record.At, Version = record.Version ?? "" };
                    break;
                case "seat" when room is not null && record is { Seat: 1 or 2, Player: { } player }:
                    room.Players[record.Seat.Value - 1] = player;
                    break;
                case "version" when room is not null:
                    room.Version = record.Version ?? "";
                    break;
                case "entry" when room is not null && record is { Seq: { } seq, Seat: { } seat, Lock: { } next } && seq == room.Entries.Count:
                    room.Entries.Add(new Entry(seq, seat, next, record.At, record.Data ?? default));
                    room.Lock = next;
                    break;
            }
        }
        return room;
    }

    /// <summary>Appends a line to the game's file (call holding its <see cref="Room.Gate"/>).</summary>
    public static Task AppendAsync(Room room, Record record) => System.IO.File.AppendAllTextAsync(room.File, Line(record) + "\n");

    private static string Line(Record record) => JsonSerializer.Serialize(record, Json);

    /// <summary>Keeps a finished game sent by a viewer: <c>replays/yyyy/MM/{time}-{id}.json</c>.</summary>
    public async Task SaveReplayAsync(string version, JsonElement replay)
    {
        var now = DateTime.UtcNow;
        var dir = Path.Combine(_root, "replays", now.ToString("yyyy"), now.ToString("MM"));
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, $"{now:yyyyMMdd-HHmmss}-{NewId()}.json");
        await System.IO.File.WriteAllTextAsync(file, JsonSerializer.Serialize(new { at = now, version, replay }, Json));
    }

    /// <summary>Drops games nobody has used for half an hour from memory (their files stay).</summary>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(5));
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                foreach (var (id, lazy) in _rooms)
                {
                    if (lazy.IsValueCreated && lazy.Value.IsCompletedSuccessfully && lazy.Value.Result is { } room
                        && room.Waiting == 0 && DateTime.UtcNow - room.Touched > TimeSpan.FromMinutes(30))
                    {
                        _rooms.TryRemove(new KeyValuePair<string, Lazy<Task<Room?>>>(id, lazy));
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>One line of a game's file.</summary>
    public sealed record Record(string Kind, DateTime At)
    {
        public string? Id { get; init; }
        public string? Version { get; init; }
        public JsonElement? Header { get; init; }
        public int? Seat { get; init; }
        public Guid? Player { get; init; }
        public int? Seq { get; init; }
        public int? Lock { get; init; }
        public JsonElement? Data { get; init; }
    }
}
