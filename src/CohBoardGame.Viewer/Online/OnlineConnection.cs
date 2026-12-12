using System.Text.Json;
using CohBoardGame.Model.Log;
using CohBoardGame.Viewer.Board;
using Microsoft.JSInterop;

namespace CohBoardGame.Viewer.Online;

/// <summary>
/// Keeps a board in step with the relay: sends what this browser changed (<see cref="BoardSession.Outgoing"/>) and
/// otherwise waits on the relay for the other player's entries (a long poll, woken at once to send something). One
/// request at a time, so what is sent and what is read never cross. Lost connections are retried; the relay refusing
/// this browser's version (the other player updated) or seat stops it with a <see cref="Problem"/>.
/// </summary>
public sealed class OnlineConnection : IAsyncDisposable
{
    /// <summary>How long a poll waits on the relay for news.</summary>
    public const int PollSeconds = 25;

    private readonly RelayClient _relay;
    private readonly Guid _player;
    private readonly CancellationTokenSource _stop = new();
    private CancellationTokenSource? _wake;
    private Func<Action, Task> _dispatch = action =>
    {
        action();
        return Task.CompletedTask;
    };
    private Task? _loop;
    private int _stamp;

    public OnlineConnection(RelayClient relay, Guid player, RelayGame game, BoardSession session)
    {
        _relay = relay;
        _player = player;
        Session = session;
        GameId = game.Id;
        Seat = game.You ?? 1;
        Note(game);
    }

    public BoardSession Session { get; }
    public string GameId { get; }

    /// <summary>This browser's seat at the relay (1: the host).</summary>
    public int Seat { get; }

    /// <summary>The link that joins this game (shown to the host to send to the other player).</summary>
    public string? InviteLink { get; init; }

    /// <summary>Saved with the game in the browser, to reconnect to it.</summary>
    public OnlineGame Info => new(_relay.BaseAddress?.ToString() ?? "", GameId, Session.Online!.Team);

    /// <summary>Whether the last request reached the relay.</summary>
    public bool Connected { get; private set; } = true;

    /// <summary>Why the game cannot go on here (another version, no seat): reload, or leave it. Null while it can.</summary>
    public string? Problem { get; private set; }

    /// <summary>The other version the game is now played with (the other player updated the viewer, or this one is newer).</summary>
    public bool VersionProblem { get; private set; }

    public bool OpponentJoined { get; private set; }


    /// <summary>What went wrong last, if anything (for the connection's tooltip).</summary>
    public string? LastError { get; private set; }

    /// <summary>Seconds since the relay last heard from the other player (null: never).</summary>
    public double? OpponentIdle { get; private set; }

    /// <summary>Something changed that the page shows (called through the dispatcher given to <see cref="Start"/>).</summary>
    public event Action? Changed;

    /// <summary>Starts keeping in step; <paramref name="dispatch"/> runs work where the page's state may be changed.</summary>
    public void Start(Func<Action, Task> dispatch)
    {
        if (_loop is not null)
            return;
        _dispatch = dispatch;
        _loop = Task.Run(() => RunAsync(_stop.Token));
    }

    /// <summary>The board changed: send it now rather than after the current poll.</summary>
    public void Kick()
    {
        try
        {
            _wake?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private async Task<T> OnPage<T>(Func<T> work)
    {
        T result = default!;
        await _dispatch(() => result = work());
        return result;
    }

    private async Task RunAsync(CancellationToken stop)
    {
        var failures = 0;
        while (!stop.IsCancellationRequested && Problem is null)
        {
            using var wake = CancellationTokenSource.CreateLinkedTokenSource(stop);
            _wake = wake;
            try
            {
                var (outgoing, seq) = await OnPage(() => (Session.Outgoing(), Session.SyncedEntries));
                if (outgoing is { } o)
                {
                    await _relay.AppendAsync(GameId, _player, seq, o.Lock, GameVersion.Current, ToJson(o.Entry), stop);
                    await OnPage(() =>
                    {
                        Session.Sent(o.Entry, o.Log, seq);
                        return true;
                    });
                }
                else
                {
                    var game = await _relay.ReadAsync(GameId, _player, seq, _stamp, PollSeconds, wake.Token);
                    await OnPage(() => Apply(game));
                }
                if (!Connected)
                {
                    Connected = true;
                    await Notify();
                }
                failures = 0;
            }
            catch (OperationCanceledException) when (!stop.IsCancellationRequested)
            {
                // Woken to send something.
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (RelayException e) when (e.Error is "conflict" or "locked")
            {
                LastError = $"{e.Error}: {e.Message}";
                // The other player wrote first: read it, and send again on top of it (or take back what is not allowed).
                try
                {
                    var game = await _relay.ReadAsync(GameId, _player, await OnPage(() => Session.SyncedEntries), null, 0, stop);
                    await OnPage(() =>
                    {
                        Apply(game);
                        if (e.Error == "locked" && game.Lock != 0 && game.Lock != Seat)
                            Session.DiscardUnsent($"It is not your move: the game server has {Session.OpponentName} to play.");
                        return true;
                    });
                }
                catch (Exception again) when (again is HttpRequestException or RelayException)
                {
                    await Wait(++failures, stop);
                }
            }
            catch (RelayException e)
            {
                await Stop(e.Error == "version"
                    ? "This game is now played with another version of the game (your opponent's viewer is newer or older than yours). Reload the page to get the latest version; if your opponent has the older one, they reload."
                    : e.Message, e.Error == "version");
            }
            catch (Exception e) when (e is HttpRequestException or JsonException or TaskCanceledException)
            {
                LastError = e.Message;
                if (Connected)
                {
                    Connected = false;
                    await Notify();
                }
                await Wait(++failures, stop);
            }
            catch (InvalidDataException e)
            {
                await Stop($"The game server sent something this viewer cannot read ({e.Message}).", false);
            }
            catch (Exception e)
            {
                // Anything else is a fault in this viewer: say so rather than stop keeping in step without a word.
                LastError = e.ToString();
                await Stop($"Something went wrong keeping the game in step ({e.GetType().Name}: {e.Message}). Reload the page.", false);
            }
            finally
            {
                _wake = null;
            }
        }
    }

    private static async Task Wait(int failures, CancellationToken stop)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(Math.Min(15, failures * failures)), stop);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task Stop(string problem, bool version)
    {
        await _dispatch(() =>
        {
            Problem = problem;
            VersionProblem = version;
            Session.OnlineProblem ??= problem;
            Changed?.Invoke();
        });
    }

    private Task Notify() => _dispatch(() => Changed?.Invoke());

    /// <summary>What the relay said: the other player's seat, the version, and the entries this board does not have yet.</summary>
    private bool Apply(RelayGame game)
    {
        _stamp = game.Stamp;
        Note(game);
        if (game.Version != GameVersion.Current)
        {
            Problem = "Your opponent plays another version of the game. Reload the page to get the latest version; if your opponent has the older one, they reload.";
            VersionProblem = true;
            Session.OnlineProblem ??= Problem;
        }
        else if (game.Entries.Count > 0)
        {
            Session.Receive([.. game.Entries.Select(e => (e.Seq, e.Seat, SyncEntry.FromJson(e.Data.GetRawText())))]);
        }
        Changed?.Invoke();
        return true;
    }

    private void Note(RelayGame game)
    {
        var other = (game.You ?? Seat) == 1 ? 1 : 0; // the other seat's index
        OpponentJoined = game.Seated.Length > other && game.Seated[other];
        OpponentIdle = game.Idle.Length > other ? game.Idle[other] : null;
    }

    private static JsonElement ToJson(SyncEntry entry)
    {
        using var document = JsonDocument.Parse(entry.ToJson());
        return document.RootElement.Clone();
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        if (_loop is not null)
        {
            try
            {
                await _loop;
            }
            catch (OperationCanceledException)
            {
            }
        }
        _stop.Dispose();
    }

    /// <summary>The player's id: kept in a cookie in this browser, so the relay knows the player again (no accounts).</summary>
    public static async Task<Guid> PlayerIdAsync(IJSRuntime js)
    {
        try
        {
            if (Guid.TryParse(await js.InvokeAsync<string?>("cohOnline.player", Guid.NewGuid().ToString()), out var id) && id != Guid.Empty)
                return id;
        }
        catch (Exception e) when (e is JSException or InvalidOperationException)
        {
        }
        return _fallback;
    }

    /// <summary>For this page's life when the cookie cannot be read (it is then a new player after a reload).</summary>
    private static readonly Guid _fallback = Guid.NewGuid();
}
