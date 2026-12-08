using CohBoardGame.Model.Map;
using CohBoardGame.Model.Units;
using static CohBoardGame.Model.Units.DamageType;

namespace CohBoardGame.Model.Content;

/// <summary>Shorthands for the icons on Building Boards, so the faction files read like the boards.</summary>
internal static class BoardIcons
{
    // Attack dice. Turreted (curved arrow) is the default; Fixed is the straight arrow; Indirect the arc over HE/Flame.
    public static AttackDie AI => new(AntiInfantry);
    public static AttackDie AP => new(ArmorPiercing);
    public static AttackDie HE => new(HighExplosive);
    public static AttackDie Flame => new(DamageType.Flame);
    public static AttackDie Fixed(AttackDie die) => die with { Fixed = true };
    public static AttackDie Indirect(AttackDie die) => die with { Indirect = true };

    public static ResourceAmounts Manpower(int mp, int fuel = 0) => new(Manpower: mp, Fuel: fuel);

    // Upgrade effects
    public static UpgradeEffect Add(AttackDie die) => new() { Name = $"+1 {Describe(die)}", AddAttacks = [die] };
    public static UpgradeEffect Defense => new() { Name = "+1 Defense", AddDefenseDice = 1 };
    public static UpgradeEffect Speed => new() { Name = "Speed Die", AddSpeedDice = 1 };
    public static UpgradeEffect PlusRange => new() { Name = "+1 Range", AddRange = 1 };
    public static UpgradeEffect Splash => new() { Name = "HE Splash", AddTraits = UnitTraits.HeSplash };
    public static UpgradeEffect Camouflage => new() { Name = "Camouflage", AddTraits = UnitTraits.Camouflage };
    public static UpgradeEffect Reinforce => new() { Name = "Reinforce", AddTraits = UnitTraits.Reinforce };
    public static UpgradeEffect SightAndSpotsCamo => new() { Name = "+2 Sight, spots Camo", AddSight = 2, AddTraits = UnitTraits.SpotsCamo };
    public static UpgradeEffect Health => new() { Name = "+1 Health", AddHealth = 1 };
    public static UpgradeEffect Sight => new() { Name = "+1 Sight", AddSight = 1 };
    public static UpgradeEffect SightAndRange => new() { Name = "+1 Sight & Range", AddSight = 1, AddRange = 1 };
    public static UpgradeEffect RemoveSlow => new() { Name = "Remove Slow", AddSlow = -1 };
    public static UpgradeEffect HeroicSacrifice => new() { Name = "Heroic Sacrifice", AddTraits = UnitTraits.HeroicSacrifice };
    public static UpgradeEffect CloseRangeFirepower => new() { Name = "Close Range Firepower", AddAttacks = [CloseRange] };

    /// <summary>Close Range Firepower: AI at range 1 and in Assaults.</summary>
    public static AttackDie CloseRange => new(AntiInfantry, CloseRange: true);

    /// <summary>An upgrade whose effect the rules model does not apply; it is only recorded.</summary>
    public static UpgradeEffect Note(string name) => new() { Name = name };

    public static UnitUpgrade Xp(int cost, params UpgradeEffect[] options) => new(UpgradeKind.Experience, cost, options);
    public static UnitUpgrade Munitions(int cost, params UpgradeEffect[] options) => new(UpgradeKind.Munitions, cost, options);

    private static string Describe(AttackDie die)
    {
        var name = die.Type switch
        {
            AntiInfantry => "AI",
            ArmorPiercing => "AP",
            HighExplosive => "HE",
            _ => "Flame",
        };
        return die.Indirect ? $"indirect {name}" : die.Fixed ? $"fixed {name}" : name;
    }
}
