namespace CohBoardGame.Model.Dice;

/// <summary>The six faces of the white Damage Die. Red faces are SpentSpeed and Flame.</summary>
public enum DieFace : byte
{
    SpentSpeed = 0,
    Flame = 1,
    AntiInfantry = 2,
    ArmorPiercing = 3,
    Speed = 4,
    HighExplosive = 5,
}

/// <summary>
/// The white Damage Die is used for HE rolls, Defense rolls and ice checks (rulebook 5.3, 5.4, 10.4).
/// Each face has probability 1/6.
/// </summary>
public static class DamageDie
{
    public static readonly IReadOnlyList<DieFace> Faces =
    [
        DieFace.SpentSpeed, DieFace.Flame, DieFace.AntiInfantry,
        DieFace.ArmorPiercing, DieFace.Speed, DieFace.HighExplosive,
    ];

    public static bool IsRed(DieFace face) => face is DieFace.SpentSpeed or DieFace.Flame;

    /// <summary>HE roll: red = miss (0), black = hit (1), green HE = crit (2).</summary>
    public static int HighExplosiveDamage(DieFace face) => face switch
    {
        DieFace.SpentSpeed or DieFace.Flame => 0,
        DieFace.HighExplosive => 2,
        _ => 1,
    };

    /// <summary>Defense roll: green and black faces block one damage.</summary>
    public static bool BlocksDamage(DieFace face) => !IsRed(face);

    /// <summary>Ice check: a red face sinks the unit.</summary>
    public static bool SinksOnIce(DieFace face) => IsRed(face);

    /// <summary>Turn-order roll: green symbols win, black symbols break ties.</summary>
    public static bool IsGreen(DieFace face) => face == DieFace.HighExplosive;
}
