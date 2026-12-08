using static CohBoardGame.Model.Tests.TestData;

namespace CohBoardGame.Model.Tests;

public class GameStateTests
{
    private static GameState NewState() => new(Hexagon(4).AddBuilding(StructureKind.Building, H(2, 0)).Build());

    [Fact]
    public void New_units_start_at_full_health_and_weapon_teams_start_packed_up()
    {
        var s = NewState();
        var rifles = s.AddUnit(Riflemen, P1, Team1, H(0, 0));
        var mortar = s.AddUnit(MortarTeam, P1, Team1, H(1, 0));

        Assert.Equal(4, rifles.Health);
        Assert.Equal(UnitStatus.None, rifles.Status);
        Assert.True(mortar.Has(UnitStatus.NoFire));
        Assert.False(mortar.IsSetUp);
        Assert.Equal(rifles, s.HolderAt(H(0, 0)));
        Assert.NotEqual(rifles.Id, mortar.Id);
    }

    [Fact]
    public void Only_one_unit_may_hold_a_hex()
    {
        var s = NewState();
        s.AddUnit(Riflemen, P1, Team1, H(0, 0));
        Assert.Throws<InvalidOperationException>(() => s.AddUnit(Riflemen, P2, Team2, H(0, 0)));
    }

    [Fact]
    public void Moving_a_unit_frees_its_old_hex()
    {
        var s = NewState();
        var u = s.AddUnit(Riflemen, P1, Team1, H(0, 0));
        s.Put(u with { Hex = H(1, 0), CpSpent = 1 });
        Assert.Null(s.HolderAt(H(0, 0)));
        Assert.Equal(1, s.HolderAt(H(1, 0))!.CpSpent);
    }

    [Fact]
    public void An_assaulter_shares_the_hex_with_its_target()
    {
        var s = NewState();
        var defender = s.AddUnit(Riflemen, P2, Team2, H(1, 0));
        var attacker = s.AddUnit(Riflemen, P1, Team1, H(0, 0));
        s.Put(attacker.With(UnitStatus.Assaulting, true) with { Hex = H(1, 0) });

        Assert.Equal(defender.Id, s.HolderAt(H(1, 0))!.Id);
        Assert.Equal(attacker.Id, s.AssaulterAt(H(1, 0))!.Id);
        Assert.Equal(2, s.UnitsOn(H(1, 0)).Count());
        Assert.Null(s.HolderAt(H(0, 0)));

        var second = s.AddUnit(Riflemen, P1, Team1, H(0, 1));
        Assert.Throws<InvalidOperationException>(() => s.Put(second.With(UnitStatus.Assaulting, true) with { Hex = H(1, 0) }));
    }

    [Fact]
    public void Heavy_vehicles_must_have_a_facing()
    {
        var s = NewState();
        Assert.Throws<InvalidOperationException>(() => s.AddUnit(Sherman, P1, Team1, H(0, 0)));
        var tank = s.AddUnit(Sherman, P1, Team1, H(0, 0), HexDirection.East);
        Assert.Equal(2, tank.Stats.CpLimit); // Slow
    }

    [Fact]
    public void Passenger_rides_with_its_transport()
    {
        var s = NewState();
        var jeep = s.AddUnit(Jeep, P1, Team1, H(0, 0));
        var rifles = s.AddUnit(Riflemen, P1, Team1, H(0, 1));
        s.Put(rifles with { Hex = null, CarriedBy = jeep.Id });

        Assert.Null(s.HolderAt(H(0, 1)));
        Assert.Equal(rifles.Id, s.PassengerOf(jeep.Id)!.Id);

        s.Put(jeep with { Hex = H(-1, 0) });
        Assert.Equal(H(-1, 0), s.LocationOf(s[rifles.Id]));

        var other = s.AddUnit(Riflemen, P1, Team1, H(0, 1));
        Assert.Throws<InvalidOperationException>(() => s.Put(other with { Hex = null, CarriedBy = jeep.Id }));
        Assert.Throws<InvalidOperationException>(() => s.Remove(jeep.Id));

        s.Remove(rifles.Id);
        s.Remove(jeep.Id);
        Assert.Null(s.HolderAt(H(-1, 0)));
    }

    [Fact]
    public void Only_infantry_ride_and_only_in_transports()
    {
        var s = NewState();
        var jeep = s.AddUnit(Jeep, P1, Team1, H(0, 0));
        var tank = s.AddUnit(Sherman, P1, Team1, H(1, 0), HexDirection.East);
        var rifles = s.AddUnit(Riflemen, P1, Team1, H(0, 1));

        Assert.Throws<InvalidOperationException>(() => s.Put(rifles with { Hex = null, CarriedBy = tank.Id }));
        Assert.Throws<InvalidOperationException>(() => s.Put(tank with { Hex = null, CarriedBy = jeep.Id }));
        Assert.Throws<InvalidOperationException>(() => s.Put(rifles with { CarriedBy = jeep.Id })); // both on hex and carried
    }

    [Fact]
    public void Hex_state_is_sparse_and_default_means_untouched()
    {
        var s = NewState();
        Assert.Equal(default, s.HexAt(H(0, 0)));

        s.UpdateHex(H(0, 0), h => h with { BarbedWire = true, Controller = Team1 });
        Assert.True(s.HasBarbedWire(H(0, 0)));
        Assert.Single(s.ChangedHexes);

        s.UpdateHex(H(0, 0), h => h.WithoutBattlefieldDefenses() with { Controller = null });
        Assert.Empty(s.ChangedHexes);
    }

    [Fact]
    public void Destroyed_building_reads_as_destroyed()
    {
        var s = NewState();
        Assert.Equal(StructureKind.Building, s.StructureAt(H(2, 0)));
        s.UpdateHex(H(2, 0), h => h with { StructureDamage = 2, StructureDestroyed = true });
        Assert.Equal(StructureKind.DestroyedBuilding, s.StructureAt(H(2, 0)));
        Assert.Equal(1, s.StructureAt(H(2, 0)).CoverDice());
    }

    [Fact]
    public void Clone_is_independent()
    {
        var s = NewState();
        var u = s.AddUnit(Riflemen, P1, Team1, H(0, 0));
        var copy = s.Clone();

        copy.Put(u with { Hex = H(1, 0) });
        copy.UpdateHex(H(3, 0), h => h with { TankTrap = true });
        var added = copy.AddUnit(Riflemen, P2, Team2, H(-1, 0));

        Assert.Equal(H(0, 0), s[u.Id].Hex);
        Assert.False(s.HasTankTrap(H(3, 0)));
        Assert.False(s.TryGetUnit(added.Id, out _));
        Assert.Same(s.Map, copy.Map);
    }
}
