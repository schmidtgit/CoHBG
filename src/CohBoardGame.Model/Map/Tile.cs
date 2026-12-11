using CohBoardGame.Model.Hexes;

namespace CohBoardGame.Model.Map;

public enum Terrain : byte
{
    Open = 0,
    /// <summary>No unit can move through a water hex. (A footbridge is an open hex with a permanent tank trap.)</summary>
    Water = 1,
}

/// <summary>What stands on a hex. Only Infantry can enter any of these.</summary>
public enum StructureKind : byte
{
    None = 0,
    /// <summary>Standard building: 3 static Defense Dice, 2 health (full game).</summary>
    Building = 1,
    /// <summary>Destroyed building (purple lines): 1 static Defense Die, indestructible, always single-hex.</summary>
    DestroyedBuilding = 2,
    /// <summary>
    /// A printed bunker. Owner: for now it plays as a standard building (2 health, 3 cover dice); the rulebook's
    /// special building (4 health, +1 AP for Infantry inside against units outside) is not used.
    /// </summary>
    Bunker = 3,
    /// <summary>Special multi-hex building, indestructible (except the Terrain Pack 2 tower).</summary>
    Cathedral = 4,
}

public static class StructureKindExtensions
{
    /// <summary>Static Defense Dice for Infantry inside (5.6.1): 3 in a building, 1 in a destroyed one.</summary>
    public static int CoverDice(this StructureKind kind) => kind switch
    {
        StructureKind.None => 0,
        StructureKind.DestroyedBuilding => 1,
        _ => 3,
    };

    /// <summary>Starting health in the full game, or null if indestructible. A bunker plays as a building for now (owner).</summary>
    public static int? DefaultHealth(this StructureKind kind) => kind switch
    {
        StructureKind.Building => 2,
        StructureKind.Bunker => 2,
        _ => null,
    };
}

/// <summary>The four resources (token colours: Manpower yellow, Munitions red, Fuel green, Victory blue).</summary>
public enum ResourceType : byte
{
    Manpower = 0,
    Fuel = 1,
    Munitions = 2,
    Victory = 3,
}

/// <summary>An amount of each resource: an income, a cost or a stockpile.</summary>
public readonly record struct ResourceAmounts(int Manpower = 0, int Fuel = 0, int Munitions = 0, int Victory = 0)
{
    public int this[ResourceType type] => type switch
    {
        ResourceType.Manpower => Manpower,
        ResourceType.Fuel => Fuel,
        ResourceType.Munitions => Munitions,
        _ => Victory,
    };

    public static ResourceAmounts Of(ResourceType type, int amount = 1) => type switch
    {
        ResourceType.Manpower => new(Manpower: amount),
        ResourceType.Fuel => new(Fuel: amount),
        ResourceType.Munitions => new(Munitions: amount),
        _ => new(Victory: amount),
    };

    public static ResourceAmounts operator +(ResourceAmounts a, ResourceAmounts b) =>
        new(a.Manpower + b.Manpower, a.Fuel + b.Fuel, a.Munitions + b.Munitions, a.Victory + b.Victory);

    public static ResourceAmounts operator -(ResourceAmounts a, ResourceAmounts b) =>
        new(a.Manpower - b.Manpower, a.Fuel - b.Fuel, a.Munitions - b.Munitions, a.Victory - b.Victory);

    /// <summary>True if any resource is below zero.</summary>
    public bool IsNegative => Manpower < 0 || Fuel < 0 || Munitions < 0 || Victory < 0;

    public override string ToString()
    {
        var self = this;
        var parts = Enum.GetValues<ResourceType>().Where(t => self[t] != 0).Select(t => $"{self[t]} {t}");
        return string.Join(", ", parts) is { Length: > 0 } text ? text : "nothing";
    }
}

/// <summary>
/// A capture point (flag hex). The team whose flag is on it gains <see cref="Income"/> each Supply Phase:
/// one of each resource icon printed on the hex, so a hex with two Fuel icons gives 2 Fuel.
/// </summary>
public sealed record ControlPoint(ResourceAmounts Income)
{
    public static ControlPoint Of(params ResourceType[] icons) =>
        new(icons.Aggregate(default(ResourceAmounts), (sum, icon) => sum + ResourceAmounts.Of(icon)));
}

/// <summary>Everything printed on (or permanently placed on) one hex of the map. Immutable.</summary>
public sealed record Tile
{
    public required HexCoord Coord { get; init; }

    public Terrain Terrain { get; init; }

    public StructureKind Structure { get; init; }

    /// <summary>
    /// Hexes with the same id form one (multi-hex) building: no building lines between them, and no
    /// cover against attackers inside the same building. Null when <see cref="Structure"/> is None.
    /// </summary>
    public int? BuildingId { get; init; }

    /// <summary>The line printed on each side of this hex.</summary>
    public HexEdges Edges { get; init; }

    /// <summary>Printed tank trap (e.g. the wheel icon on Moro River): blocks vehicles, cannot be destroyed.</summary>
    public bool PermanentTankTrap { get; init; }

    /// <summary>Ice tile (snow maps): units attacked here make an ice check.</summary>
    public bool Ice { get; init; }

    public ControlPoint? ControlPoint { get; init; }

    /// <summary>The team whose Spawn Area (and therefore Retreat/Reinforcement Point) this hex is.</summary>
    public TeamId? SpawnArea { get; init; }
}
