using System.Text.Json;
using CohBoardGame.Model.Rules;
using CohBoardGame.Model.State;

namespace CohBoardGame.Model.Log;

/// <summary>
/// Where a game played over the internet is kept, saved with it in the browser so it can be reconnected to: the relay's
/// address, the game's id there, and the team this browser plays.
/// </summary>
public sealed record OnlineGame(string Relay, string Id, TeamId Team);

/// <summary>
/// What the player who created a game over the internet set up, kept by the relay for the player who joins: the map,
/// each team's faction, the team the creator (the host) plays, and the match's settings (also in its first entry). The
/// other player gets the other team.
/// </summary>
public sealed record OnlineHeader(string Map, string Team1, string Team2, TeamId Host, bool OperationsDeck = true, bool CoreCommanders = true)
{
    public static OnlineHeader For(GameSetup setup, TeamId host, bool operationsDeck, bool coreCommanders) =>
        new(setup.Map.Id, setup.Team1.Faction.Name, setup.Team2.Faction.Name, host, operationsDeck, coreCommanders);

    /// <summary>The setup, from the map and faction libraries (throws <see cref="InvalidDataException"/> if one is unknown).</summary>
    public GameSetup ToSetup() => new GameRecord(GameRecord.FormatName, GameRecord.CurrentVersion, Map, Team1, Team2, []).ToSetup();

    public string ToJson() => JsonSerializer.Serialize(this, GameLogJson.Compact.OnlineHeader);

    public static OnlineHeader FromJson(string json) => Read(json, GameLogJson.Compact.OnlineHeader) ?? throw new InvalidDataException("No header.");

    internal static T? Read<T>(string json, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type)
    {
        try
        {
            return JsonSerializer.Deserialize(json, type);
        }
        catch (Exception e) when (e is JsonException or NotSupportedException or FormatException or ArgumentException or KeyNotFoundException)
        {
            throw new InvalidDataException($"Not readable: {e.Message}", e);
        }
    }
}

/// <summary>The steps both teams play at once, each team committing its choices before anything happens.</summary>
public enum CommitStep
{
    /// <summary>Damage step 1: the set-up machine guns' targets.</summary>
    MachineGuns,

    /// <summary>Damage step 2: every other unit's target; then the dice are rolled.</summary>
    Targets,

    /// <summary>Where each Wrench goes at the end of the Supply Phase; then the round ends.</summary>
    Repairs,
}

/// <summary>A team's choices for a step both teams play at once, made when the log had <see cref="At"/> actions.</summary>
public sealed record SyncCommit(TeamId Team, int At, CommitStep Step, IReadOnlyList<Assignment>? Shots = null, IReadOnlyList<RepairOrder>? Repairs = null);

/// <summary>
/// One entry of a game played over the internet (docs/MULTIPLAYER.md), as the relay keeps it: the log is now its first
/// <see cref="From"/> actions followed by <see cref="Actions"/> (an Undo keeps fewer than it had), and the writer may
/// commit its choices for a step both teams play at once (<see cref="Commit"/>).
/// </summary>
public sealed record SyncEntry(int From, IReadOnlyList<GameAction> Actions, SyncCommit? Commit = null)
{
    public string ToJson() => JsonSerializer.Serialize(this, GameLogJson.Compact.SyncEntry);

    /// <summary>Reads an entry; throws <see cref="InvalidDataException"/> if it is not one.</summary>
    public static SyncEntry FromJson(string json)
    {
        var entry = OnlineHeader.Read(json, GameLogJson.Compact.SyncEntry) ?? throw new InvalidDataException("An empty entry.");
        if (entry.From < 0 || entry.Actions is null || entry.Actions.Any(a => a is null))
            throw new InvalidDataException("An entry with an action missing.");
        return entry;
    }
}
