using CohBoardGame.Model.Content;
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

public class MoroRiverTests
{
    private static readonly GameMap Map = Maps.MoroRiver.Create();
    private static readonly GameMap AcrossTheDon = Maps.AcrossTheDon.Create();

    /// <summary>180° rotation of the board.</summary>
    private static HexCoord Rotate(HexCoord hex)
    {
        var (col, row) = MapLibrary.BoardPosition(hex);
        return MapLibrary.At((row % 2 == 0 ? 11 : 12) - col, 10 - row);
    }

    private static HexCoord[] Row(int row, int from, int to) =>
        Enumerable.Range(from, to - from + 1).Select(col => MapLibrary.At(col, row)).ToArray();

    [Fact]
    public void Board_is_the_across_the_don_panels_with_its_own_flags_and_spawns()
    {
        Assert.Equal(6 * 12 + 5 * 13, Map.Tiles.Count);
        HexCoord[] uncovered = [MapLibrary.At(0, 3), MapLibrary.At(0, 7), MapLibrary.At(12, 5), MapLibrary.At(12, 7)];
        foreach (var tile in Map.Tiles)
        {
            var don = AcrossTheDon[tile.Coord];
            Assert.Equal(don.Terrain, tile.Terrain);
            Assert.Equal(don.Structure, tile.Structure);
            Assert.Equal(don.BuildingId, tile.BuildingId);
            Assert.Equal(don.PermanentTankTrap, tile.PermanentTankTrap);
            foreach (var side in HexDirections.All)
            {
                Assert.Equal(don.Edges.IsImpassable(side), tile.Edges.IsImpassable(side));
                if (!uncovered.Contains(tile.Coord))
                    Assert.Equal(don.Edges.Cover(side), tile.Edges.Cover(side));
            }
        }
        // Light cover hidden under Across the Don's spawn labels.
        Assert.Equal(CoverLevel.Light, Map.CoverOn(MapLibrary.At(0, 3), HexDirection.East));
        Assert.Equal(CoverLevel.Light, Map.CoverOn(MapLibrary.At(12, 7), HexDirection.West));
    }

    [Fact]
    public void Team_1_spawns_along_the_top_and_Team_2_along_the_bottom()
    {
        Assert.Equal(Row(0, 4, 11), Map.SpawnArea(MapLibrary.Team1).OrderBy(h => h.Q));
        Assert.Equal(Row(10, 0, 7), Map.SpawnArea(MapLibrary.Team2).OrderBy(h => h.Q));
        Assert.Equal(BoardSide.Top, Map.SpawnSide(MapLibrary.Team1));
        Assert.Equal(BoardSide.Bottom, Map.SpawnSide(MapLibrary.Team2));
        Assert.Equal(HexDirection.SouthWest, Map.TowardsEnemySpawn(MapLibrary.Team1));
        Assert.Equal(HexDirection.NorthEast, Map.TowardsEnemySpawn(MapLibrary.Team2));

        Assert.Equal(BoardSide.Left, AcrossTheDon.SpawnSide(MapLibrary.Team1));
        Assert.Equal(BoardSide.Right, AcrossTheDon.SpawnSide(MapLibrary.Team2));
        Assert.Equal(HexDirection.East, AcrossTheDon.TowardsEnemySpawn(MapLibrary.Team1));
        Assert.Equal(HexDirection.West, AcrossTheDon.TowardsEnemySpawn(MapLibrary.Team2));
    }

    [Fact]
    public void Flags_and_spawns_are_point_symmetric_except_one_fuel_munitions_flag()
    {
        Assert.Equal(12, Map.ControlPoints.Count());
        var total = Map.ControlPoints.Aggregate(default(ResourceAmounts), (sum, t) => sum + t.ControlPoint!.Income);
        Assert.Equal(new ResourceAmounts(Manpower: 6, Fuel: 6, Munitions: 6, Victory: 6), total);

        // As printed: Team 1's Fuel + Munitions flag is at (7,2), Team 2's at (4,7) rather than at the mirror image (4,8).
        HexCoord odd1 = MapLibrary.At(7, 2), odd2 = MapLibrary.At(4, 7);
        Assert.Equal(Map[odd1].ControlPoint, Map[odd2].ControlPoint);
        foreach (var tile in Map.Tiles.Where(t => t.Coord != odd1 && t.Coord != odd2 && Rotate(t.Coord) != odd1 && Rotate(t.Coord) != odd2))
        {
            var mirror = Map[Rotate(tile.Coord)];
            Assert.Equal(tile.ControlPoint, mirror.ControlPoint);
            Assert.Equal(tile.SpawnArea is null, mirror.SpawnArea is null);
        }
    }

    [Fact]
    public void Every_hex_infantry_can_stand_on_is_reachable_from_both_spawns()
    {
        var s = new GameState(Map);
        var standable = Map.Tiles.Where(t => t.Terrain != Terrain.Water).Select(t => t.Coord).ToHashSet();
        foreach (var team in new[] { MapLibrary.Team1, MapLibrary.Team2 })
        {
            var start = Map.SpawnArea(team).First();
            var seen = new HashSet<HexCoord> { start };
            var queue = new Queue<HexCoord>([start]);
            while (queue.Count > 0)
            {
                var hex = queue.Dequeue();
                foreach (var d in HexDirections.All)
                    if (Movement.CanStep(s, UnitType.Infantry, hex, d) && seen.Add(hex.Neighbor(d)))
                        queue.Enqueue(hex.Neighbor(d));
            }
            Assert.Equal(standable.Count, seen.Count);
        }
    }

    [Fact]
    public void Is_offered_with_its_starting_stockpile_and_vehicles_start_facing_the_enemy()
    {
        Assert.Contains(Maps.MoroRiver, Maps.All);
        Assert.Same(Maps.MoroRiver, Maps.Named("Moro River"));
        Assert.Same(Maps.MoroRiver, Maps.Named("moro-river"));
        Assert.Equal(new ResourceAmounts(Manpower: 4, Fuel: 2, Munitions: 3), Maps.MoroRiver.StartingStockpile); // owner's map file, 2026-12-12

        var game = new Game(GameSetup.Create(Maps.MoroRiver, Factions.Us, Factions.Wehrmacht));
        var sherman = Sandbox.Place(game, MapLibrary.Team1, UsForces.Sherman, MapLibrary.At(6, 0));
        Assert.Equal(HexDirection.SouthWest, sherman.Facing);
    }
}

public class TroisPontsTests
{
    private static readonly GameMap Map = Maps.TroisPonts.Create();

    /// <summary>180° rotation of the board: even rows are columns 0–12, odd rows 1–12.</summary>
    private static HexCoord Rotate(HexCoord hex)
    {
        var (col, row) = MapLibrary.BoardPosition(hex);
        return MapLibrary.At((row % 2 == 0 ? 12 : 13) - col, 10 - row);
    }

    private static HexCoord[] Row(int row, int from, int to) =>
        Enumerable.Range(from, to - from + 1).Select(col => MapLibrary.At(col, row)).ToArray();

    [Fact]
    public void Board_has_13_hexes_in_even_rows_from_the_left_edge_and_12_in_odd_rows()
    {
        Assert.Equal(6 * 13 + 5 * 12, Map.Tiles.Count);
        Assert.True(Map.Contains(MapLibrary.At(0, 0)));
        Assert.True(Map.Contains(MapLibrary.At(12, 10)));
        Assert.False(Map.Contains(MapLibrary.At(0, 1)));
        Assert.True(Map.Contains(MapLibrary.At(1, 1)));
        Assert.True(Map.Contains(MapLibrary.At(12, 9)));
        Assert.False(Map.Contains(MapLibrary.At(13, 9)));
    }

    [Fact]
    public void Team_1_spawns_along_the_top_and_Team_2_along_the_bottom()
    {
        Assert.Equal(Row(0, 0, 9), Map.SpawnArea(MapLibrary.Team1).OrderBy(h => h.Q));
        Assert.Equal(Row(10, 3, 12), Map.SpawnArea(MapLibrary.Team2).OrderBy(h => h.Q));
        Assert.Equal(BoardSide.Top, Map.SpawnSide(MapLibrary.Team1));
        Assert.Equal(BoardSide.Bottom, Map.SpawnSide(MapLibrary.Team2));
        Assert.Equal(HexDirection.SouthEast, Map.TowardsEnemySpawn(MapLibrary.Team1));
        Assert.Equal(HexDirection.NorthWest, Map.TowardsEnemySpawn(MapLibrary.Team2));
    }

    [Fact]
    public void Flags_and_spawns_are_point_symmetric_and_total_the_starting_stockpile()
    {
        Assert.Equal(12, Map.ControlPoints.Count());
        var total = Map.ControlPoints.Aggregate(default(ResourceAmounts), (sum, t) => sum + t.ControlPoint!.Income);
        Assert.Equal(new ResourceAmounts(Manpower: 6, Fuel: 4, Munitions: 4, Victory: 6), total);
        foreach (var tile in Map.Tiles)
        {
            var mirror = Map[Rotate(tile.Coord)];
            Assert.Equal(tile.ControlPoint, mirror.ControlPoint);
            Assert.Equal(tile.SpawnArea is null, mirror.SpawnArea is null);
        }
    }

    [Fact]
    public void Has_the_river_three_bridges_and_its_buildings()
    {
        HexCoord[] water = [MapLibrary.At(7, 2), MapLibrary.At(7, 3), MapLibrary.At(7, 7), MapLibrary.At(7, 8), MapLibrary.At(8, 10)];
        Assert.Equal(water.OrderBy(h => h.R).ThenBy(h => h.Q), Map.Tiles.Where(t => t.Terrain == Terrain.Water).Select(t => t.Coord).OrderBy(h => h.R).ThenBy(h => h.Q));
        foreach (var bridge in new[] { MapLibrary.At(8, 2), MapLibrary.At(6, 4), MapLibrary.At(8, 9) })
            Assert.Equal(Terrain.Open, Map[bridge].Terrain);
        Assert.Equal(6, Map.Tiles.Count(t => t.Structure == StructureKind.Building));
        Assert.Equal(StructureKind.DestroyedBuilding, Map[MapLibrary.At(3, 3)].Structure);
        Assert.Equal(StructureKind.DestroyedBuilding, Map[MapLibrary.At(10, 8)].Structure);
        Assert.DoesNotContain(Map.Tiles, t => t.PermanentTankTrap);

        // Red lines apply to both hexes.
        Assert.True(Map[MapLibrary.At(9, 1)].Edges.IsImpassable(HexDirection.SouthEast));
        Assert.True(Map[MapLibrary.At(9, 2)].Edges.IsImpassable(HexDirection.NorthWest));
        // Cover belongs to the hex it is drawn in.
        Assert.Equal(CoverLevel.Heavy, Map.CoverOn(MapLibrary.At(7, 1), HexDirection.West));
        Assert.Equal(CoverLevel.Light, Map.CoverOn(MapLibrary.At(12, 5), HexDirection.West));
    }

    [Fact]
    public void Every_hex_infantry_can_stand_on_is_reachable_from_both_spawns()
    {
        var s = new GameState(Map);
        var standable = Map.Tiles.Where(t => t.Terrain != Terrain.Water).Select(t => t.Coord).ToHashSet();
        foreach (var team in new[] { MapLibrary.Team1, MapLibrary.Team2 })
        {
            var start = Map.SpawnArea(team).First();
            var seen = new HashSet<HexCoord> { start };
            var queue = new Queue<HexCoord>([start]);
            while (queue.Count > 0)
            {
                var hex = queue.Dequeue();
                foreach (var d in HexDirections.All)
                    if (Movement.CanStep(s, UnitType.Infantry, hex, d) && seen.Add(hex.Neighbor(d)))
                        queue.Enqueue(hex.Neighbor(d));
            }
            Assert.Equal(standable.Count, seen.Count);
        }
    }

    [Fact]
    public void Is_offered_with_its_starting_stockpile_and_vehicles_start_facing_the_enemy()
    {
        Assert.Contains(Maps.TroisPonts, Maps.All);
        Assert.Same(Maps.TroisPonts, Maps.Named("Trois Ponts"));
        Assert.Same(Maps.TroisPonts, Maps.Named("trois-ponts"));
        Assert.Equal(new ResourceAmounts(Manpower: 4, Fuel: 2, Munitions: 3), Maps.TroisPonts.StartingStockpile); // owner's map file, 2026-12-12

        var game = new Game(GameSetup.Create(Maps.TroisPonts, Factions.Us, Factions.Wehrmacht));
        var sherman = Sandbox.Place(game, MapLibrary.Team1, UsForces.Sherman, MapLibrary.At(6, 0));
        Assert.Equal(HexDirection.SouthEast, sherman.Facing);
    }
}
