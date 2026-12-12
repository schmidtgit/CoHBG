using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CohBoardGame.Viewer.Online;

/// <summary>Where the relay is and how to reach it (tests reach an in-process relay).</summary>
public sealed class RelaySettings
{
    /// <summary>
    /// The hosted relay (deploy/relay). <c>wwwroot/appsettings.json</c> overrides it ("Relay"), and
    /// <c>appsettings.Development.json</c> points <c>dotnet run</c> at a local one (<c>dotnet run --project src/CohBoardGame.Server</c>).
    /// </summary>
    public const string DefaultUrl = "https://relay.302.name";

    public string Url { get; init; } = DefaultUrl;

    /// <summary>Makes the HTTP client for the relay (its base address is <see cref="Url"/>).</summary>
    public Func<HttpClient>? Http { get; init; }

    public RelayClient Client() => new(Http?.Invoke() ?? new HttpClient { BaseAddress = new Uri(Url) });
}

/// <summary>What the relay said when it refused a request (docs/MULTIPLAYER.md).</summary>
public sealed class RelayException(HttpStatusCode status, string error, string message, int? count = null, int? lockSeat = null, string? version = null)
    : Exception(message)
{
    public HttpStatusCode Status { get; } = status;

    /// <summary>"conflict", "locked", "version", "full", "not-found", ...</summary>
    public string Error { get; } = error;

    public int? Count { get; } = count;
    public int? Lock { get; } = lockSeat;
    public string? Version { get; } = version;
}

public sealed record RelayEntry(int Seq, int Seat, JsonElement Data);

/// <summary>A game as the relay keeps it (<c>GameView</c> in the server).</summary>
public sealed record RelayGame(string Id, string Version, JsonElement Header, int? You, bool[] Seated, double?[] Idle, int Lock, int Stamp,
    int Count, IReadOnlyList<RelayEntry> Entries);

/// <summary>
/// The relay's HTTP API, as the viewer uses it. The player's id goes in a header (the relay is on another domain, so
/// cookies do not reach it); every request is a plain CORS request without credentials.
/// </summary>
public sealed class RelayClient(HttpClient http)
{
    public const string PlayerHeader = "X-Player";

    public HttpClient Http { get; } = http;

    public Uri? BaseAddress => Http.BaseAddress;

    public async Task<RelayGame> CreateAsync(Guid player, string version, JsonElement header, CancellationToken cancel = default) =>
        await Send<RelayGame>(HttpMethod.Post, "games", player, new CreateBody(version, header), cancel);

    public async Task<RelayGame> JoinAsync(string game, Guid player, string version, CancellationToken cancel = default) =>
        await Send<RelayGame>(HttpMethod.Post, $"games/{Uri.EscapeDataString(game)}/join", player, new JoinBody(version), cancel);

    /// <summary>The game with its entries after the first <paramref name="after"/>, waiting up to <paramref name="wait"/> seconds for news.</summary>
    public async Task<RelayGame> ReadAsync(string game, Guid player, int after, int? stamp, int wait, CancellationToken cancel = default) =>
        await Send<RelayGame>(HttpMethod.Get, $"games/{Uri.EscapeDataString(game)}?after={after}&wait={wait}{(stamp is { } s ? $"&stamp={s}" : "")}",
            player, null, cancel);

    public async Task AppendAsync(string game, Guid player, int seq, int lockSeat, string version, JsonElement data, CancellationToken cancel = default) =>
        await Send<AppendReply>(HttpMethod.Post, $"games/{Uri.EscapeDataString(game)}/entries", player, new AppendBody(seq, lockSeat, version, data), cancel);

    public async Task SaveReplayAsync(string version, JsonElement replay, CancellationToken cancel = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "replays")
        {
            Content = JsonContent.Create(new ReplayBody(version, replay), RelayJson.Default.ReplayBody),
        };
        using var response = await Http.SendAsync(request, cancel);
        response.EnsureSuccessStatusCode();
    }

    private async Task<T> Send<T>(HttpMethod method, string path, Guid player, object? body, CancellationToken cancel)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Add(PlayerHeader, player.ToString());
        if (body is not null)
            request.Content = JsonContent.Create(body, RelayJson.Default.GetTypeInfo(body.GetType())!);
        using var response = await Http.SendAsync(request, cancel);
        if (!response.IsSuccessStatusCode)
        {
            Problem? problem = null;
            try
            {
                problem = await response.Content.ReadFromJsonAsync(RelayJson.Default.Problem, cancel);
            }
            catch (Exception e) when (e is JsonException or NotSupportedException)
            {
            }
            throw new RelayException(response.StatusCode, problem?.Error ?? "http", problem?.Message ?? $"The game server answered {(int)response.StatusCode}.",
                problem?.Count, problem?.Lock, problem?.Version);
        }
        return (T)(await response.Content.ReadFromJsonAsync(typeof(T), RelayJson.Default, cancel)
            ?? throw new RelayException(response.StatusCode, "empty", "The game server sent nothing."));
    }

    internal sealed record CreateBody(string Version, JsonElement Header);
    internal sealed record JoinBody(string Version);
    internal sealed record AppendBody(int Seq, int Lock, string Version, JsonElement Data);
    internal sealed record ReplayBody(string Version, JsonElement Replay);
    internal sealed record AppendReply(int Seq, int Count);
    internal sealed record Problem(string? Error, string? Message, int? Count, int? Lock, string? Version);
}

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(RelayGame))]
[JsonSerializable(typeof(RelayClient.CreateBody))]
[JsonSerializable(typeof(RelayClient.JoinBody))]
[JsonSerializable(typeof(RelayClient.AppendBody))]
[JsonSerializable(typeof(RelayClient.ReplayBody))]
[JsonSerializable(typeof(RelayClient.AppendReply))]
[JsonSerializable(typeof(RelayClient.Problem))]
internal sealed partial class RelayJson : JsonSerializerContext;
