namespace DcsFront;

/// Threat grid for the planned segment, local to it: the box spans the endpoints of the segment plus margin, so A*
/// works on every map (a fixed global box clamped points outside to its edge and turned routes
/// on other maps into detours around the map).
/// Radar ranges depend on height (altitude band) and bearing (terrain masking, effective range per ECE-495);
/// IR systems have a flat band, no horizon.
internal sealed class ThreatGrid
{
    const int B = 24;   // bearing directions of the masking table
    /// The grid box spans the endpoints of the segment plus this margin: covers CAS hold points (46 km), circle and
    /// breakout distances (25-30 km) and detours around SAM belts. What lies further from the segment line is not part of the planning.
    public const double Margin = 150_000;
    /// Grid cell edge: the A* lattice step, also the tie-break distance in the cost model.
    public const double GC = 8000;
    public readonly double X0, Z0;
    public readonly int GW, GH;
    public readonly double[] Alts;
    readonly List<Air.Threat> th;
    public readonly double[][] C;
    public readonly bool Mtr;          // row 0 = terrain profile: cost per cell on the local MTR height (crest + 300 m)
    readonly double[][][]? Rdg;        // [threat][bearing][ring]: highest crest between site and this ring (masking, height-independent)
    readonly double[] HS;              // [threat]: terrain height under the site, the near term of its radar horizon

    public ThreatGrid(P a, P b, List<Air.Threat> th, IEnumerable<double> alts, Theater? ter = null)
    {
        this.th = th;
        Alts = alts.OrderBy(x => x).Distinct().ToArray();
        if (Alts.Length == 0) Alts = [3000];
        X0 = Math.Min(a.X, b.X) - Margin; Z0 = Math.Min(a.Z, b.Z) - Margin;
        GH = Math.Max(1, (int)Math.Ceiling((Math.Max(a.X, b.X) + Margin - X0) / GC));
        GW = Math.Max(1, (int)Math.Ceiling((Math.Max(a.Z, b.Z) + Margin - Z0) / GC));
        C = Alts.Select(_ => new double[GW * GH]).ToArray();
        HS = th.Select(t => ter?.Height(t.X, t.Z) ?? 0).ToArray();
        Mtr = ter != null;
        double[]? mtrC = null;
        if (Mtr)
        {
            mtrC = new double[GW * GH];
            for (int i = 0; i < mtrC.Length; i++) { var c = Cell(i); mtrC[i] = ter!.Peak(c.X, c.Z, 3000) + 300; }
            Rdg = th.Select(t =>
            {
                int rings = Math.Max(1, (int)Math.Ceiling(t.R / 3000));
                var rd = new double[B][];
                for (int k = 0; k < B; k++)
                {
                    double brg = 360.0 * k / B, ridge = 0;
                    var cum = new double[rings];
                    for (int j = 0; j < rings; j++)
                    {
                        var p = Geo.Move(new P(t.X, t.Z), brg, 3000.0 * (j + 1));
                        cum[j] = ridge = Math.Max(ridge, ter!.Height(p.X, p.Z));   // only the crest between site and this ring can mask
                    }
                    rd[k] = cum;
                }
                return rd;
            }).ToArray();
        }
        double dx = b.X - a.X, dz = b.Z - a.Z, l2 = dx * dx + dz * dz;
        for (int ai = 0; ai < Alts.Length; ai++)
            for (int i = 0; i < C[ai].Length; i++)
            {
                var c = Cell(i);
                double cost = 1;
                for (int t = 0; t < th.Count; t++)
                {
                    int ks = (int)(Geo.Brg(new P(th[t].X, th[t].Z), c) / 360 * B) % B;
                    double d = Geo.Dist(c.X, c.Z, th[t].X, th[t].Z);
                // low-level row: rated at the local MTR height of this cell (valleys 300 m, not the global candidate)
                    double r = Reach(t, ai == 0 && Mtr ? mtrC![i] : Alts[ai], ks, d);
                    if (r <= 0) continue;
                    if (d < r + GC) cost += th[t].Leth * 8 * (1.2 - Math.Min(1, d / (r + GC)) * 0.6);   // flying through a ring is far dearer than a sensible detour
                }
                if (l2 > 0)   // tiny axis deduction: A* picks the direct line on a tie (same cost, staircases), stays far below any threat (40 km off the axis = 0.4 < 9.6)
                {
                    double f = Math.Clamp(((c.X - a.X) * dx + (c.Z - a.Z) * dz) / l2, 0, 1);
                    double ex = c.X - (a.X + f * dx), ez = c.Z - (a.Z + f * dz);
                    cost += Math.Sqrt(ex * ex + ez * ez) * 0.00001;
                }
                C[ai][i] = cost;
            }
    }
    public P Cell(int i) => new(X0 + (i / GW + 0.5) * GC, Z0 + (i % GW + 0.5) * GC);
    public int Idx(P p) => Math.Clamp((int)((p.X - X0) / GC), 0, GH - 1) * GW + Math.Clamp((int)((p.Z - Z0) / GC), 0, GW - 1);
    int Ai(double alt) { int k = 0; double bd = double.MaxValue; for (int i = 0; i < Alts.Length; i++) { double d = Math.Abs(Alts[i] - alt); if (d < bd) { bd = d; k = i; } } return k; }
    public double CostAt(P p, double alt) => C[Ai(alt)][Idx(p)];
    // Range of site t in sector k for a flight at alt, seen from a point d metres away: altitude band,
    // limited by the radar horizon over the crest between site and this point, zero once the flight is below the crest. Every
    // cost calculation for a candidate route has to go through here – with the height it would actually fly and the distance to the point:
    // the far end of the beam must not blind the site in front of its own gate.
    public double Reach(int t, double alt, int k, double d)
    {
        double r = th[t].RangeAt(alt);
        if (r <= 0) return 0;                                       // outside the altitude band of the site
        if (th[t].IR || Rdg == null) return r;                      // short IR seekers see over every crest
        int jr = (int)(d / 3000) - 1;                               // only crests strictly inside the point range can mask it
        double ridge = jr < 0 ? 0 : Rdg[t][k][Math.Min(jr, Rdg[t][k].Length - 1)];
        if (alt <= ridge) return 0;                                 // this side of the crest: the site is blind
        return Math.Min(r, 4.12 * (Math.Sqrt(HS[t] + 30) + Math.Sqrt(alt - ridge)) * 1000);   // horizon per ECE-495
    }

    /// Threat load of a straight leg at the height plus its length – for collapsing waypoints: drop the one whose combined leg is cheapest.
    public double LegCost(P a, P b, double alt)
    {
        double e = 0;
        int n = Math.Max(1, (int)(Geo.Dist(a, b) / 5000));
        for (int i = 0; i <= n; i++)
        {
            var p = Geo.Lerp(a, b, (double)i / n);
            double c = CostAt(p, alt) - 1;
            if (c > 0.01) e += c;
        }
        return e + Geo.Dist(a, b) / 1000;
    }
    public int Count => th.Count;

    /// Lethality integral of a leg for the threats [from,to): sum Leth x km inside the range a site really has against this
    /// point – altitude band, radar horizon over the crest between, minimum range. The same geometry the planner
    /// pays for: a package flown around a belt or behind a crest does not count as flying through it. mask=false for
    /// fighter patrols, which move and do not sit at a radar site.
    public double Risk(P a, P b, double alt, int from, int to, bool mask)
    {
        double e = 0, len = Geo.Dist(a, b);
        int n = Math.Max(1, (int)(len / 4000));
        for (int i = 0; i <= n; i++)
        {
            var p = Geo.Lerp(a, b, (double)i / n);
            for (int t = from; t < to; t++)
            {
                double d = Geo.Dist(p.X, p.Z, th[t].X, th[t].Z);
                double r = mask ? Reach(t, alt, (int)(Geo.Brg(new P(th[t].X, th[t].Z), p) / 360 * B) % B, d) : th[t].RangeAt(alt);
                if (r <= 0) continue;
                if (d < th[t].MinR || d > r) continue;
                e += th[t].Leth * len / n / 1000;
            }
        }
        return e;
    }

    /// A* over the threat grid at the given height; return: intermediate points (without a and b), simplified.
    public List<P> Route(P a, P b, double alt)
    {
        var C = this.C[Ai(alt)];
        int s = Idx(a), t = Idx(b);
        var dist = new Dictionary<int, double> { [s] = 0 };
        var prev = new Dictionary<int, int>();
        var pq = new PriorityQueue<int, double>();
        pq.Enqueue(s, 0);
        double H(int i) { var c = Cell(i); return Geo.Dist(c.X, c.Z, b.X, b.Z) / GC; }
        while (pq.TryDequeue(out var n, out _))
        {
            if (n == t) break;
            int r = n / GW, c = n % GW;
            for (int dr = -1; dr <= 1; dr++)
                for (int dc = -1; dc <= 1; dc++)
                {
                    if (dr == 0 && dc == 0) continue;
                    int rr = r + dr, cc = c + dc;
                    if (rr < 0 || cc < 0 || rr >= GH || cc >= GW) continue;
                    int m = rr * GW + cc;
                    double nd = dist[n] + (dr != 0 && dc != 0 ? 1.4142 : 1) * (C[n] + C[m]) / 2;
                    if (dist.TryGetValue(m, out var od) && od <= nd) continue;
                    dist[m] = nd; prev[m] = n;
                    pq.Enqueue(m, nd + H(m));
                }
        }
        var cells = new List<P>();
        if (prev.ContainsKey(t)) for (int v = t; v != s; v = prev[v]) cells.Add(Cell(v));
        cells.Reverse();
        var pts = new List<P> { a };
        pts.AddRange(cells.Take(Math.Max(0, cells.Count - 1)));
        pts.Add(b);
        var keep = Simplify(pts, 7000);
        return keep.Skip(1).Take(keep.Count - 2).ToList();
    }

    /// Waypoints within `tol` of the line between their neighbours fall away (recursive, farthest first).
    internal static List<P> Simplify(List<P> p, double tol)
    {
        if (p.Count < 3) return p;
        double md = 0; int mi = 0;
        for (int i = 1; i < p.Count - 1; i++) { double d = Geo.SegDist(p[i], p[0], p[^1]); if (d > md) { md = d; mi = i; } }
        if (md < tol) return [p[0], p[^1]];
        var l = Simplify(p.Take(mi + 1).ToList(), tol);
        var r = Simplify(p.Skip(mi).ToList(), tol);
        return l.Take(l.Count - 1).Concat(r).ToList();
    }

}
