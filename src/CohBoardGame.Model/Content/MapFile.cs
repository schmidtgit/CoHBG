using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using CohBoardGame.Model.Hexes;
using CohBoardGame.Model.Log;
using CohBoardGame.Model.Map;

namespace CohBoardGame.Model.Content;

/// <summary>
/// A map as a file (the viewer's map editor writes them): its name, an optional description, the stockpile each player
/// starts with, and every hex with what is printed on it. Hexes are "column,row" as on the board (<see cref="MapLibrary.At"/>).
/// Files in <c>Content/Maps</c> are built into the model and join <see cref="Maps.All"/>.
/// </summary>
public sealed record MapFile(
    string Format,
    int Version,
    string Id,
    string Name,
    string? Description,
    MapResources StartingResources,
    IReadOnlyList<MapHex> Hexes)
{
    public const string FormatName = "coh-board-game-map";
    public const int CurrentVersion = 1;

    /// <summary>The map's look: forest, winter or desert (not used in play yet). Forest when the file has none.</summary>
    public MapTheme Theme { get; init; } = MapTheme.Forest;

    /// <summary>The id a map of this name gets: lower case, words joined by "-" ("Across the Don" → "across-the-don").</summary>
    public static string IdFor(string name)
    {
        var chars = name.Trim().ToLowerInvariant().Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-');
        var id = string.Join("-", new string(chars.ToArray()).Split('-', StringSplitOptions.RemoveEmptyEntries));
        return id;
    }

    /// <summary>What keeps the file from being a playable map (empty: none).</summary>
    public IReadOnlyList<string> Problems()
    {
        var problems = new List<string>();
        if (string.IsNullOrWhiteSpace(Name))
            problems.Add("The map needs a name.");
        if (string.IsNullOrWhiteSpace(Id) || Id != IdFor(Id))
            problems.Add($"The id \"{Id}\" must be lower case letters, digits and dashes.");
        if (StartingResources is null || StartingResources.Manpower < 0 || StartingResources.Fuel < 0 || StartingResources.Munitions < 0)
            problems.Add("Starting resources cannot be negative.");
        if (Hexes is null || Hexes.Count == 0)
        {
            problems.Add("The map has no hexes.");
            return problems;
        }
        foreach (var twice in Hexes.GroupBy(h => h.Hex).Where(g => g.Count() > 1))
            problems.Add($"Hex {Text(twice.Key)} is listed {twice.Count()} times.");
        foreach (var team in new[] { MapLibrary.Team1, MapLibrary.Team2 })
        {
            if (!Hexes.Any(h => h.Spawn == team))
                problems.Add($"Team {team.Value} has no spawn hexes.");
        }
        foreach (var hex in Hexes)
        {
            if (hex.Water == true && hex.Structure is not null)
                problems.Add($"Hex {Text(hex.Hex)} is water and cannot hold a building.");
            if (hex.Spawn is { } spawn && spawn != MapLibrary.Team1 && spawn != MapLibrary.Team2)
                problems.Add($"Hex {Text(hex.Hex)} spawns team {spawn.Value}: only teams 1 and 2 play.");
            if (hex.Structure == StructureKind.None)
                problems.Add($"Hex {Text(hex.Hex)}: leave the structure out for none.");
        }
        if (!Hexes.Any(h => h.Flag is { Count: > 0 }))
            problems.Add("The map has no flags.");
        return problems;
    }

    /// <summary>The playable map; throws <see cref="InvalidDataException"/> with the <see cref="Problems"/> if it is not one.</summary>
    public GameMap ToGameMap()
    {
        if (Problems() is { Count: > 0 } problems)
            throw new InvalidDataException(string.Join(" ", problems));
        return Draft();
    }

    /// <summary>
    /// The board as far as it goes, playable or not (the map editor draws it while the map is being made); throws
    /// <see cref="InvalidDataException"/> only if it cannot be built at all (a building on water, say).
    /// </summary>
    public GameMap Draft()
    {
        var b = new MapBuilder(string.IsNullOrWhiteSpace(Name) ? "New map" : Name);
        foreach (var hex in Hexes)
            b.AddHex(hex.Hex);
        foreach (var hex in Hexes)
        {
            if (hex.Water == true)
                b.SetWater(hex.Hex);
            if (hex.Ice == true)
                b.SetIce(hex.Hex);
            if (hex.TankTrap == true)
                b.SetPermanentTankTrap(hex.Hex);
            if (hex.Spawn is { } team)
                b.SetSpawnArea(team, hex.Hex);
            if (hex.Flag is { Count: > 0 } icons)
                b.SetControlPoint(hex.Hex, [.. icons]);
            if (hex.LightCover is { Count: > 0 } light)
                b.SetCover(hex.Hex, CoverLevel.Light, [.. light]);
            if (hex.HeavyCover is { Count: > 0 } heavy)
                b.SetCover(hex.Hex, CoverLevel.Heavy, [.. heavy]);
            if (hex.RedLines is { Count: > 0 } red)
                b.SetImpassable(hex.Hex, [.. red]);
        }
        // Hexes with the same building number are one building; a destroyed building is always one hex.
        foreach (var group in Hexes.Where(h => h.Structure is not null).GroupBy(h => (h.Structure, Group: h.Structure == StructureKind.DestroyedBuilding ? null : h.Building)))
        {
            if (group.Key.Group is null)
            {
                foreach (var single in group)
                    b.AddBuilding(single.Structure!.Value, single.Hex);
            }
            else
            {
                b.AddBuilding(group.Key.Structure!.Value, group.Select(h => h.Hex).ToArray());
            }
        }
        try
        {
            return b.Build();
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException)
        {
            throw new InvalidDataException(e.Message, e);
        }
    }

    /// <summary>The map as an entry of the library (its board is built once, on first use).</summary>
    public MapEntry ToEntry()
    {
        var map = ToGameMap();
        return new MapEntry(Id, Name, () => map, new ResourceAmounts(StartingResources.Manpower, StartingResources.Fuel, StartingResources.Munitions))
        {
            Description = string.IsNullOrWhiteSpace(Description) ? null : Description.Trim(),
            Theme = Theme,
        };
    }

    /// <summary>A map as a file, e.g. a printed map to start a new one from.</summary>
    public static MapFile From(GameMap map, string name, string? description, ResourceAmounts startingResources, MapTheme theme = MapTheme.Forest)
    {
        // Building numbers: one per multi-hex building, in board order.
        var numbers = new Dictionary<int, int>();
        var hexes = new List<MapHex>();
        foreach (var tile in map.Tiles.OrderBy(t => t.Coord.R).ThenBy(t => MapLibrary.BoardPosition(t.Coord).Column))
        {
            int? building = null;
            if (tile.BuildingId is { } id && tile.Structure != StructureKind.DestroyedBuilding)
            {
                if (!numbers.TryGetValue(id, out var number))
                    numbers[id] = number = numbers.Count + 1;
                building = number;
            }
            List<HexDirection>? Sides(Func<HexDirection, bool> has) =>
                HexDirections.All.Where(has).ToList() is { Count: > 0 } sides ? sides : null;
            hexes.Add(new MapHex(tile.Coord)
            {
                Water = tile.Terrain == Terrain.Water ? true : null,
                Structure = tile.Structure == StructureKind.None ? null : tile.Structure,
                Building = building,
                TankTrap = tile.PermanentTankTrap ? true : null,
                Ice = tile.Ice ? true : null,
                Spawn = tile.SpawnArea,
                Flag = tile.ControlPoint is { } cp ? Icons(cp.Income) : null,
                LightCover = Sides(d => tile.Edges.Cover(d) == CoverLevel.Light),
                HeavyCover = Sides(d => tile.Edges.Cover(d) == CoverLevel.Heavy),
                RedLines = Sides(tile.Edges.IsImpassable),
            });
        }
        return new MapFile(FormatName, CurrentVersion, IdFor(name), name, description,
            new MapResources(startingResources.Manpower, startingResources.Fuel, startingResources.Munitions), hexes) { Theme = theme };
    }

    /// <summary>A flag's resource icons, one per point of income.</summary>
    public static List<ResourceType> Icons(ResourceAmounts income) =>
        Enum.GetValues<ResourceType>().SelectMany(t => Enumerable.Repeat(t, Math.Max(0, income[t]))).ToList();

    public string ToJson() => JsonSerializer.Serialize(this, MapFileJson.Readable.MapFile);

    /// <summary>Reads a map file; throws <see cref="InvalidDataException"/> if it is not one.</summary>
    public static MapFile FromJson(string json)
    {
        MapFile? file;
        try
        {
            file = JsonSerializer.Deserialize(json, MapFileJson.Readable.MapFile);
        }
        catch (Exception e) when (e is JsonException or NotSupportedException or FormatException or ArgumentException)
        {
            throw new InvalidDataException($"Not a readable map file: {e.Message}", e);
        }
        if (file is null || file.Format != FormatName)
            throw new InvalidDataException("Not a map file from this tool.");
        if (file.Version > CurrentVersion)
            throw new InvalidDataException($"The map is from a newer version of the tool (format {file.Version}).");
        return file;
    }

    /// <summary>
    /// The map files built into the model (<c>Content/Maps/*.json</c>), with what kept any of them out (a file that is
    /// not a playable map, or one whose id is taken).
    /// </summary>
    public static (IReadOnlyList<MapEntry> Maps, IReadOnlyList<string> Problems) Embedded(IEnumerable<string> takenIds)
    {
        var maps = new List<MapEntry>();
        var problems = new List<string>();
        var taken = new HashSet<string>(takenIds, StringComparer.OrdinalIgnoreCase);
        var assembly = typeof(MapFile).Assembly;
        foreach (var resource in assembly.GetManifestResourceNames().Where(n => n.EndsWith(".json", StringComparison.OrdinalIgnoreCase)).Order())
        {
            try
            {
                using var stream = assembly.GetManifestResourceStream(resource)!;
                using var reader = new StreamReader(stream);
                var file = FromJson(reader.ReadToEnd());
                if (!taken.Add(file.Id))
                {
                    problems.Add($"{resource}: another map already has the id \"{file.Id}\".");
                    continue;
                }
                maps.Add(file.ToEntry());
            }
            catch (InvalidDataException e)
            {
                problems.Add($"{resource}: {e.Message}");
            }
        }
        return (maps, problems);
    }

    private static string Text(HexCoord hex) => MapLibrary.BoardPosition(hex) is var (column, row) ? $"{column},{row}" : "";
}

/// <summary>The stockpile each player starts with.</summary>
public sealed record MapResources(int Manpower, int Fuel, int Munitions);

/// <summary>What a map looks like (not used in play yet).</summary>
public enum MapTheme
{
    Forest = 0,
    Winter = 1,
    Desert = 2,
}

/// <summary>
/// One hex of a <see cref="MapFile"/>: only what is on it is written. Hexes with the same <see cref="Building"/> number
/// are one (multi-hex) building; cover lines are drawn inside this hex on the listed sides, red lines along the edge
/// (for both hexes).
/// </summary>
public sealed record MapHex(HexCoord Hex)
{
    public bool? Water { get; init; }
    public StructureKind? Structure { get; init; }
    public int? Building { get; init; }
    public bool? TankTrap { get; init; }
    public bool? Ice { get; init; }
    public TeamId? Spawn { get; init; }
    public IReadOnlyList<ResourceType>? Flag { get; init; }
    public IReadOnlyList<HexDirection>? LightCover { get; init; }
    public IReadOnlyList<HexDirection>? HeavyCover { get; init; }
    public IReadOnlyList<HexDirection>? RedLines { get; init; }
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UseStringEnumConverter = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    WriteIndented = true,
    Converters = [typeof(HexCoordJsonConverter), typeof(TeamIdJsonConverter)])]
[JsonSerializable(typeof(MapFile))]
internal sealed partial class MapFileJson : JsonSerializerContext
{
    /// <remarks>Created on first use, as <see cref="GameLogJson.Readable"/>.</remarks>
    public static MapFileJson Readable =>
        field ??= new(new JsonSerializerOptions(Default.Options) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
}
