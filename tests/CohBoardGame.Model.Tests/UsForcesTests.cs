using CohBoardGame.Model.Content;
using static CohBoardGame.Model.Tests.TestData;

namespace CohBoardGame.Model.Tests;

public class UpgradeTests
{
    [Fact]
    public void Riflemen_choose_AP_or_AI_for_each_upgrade_and_buy_each_once()
    {
        var s = new GameState(Hexagon(3).Build());
        var rifles = s.AddUnit(UsForces.Riflemen, P1, Team1, H(0, 0));

        var upgraded = rifles.Purchase(slot: 0, option: 0).Purchase(slot: 1, option: 1); // XP: AP, Munitions: AI
        Assert.Equal([DamageType.AntiInfantry, DamageType.ArmorPiercing, DamageType.AntiInfantry],
            upgraded.Stats.Attacks.Select(a => a.Type));
        Assert.Equal(new[] { new PurchasedUpgrade(0, 0), new PurchasedUpgrade(1, 1) }, upgraded.PurchasedUpgrades.ToArray());
        Assert.Throws<InvalidOperationException>(() => upgraded.Purchase(0, 1));
        Assert.Single(rifles.Stats.Attacks); // the original is unchanged
    }

    [Fact]
    public void Upgrades_change_the_stats_the_rules_use()
    {
        var s = new GameState(Hexagon(6).Build());
        var major = s.AddUnit(UsForces.Major, P1, Team1, H(0, 0)).Purchase(1);
        s.Put(major);
        Assert.Equal(4, major.Stats.Sight);
        Assert.True(major.Stats.Has(UnitTraits.SpotsCamo));
        Assert.Equal(H(0, 0).Within(4).Count(), Visibility.SeenByTeam(s, Team1).Count);

        var mg = s.AddUnit(UsForces.MachineGunTeam, P1, Team1, H(3, 0)).Purchase(0); // Speed
        s.Put(mg);
        Assert.Equal(4, Movement.RangeOf(s, mg).Budget);
    }
}

public class UsForcesTests
{
    [Fact]
    public void Printed_board_stats()
    {
        Assert.Equal((4, 2, 1), (UsForces.Riflemen.BaseStats.MaxHealth, UsForces.Riflemen.BaseStats.Range, UsForces.Riflemen.BaseStats.Wrenches));
        Assert.Equal(new ResourceAmounts(Manpower: 4), UsForces.Riflemen.Cost);

        var mortar = UsForces.MortarTeam;
        Assert.True(mortar.IsWeaponTeam);
        Assert.Equal((3, 5, 2), (mortar.BaseStats.MaxHealth, mortar.BaseStats.Range, mortar.BaseStats.MinRange));
        Assert.True(mortar.BaseStats.Attacks.Single() is { Type: DamageType.HighExplosive, Indirect: true });

        var major = UsForces.Major;
        Assert.Equal((3, 3, 2, 3), (major.BaseStats.MaxHealth, major.BaseStats.Range, major.BaseStats.MinRange, major.Tier));
        Assert.Equal(2, major.BaseStats.Attacks.Count(a => a.Type == DamageType.HighExplosive));
        Assert.True(major.BaseStats.Has(UnitTraits.HeSplash | UnitTraits.RetreatPoint | UnitTraits.Reinforce));
        Assert.False(major.RequiresSetUp);
        Assert.Equal(1, major.MaxInPlay);

        Assert.All(UsForces.All, p => Assert.Equal(2, p.Upgrades.Length));
        Assert.Equal(3, UsForces.AtGun.Purchase().Stats.Attacks.Count(a => a.Type == DamageType.ArmorPiercing));
    }
}

file static class ProfileExtensions
{
    /// <summary>A fresh unit of this profile with its XP upgrade bought.</summary>
    public static Unit Purchase(this UnitProfile profile)
    {
        var s = new GameState(Hexagon(1).Build());
        return s.AddUnit(profile, P1, Team1, H(0, 0)).Purchase(0);
    }
}

public class WeaponTeamTests
{
    [Fact]
    public void Weapon_teams_spawn_packed_and_set_up_for_one_cp_facing_a_direction()
    {
        var s = new GameState(Hexagon(6).Build());
        var mg = s.AddUnit(UsForces.MachineGunTeam, P1, Team1, H(0, 0));
        Assert.False(Attacks.CanFire(mg));

        var setUp = WeaponTeams.SetUp(s, mg, HexDirection.East);
        Assert.True(setUp.IsSetUp && Attacks.CanFire(setUp));
        Assert.Equal(1, setUp.CpSpent);
        Assert.Equal([H(0, 0)], Movement.RangeOf(s, setUp).Destinations.Keys); // must pack up to move

        var packed = WeaponTeams.PackUp(s, setUp);
        Assert.Equal(2, packed.CpSpent);
        Assert.False(packed.IsSetUp);
        Assert.Equal(1, Movement.RangeOf(s, packed).Budget);
    }

    [Fact]
    public void Set_up_team_threatens_only_its_arc_unless_it_has_cp_to_turn()
    {
        var s = new GameState(Hexagon(8).Build());
        var mg = WeaponTeams.SetUp(s, s.AddUnit(UsForces.MachineGunTeam, P1, Team1, H(0, 0)), HexDirection.East);
        var exhausted = mg with { CpSpent = 3 };
        s.Put(exhausted);

        var threat = Attacks.ThreatRange(s, Movement.RangeOf(s, exhausted));
        Assert.Equal(1 + 3 + 5, threat.Count); // the arc at ranges 1, 2 and 3
        Assert.DoesNotContain(H(-1, 0), threat);

        s.Put(mg); // 2 CP left: pack up and set up facing anywhere
        Assert.Equal(H(0, 0).Within(3).Count() - 1, Attacks.ThreatRange(s, Movement.RangeOf(s, mg)).Count); // all but its own hex
    }

    [Fact]
    public void Packed_mortar_threatens_what_it_can_reach_after_moving_and_setting_up()
    {
        var s = new GameState(Hexagon(10).Build());
        var mortar = s.AddUnit(UsForces.MortarTeam, P1, Team1, H(0, 0));
        var threat = Attacks.ThreatRange(s, Movement.RangeOf(s, mortar));
        Assert.Equal(H(0, 0).Within(2 + 5).Count(), threat.Count); // 2 moves + 1 CP to set up, range 5
    }

    [Fact]
    public void Some_teams_cannot_set_up_in_buildings()
    {
        var s = new GameState(Hexagon(3).AddBuilding(StructureKind.Building, H(0, 0)).Build());
        var mortar = s.AddUnit(UsForces.MortarTeam, P1, Team1, H(0, 0));
        var mg = s.AddUnit(UsForces.MachineGunTeam, P1, Team1, H(1, 0));
        Assert.False(WeaponTeams.CanSetUp(s, mortar));
        Assert.True(WeaponTeams.CanSetUp(s, mg));
    }
}

public class WehrmachtTests
{
    [Fact]
    public void Both_factions_have_nine_units_with_distinct_counters()
    {
        Assert.Equal(9, UsForces.All.Count);
        Assert.Equal(9, Wehrmacht.All.Count);
        Assert.All(new[] { UsForces.All, Wehrmacht.All }, all =>
        {
            Assert.Equal(all.Count, all.Select(p => p.ShortName).Distinct().Count());
            Assert.Equal([3, 3, 3], all.GroupBy(p => p.Tier).Select(g => g.Count()));
        });
    }

    [Fact]
    public void Printed_board_stats()
    {
        var pzg = Wehrmacht.PanzerGrenadiers;
        Assert.Equal((5, 3), (pzg.BaseStats.MaxHealth, pzg.BaseStats.Range));
        Assert.Equal(new ResourceAmounts(Manpower: 5), pzg.Cost);

        var brummbar = Wehrmacht.Brummbar;
        Assert.Equal(2, brummbar.BaseStats.CpLimit); // Slow
        Assert.All(brummbar.BaseStats.Attacks, a => Assert.True(a is { Type: DamageType.HighExplosive, Fixed: true }));
        Assert.Equal(new ResourceAmounts(Manpower: 1, Fuel: 5), brummbar.Cost);
        Assert.Equal(1, brummbar.BaseStats.DefenseDice);

        Assert.Equal(2, Wehrmacht.PanzerIV.BaseStats.Attacks.Count(a => a is { Type: DamageType.ArmorPiercing, Fixed: false }));
        Assert.True(Wehrmacht.Mg42Team.IsWeaponTeam && Wehrmacht.Mg42Team.BaseStats.Has(UnitTraits.MachineGun));
    }

    [Fact]
    public void Brummbar_rolls_three_static_defense_dice_against_AP_from_the_front_and_one_from_the_side()
    {
        var stats = Wehrmacht.Brummbar.BaseStats;
        int StaticDiceVsAp(HexCoord attacker) =>
            stats.DefenseDice + (FiringArc.FrontalArmorApplies(H(0, 0), HexDirection.West, attacker) ? DefenseMatrix.FrontalArmorDice : 0);

        Assert.Equal(3, StaticDiceVsAp(H(-3, 0)));
        Assert.Equal(1, StaticDiceVsAp(H(0, -3)));
        Assert.Equal(1, StaticDiceVsAp(H(3, 0)));
    }

    [Fact]
    public void Panzer_grenadiers_can_buy_their_munitions_upgrade_twice()
    {
        var s = new GameState(Hexagon(2).Build());
        var pzg = s.AddUnit(Wehrmacht.PanzerGrenadiers, P2, Team2, H(0, 0)).Purchase(1).Purchase(2);
        Assert.Equal(3, pzg.Stats.Attacks.Count(a => a.Type == DamageType.ArmorPiercing));
    }

    [Fact]
    public void A_second_speed_die_gives_a_second_free_action()
    {
        var s = new GameState(Hexagon(6).Build());
        var kubel = s.AddUnit(Wehrmacht.Kubelwagen, P2, Team2, H(0, 0)).Purchase(1);
        s.Put(kubel);
        Assert.Equal(5, CommandPoints.Available(kubel));

        var moved = Movement.Move(s, Movement.RangeOf(s, kubel), H(3, 0));
        Assert.Equal((2, 1), (moved.SpeedDiceUsed, moved.CpSpent));
        Assert.Equal((0, 0), (CommandPoints.Refresh(moved).SpeedDiceUsed, CommandPoints.Refresh(moved).CpSpent));
    }

    [Fact]
    public void Fixed_guns_threaten_their_arc_and_turrets_everything()
    {
        var s = new GameState(Hexagon(8).Build());
        var brummbar = s.AddUnit(Wehrmacht.Brummbar, P2, Team2, H(0, 0), HexDirection.West) with { CpSpent = 2 };
        s.Put(brummbar);
        Assert.Equal(1 + 3 + 5, Attacks.ThreatRange(s, Movement.RangeOf(s, brummbar)).Count);

        var turning = brummbar with { CpSpent = 1 }; // one rotation or move: arcs of three facings
        s.Put(turning);
        Assert.True(Attacks.ThreatRange(s, Movement.RangeOf(s, turning)).Count > 9);

        var panzer = s.AddUnit(Wehrmacht.PanzerIV, P2, Team2, H(5, -3), HexDirection.West) with { CpSpent = 3 };
        s.Put(panzer);
        Assert.Equal(H(0, 0).Within(3).Count() - 1, Attacks.ThreatRange(s, Movement.RangeOf(s, panzer)).Count);
    }
}
