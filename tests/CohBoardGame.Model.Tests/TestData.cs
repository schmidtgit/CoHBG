namespace CohBoardGame.Model.Tests;

/// <summary>Small unit profiles and maps shared by the tests.</summary>
internal static class TestData
{
    public static readonly PlayerId P1 = new(1);
    public static readonly PlayerId P2 = new(2);
    public static readonly TeamId Team1 = new(1);
    public static readonly TeamId Team2 = new(2);

    public static readonly UnitProfile Riflemen = new()
    {
        Name = "Riflemen",
        Type = UnitType.Infantry,
        BaseStats = new UnitStats { MaxHealth = 4, Range = 2, Attacks = [new(DamageType.AntiInfantry)], Wrenches = 1 },
    };

    public static readonly UnitProfile MortarTeam = new()
    {
        Name = "Mortar Team",
        Type = UnitType.Infantry,
        IsWeaponTeam = true,
        BaseStats = new UnitStats
        {
            MaxHealth = 3, Range = 5, MinRange = 2,
            Attacks = [new(DamageType.HighExplosive, Indirect: true)],
            Traits = UnitTraits.CannotSetUpInBuildings | UnitTraits.CannotSetUpInTransports,
        },
    };

    public static readonly UnitProfile Jeep = new()
    {
        Name = "Willys Jeep",
        Type = UnitType.LightVehicle,
        BaseStats = new UnitStats
        {
            MaxHealth = 2, Range = 2, Attacks = [new(DamageType.AntiInfantry)], SpeedDice = 1,
            Traits = UnitTraits.Transport | UnitTraits.Capture | UnitTraits.Reinforce,
        },
    };

    public static readonly UnitProfile Sherman = new()
    {
        Name = "M4A3 Sherman",
        Type = UnitType.HeavyVehicle,
        BaseStats = new UnitStats
        {
            MaxHealth = 6, Range = 3, Slow = 1,
            Attacks = [new(DamageType.ArmorPiercing), new(DamageType.AntiInfantry)],
        },
    };

    public static readonly UnitProfile MgBunker = new()
    {
        Name = "MG Bunker",
        Type = UnitType.Emplacement,
        BaseStats = new UnitStats { MaxHealth = 4, Range = 3, Attacks = [new(DamageType.AntiInfantry)], Traits = UnitTraits.MachineGun },
    };

    /// <summary>A hexagon-shaped board of the given radius around (0,0).</summary>
    public static MapBuilder Hexagon(int radius)
    {
        var b = new MapBuilder("test");
        for (var q = -radius; q <= radius; q++)
            for (var r = -radius; r <= radius; r++)
                if (new HexCoord(q, r).Length <= radius)
                    b.AddHex(new HexCoord(q, r));
        return b;
    }

    public static HexCoord H(int q, int r) => new(q, r);
}
