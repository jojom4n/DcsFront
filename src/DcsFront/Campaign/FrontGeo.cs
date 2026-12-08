namespace DcsFront;

/// Front geometry: routes through own territory, the front line and the security line drawn on the map.
static class FrontGeo
{
    /// Shortest way (node list without start) through own territory; the target may be hostile. Convoys avoid destroyed bridges.
    /// Attack: unoccupied enemy places may be crossed (and taken on the way). Rail: tracks only, otherwise roads. Snow closes the passes.
    public static List<int>? Path(World w, int from, int to, Side side, bool convoy, double maxCost = double.MaxValue, bool attack = false, bool rail = false)
    {
        var held = attack ? w.Units.Where(u => u.Side != side && u.Next < 0).Select(u => u.Node).ToHashSet() : null;
        if (from == to) return [];
        var dist = new Dictionary<int, double> { [from] = 0 };
        var prev = new Dictionary<int, int>();
        var pq = new PriorityQueue<int, double>();
        pq.Enqueue(from, 0);
        while (pq.TryDequeue(out var n, out var d))
        {
            if (d > dist[n]) continue;
            if (n == to) break;
            foreach (var ei in w.Nodes[n].Adj)
            {
                var e = w.Edges[ei];
                int m = e.Other(n);
                if (e.Rail != rail || e.Snow && w.Wx.Snow) continue;
                if (m != to && w.Nodes[m].Owner != side && (held == null || held.Contains(m))) continue;
                double c = e.Cost;
                if (Broken(e, w)) { if (convoy) continue; c *= 5; }
                double nd = d + c;
                if (nd > maxCost || dist.TryGetValue(m, out var od) && od <= nd) continue;
                dist[m] = nd; prev[m] = n;
                pq.Enqueue(m, nd);
            }
        }
        if (!prev.ContainsKey(to)) return null;
        var path = new List<int>();
        for (int v = to; v != from; v = prev[v]) path.Add(v);
        path.Reverse();
        return path;
    }

    public static bool Broken(Edge e, World w) => e.Bridge >= 0 && w.Objs.First(o => o.Id == e.Bridge).Health < 0.3;
    public static double PathLen(World w, int from, List<int> path)
    {
        double l = 0; int a = from;
        foreach (var b in path) { l += Geo.Dist(w.Nodes[a].X, w.Nodes[a].Z, w.Nodes[b].X, w.Nodes[b].Z); a = b; }
        return l;
    }

    public static Edge? EdgeOf(World w, int a, int b, bool rail = false) => w.Nodes[a].Adj.Select(i => w.Edges[i]).FirstOrDefault(e => e.Other(a) == b && e.Rail == rail);
    public static (string What, string Items) Kind(Convoy c) => c.Navy ? (c.Name, "ships") : c.Reinf >= 0 ? (c.Ship ? "Troopship" : "Troop train", c.Ship ? "holds" : "cars")
        : c.Ship ? ("Freighter", "holds") : c.Rail ? ("Freight train", "cars") : ("Convoy", "trucks");
    public static int StartNode(World w, Convoy c) => c.Origin >= 0 ? c.Origin : w.Objs.First(o => o.Id == c.From).Node;
    /// Count supply over bridges (interdiction targets beyond the river).
    internal static void FlowOn(World w, int from, List<int> path, double t, bool rail = false)
    {
        int a = from;
        foreach (var b in path) { if (EdgeOf(w, a, b, rail) is { Bridge: >= 0 } e) w.Objs.First(o => o.Id == e.Bridge).Flow += t; a = b; }
    }

    public static (int R, int B)? Front(World w, Axis ax)
    {
        for (int i = 0; i + 1 < ax.Keys.Count; i++)
            if (w.Nodes[ax.Keys[i]].Owner == Side.Red && w.Nodes[ax.Keys[i + 1]].Owner == Side.Blue) return (ax.Keys[i], ax.Keys[i + 1]);
        return null;
    }
    /// Range of ship-borne air defence (strongest ship still afloat): S-300F / SM-2 75 km, SM-1 40 km, Osa-M 15 km, otherwise close range.
    public static double NavyRange(Convoy c) => c.Types.Take(c.Trucks).Select(t => t switch { "MOSCOW" or "TICONDEROG" or "USS_Arleigh_Burke_IIa" => 75000.0, "PERRY" => 40000, "REZKY" or "ALBATROS" or "NEUSTRASH" => 15000, _ => 5000 }).DefaultIfEmpty(0).Max();
    /// Security line: on every road across the front one strong point (platoon) per side at 35 % from own place toward the enemy, where no unit stands,
    /// between them every ~9 km along the front line (also in the mountains) 3 km behind the line. Belongs to the nearest own combat unit
    /// (losses in DCS hit it). Derived from ownership and units, not stored.
    public record Post(Side Side, double X, double Z, int Unit, int Toward);
    public static List<Post> Line(World w)
    {
        var l = new List<Post>();
        foreach (var e in w.Edges.Where(e => !e.Rail))
        {
            Node a = w.Nodes[e.A], b = w.Nodes[e.B];
            if (a.Owner == b.Owner || a.Owner == Side.None || b.Owner == Side.None) continue;
            foreach (var (o, t) in new[] { (a, b), (b, a) })
            {
                if (w.Units.Any(u => u.Node == o.Id && u.Side == o.Owner && u.Next < 0)) continue;
                double x = o.X + (t.X - o.X) * 0.35, z = o.Z + (t.Z - o.Z) * 0.35;
                if (w.Units.Where(u => u.Side == o.Owner && u.Kind is not (UK.Art or UK.Shorad)).MinBy(u => Geo.Dist(u.X, u.Z, x, z)) is { } u) l.Add(new(o.Owner, x, z, u.Id, t.Id));
            }
        }
        foreach (var m in FrontLine(w))
            foreach (var s in new[] { Side.Red, Side.Blue })
            {
                if (l.Any(p => p.Side == s && Geo.Dist(p.X, p.Z, m.X, m.Z) < 9000) || w.Units.Any(u => u.Side == s && Geo.Dist(u.X, u.Z, m.X, m.Z) < 9000)) continue;
                if (w.Nodes.Where(n => n.Owner == s).MinBy(n => Geo.Dist(n.X, n.Z, m.X, m.Z)) is not { } o || w.Nodes.Where(n => n.Owner == s.Enemy()).MinBy(n => Geo.Dist(n.X, n.Z, m.X, m.Z)) is not { } t) continue;
                double d = Math.Max(1, Geo.Dist(o.X, o.Z, m.X, m.Z)), k = Math.Min(3000, d * 0.4) / d, x = m.X + (o.X - m.X) * k, z = m.Z + (o.Z - m.Z) * k;
                if (w.Units.Where(u => u.Side == s && u.Kind is not (UK.Art or UK.Shorad)).MinBy(u => Geo.Dist(u.X, u.Z, x, z)) is { } u) l.Add(new(s, x, z, u.Id, t.Id));
            }
        return l;
    }
    /// Front line as on the map: zero line of (distance to the nearest blue − to the nearest red place) in a 2.5 km grid, up to 40 km from places,
    /// without sea. Points on the line, recomputed only when ownership changes.
    static (Theater? Th, string Key, List<P> Pts) frontCache = (null, "", []);
    public static List<P> FrontLine(World w)
    {
        var key = string.Concat(w.Nodes.Select(n => (int)n.Owner));
        if (frontCache.Th == w.Th && frontCache.Key == key) return frontCache.Pts;
        const double C = 2500;
        double x0 = w.Nodes.Min(n => n.X) - 40000, z0 = w.Nodes.Min(n => n.Z) - 40000;
        int rows = (int)((w.Nodes.Max(n => n.X) + 40000 - x0) / C), cols = (int)((w.Nodes.Max(n => n.Z) + 40000 - z0) / C);
        var D = new double[rows, cols];
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
            {
                double x = x0 + r * C, z = z0 + c * C, bb = double.MaxValue, br = double.MaxValue;
                D[r, c] = double.NaN;
                if (w.Th.Water(x, z)) continue;
                foreach (var n in w.Nodes)
                {
                    double q = (n.X - x) * (n.X - x) + (n.Z - z) * (n.Z - z);
                    if (n.Owner == Side.Blue) bb = Math.Min(bb, q); else if (n.Owner == Side.Red) br = Math.Min(br, q);
                }
                if (Math.Min(bb, br) < 1.6e9) D[r, c] = Math.Sqrt(bb) - Math.Sqrt(br);
            }
        var pts = new List<P>();
        void Cut(int r, int c, int r2, int c2)
        {
            double a = D[r, c], b = D[r2, c2];
            if (double.IsNaN(a) || double.IsNaN(b) || (a < 0) == (b < 0)) return;
            double t = a / (a - b);
            pts.Add(new(x0 + (r + (r2 - r) * t) * C, z0 + (c + (c2 - c) * t) * C));
        }
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++) { if (c + 1 < cols) Cut(r, c, r, c + 1); if (r + 1 < rows) Cut(r, c, r + 1, c); }
        frontCache = (w.Th, key, pts);
        return pts;
    }

    internal static IEnumerable<Unit> AtFront(World w, Side s, int node) => w.Units.Where(u => u.Side == s && u.Node == node && u.Next < 0 && u.Kind is not (UK.Art or UK.Shorad));
}
