using Bunit;
using CohBoardGame.Model.Content;
using CohBoardGame.Model.Hexes;
using CohBoardGame.Model.Map;
using CohBoardGame.Viewer.Board;
using CohBoardGame.Viewer.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace CohBoardGame.Viewer.Tests;

/// <summary>The map editor: a map's details and hexes, written as a map file.</summary>
public class MapEditorTests : BunitContext
{
    public MapEditorTests() => JSInterop.Mode = JSRuntimeMode.Loose;

    private static void Tool(IRenderedComponent<MapEditor> cut, string label) =>
        cut.FindAll("button.tool").First(b => b.TextContent == label).Click();

    private static void Tap(IRenderedComponent<MapEditor> cut, string hex) =>
        cut.Find($"polygon[data-hex='{hex}']:not(.zone)").Click();

    [Fact]
    public void A_map_made_in_the_editor_downloads_as_a_playable_map_file()
    {
        var cut = Render<MapEditor>();
        // A blank board shaped like Across the Don: 12 and 13 hexes a row.
        Assert.Equal(137, cut.FindAll("polygon.hex").Count);

        cut.Find("input[placeholder='e.g. Hill 192']").Input("Hill 192");
        cut.Find("textarea").Input("A ridge to hold.");
        cut.Find("select.map-theme").Change("Winter");
        Tool(cut, "Spawn 1");
        Tap(cut, "0,1");
        Tool(cut, "Spawn 2");
        Tap(cut, "12,1");
        Tool(cut, "Flag"); // Manpower + Victory picked to start with
        Tap(cut, "6,5");
        Tool(cut, "Water");
        Tap(cut, "6,0");
        Tool(cut, "Building");
        Tap(cut, "3,4");
        Tap(cut, "4,4");
        Tool(cut, "Join buildings");
        Tap(cut, "3,4");
        Tap(cut, "4,4");
        Tool(cut, "Red line");
        cut.Find("polygon.zone[data-hex='5,5'][data-side='East']").Click();
        Tool(cut, "Hexes");
        Tap(cut, "0,0"); // removed
        Assert.Contains("Ready to play", cut.Find(".output").TextContent);

        var download = JSInterop.SetupVoid("cohFiles.download", _ => true);
        cut.Find("button.download").Click();

        var call = Assert.Single(download.Invocations);
        Assert.Equal("hill-192.json", call.Arguments[0]); // the id from the name
        var entry = MapFile.FromJson((string)call.Arguments[1]!).ToEntry();
        Assert.Equal(("hill-192", "Hill 192", "A ridge to hold.", new ResourceAmounts(6, 6, 6), MapTheme.Winter), (entry.Id, entry.Name, entry.Description, entry.StartingStockpile, entry.Theme));
        var map = entry.Create();
        Assert.Equal(136, map.Tiles.Count);
        Assert.False(map.Contains(MapLibrary.At(0, 0)));
        Assert.Equal(MapLibrary.Team1, map[MapLibrary.At(0, 1)].SpawnArea);
        Assert.Equal(MapLibrary.Team2, map[MapLibrary.At(12, 1)].SpawnArea);
        Assert.Equal(new ResourceAmounts(Manpower: 1, Victory: 1), map[MapLibrary.At(6, 5)].ControlPoint!.Income);
        Assert.Equal(Terrain.Water, map[MapLibrary.At(6, 0)].Terrain);
        Assert.Equal(map[MapLibrary.At(3, 4)].BuildingId, map[MapLibrary.At(4, 4)].BuildingId); // one two-hex building
        Assert.True(map.IsImpassable(MapLibrary.At(5, 5), HexDirection.East));
        Assert.True(map.IsImpassable(MapLibrary.At(6, 5), HexDirection.West)); // the red line is on both hexes
    }

    [Fact]
    public void The_id_can_be_set_by_hand_and_must_be_a_valid_one()
    {
        var cut = Render<MapEditor>();
        cut.Find(".start-from select").Change("map:moro-river");
        cut.Find(".start-from button").Click();
        Assert.Equal("moro-river-edited", cut.Find("input.map-id").GetAttribute("placeholder"));

        cut.Find("input.map-id").Input("Bad Id!");
        Assert.Contains("The id \"Bad Id!\" must be lower case letters, digits and dashes.", cut.Find(".problems").TextContent);

        cut.Find("input.map-id").Input("river-2");
        var download = JSInterop.SetupVoid("cohFiles.download", _ => true);
        cut.Find("button.download").Click();
        var call = Assert.Single(download.Invocations);
        Assert.Equal("river-2.json", call.Arguments[0]);
        Assert.Equal("river-2", MapFile.FromJson((string)call.Arguments[1]!).Id);
    }

    [Fact]
    public void The_first_row_can_be_offset_and_a_bunker_is_its_own_tile()
    {
        var cut = Render<MapEditor>();
        cut.Find(".start-from select").Change("blank-equal");
        cut.Find(".start-from button").Click();
        Assert.Equal(143, cut.FindAll("polygon.hex").Count); // 11 rows of 13

        // Offset: the hexes move down a board row (rows 1–11), so the first row now starts half a hex further left.
        cut.Find(".offset input").Change(true);
        Assert.Contains("rows 1–11", cut.Find(".board-note").TextContent);
        Assert.Empty(cut.FindAll("polygon.hit[data-hex='0,0']"));
        Assert.NotNull(cut.Find("polygon.hit[data-hex='0,1']"));

        Tool(cut, "Bunker");
        Tap(cut, "5,6");
        Tool(cut, "Destroyed");
        Tap(cut, "7,6");
        Assert.Single(cut.FindAll("polygon.structure.bunker"));
        Assert.Single(cut.FindAll("polygon.structure.destroyed"));

        cut.Find("input[placeholder='e.g. Hill 192']").Input("Bunker Hill");
        Tool(cut, "Spawn 1");
        Tap(cut, "0,1");
        Tool(cut, "Spawn 2");
        Tap(cut, "12,11");
        Tool(cut, "Flag");
        Tap(cut, "6,5");
        var download = JSInterop.SetupVoid("cohFiles.download", _ => true);
        cut.Find("button.download").Click();
        var file = MapFile.FromJson((string)Assert.Single(download.Invocations).Arguments[1]!);
        Assert.Equal(1, file.Hexes.Min(h => MapLibrary.BoardPosition(h.Hex).Row));
        var map = file.ToGameMap();
        Assert.Equal(StructureKind.Bunker, map[MapLibrary.At(5, 6)].Structure);
        Assert.Equal(StructureKind.DestroyedBuilding, map[MapLibrary.At(7, 6)].Structure);
        // The offset first row sits half a hex left of the second: board row 1 is shifted left of row 2.
        var layout = BoardLayout.Fit(map.Tiles.Select(t => t.Coord));
        Assert.True(layout.Center(MapLibrary.At(0, 1)).X < layout.Center(MapLibrary.At(0, 2)).X);

        // Opening the file again keeps the offset.
        var again = Render<MapEditor>();
        again.FindComponent<Microsoft.AspNetCore.Components.Forms.InputFile>().UploadFiles(InputFileContent.CreateFromText(file.ToJson(), "bunker-hill.json"));
        Assert.True(again.Find(".offset input").HasAttribute("checked"));
        Assert.Equal(143, again.FindAll("polygon.hex").Count);
    }

    [Fact]
    public void Offsetting_rows_of_12_and_13_swaps_the_short_and_long_rows_and_back()
    {
        var cut = Render<MapEditor>(); // a blank board with a short first row, as Across the Don
        List<string> Board() => [.. cut.FindAll("polygon.hit").Select(p => p.GetAttribute("data-hex")!).Order()];
        var before = Board();
        Assert.Equal(137, before.Count);

        cut.Find(".offset input").Change(true);

        // A long first row from the left edge, as Trois Ponts: 13 hexes on rows 1, 3, ..., 12 on rows 2, 4, ...
        var rows = Board().GroupBy(h => int.Parse(h.Split(',')[1])).ToDictionary(g => g.Key, g => g.Select(h => int.Parse(h.Split(',')[0])).Order().ToList());
        Assert.Equal(Enumerable.Range(1, 11), rows.Keys.Order());
        Assert.All(rows.Where(r => r.Key % 2 == 1), r => Assert.Equal(Enumerable.Range(0, 13), r.Value));
        Assert.All(rows.Where(r => r.Key % 2 == 0), r => Assert.Equal(Enumerable.Range(0, 12), r.Value));

        cut.Find(".offset input").Change(false);
        Assert.Equal(before, Board());
    }

    [Fact]
    public void A_printed_map_is_a_starting_point_and_problems_are_listed()
    {
        var cut = Render<MapEditor>();
        Assert.Contains("The map needs a name.", cut.Find(".problems").TextContent);

        cut.Find(".start-from select").Change("map:trois-ponts");
        cut.Find(".start-from button").Click();

        Assert.Equal(138, cut.FindAll("polygon.hex").Count);
        Assert.Equal("Trois Ponts (edited)", cut.Find("input[placeholder='e.g. Hill 192']").GetAttribute("value"));
        Assert.Contains("Ready to play", cut.Find(".output").TextContent);
    }

    [Fact]
    public void The_editor_opens_at_question_mark_map_editor_and_debug_builds_link_to_it()
    {
        var nav = Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo("/?map-editor");
        var setup = Render<Home>();
        Assert.NotNull(setup.Find(".map-editor"));

        // Back (the same page, without the query) shows the setup screen again.
        nav.NavigateTo("/");
        Assert.Empty(setup.FindAll(".map-editor"));
        Assert.NotNull(setup.Find(".setup"));
#if DEBUG
        Assert.Equal("map-editor", setup.Find("a.editor-link").GetAttribute("href"));
#else
        Assert.Empty(setup.FindAll("a.editor-link"));
#endif
    }
}
