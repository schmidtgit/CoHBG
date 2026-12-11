using CohBoardGame.Model.Content;
using CohBoardGame.Model.Hexes;
using CohBoardGame.Model.Map;

namespace CohBoardGame.Model.Tests;

public class MapFileTests
{
    [Theory]
    [InlineData("across-the-don")]
    [InlineData("moro-river")]
    [InlineData("trois-ponts")]
    public void A_printed_map_written_as_a_file_reads_back_the_same(string id)
    {
        var entry = Maps.Named(id);
        var map = entry.Create();

        var file = MapFile.FromJson(MapFile.From(map, entry.Name, "A test.", entry.StartingStockpile).ToJson());
        var again = file.ToEntry();

        Assert.Equal((id, entry.Name, "A test.", entry.StartingStockpile), (again.Id, again.Name, again.Description, again.StartingStockpile));
        var read = again.Create();
        Assert.Equal(map.Tiles.Count, read.Tiles.Count);
        foreach (var tile in map.Tiles)
        {
            var other = read[tile.Coord];
            Assert.Equal((tile.Terrain, tile.Structure, tile.Edges, tile.PermanentTankTrap, tile.Ice, tile.SpawnArea, tile.ControlPoint?.Income),
                (other.Terrain, other.Structure, other.Edges, other.PermanentTankTrap, other.Ice, other.SpawnArea, other.ControlPoint?.Income));
            // Hexes of one building are one building again (the numbers themselves may differ).
            foreach (var neighbour in map.Neighbors(tile.Coord))
                Assert.Equal(tile.BuildingId is not null && tile.BuildingId == map[neighbour].BuildingId,
                    other.BuildingId is not null && other.BuildingId == read[neighbour].BuildingId);
        }
    }

    [Fact]
    public void The_file_writes_hexes_as_on_the_board_and_only_what_is_on_them()
    {
        var b = new MapBuilder("Two hexes");
        var (left, right) = (MapLibrary.At(0, 1), MapLibrary.At(1, 1));
        b.AddHex(left).AddHex(right);
        b.SetSpawnArea(MapLibrary.Team1, left).SetSpawnArea(MapLibrary.Team2, right);
        b.SetControlPoint(left, ResourceType.Fuel, ResourceType.Fuel);
        b.SetImpassable(left, HexDirection.East);
        b.SetCover(right, CoverLevel.Heavy, HexDirection.NorthWest);

        var json = MapFile.From(b.Build(), "Two hexes", null, new ResourceAmounts(6, 4, 4)).ToJson();

        Assert.Contains("\"format\": \"coh-board-game-map\"", json);
        Assert.Contains("\"id\": \"two-hexes\"", json);
        Assert.Contains("\"hex\": \"0,1\"", json);
        Assert.Contains("\"flag\": [\n        \"Fuel\",\n        \"Fuel\"\n      ]", json.Replace("\r", ""));
        Assert.Contains("\"redLines\"", json);
        Assert.Contains("\"heavyCover\"", json);
        Assert.DoesNotContain("\"water\"", json);
        Assert.DoesNotContain("\"description\"", json);
        Assert.Contains("\"startingResources\": {\n    \"manpower\": 6,\n    \"fuel\": 4,\n    \"munitions\": 4\n  }", json.Replace("\r", ""));
    }

    [Fact]
    public void A_map_without_a_name_spawns_or_flags_is_not_playable()
    {
        var file = new MapFile(MapFile.FormatName, MapFile.CurrentVersion, "", "", null, new MapResources(6, 6, -1),
            [new MapHex(MapLibrary.At(0, 0)) { Water = true, Structure = StructureKind.Building }]);

        var problems = file.Problems();

        Assert.Contains("The map needs a name.", problems);
        Assert.Contains("Starting resources cannot be negative.", problems);
        Assert.Contains("Team 1 has no spawn hexes.", problems);
        Assert.Contains("Team 2 has no spawn hexes.", problems);
        Assert.Contains("The map has no flags.", problems);
        Assert.Contains("Hex 0,0 is water and cannot hold a building.", problems);
        Assert.Throws<InvalidDataException>(file.ToGameMap);
    }

    [Theory]
    [InlineData("Across the Don", "across-the-don")]
    [InlineData("  Hill 192 – Night  ", "hill-192-night")]
    [InlineData("Saint-Lô!", "saint-l")]
    public void The_id_comes_from_the_name(string name, string id) => Assert.Equal(id, MapFile.IdFor(name));

    [Fact]
    public void Every_map_file_in_the_project_is_playable() => Assert.Empty(Maps.FileProblems);

    [Fact]
    public void The_theme_is_kept_and_a_file_without_one_is_forest()
    {
        var map = Maps.AcrossTheDon;
        var json = MapFile.From(map.Create(), "Snowy Don", null, map.StartingStockpile, MapTheme.Winter).ToJson();
        Assert.Contains("\"theme\": \"Winter\"", json);
        Assert.Equal(MapTheme.Winter, MapFile.FromJson(json).ToEntry().Theme);
        var without = System.Text.Json.Nodes.JsonNode.Parse(json)!.AsObject();
        Assert.True(without.Remove("theme"));
        Assert.Equal(MapTheme.Forest, MapFile.FromJson(without.ToJsonString()).Theme);
    }

    [Fact]
    public void A_bunker_from_a_file_is_a_bunker()
    {
        var b = new MapBuilder("Bunker");
        b.AddHex(MapLibrary.At(0, 0)).AddBuilding(StructureKind.Bunker, MapLibrary.At(0, 0));
        var read = MapFile.FromJson(MapFile.From(b.Build(), "Bunker", null, default).ToJson()).Draft();
        Assert.Equal(StructureKind.Bunker, read[MapLibrary.At(0, 0)].Structure);
        Assert.Equal(4, StructureKind.Bunker.DefaultHealth());
        Assert.Equal(StructureKind.Building.CoverDice(), StructureKind.Bunker.CoverDice());
    }
}
