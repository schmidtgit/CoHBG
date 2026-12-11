using System.Globalization;
using CohBoardGame.Model.Content;
using CohBoardGame.Model.Hexes;

namespace CohBoardGame.Viewer.Board;

/// <summary>
/// Where hexes are drawn, in SVG units, in the proportions of the printed board (once calibrated against photos of it):
/// hex (0,0) is centred at (<see cref="OriginX"/>, <see cref="OriginY"/>), hexes are
/// <see cref="HexWidth"/> wide (flat side to flat side) and rows are <see cref="RowHeight"/> apart.
/// </summary>
public sealed record BoardLayout(
    double OriginX,
    double OriginY,
    double HexWidth,
    double RowHeight,
    double Width,
    double Height)
{
    /// <summary>"Across the Don", as a photo of the printed board (912 × 684 px).</summary>
    public static readonly BoardLayout AcrossTheDon = new(70.13, 54.55, 70.11, 57.57, 912, 684);

    /// <summary>"Moro River": the same panels as Across the Don (912 × 682 px).</summary>
    public static readonly BoardLayout MoroRiver = AcrossTheDon with { Height = 682 };

    /// <summary>"Trois Ponts", as the printed grid lines of a picture of it (686 × 513 px).</summary>
    public static readonly BoardLayout TroisPonts = new(25.8, 42.6, 52.48, 42.9, 686, 513);

    private static readonly Dictionary<string, BoardLayout> ByMap = new()
    {
        [Maps.AcrossTheDon.Id] = AcrossTheDon,
        [Maps.MoroRiver.Id] = MoroRiver,
        [Maps.TroisPonts.Id] = TroisPonts,
    };

    /// <summary>The printed map's layout, or for a map from a file (<see cref="MapFile"/>) one fitted to its hexes.</summary>
    public static BoardLayout For(MapEntry map) =>
        ByMap.TryGetValue(map.Id, out var layout) ? layout : Fit(map.Create().Tiles.Select(t => t.Coord));

    /// <summary>
    /// A layout around <paramref name="hexes"/>, hexes the size of the printed boards', with a small margin: for maps
    /// from files and the map editor.
    /// </summary>
    public static BoardLayout Fit(IEnumerable<HexCoord> hexes)
    {
        var list = hexes.ToList();
        if (list.Count == 0)
            list.Add(default);
        const double hexWidth = 70.11, rowHeight = 57.57, margin = 8;
        var across = list.Select(h => h.Q + h.R / 2.0).ToList();
        var (minX, maxX) = (across.Min() * hexWidth, across.Max() * hexWidth);
        var (minR, maxR) = (list.Min(h => h.R), list.Max(h => h.R));
        var corner = rowHeight / 1.5;
        return new BoardLayout(
            OriginX: margin + hexWidth / 2 - minX,
            OriginY: margin + corner - rowHeight * minR,
            HexWidth: hexWidth,
            RowHeight: rowHeight,
            Width: maxX - minX + hexWidth + 2 * margin,
            Height: rowHeight * (maxR - minR) + 2 * corner + 2 * margin);
    }

    /// <summary>Distance from a hex centre to its top corner.</summary>
    public double CornerRadius => RowHeight / 1.5;

    public (double X, double Y) Center(HexCoord hex) =>
        (OriginX + HexWidth * (hex.Q + hex.R / 2.0), OriginY + RowHeight * hex.R);

    /// <summary>Corner i of a pointy-top hex; side d runs from corner d to corner d+1 (same order as <see cref="HexDirection"/>).</summary>
    public (double X, double Y) Corner(HexCoord hex, int i)
    {
        var (x, y) = Center(hex);
        double hw = HexWidth / 2, s = CornerRadius;
        return (i % 6) switch
        {
            0 => (x + hw, y + s / 2),
            1 => (x + hw, y - s / 2),
            2 => (x, y - s),
            3 => (x - hw, y - s / 2),
            4 => (x - hw, y + s / 2),
            _ => (x, y + s),
        };
    }

    /// <summary>SVG polygon points, optionally shrunk towards the centre by <paramref name="inset"/> units.</summary>
    public string Polygon(HexCoord hex, double inset = 0) =>
        string.Join(" ", Enumerable.Range(0, 6).Select(i => Point(Inward(hex, Corner(hex, i), inset))));

    /// <summary>One side of the hex, moved <paramref name="inset"/> units inside it.</summary>
    public (double X1, double Y1, double X2, double Y2) Side(HexCoord hex, HexDirection side, double inset)
    {
        var a = Inward(hex, Corner(hex, (int)side), inset);
        var b = Inward(hex, Corner(hex, (int)side + 1), inset);
        return (a.X, a.Y, b.X, b.Y);
    }

    private (double X, double Y) Inward(HexCoord hex, (double X, double Y) p, double inset)
    {
        var (cx, cy) = Center(hex);
        var f = inset / (HexWidth / 2);
        return (p.X + (cx - p.X) * f, p.Y + (cy - p.Y) * f);
    }

    public static string F(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    private static string Point((double X, double Y) p) => $"{F(p.X)},{F(p.Y)}";
}
