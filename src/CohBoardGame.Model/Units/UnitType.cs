namespace CohBoardGame.Model.Units;

/// <summary>The four unit types, given by the colour of the health heart (rulebook 2.3).</summary>
public enum UnitType : byte
{
    /// <summary>Green (G). Includes Weapon Teams (see <see cref="UnitProfile.IsWeaponTeam"/>).</summary>
    Infantry = 0,
    /// <summary>Yellow (Y).</summary>
    LightVehicle = 1,
    /// <summary>Red (R).</summary>
    HeavyVehicle = 2,
    /// <summary>Purple (P).</summary>
    Emplacement = 3,
}

/// <summary>Movement and combat rules that follow purely from the unit type.</summary>
public static class UnitTypeRules
{
    public static bool IsVehicle(this UnitType t) => t is UnitType.LightVehicle or UnitType.HeavyVehicle;

    /// <summary>Emplacements never move once constructed.</summary>
    public static bool CanMove(this UnitType t) => t != UnitType.Emplacement;

    /// <summary>Heavy vehicles always face a flat side; they move only forward/backward plus one rotation tick.</summary>
    public static bool HasPermanentFacing(this UnitType t) => t == UnitType.HeavyVehicle;

    /// <summary>Barbed wire stops Infantry (and Emplacements from being built there).</summary>
    public static bool BlockedByBarbedWire(this UnitType t) => t == UnitType.Infantry;

    /// <summary>Tank traps stop all vehicles.</summary>
    public static bool BlockedByTankTraps(this UnitType t) => t.IsVehicle();

    /// <summary>Only Infantry enter Buildings (including Destroyed Buildings).</summary>
    public static bool CanEnterStructures(this UnitType t) => t == UnitType.Infantry;

    /// <summary>A heavy vehicle entering a hex destroys sandbags and barbed wire there.</summary>
    public static bool CrushesDefenses(this UnitType t) => t == UnitType.HeavyVehicle;

    /// <summary>Only Infantry benefit from Cover (cover lines, sandbags, buildings).</summary>
    public static bool BenefitsFromCover(this UnitType t) => t == UnitType.Infantry;

    /// <summary>Only Infantry can be Pinned.</summary>
    public static bool CanBePinned(this UnitType t) => t == UnitType.Infantry;

    /// <summary>Infantry and Emplacements always capture; vehicles only with the Capture ability.</summary>
    public static bool AlwaysCaptures(this UnitType t) => t is UnitType.Infantry or UnitType.Emplacement;

    /// <summary>Heavy vehicles may assign each damage type to a different target.</summary>
    public static bool CanSplitDamage(this UnitType t) => t == UnitType.HeavyVehicle;

    /// <summary>Heavy vehicles get 2 static Defense Dice vs AP from inside their frontal arc.</summary>
    public static bool HasFrontalArmor(this UnitType t) => t == UnitType.HeavyVehicle;
}
