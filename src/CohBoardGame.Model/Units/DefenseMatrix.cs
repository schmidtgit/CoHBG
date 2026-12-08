namespace CohBoardGame.Model.Units;

/// <summary>The four damage types (rulebook 5.2). Each damage die deals one damage, except HE which is rolled.</summary>
public enum DamageType : byte
{
    AntiInfantry = 0,
    ArmorPiercing = 1,
    /// <summary>Rolled: miss 0, hit 1, crit 2.</summary>
    HighExplosive = 2,
    /// <summary>Guaranteed damage: cannot be reduced by Defense Dice, but still triggers Cover.</summary>
    Flame = 3,
}

/// <summary>One cell of the Resistance Defense Matrix.</summary>
public enum Resistance : byte
{
    /// <summary>Dash: no inherent defense.</summary>
    None = 0,
    /// <summary>Shield: one Defense Die per successful damage die of this type (per HE hit/crit, not per point).</summary>
    Resistant = 1,
    /// <summary>No-fire symbol: cannot be damaged by this type.</summary>
    Immune = 2,
}

/// <summary>The Resistance Defense Matrix (rulebook 5.5) and the Ice Matrix (10.4).</summary>
public static class DefenseMatrix
{
    /// <summary>Static Frontal Armor Defense dice for a heavy vehicle hit by AP inside its frontal arc (5.7).</summary>
    public const int FrontalArmorDice = 2;

    private const Resistance N = Resistance.None;
    private const Resistance R = Resistance.Resistant;
    private const Resistance X = Resistance.Immune;

    //                                          AI  AP  HE  Flame
    private static readonly Resistance[,] Units =
    {
        /* Infantry     */ { N, R, N, N },
        /* LightVehicle */ { R, N, R, N },
        /* HeavyVehicle */ { X, N, R, X }, // AP: no resistance, but Frontal Armor (static defense) instead
        /* Emplacement  */ { R, R, N, N },
    };

    private static readonly Resistance[] Buildings = [X, X, N, N];

    //                                         AI  AP  HE  Flame
    private static readonly int[,] IceDice =
    {
        /* Infantry     */ { 0, 1, 1, 0 },
        /* LightVehicle */ { 0, 1, 1, 2 },
        /* HeavyVehicle */ { 0, 1, 2, 2 },
        /* Emplacement  */ { 0, 1, 1, 1 },
    };

    public static Resistance For(UnitType target, DamageType damage) => Units[(int)target, (int)damage];

    /// <summary>Buildings only take damage from HE and Flame.</summary>
    public static Resistance ForBuilding(DamageType damage) => Buildings[(int)damage];

    /// <summary>
    /// "Relevant damage" for XP: damage that can hurt the target. (Flame vs a heavy vehicle on ice is the
    /// one exception, handled by the ice rules.)
    /// </summary>
    public static bool IsRelevant(UnitType target, DamageType damage) => For(target, damage) != Resistance.Immune;

    /// <summary>
    /// Dice rolled for an ice check when this damage type is assigned to a unit on an ice tile.
    /// The defender rolls only the highest count among the assigned types; any red face sinks the unit.
    /// </summary>
    public static int IceCheckDice(UnitType target, DamageType damage) => IceDice[(int)target, (int)damage];
}
