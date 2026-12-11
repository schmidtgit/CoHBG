using CohBoardGame.Model.Map;
using CohBoardGame.Model.Units;

namespace CohBoardGame.Model.Content;

/// <summary>
/// A Tier Building Board. Tier 1 is built at the start; the others are bought in order. For OKW the building is an
/// <see cref="Emplacement"/> on the map, converted from a supply truck.
/// </summary>
public sealed record TierBuilding(int Tier, string Name, ResourceAmounts Cost, UnitProfile? Emplacement = null);

/// <summary>An army: its Tier Buildings and the units on them.</summary>
public sealed record Faction(string Name, IReadOnlyList<TierBuilding> Buildings, IReadOnlyList<UnitProfile> Units)
{
    public TierBuilding Building(int tier) => Buildings.Single(b => b.Tier == tier);

    public override string ToString() => Name;
}

/// <summary>A playable map, and the stockpile each player starts with on it (from the Mission Booklet).</summary>
public sealed record MapEntry(string Id, string Name, Func<GameMap> Create, ResourceAmounts StartingStockpile)
{
    /// <summary>A line or two about the map, for the setup screen (null: none).</summary>
    public string? Description { get; init; }

    /// <summary>The map's look: forest, winter or desert (not used in play yet).</summary>
    public MapTheme Theme { get; init; } = MapTheme.Forest;

    public override string ToString() => Name;
}

public static class Factions
{
    /// <summary>Every faction's Tier 2 building costs 1 Manpower + 2 Fuel.</summary>
    public static readonly ResourceAmounts Tier2Cost = new(Manpower: 1, Fuel: 2);

    /// <summary>Every faction's Tier 3 building costs 1 Manpower + 3 Fuel (and needs Tier 2 first).</summary>
    public static readonly ResourceAmounts Tier3Cost = new(Manpower: 1, Fuel: 3);

    public static readonly Faction Us = new(UsForces.Faction,
    [
        new TierBuilding(1, "US Headquarters", default),
        new TierBuilding(2, "Company Command Post", Tier2Cost),
        new TierBuilding(3, "Battalion Command Post", Tier3Cost),
    ], UsForces.All);

    public static readonly Faction Wehrmacht = new(Content.Wehrmacht.Faction,
    [
        new TierBuilding(1, "Wehrmacht Headquarters", default),
        new TierBuilding(2, "Panzergrenadier Kompanie", Tier2Cost),
        new TierBuilding(3, "Panzer Korps", Tier3Cost),
    ], Content.Wehrmacht.All);

    public static readonly Faction British = new(Content.British.Faction,
    [
        new TierBuilding(1, "British Headquarters", default),
        new TierBuilding(2, "Platoon Command Post", Tier2Cost),
        new TierBuilding(3, "Company Command Post", Tier3Cost),
    ], Content.British.All);

    public static readonly Faction Soviet = new(Content.Soviet.Faction,
    [
        new TierBuilding(1, "Soviet Headquarters", default),
        new TierBuilding(2, "Support Kampaneye", Tier2Cost),
        new TierBuilding(3, "Armor Kampaneye", Tier3Cost),
    ], Content.Soviet.All);

    /// <summary>OKW builds Tier 2 and 3 by converting an SWS Supply Truck into the building's emplacement.</summary>
    public static readonly Faction Okw = new(Content.Okw.Faction,
    [
        new TierBuilding(1, "Oberkommando West HQ", default),
        new TierBuilding(2, "OKW Battlegroup", Tier2Cost, Content.Okw.Battlegroup),
        new TierBuilding(3, "Schwerer Panzer HQ", Tier3Cost, Content.Okw.SchwererPanzerHq),
    ], Content.Okw.All);

    public static readonly Faction Dak = new(Content.Dak.Faction,
    [
        new TierBuilding(1, "DAK Headquarters", default),
        new TierBuilding(2, "DAK Mechanized Kompanie", Tier2Cost),
        new TierBuilding(3, "DAK Panzerarmee Kommand", Tier3Cost),
    ], Content.Dak.All);

    public static readonly IReadOnlyList<Faction> All = [Us, Wehrmacht, British, Soviet, Okw, Dak];
}

public static class Maps
{
    public static readonly MapEntry AcrossTheDon = new("across-the-don", "Across the Don", Shared(MapLibrary.AcrossTheDon),
        new ResourceAmounts(Manpower: 6, Fuel: 6, Munitions: 6));

    public static readonly MapEntry MoroRiver = new("moro-river", "Moro River", Shared(MapLibrary.MoroRiver),
        new ResourceAmounts(Manpower: 6, Fuel: 6, Munitions: 6));

    public static readonly MapEntry TroisPonts = new("trois-ponts", "Trois Ponts", Shared(MapLibrary.TroisPonts),
        new ResourceAmounts(Manpower: 6, Fuel: 4, Munitions: 4));

    /// <summary>Maps never change, so every game can share one (and the sight-line caches built for it).</summary>
    private static Func<GameMap> Shared(Func<GameMap> build)
    {
        var map = new Lazy<GameMap>(build);
        return () => map.Value;
    }

    /// <summary>The printed maps transcribed in <see cref="MapLibrary"/>.</summary>
    public static readonly IReadOnlyList<MapEntry> Printed = [AcrossTheDon, MoroRiver, TroisPonts];

    private static readonly (IReadOnlyList<MapEntry> Maps, IReadOnlyList<string> Problems) Files = MapFile.Embedded(Printed.Select(m => m.Id));

    /// <summary>Every map: the printed ones, then the map files in <c>Content/Maps</c> (see <see cref="MapFile"/>).</summary>
    public static readonly IReadOnlyList<MapEntry> All = [.. Printed, .. Files.Maps];

    /// <summary>Map files in <c>Content/Maps</c> that were left out, and why.</summary>
    public static IReadOnlyList<string> FileProblems => Files.Problems;

    /// <summary>The map with this id or name, in any case: "moro-river" or "Moro River".</summary>
    public static MapEntry Named(string idOrName) =>
        All.FirstOrDefault(m => m.Id.Equals(idOrName, StringComparison.OrdinalIgnoreCase) || m.Name.Equals(idOrName, StringComparison.OrdinalIgnoreCase))
        ?? throw new ArgumentException($"Unknown map \"{idOrName}\": use {string.Join(", ", All.Select(m => m.Id))}.");
}
