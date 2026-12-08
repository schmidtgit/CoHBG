using static CohBoardGame.Model.Tests.TestData;

namespace CohBoardGame.Model.Tests;

public class MapTests
{
    [Fact]
    public void Rectangle_has_columns_times_rows_hexes()
    {
        var map = MapBuilder.Rectangle("moro", 10, 8).Build();
        Assert.Equal(80, map.Tiles.Count);
        Assert.True(map.Contains(HexCoord.FromOffset(9, 7)));
        Assert.False(map.Contains(HexCoord.FromOffset(10, 7)));
    }

    [Fact]
    public void Cover_is_drawn_in_one_hex_only()
    {
        var map = Hexagon(2)
            .SetCover(H(0, 0), CoverLevel.Heavy, HexDirection.East, HexDirection.NorthEast)
            .SetCover(H(1, 0), CoverLevel.Light, HexDirection.West)
            .Build();

        Assert.Equal(CoverLevel.Heavy, map.CoverOn(H(0, 0), HexDirection.East));
        Assert.Equal(CoverLevel.Heavy, map.CoverOn(H(0, 0), HexDirection.NorthEast));
        Assert.Equal(CoverLevel.Light, map.CoverOn(H(1, 0), HexDirection.West));
        Assert.Equal(CoverLevel.None, map.CoverOn(H(1, -1), HexDirection.SouthWest));
        Assert.False(map.IsImpassable(H(0, 0), HexDirection.East));
    }

    [Fact]
    public void Red_lines_are_always_on_both_hexes()
    {
        var map = Hexagon(2).SetImpassable(H(0, 0), HexDirection.NorthEast).Build();
        Assert.True(map.IsImpassable(H(0, 0), HexDirection.NorthEast));
        Assert.True(map.IsImpassable(H(1, -1), HexDirection.SouthWest));
        Assert.False(map.IsImpassable(H(0, 0), HexDirection.East));

        var cleared = Hexagon(2).SetImpassable(H(0, 0), HexDirection.NorthEast).RemoveImpassable(H(1, -1), HexDirection.SouthWest).Build();
        Assert.False(cleared.IsImpassable(H(0, 0), HexDirection.NorthEast));
    }

    [Fact]
    public void A_side_can_have_cover_and_a_red_line()
    {
        // e.g. a river bank: heavy cover facing the river, which cannot be crossed.
        var map = Hexagon(2)
            .SetCover(H(0, 0), CoverLevel.Heavy, HexDirection.East)
            .SetImpassable(H(0, 0), HexDirection.East)
            .Build();
        Assert.Equal(CoverLevel.Heavy, map.CoverOn(H(0, 0), HexDirection.East));
        Assert.True(map.IsImpassable(H(0, 0), HexDirection.East));
        Assert.Equal(CoverLevel.None, map.CoverOn(H(1, 0), HexDirection.West));
    }

    [Fact]
    public void One_sided_red_line_is_rejected()
    {
        // The neighbour did not exist yet when the line was drawn.
        var builder = new MapBuilder("x").AddHex(H(0, 0)).SetImpassable(H(0, 0), HexDirection.East).AddHex(H(1, 0));
        Assert.Throws<InvalidOperationException>(() => builder.Build());
    }

    [Fact]
    public void Multi_hex_building_shares_one_id_but_destroyed_buildings_never_do()
    {
        var map = Hexagon(3)
            .AddBuilding(StructureKind.Building, H(0, 0), H(1, 0))
            .AddBuilding(StructureKind.Building, H(-2, 0))
            .AddBuilding(StructureKind.DestroyedBuilding, H(0, 2), H(1, 2))
            .Build();

        Assert.Equal(map[H(0, 0)].BuildingId, map[H(1, 0)].BuildingId);
        Assert.NotEqual(map[H(0, 0)].BuildingId, map[H(-2, 0)].BuildingId);
        Assert.NotEqual(map[H(0, 2)].BuildingId, map[H(1, 2)].BuildingId);
        Assert.Null(map[H(0, 1)].BuildingId);
    }

    [Fact]
    public void Map_features_are_stored_on_tiles()
    {
        var map = Hexagon(3)
            .SetControlPoint(H(1, 1), ResourceType.Fuel, ResourceType.Fuel)
            .SetSpawnArea(Team1, H(-3, 0), H(-3, 1))
            .SetPermanentTankTrap(H(2, 0))
            .SetIce(H(0, -1))
            .Build();

        Assert.Equal(new ResourceAmounts(Fuel: 2), map[H(1, 1)].ControlPoint!.Income);
        Assert.Equal([H(-3, 0), H(-3, 1)], map.SpawnArea(Team1).OrderBy(h => h.R));
        Assert.Empty(map.SpawnArea(Team2));
        Assert.True(map[H(2, 0)].PermanentTankTrap);
        Assert.True(map[H(0, -1)].Ice);
    }

    [Fact]
    public void Invalid_maps_are_rejected()
    {
        Assert.Throws<InvalidOperationException>(() =>
            Hexagon(1).SetWater(H(0, 0)).AddBuilding(StructureKind.Building, H(0, 0)).Build());
        Assert.Throws<ArgumentException>(() => Hexagon(1).SetWater(H(5, 5)));
    }
}
