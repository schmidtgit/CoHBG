namespace CohBoardGame.Model.Hexes;

/// <summary>
/// A stretch of a centre-to-centre line: inside <see cref="Hex"/>, or, when <see cref="OtherHex"/> is set,
/// running exactly along the edge shared by <see cref="Hex"/> and <see cref="OtherHex"/>.
/// </summary>
public readonly record struct LineSection(HexCoord Hex, HexCoord? OtherHex = null)
{
    public bool IsAlongEdge => OtherHex is not null;
}

/// <summary>
/// Exact geometry of the straight line between two hex centres ("measure in a line from the center of
/// the unit's hex to the center of the target's hex", rulebook 5.6.1 / 5.6.2).
/// <para>
/// Everything is computed with integers in a scaled axial frame where a hex centre is (3q, 3r) and every
/// hex corner is an integer point. That frame is an affine image of the board, so straightness and
/// "does the line touch this corner / run along this edge" are preserved exactly, with no floating point.
/// </para>
/// </summary>
public static class HexGeometry
{
    // Corner offsets from a hex centre in the scaled frame. Corner i and corner i+1 bound side i
    // (the side facing HexDirection i). Corner 0 is the lower-right corner of a pointy-top hex.
    // In this frame the corners run clockwise: Cross(Corners[i], Corners[i+1]) < 0.
    private static readonly Vec[] Corners = [new(1, 1), new(2, -1), new(1, -2), new(-1, -1), new(-2, 1), new(-1, 2)];

    /// <summary>
    /// The sides of <paramref name="hex"/> that the line from its centre to the centre of
    /// <paramref name="toward"/> crosses or touches. Normally one side; two when the line leaves
    /// through a corner (it "barely touches" both). Empty when both are the same hex.
    /// </summary>
    public static HexDirectionSet SidesFacing(HexCoord hex, HexCoord toward)
    {
        if (hex == toward)
            return HexDirectionSet.None;

        var d = Scaled(toward - hex);
        var sides = HexDirectionSet.None;
        for (var i = 0; i < 6; i++)
        {
            // d lies in the closed sector between corner i and corner i+1.
            if (Cross(Corners[i], d) <= 0 && Cross(d, Corners[(i + 1) % 6]) <= 0)
                sides |= ((HexDirection)i).ToSet();
        }
        return sides;
    }

    /// <summary>
    /// The hexes whose interior the line from <paramref name="from"/> to <paramref name="to"/> passes
    /// through, in order (both endpoints included). A hex the line only touches at a corner, or only
    /// runs along the edge of, is not included.
    /// </summary>
    public static IReadOnlyList<HexCoord> InteriorPath(HexCoord from, HexCoord to) =>
        Trace(from, to).Where(s => !s.IsAlongEdge).Select(s => s.Hex).ToList();

    /// <summary>
    /// The line from <paramref name="from"/> to <paramref name="to"/> split into consecutive sections,
    /// each either inside one hex or running exactly along the edge between two hexes. Points where it
    /// only touches a corner are not sections.
    /// </summary>
    public static IReadOnlyList<LineSection> Trace(HexCoord from, HexCoord to)
    {
        if (from == to)
            return [new LineSection(from)];

        var p0 = Scaled(from);
        var d = Scaled(to) - p0;
        var candidates = Candidates(from, to);

        // Every parameter t in (0,1) at which the line meets a corner or crosses an edge.
        var cuts = new SortedSet<Fraction> { Fraction.Zero, Fraction.One };
        foreach (var hex in candidates)
        {
            var c = Scaled(hex);
            for (var i = 0; i < 6; i++)
            {
                var v = c + Corners[i];
                var w = c + Corners[(i + 1) % 6];
                var sv = Math.Sign(Cross(d, v - p0));
                var sw = Math.Sign(Cross(d, w - p0));

                if (sv == 0)
                {
                    var t = new Fraction(Dot(v - p0, d), Dot(d, d));
                    if (t > Fraction.Zero && t < Fraction.One)
                        cuts.Add(t);
                }

                if (sv * sw < 0)
                {
                    var e = w - v;
                    if (Math.Sign(Cross(e, p0 - v)) * Math.Sign(Cross(e, p0 + d - v)) < 0)
                        cuts.Add(new Fraction(Cross(v - p0, e), Cross(d, e)));
                }
            }
        }

        // Between consecutive cuts the line is either inside one hex or running along an edge.
        var sections = new List<LineSection>();
        Fraction? previous = null;
        foreach (var t in cuts)
        {
            if (previous is { } a)
            {
                var section = SectionAt(p0, d, Fraction.Midpoint(a, t), candidates);
                if (sections.Count == 0 || sections[^1] != section)
                    sections.Add(section);
            }
            previous = t;
        }
        return sections;
    }

    /// <summary>
    /// Where the point p0 + t·d lies: strictly inside one hex, or on the edge between two hexes.
    /// (Never a corner: every corner on the line is a cut, and t is the midpoint between cuts.)
    /// </summary>
    private static LineSection SectionAt(Vec p0, Vec d, Fraction t, IEnumerable<HexCoord> candidates)
    {
        // Point M = (mx, my) / md
        var md = (Int128)t.Den;
        var mx = p0.X * md + d.X * (Int128)t.Num;
        var my = p0.Y * md + d.Y * (Int128)t.Num;

        var onBoundaryOf = new List<HexCoord>(2);
        foreach (var hex in candidates)
        {
            var c = Scaled(hex);
            var strictlyInside = true;
            var outside = false;
            for (var i = 0; i < 6 && !outside; i++)
            {
                var v = c + Corners[i];
                var e = Corners[(i + 1) % 6] - Corners[i];
                var side = e.X * (my - v.Y * md) - e.Y * (mx - v.X * md);
                outside = side > 0;
                strictlyInside &= side < 0;
            }
            if (outside)
                continue;
            if (strictlyInside)
                return new LineSection(hex);
            onBoundaryOf.Add(hex);
        }

        if (onBoundaryOf.Count != 2)
            throw new InvalidOperationException($"Line point lies on {onBoundaryOf.Count} hex boundaries; expected an edge.");
        var (first, second) = (onBoundaryOf[0], onBoundaryOf[1]);
        return (first.Q, first.R).CompareTo((second.Q, second.R)) < 0
            ? new LineSection(first, second)
            : new LineSection(second, first);
    }

    /// <summary>
    /// A superset of the hexes the line can touch: hexes on the rounded line and their neighbours.
    /// (Any point of the line is within 1.65 centre-spacings of a rounded sample's centre, closer than
    /// the second ring at √3.)
    /// </summary>
    private static HashSet<HexCoord> Candidates(HexCoord a, HexCoord b)
    {
        var n = a.DistanceTo(b);
        var set = new HashSet<HexCoord>();
        for (var i = 0; i <= n; i++)
        {
            var t = (double)i / n;
            var h = Round(a.Q + (b.Q - a.Q) * t, a.R + (b.R - a.R) * t);
            set.Add(h);
            foreach (var nb in h.Neighbors())
                set.Add(nb);
        }
        return set;
    }

    private static HexCoord Round(double q, double r)
    {
        var s = -q - r;
        double rq = Math.Round(q), rr = Math.Round(r), rs = Math.Round(s);
        double dq = Math.Abs(rq - q), dr = Math.Abs(rr - r), ds = Math.Abs(rs - s);
        if (dq > dr && dq > ds) rq = -rr - rs;
        else if (dr > ds) rr = -rq - rs;
        return new HexCoord((int)rq, (int)rr);
    }

    private static Vec Scaled(HexCoord h) => new(3L * h.Q, 3L * h.R);
    private static long Cross(Vec a, Vec b) => a.X * b.Y - a.Y * b.X;
    private static long Dot(Vec a, Vec b) => a.X * b.X + a.Y * b.Y;

    private readonly record struct Vec(long X, long Y)
    {
        public static Vec operator +(Vec a, Vec b) => new(a.X + b.X, a.Y + b.Y);
        public static Vec operator -(Vec a, Vec b) => new(a.X - b.X, a.Y - b.Y);
    }

    /// <summary>Exact rational number, always reduced with a positive denominator.</summary>
    private readonly record struct Fraction : IComparable<Fraction>
    {
        public static readonly Fraction Zero = new(0, 1);
        public static readonly Fraction One = new(1, 1);

        public long Num { get; }
        public long Den { get; }

        public Fraction(long num, long den)
        {
            if (den == 0) throw new DivideByZeroException();
            if (den < 0) { num = -num; den = -den; }
            var g = (long)ulong.Max(1, Gcd((ulong)Math.Abs(num), (ulong)den));
            Num = num / g;
            Den = den / g;
        }

        public static Fraction Midpoint(Fraction a, Fraction b) =>
            new(a.Num * b.Den + b.Num * a.Den, 2 * a.Den * b.Den);

        public int CompareTo(Fraction other) => ((Int128)Num * other.Den).CompareTo((Int128)other.Num * Den);
        public static bool operator <(Fraction a, Fraction b) => a.CompareTo(b) < 0;
        public static bool operator >(Fraction a, Fraction b) => a.CompareTo(b) > 0;

        private static ulong Gcd(ulong a, ulong b)
        {
            while (b != 0) (a, b) = (b, a % b);
            return a;
        }
    }
}
