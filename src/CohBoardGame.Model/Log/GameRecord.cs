using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using CohBoardGame.Model.Content;
using CohBoardGame.Model.Hexes;
using CohBoardGame.Model.State;

namespace CohBoardGame.Model.Log;

/// <summary>One line of the log: the round it happened in, what it did, and the action that replays it.</summary>
public sealed record LoggedAction(int Round, string Text, GameAction Action);

/// <summary>
/// A saved game: the setup (map id and faction names) and every action in order. The <see cref="LoggedAction.Text"/>
/// and round are for people reading the file; replaying uses only the actions. Hexes are written as printed on the
/// board, "column,row". <see cref="AiTeams"/> names the teams the computer plays in a game against the AI (none in a
/// table companion game), so loading it brings the AI opponent back. <see cref="Game"/> is the version of the game the
/// viewer played it with, and <see cref="Online"/> says where a game played over the internet is kept (docs/MULTIPLAYER.md).
/// </summary>
public sealed record GameRecord(string Format, int Version, string Map, string Team1, string Team2, IReadOnlyList<LoggedAction> Actions,
    IReadOnlyList<TeamId>? AiTeams = null, string? Game = null, OnlineGame? Online = null)
{
    public const string FormatName = "coh-board-game-log";

    /// <summary>Format 2: buildings take damage (<see cref="GameSetup.BuildingDamage"/>). Format 1 logs replay without it.</summary>
    public const int CurrentVersion = 2;

    public static GameRecord For(GameSetup setup, IReadOnlyList<LoggedAction> actions) =>
        new(FormatName, setup.BuildingDamage ? CurrentVersion : 1, setup.Map.Id, setup.Team1.Faction.Name, setup.Team2.Faction.Name, actions);

    /// <summary>The setup this game was played with, from the map and faction libraries.</summary>
    public GameSetup ToSetup()
    {
        var map = Maps.All.FirstOrDefault(m => m.Id == Map) ?? throw new InvalidDataException($"Unknown map \"{Map}\".");
        return GameSetup.Create(map, FactionNamed(Team1), FactionNamed(Team2)) with { BuildingDamage = Version >= 2 };
    }

    private static Faction FactionNamed(string name) =>
        Factions.All.FirstOrDefault(f => f.Name == name) ?? throw new InvalidDataException($"Unknown faction \"{name}\".");

    public string ToJson() => JsonSerializer.Serialize(this, GameLogJson.Readable.GameRecord);

    /// <summary>Reads a saved game; throws <see cref="InvalidDataException"/> if it is not one.</summary>
    public static GameRecord FromJson(string json)
    {
        GameRecord? record;
        try
        {
            record = JsonSerializer.Deserialize(json, GameLogJson.Readable.GameRecord);
        }
        catch (Exception e) when (e is JsonException or NotSupportedException or FormatException or ArgumentException)
        {
            throw new InvalidDataException($"Not a readable game log: {e.Message}", e);
        }
        if (record is null || record.Format != FormatName)
            throw new InvalidDataException("Not a game log from this tool.");
        if (record.Version > CurrentVersion)
            throw new InvalidDataException($"The log is from a newer version of the tool (format {record.Version}).");
        if (record.Actions is null || record.Actions.Any(a => a?.Action is null))
            throw new InvalidDataException("The log has an entry without an action.");
        return record;
    }
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UseStringEnumConverter = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    AllowOutOfOrderMetadataProperties = true,
    WriteIndented = true,
    Converters = [typeof(HexCoordJsonConverter), typeof(UnitIdJsonConverter), typeof(TeamIdJsonConverter)])]
[JsonSerializable(typeof(GameRecord))]
[JsonSerializable(typeof(SyncEntry))]
[JsonSerializable(typeof(OnlineHeader))]
internal sealed partial class GameLogJson : JsonSerializerContext
{
    /// <summary>Writes arrows, minus signs and "+" as they are (the file is read by people, never embedded in HTML).</summary>
    /// <remarks>Created on first use: the generated <see cref="Default"/> is not ready while static fields initialise.</remarks>
    public static GameLogJson Readable =>
        field ??= new(new JsonSerializerOptions(Default.Options) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

    /// <summary>As <see cref="Readable"/>, on one line: what is sent over the internet.</summary>
    public static GameLogJson Compact =>
        field ??= new(new JsonSerializerOptions(Default.Options) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, WriteIndented = false });
}

/// <summary>A hex as printed on the board: "column,row".</summary>
internal sealed class HexCoordJsonConverter : JsonConverter<HexCoord>
{
    public override HexCoord Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var text = reader.GetString() ?? throw new JsonException("A hex must be \"column,row\".");
        var parts = text.Split(',');
        if (parts.Length != 2 || !int.TryParse(parts[0], out var column) || !int.TryParse(parts[1], out var row))
            throw new JsonException($"A hex must be \"column,row\", not \"{text}\".");
        return MapLibrary.At(column, row);
    }

    public override void Write(Utf8JsonWriter writer, HexCoord value, JsonSerializerOptions options)
    {
        var (column, row) = MapLibrary.BoardPosition(value);
        writer.WriteStringValue($"{column},{row}");
    }
}

internal sealed class UnitIdJsonConverter : JsonConverter<UnitId>
{
    public override UnitId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => new(reader.GetInt32());

    public override void Write(Utf8JsonWriter writer, UnitId value, JsonSerializerOptions options) => writer.WriteNumberValue(value.Value);
}

internal sealed class TeamIdJsonConverter : JsonConverter<TeamId>
{
    public override TeamId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => new(reader.GetInt32());

    public override void Write(Utf8JsonWriter writer, TeamId value, JsonSerializerOptions options) => writer.WriteNumberValue(value.Value);
}
