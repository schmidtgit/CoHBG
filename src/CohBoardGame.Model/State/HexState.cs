using CohBoardGame.Model.Hexes;

namespace CohBoardGame.Model.State;

/// <summary>
/// What can change on a hex during play. <c>default</c> means "nothing has happened here", so
/// <see cref="GameState"/> only stores hexes that differ from it.
/// </summary>
public readonly record struct HexState
{
    /// <summary>Constructed barbed wire: Infantry cannot enter. Destroyed by a heavy vehicle entering.</summary>
    public bool BarbedWire { get; init; }

    /// <summary>Constructed tank trap: vehicles cannot enter. (Printed ones are on the <see cref="Map.Tile"/>.)</summary>
    public bool TankTrap { get; init; }

    /// <summary>Sides covered by sandbags (Heavy Cover). Destroyed by a heavy vehicle entering.</summary>
    public HexDirectionSet Sandbags { get; init; }

    /// <summary>Damage the structure on this hex has taken.</summary>
    public int StructureDamage { get; init; }

    /// <summary>The building here has been destroyed and is now a Destroyed Building.</summary>
    public bool StructureDestroyed { get; init; }

    /// <summary>The team whose flag is on this control point.</summary>
    public TeamId? Controller { get; init; }

    /// <summary>Smoke (a commander ability) fills the hex until the round ends: see <see cref="Rules.Smoke"/>.</summary>
    public bool Smoke { get; init; }

    /// <summary>Barbed wire, tank traps and sandbags share 2 "flat" health and are removed together.</summary>
    public bool HasBattlefieldDefenses => BarbedWire || TankTrap || Sandbags != HexDirectionSet.None;

    public HexState WithoutBattlefieldDefenses() => this with { BarbedWire = false, TankTrap = false, Sandbags = HexDirectionSet.None };
}
