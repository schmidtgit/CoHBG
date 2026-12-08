using CohBoardGame.Model.Content;
using static CohBoardGame.Model.Tests.TestData;

namespace CohBoardGame.Model.Tests;

public class TransportTests
{
    private static GameState Board() => new(Hexagon(8).Build());

    [Fact]
    public void Infantry_get_into_an_own_adjacent_transport_for_one_cp()
    {
        var s = Board();
        var kubel = s.AddUnit(Wehrmacht.Kubelwagen, P2, Team2, H(1, 0));
        var gren = s.AddUnit(Wehrmacht.Grenadiers, P2, Team2, H(0, 0));

        var range = Movement.RangeOf(s, gren);
        Assert.Equal(1, range.Embarks[H(1, 0)]);
        Assert.False(range.Destinations.ContainsKey(H(1, 0)));
        Assert.Equal(2, range.Destinations[H(2, 0)]); // can still move through it

        var inside = Movement.Move(s, range, H(1, 0));
        Assert.Equal((null, kubel.Id, 1), (inside.Hex, inside.CarriedBy, inside.CpSpent));
        Assert.Equal(kubel.Id, s.HolderAt(H(1, 0))!.Id);
        Assert.Equal(inside.Id, s.PassengerOf(kubel.Id)!.Id);
        Assert.Null(s.HolderAt(H(0, 0)));
    }

    [Fact]
    public void Only_own_transports_with_room_can_be_entered()
    {
        var s = Board();
        s.AddUnit(UsForces.WillysJeep, P1, Team1, H(1, 0));          // enemy jeep
        var full = s.AddUnit(Wehrmacht.Kubelwagen, P2, Team2, H(-1, 0));
        s.AddPassenger(Wehrmacht.Grenadiers, P2, Team2, full.Id);
        s.AddUnit(Wehrmacht.SdKfz222, P2, Team2, H(0, 1));            // no Transport ability
        var gren = s.AddUnit(Wehrmacht.Grenadiers, P2, Team2, H(0, 0));

        var range = Movement.RangeOf(s, gren);
        Assert.Empty(range.Embarks);
        Assert.True(range.Assaults.ContainsKey(H(1, 0))); // the enemy jeep can only be assaulted
        Assert.Throws<InvalidOperationException>(() => s.AddPassenger(Wehrmacht.Grenadiers, P2, Team2, full.Id));
        Assert.Throws<InvalidOperationException>(() => s.AddPassenger(Wehrmacht.Grenadiers, P1, Team1, full.Id));
    }

    [Fact]
    public void Infantry_can_spawn_inside_and_ride_along_for_free()
    {
        var s = Board();
        var jeep = s.AddUnit(UsForces.WillysJeep, P1, Team1, H(0, 0));
        var rifles = s.AddPassenger(UsForces.Riflemen, P1, Team1, jeep.Id);

        Movement.Move(s, Movement.RangeOf(s, jeep), H(3, 0));
        Assert.Equal(H(3, 0), s.LocationOf(s[rifles.Id]));
        Assert.Equal(0, s[rifles.Id].CpSpent);
    }

    [Fact]
    public void Passengers_get_out_onto_an_adjacent_hex_for_one_cp_and_may_keep_moving()
    {
        var s = Board();
        var jeep = s.AddUnit(UsForces.WillysJeep, P1, Team1, H(0, 0));
        var rifles = s.AddPassenger(UsForces.Riflemen, P1, Team1, jeep.Id);

        var range = Movement.RangeOf(s, rifles);
        Assert.Equal(0, range.Destinations[H(0, 0)]);     // staying inside
        Assert.Equal(1, range.Destinations[H(1, 0)]);     // getting out
        Assert.Equal(3, range.Destinations[H(3, 0)]);
        Assert.Equal(37, range.Destinations.Count);

        var outside = Movement.Move(s, range, H(0, 1));
        Assert.Equal((H(0, 1), (UnitId?)null, 1), (outside.Hex!.Value, outside.CarriedBy, outside.CpSpent));
        Assert.Null(s.PassengerOf(jeep.Id));
    }

    [Fact]
    public void Passengers_cannot_be_targeted_but_fire_out_and_spot_as_a_separate_unit()
    {
        var s = Board();
        var jeep = s.AddUnit(UsForces.WillysJeep, P1, Team1, H(0, 0)) with { CpSpent = 3, SpeedDiceUsed = 1 };
        s.Put(jeep);
        var major = s.AddPassenger(UsForces.Major, P1, Team1, jeep.Id).Purchase(1); // sight 4
        s.Put(major);

        Assert.False(Transport.CanBeTargeted(major));
        Assert.True(Transport.CanBeTargeted(jeep));
        Assert.True(Attacks.CanFire(major));
        Assert.Contains(H(3, 0), Attacks.ThreatRange(s, Movement.RangeOf(s, major with { CpSpent = 3 })));
        Assert.Equal(H(0, 0).Within(4).Count(), Visibility.SeenByTeam(s, Team1).Count);
    }

    [Fact]
    public void Weapon_teams_cannot_set_up_or_fire_inside_a_transport()
    {
        var s = Board();
        var kubel = s.AddUnit(Wehrmacht.Kubelwagen, P2, Team2, H(0, 0));
        var mg = s.AddPassenger(Wehrmacht.Mg42Team, P2, Team2, kubel.Id);

        Assert.False(WeaponTeams.CanSetUp(s, mg));
        Assert.False(Attacks.CanFire(mg));
        var oneCpLeft = mg with { CpSpent = 2 }; // cannot both get out and set up
        s.Put(oneCpLeft);
        Assert.Empty(Attacks.ThreatRange(s, Movement.RangeOf(s, oneCpLeft)));

        s.Put(mg); // 3 CP: get out (1), move (1), set up (1), then range 3
        var threat = Attacks.ThreatRange(s, Movement.RangeOf(s, mg));
        Assert.Contains(H(5, 0), threat);
        Assert.DoesNotContain(H(6, 0), threat);
    }

    [Fact]
    public void Destroying_a_transport_destroys_its_passenger()
    {
        var s = Board();
        var kubel = s.AddUnit(Wehrmacht.Kubelwagen, P2, Team2, H(0, 0));
        var gren = s.AddPassenger(Wehrmacht.Grenadiers, P2, Team2, kubel.Id);

        var destroyed = Transport.Destroy(s, kubel.Id);
        Assert.Equal([kubel.Id, gren.Id], destroyed.Select(u => u.Id));
        Assert.Empty(s.Units);
    }
}
