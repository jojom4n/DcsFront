namespace DcsFront;

/// Movement of everything that travels: units on roads and tracks, freighters, troop ships and trains, warships on station.
static class NavyOps
{
    // ---------- Movement ----------

    internal static void Move(World w, double hours)
    {
        foreach (var u in w.Units.ToList())                                // street fighting during the advance can wear units down
        {
            if (u.InDcs || !w.Units.Contains(u)) continue;
            if (u.Next < 0 && u.Path.Count > 0)
            {
                int nx = u.Path[0];
                u.Path.RemoveAt(0);
                if (w.Nodes[nx].Owner != u.Side && w.Units.Any(o => o.Side != u.Side && o.Node == nx && o.Next < 0)) { u.Path.Clear(); }
                else { u.Next = nx; u.Prog = 0; }
            }
            if (u.Next >= 0)
            {
                var e = FrontGeo.EdgeOf(w, u.Node, u.Next);
                double len = e?.Len ?? Geo.Dist(w.Nodes[u.Node].X, w.Nodes[u.Node].Z, w.Nodes[u.Next].X, w.Nodes[u.Next].Z);
                double slow = e == null ? 1 : e.Len / e.Cost * (FrontGeo.Broken(e, w) ? 0.2 : 1);
                if (w.Wx.Rain) slow *= 0.8;
                double sp = GroundWar.Kmh[u.Kind] * 1000 * slow * (u.Fuel < 0.03 ? 0 : u.Fuel < 0.15 ? 0.5 : 1);
                if (sp == 0 && !u.Why.StartsWith("out of fuel")) u.Why = $"out of fuel, stranded short of {w.Nodes[u.Next].Name}";
                u.Prog += sp * hours;
                u.Fuel = Math.Max(0, u.Fuel - sp * hours * Logistics.PolPerM);
                if (u.Prog >= len)
                {
                    u.Node = u.Next; u.Next = -1; u.Prog = 0;
                    GroundWar.Arrive(w, u);
                }
            }
            GroundWar.Place(w, u);
        }
        foreach (var c in w.Convoys.ToList())
        {
            if (c.InDcs) continue;
            if (c.Navy) { Patrol(w, c, hours); continue; }
            if (c.Ship) { Sail(w, c, hours); continue; }
            if (c.Leg >= c.Path.Count) { Logistics.Deliver(w, c); continue; }
            int from = c.Leg == 0 ? FrontGeo.StartNode(w, c) : c.Path[c.Leg - 1], to = c.Path[c.Leg];
            var what = FrontGeo.Kind(c).What;
            if (w.Nodes[to].Owner != c.Side) { Logistics.Fl(c.Side, "- Transport verloren", c.Tons + c.Fuel); w.Convoys.Remove(c); w.Log(c.Side, "convoy", $"{what} to {Intel.ObjName(w, c.To)} cut off at {w.Nodes[to].Name}, cargo lost.", c.X, c.Z); continue; }
            var e = FrontGeo.EdgeOf(w, from, to, c.Rail);
            if (e != null && (FrontGeo.Broken(e, w) || e.Snow && w.Wx.Snow))
            {
                var p = FrontGeo.Path(w, from, w.Objs.First(o => o.Id == c.To).Node, c.Side, true, rail: c.Rail);
                if (p == null)
                {
                    if (!FrontGeo.Broken(e, w)) continue;                           // pass snowed in: wait until it is cleared
                    Logistics.Fl(c.Side, "- Transport lost", c.Tons + c.Fuel); w.Convoys.Remove(c); w.Log(c.Side, "convoy", $"{what} to {Intel.ObjName(w, c.To)} turns back: {Intel.ObjName(w, e.Bridge)} destroyed, no detour.", c.X, c.Z); continue;
                }
                c.Path = c.Path.Take(c.Leg).Concat(p).ToList();
                continue;
            }
            double len = e?.Len ?? Geo.Dist(w.Nodes[from].X, w.Nodes[from].Z, w.Nodes[to].X, w.Nodes[to].Z);
            c.Prog += (c.Rail ? 60000 : 35000) * (e == null ? 1 : e.Len / e.Cost) * hours;
            var pa = w.Nodes[from]; var pb = w.Nodes[to];
            double f = Math.Min(1, c.Prog / Math.Max(1, len));
            c.X = pa.X + (pb.X - pa.X) * f; c.Z = pa.Z + (pb.Z - pa.Z) * f;
            if (c.Prog >= len)
            {
                if (e is { Bridge: >= 0 }) w.Objs.First(o => o.Id == e.Bridge).Flow += c.Tons + c.Fuel + (c.Reinf >= 0 ? 300 : 0);
                c.Leg++; c.Prog = 0;
            }
        }
    }
    /// Freighters: straight at the port until the coast comes (roadstead), then unload. Port destroyed: wait at the roadstead.
    static void Sail(World w, Convoy c, double hours)
    {
        var p = w.Objs.First(o => o.Id == c.To);
        double d = Math.Max(1, Geo.Dist(c.X, c.Z, p.X, p.Z)), step = 25000 * hours;
        double nx = c.X + (p.X - c.X) / d * step, nz = c.Z + (p.Z - c.Z) / d * step;
        if (d > step && w.Th.Water(nx, nz)) { c.X = nx; c.Z = nz; }
        else if (p.Health >= 0.3 || p.Side != c.Side) Logistics.Deliver(w, c);
    }
    /// Warships: ready off the next hostile port (blockade), damaged or out of ammunition back off the home port (reload).
    /// Known enemy ships in range get anti-ship missiles: freighters out to 60 km, warships out to 150 km.
    // ponytail: course greedy around headlands (±25…80°), water A* in case units get stuck
    internal static void Patrol(World w, Convoy c, double hours)
    {
        var home = w.Objs.First(o => o.Id == c.To);
        bool fit = c.Trucks * 2 > c.Trucks0 && c.Missiles >= 4;
        var (port, dest) = fit ? w.Objs.Where(o => o.Kind == OK.Port && o.Side == c.Side.Enemy() && o.Health > 0).Select(o => (o, p: Scenario.Offshore(w, o, 35000)))
            .Where(t => t.p != null).OrderBy(t => Geo.Dist(t.p!.Value.X, t.p.Value.Z, home.X, home.Z)).FirstOrDefault() : default;   // no enemy port left: default
        if (dest == null && home.Side == c.Side) (port, dest) = (home, Scenario.Offshore(w, home));
        if (dest is { } d)
        {
            var at = new P(c.X, c.Z); double dist = Geo.Dist(c.X, c.Z, d.X, d.Z);
            if (dist > 2000)
            {
                foreach (var o in new[] { 0, 25, -25, 50, -50, 80, -80 })
                    if (Geo.Move(at, Geo.Brg(at, d) + o, Math.Min(dist, 30000 * hours)) is var n && w.Th.Water(n.X, n.Z)) { c.X = n.X; c.Z = n.Z; break; }
                if (port!.Side != c.Side && Geo.Dist(c.X, c.Z, d.X, d.Z) <= 2000) w.Log(Side.None, "sea", $"{c.Name} blockades {port.Name}.", c.X, c.Z);
            }
            else if (port == home && w.Time.Minute == 0) c.Missiles = Math.Min(c.Ssm * c.Trucks / Math.Max(1, c.Trucks0), c.Missiles + 2);   // reload off the home port
        }
        foreach (var e in w.Convoys.Where(e => e.Side != c.Side && e.Ship && !e.InDcs && Geo.Dist(c.X, c.Z, e.X, e.Z) < (e.Navy ? 150000 : 60000)).ToList())
        {
            if (c.Missiles <= 0 || !w.Intel(c.Side).ContainsKey($"C{e.Id}") || !w.Chance(0.6 * hours)) continue;
            int shots = Math.Min(c.Missiles, e.Navy ? 4 : 2), hits = Enumerable.Range(0, shots).Count(_ => w.Chance(!e.Navy ? 0.6 : FrontGeo.NavyRange(e) > 40000 ? 0.2 : 0.35));
            c.Missiles -= shots;
            string what = e.Navy ? e.Name : $"{FrontGeo.Kind(e).What} bound for {Intel.ObjName(w, e.To)}";
            int sunk = Sink(w, e, e.Navy ? hits : hits > 0 ? e.Trucks : 0);
            w.Log(sunk > 0 ? Side.None : c.Side, "sea", sunk == 0 ? $"{c.Name} fires {shots} anti-ship missiles at {what} – no hits." : e.Navy ? $"{what}: {sunk} ship(s) sunk by {c.Name}." : $"{what} sunk by {c.Name}.", e.X, e.Z);
        }
    }
    /// Hits on ships: a freighter sinks per hit, a warship after two; cargo and missiles go down proportionally with them.
    public static int Sink(World w, Convoy c, int hits)
    {
        int n = Math.Min(c.Trucks, c.Navy ? hits / 2 + (hits % 2 == 1 && w.Chance(0.5) ? 1 : 0) : hits);
        if (n <= 0) return 0;
        double keep = 1 - (double)n / c.Trucks;
        Logistics.Fl(c.Side, "- versenkt", (c.Tons + c.Fuel) * (1 - keep));
        c.Tons *= keep; c.Fuel *= keep; c.Missiles = (int)(c.Missiles * keep); c.Trucks -= n;
        if (c.Trucks <= 0) w.Convoys.Remove(c);
        return n;
    }
}
