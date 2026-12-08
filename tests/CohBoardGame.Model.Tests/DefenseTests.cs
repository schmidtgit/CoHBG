namespace CohBoardGame.Model.Tests;

public class DefenseTests
{
    [Theory]
    // Rulebook 5.5 Resistance Defense Matrix
    [InlineData(UnitType.Infantry, DamageType.AntiInfantry, Resistance.None)]
    [InlineData(UnitType.Infantry, DamageType.ArmorPiercing, Resistance.Resistant)]
    [InlineData(UnitType.Infantry, DamageType.HighExplosive, Resistance.None)]
    [InlineData(UnitType.Infantry, DamageType.Flame, Resistance.None)]
    [InlineData(UnitType.LightVehicle, DamageType.AntiInfantry, Resistance.Resistant)]
    [InlineData(UnitType.LightVehicle, DamageType.ArmorPiercing, Resistance.None)]
    [InlineData(UnitType.LightVehicle, DamageType.HighExplosive, Resistance.Resistant)]
    [InlineData(UnitType.LightVehicle, DamageType.Flame, Resistance.None)]
    [InlineData(UnitType.HeavyVehicle, DamageType.AntiInfantry, Resistance.Immune)]
    [InlineData(UnitType.HeavyVehicle, DamageType.ArmorPiercing, Resistance.None)]
    [InlineData(UnitType.HeavyVehicle, DamageType.HighExplosive, Resistance.Resistant)]
    [InlineData(UnitType.HeavyVehicle, DamageType.Flame, Resistance.Immune)]
    [InlineData(UnitType.Emplacement, DamageType.AntiInfantry, Resistance.Resistant)]
    [InlineData(UnitType.Emplacement, DamageType.ArmorPiercing, Resistance.Resistant)]
    [InlineData(UnitType.Emplacement, DamageType.HighExplosive, Resistance.None)]
    [InlineData(UnitType.Emplacement, DamageType.Flame, Resistance.None)]
    public void Resistance_matrix_matches_the_rulebook(UnitType target, DamageType damage, Resistance expected)
    {
        Assert.Equal(expected, DefenseMatrix.For(target, damage));
    }

    [Fact]
    public void Buildings_only_take_HE_and_flame()
    {
        Assert.Equal(Resistance.Immune, DefenseMatrix.ForBuilding(DamageType.AntiInfantry));
        Assert.Equal(Resistance.Immune, DefenseMatrix.ForBuilding(DamageType.ArmorPiercing));
        Assert.Equal(Resistance.None, DefenseMatrix.ForBuilding(DamageType.HighExplosive));
        Assert.Equal(Resistance.None, DefenseMatrix.ForBuilding(DamageType.Flame));
    }

    [Fact]
    public void Ice_matrix_matches_the_rulebook()
    {
        int[,] expected = { { 0, 1, 1, 0 }, { 0, 1, 1, 2 }, { 0, 1, 2, 2 }, { 0, 1, 1, 1 } };
        foreach (var t in Enum.GetValues<UnitType>())
            foreach (var d in Enum.GetValues<DamageType>())
                Assert.Equal(expected[(int)t, (int)d], DefenseMatrix.IceCheckDice(t, d));
    }

    [Fact]
    public void Damage_die_odds()
    {
        Assert.Equal(6, DamageDie.Faces.Distinct().Count());
        Assert.Equal(4, DamageDie.Faces.Count(DamageDie.BlocksDamage));     // 2/3 defense success
        Assert.Equal(2, DamageDie.Faces.Count(DamageDie.SinksOnIce));
        Assert.Equal(5, DamageDie.Faces.Sum(DamageDie.HighExplosiveDamage)); // E[HE] = 5/6
        Assert.Equal(2, DamageDie.Faces.Count(f => DamageDie.HighExplosiveDamage(f) == 0));
        Assert.Equal(1, DamageDie.Faces.Count(f => DamageDie.HighExplosiveDamage(f) == 2));
    }
}
