namespace DcsFront;

/// Routing: altitude plans, line of sight over the terrain, the route between base
/// and target, and where a flight stands at a given time.

static class Routing
{
    public sealed record AssessLine(string id, string status, string text, object? data = null);
    public sealed record WpFuel(int i, double nm, double fuelLb, double minutes);
    public sealed record FuelData(double needNm, double reachNm, double fuelLb, double minutes, List<WpFuel> wps);
    public sealed record RouteSite(string name, double x, double z, double r, double leth);
    public sealed record RouteLeg(int i, string from, string to, double risk, double alt, double agl, double nm, double minutes, List<RouteSite> sites);
    public sealed record RouteExposure(List<RouteLeg> legs);
    public static (double X, double Z, double Alt) PosAt(Flight f, DateTime t)
    {
        var r = f.Route;
        if (t <= r[0].T) return (r[0].X, r[0].Z, r[0].Alt);
        for (int i = 1; i < r.Count; i++)
            if (t <= r[i].T)
            {
                if (r[i].Kind == "orbit2") return (r[i - 1].X, r[i - 1].Z, r[i - 1].Alt);
                double fr = (t - r[i - 1].T).TotalSeconds / Math.Max(1, (r[i].T - r[i - 1].T).TotalSeconds);
                double alt = r[i - 1].Kind == "start" ? r[i - 1].Alt + (r[i].Alt - r[i - 1].Alt) * Math.Min(1, fr * 3) : r[i].Kind == "land" ? r[i - 1].Alt + (r[i].Alt - r[i - 1].Alt) * fr : r[i].Alt;
                return (r[i - 1].X + (r[i].X - r[i - 1].X) * fr, r[i - 1].Z + (r[i].Z - r[i - 1].Z) * fr, alt);
            }
        return (r[^1].X, r[^1].Z, r[^1].Alt);
    }
    /// Live check of a flight: fuel, threats, timing.
    public static List<AssessLine> Assess(World w, Flight f)
    {
        var l = new List<AssessLine>();
        var perf = Airframe.PerfOf(f.Type);
        double len = 0;
        for (int i = 1; i < f.Route.Count; i++) len += Geo.Dist(f.Route[i - 1].X, f.Route[i - 1].Z, f.Route[i].X, f.Route[i].Z);
        var oi = f.Route.FindIndex(x => x.Kind == "orbit2");
        double orbitKm = oi > 0 ? (f.Route[oi].T - f.Route[oi - 1].T).TotalSeconds * perf.Spd * 0.8 / 1000 : 0;
        double reach = perf.Radius * 2.3;
        double need = len / 1000 + orbitKm;
        double needNm = need / 1.852, reachNm = reach / 1.852;
        double fuelLb = Loadout.PolOf(f.Type) * 1000 * 2.20462;   // PolOf is the fuel loaded per aircraft, in tonnes
        double speedKt = perf.Spd * 1.944, minutes = reachNm / Math.Max(1, speedKt) * 60;
        var wps = new List<WpFuel>(); double cum = 0; bool orbitAdded = false;
        for (int i = 0; i < f.Route.Count; i++)
        {
            if (i > 0) cum += Geo.Dist(f.Route[i - 1].X, f.Route[i - 1].Z, f.Route[i].X, f.Route[i].Z) / 1852;
            if (oi > 0 && i >= oi && !orbitAdded) { cum += orbitKm / 1.852; orbitAdded = true; }
            double left = Math.Clamp(1 - cum / Math.Max(0.001, reachNm), 0, 1);
            wps.Add(new WpFuel(i, cum, fuelLb * left, minutes * left));
        }
        var tw = f.Route.FirstOrDefault(r => r.Kind is "target" or "orbit") ?? f.Route[^1];
        var tk = w.Flights.Where(o => o.Side == f.Side && o.Task == "Tanker" && !o.Done && o.Route.Any(r => r.Kind == "orbit") && Stations.OrbitEnd(o) > tw.T.AddMinutes(-60) && o.Takeoff < tw.T)
            .MinBy(o => Geo.Dist(o.Route.First(r => r.Kind == "orbit").X, o.Route.First(r => r.Kind == "orbit").Z, tw.X, tw.Z));
        string fuelText = need <= reach ? $"✓ Fuel: {needNm:0} NM of approx. {reachNm:0} NM"
            : $"⚠ Fuel: {needNm:0} NM route, range approx. {reachNm:0} NM – " + (tk == null ? "no friendly tanker at TOT" : $"Tanker {tk.Callsign} {tk.Freq:0.0} MHz, TACAN {tk.Tacan}X, on station until {Stations.OrbitEnd(tk):HH:mm}");
        l.Add(new AssessLine("fuel", need <= reach ? "ok" : "fail", fuelText, new FuelData(needNm, reachNm, fuelLb, minutes, wps)));
        var clash = new Dictionary<string, DateTime>();
        bool Near(Flight x, double px, double pz) => Geo.Dist(px, pz, x.Route[0].X, x.Route[0].Z) < 10000 || Geo.Dist(px, pz, x.Route[^1].X, x.Route[^1].Z) < 10000;
        var others = w.Flights.Where(o => o.Side == f.Side && o != f && o.Pkg != f.Pkg && !o.Done && o.Route.Count > 1 && !(o.Task == f.Task && o.TargetKind == f.TargetKind && f.TargetKind.StartsWith("station"))).ToList();
        for (var t = f.Route[0].T.AddMinutes(2); t < f.Route[^1].T; t = t.AddMinutes(2))   // ponytail: sample every 2 min, fast crossings can slip through
        {
            var (x, z, a) = PosAt(f, t);
            if (Near(f, x, z)) continue;
            foreach (var o in others.Where(o => o.Route[0].T < t && o.Route[^1].T > t && !clash.ContainsKey(o.Callsign)))
            {
                var (ox, oz, oa) = PosAt(o, t);
                if (Math.Abs(oa - a) < 300 && Geo.Dist(x, z, ox, oz) < 3000 && !Near(o, ox, oz)) clash[o.Callsign] = t;
            }
        }
        if (f.Status == "planned" && w.Sqns.FirstOrDefault(q => q.Id == f.Sqn) is { } fq && Stations.BaseOf(w, fq) is var fb && Loadout.Short(w, fb, f.Load, f.N) is { Length: > 0 } sh) l.Add(new AssessLine("weapons", "warn", $"⚠ Not enough weapons at {fb.Name}: {sh} – choose another loadout"));
        l.Add(new AssessLine("conflict", clash.Count == 0 ? "ok" : "warn", clash.Count == 0 ? "✓ no conflicts with other friendly flights" : $"⚠ Conflict (< 1.6 NM, < 1000 ft): " + string.Join(", ", clash.Select(c => $"{c.Key} {c.Value:HH:mm}"))));
        var hits = new Dictionary<string, double>();
        var legs = new List<RouteLeg>();
        (double lo, double hi) CircleSpan(P a, P b, P c, double r)
        {
            double dx = b.X - a.X, dz = b.Z - a.Z, fx = a.X - c.X, fz = a.Z - c.Z;
            double aa = dx * dx + dz * dz, bb = 2 * (fx * dx + fz * dz), cc = fx * fx + fz * fz - r * r;
            if (aa < 0.0001) return cc <= 0 ? (0.0, 1.0) : (1.0, 0.0);
            double disc = bb * bb - 4 * aa * cc;
            if (disc < 0) return (1.0, 0.0);
            double root = Math.Sqrt(disc), lo = Math.Max(0, (-bb - root) / (2 * aa)), hi = Math.Min(1, (-bb + root) / (2 * aa));
            return lo <= hi ? (lo, hi) : (1.0, 0.0);
        }
        for (int i = 1; i < f.Route.Count; i++)
        {
            var a = f.Route[i - 1]; var b = f.Route[i];
            var pa = new P(a.X, a.Z); var pb = new P(b.X, b.Z);
            double alt = Math.Min(a.Alt, b.Alt), legLen = Geo.Dist(pa, pb), risk = 0;
            var sites = new List<RouteSite>();
            foreach (var t in ThreatModel.Threats(w, f.Side, alt))
            {
                double dd = Geo.SegDist(new P(t.X, t.Z), pa, pb);
                if (dd >= t.R) continue;
                // Keep the original checklist semantics: a closest approach inside the minimum
                // launch range does not add a named hit. Exposure below still measures the annulus.
                if (dd >= t.MinR) hits[t.Name] = Math.Max(hits.GetValueOrDefault(t.Name), t.Leth);
                var outer = CircleSpan(pa, pb, new P(t.X, t.Z), t.R);
                double exposed = Math.Max(0, outer.hi - outer.lo) * legLen;
                if (t.MinR > 0 && t.MinR < t.R)
                {
                    var inner = CircleSpan(pa, pb, new P(t.X, t.Z), t.MinR);
                    double overlap = Math.Max(0, Math.Min(outer.hi, inner.hi) - Math.Max(outer.lo, inner.lo));
                    exposed = Math.Max(0, exposed - overlap * legLen);
                }
                if (exposed <= 0) continue;
                risk += t.Leth * exposed / 1000;   // lethality-km: distance in the engagement annulus
                sites.Add(new RouteSite(t.Name, t.X, t.Z, t.R, t.Leth));
            }
            double midX = (a.X + b.X) / 2, midZ = (a.Z + b.Z) / 2;
            legs.Add(new RouteLeg(i, string.IsNullOrEmpty(a.Name) ? a.Kind : a.Name, string.IsNullOrEmpty(b.Name) ? b.Kind : b.Name,
                risk, alt, Math.Max(0, alt - w.Th.Height(midX, midZ)), legLen / 1852, Math.Max(0, (b.T - a.T).TotalSeconds / 60), sites));
        }
        l.Add(new AssessLine("airdefense", hits.Count == 0 ? "ok" : "warn", hits.Count == 0 ? "✓ no known air defenses on the route" : "⚠ Route through known air defenses: " + string.Join(", ", hits.OrderByDescending(h => h.Value).Select(h => h.Key)), new RouteExposure(legs)));
        for (int i = 1; i < f.Route.Count; i++)
        {
            var a = f.Route[i - 1]; var b = f.Route[i];
            double sec = (b.T - a.T).TotalSeconds, d = Geo.Dist(a.X, a.Z, b.X, b.Z);
            if (b.Kind != "orbit2" && sec > 0 && d / sec > perf.Spd * 1.35) l.Add(new AssessLine("timing", "warn", $"⚠ Timing: {a.Name}→{b.Name} requires {d / sec * 1.944:0} kt"));
        }
        if (f.Status == "planned" && f.Takeoff < w.Time.AddMinutes(10)) l.Add(new AssessLine("takeoff", "warn", "⚠ Takeoff in less than 10 minutes"));
        foreach (var r in f.Route.Where(r => r.Kind is not ("start" or "land")))
            if (r.Alt < w.Th.Peak(r.X, r.Z, 2000) + 150) { l.Add(new AssessLine("terrain", "fail", $"⚠ Terrain: {(r.Name == "" ? r.Kind : r.Name)} below terrain elevation")); break; }
        return l;
    }
    /// Recompute times after a route change: TOT stays fixed, station time is preserved.
    public static void Retime(Flight f)
    {
        var r = f.Route;
        int ti = Math.Max(1, r.FindIndex(x => x.Kind is "target" or "orbit"));
        int oi = r.FindIndex(x => x.Kind == "orbit2");
        double station = oi > 0 ? (r[oi].T - r[oi - 1].T).TotalSeconds : 0;
        double Leg(int i) => Geo.Dist(r[i - 1].X, r[i - 1].Z, r[i].X, r[i].Z) / Math.Max(60, r[i].Kind == "land" ? r[i - 1].Spd : r[i].Spd);
        r[ti].T = f.Tot;
        for (int i = ti - 1; i >= 0; i--) r[i].T = r[i + 1].T.AddSeconds(-Leg(i + 1) - (i == 0 ? 360 : 0));
        for (int i = ti + 1; i < r.Count; i++) r[i].T = r[i - 1].T.AddSeconds(i == oi ? Math.Max(Leg(i), station) : Leg(i) + (r[i].Kind == "land" ? 300 : 0));
        f.Takeoff = r[0].T; f.Land = r[^1].T;
    }
    /// New intermediate points (takeoff and landing stay). The points come without times – remember station duration beforehand.
    public static void SetRoute(Flight f, List<Wp> mid)
    {
        if (!mid.Any(r => r.Kind is "target" or "orbit")) throw new ArgumentException("Target/station waypoint missing");
        int o0 = f.Route.FindIndex(x => x.Kind == "orbit2");
        var station = o0 > 0 ? f.Route[o0].T - f.Route[o0 - 1].T : TimeSpan.Zero;
        f.Route = [f.Route[0], .. mid, f.Route[^1]];
        int oi = f.Route.FindIndex(x => x.Kind == "orbit2");
        if (oi > 0) f.Route[oi].T = f.Route[oi - 1].T + station;
        Retime(f);
    }
    /// CAS hold point: from the enemy front position toward own line, 6 km behind the boundary (Miz: strike radius reaches the target).
    static P Hold(World w, Side s, P en)
    {
        var own = w.Nodes.Where(n => n.Owner == s).MinBy(n => Geo.Dist(n.X, n.Z, en.X, en.Z));
        if (own == null) return en;
        double brg = Geo.Brg(en, new P(own.X, own.Z));
        for (double d = 2000; d <= 40000; d += 2000)
            if (Sar.OwnerAt(w, Geo.Move(en, brg, d).X, Geo.Move(en, brg, d).Z) == s) return Geo.Move(en, brg, d + 6000);
        return Geo.Move(en, brg, 20000);
    }
    /// Route: takeoff – navigation (around threats) – push – IP – target – departure – navigation (same way back) – landing. Times backwards from the TOT.
    /// Waypoint budget: max 8 between takeoff and landing (F-14A/B = 3 numbered + 5 NTP + home base still fit);
    /// navigation points are collapsed, tactical points (push/IP/target/breakout) stay.
    public static List<Wp> BuildRoute(World w, Flight f, Obj b, P tgt, DateTime tot, double alt, double station, ThreatGrid grid)
    {
        var perf = Airframe.PerfOf(f.Type);
        double v = perf.Spd;
        var home = new P(b.X, b.Z);
        double elev = w.Th.Height(b.X, b.Z);
        var r = new List<Wp>();
        var land = f.TargetKind == "lift" && w.Objs.FirstOrDefault(o => o.Id == f.Target) is { } dst ? dst : b;
        var lp = new P(land.X, land.Z);
        bool orbit = station > 0 || f.Task is "CAP" or "AWACS" or "Tanker";
        P? front = orbit && f.TargetKind == "node" && f.Target >= 0 && f.Target < w.Nodes.Count ? new P(w.Nodes[f.Target].X, w.Nodes[f.Target].Z) : null;
        if (front is { } fp) tgt = Hold(w, f.Side, fp);                    // CAS (and their SEAD) waits this side of the line of contact, on call over the front
        bool helo = Airframe.Helo(f.Type);
        bool atk = !orbit && f.Task != "CSAR" && land == b;
        double[] cand = atk ? grid.Alts : [grid.Alts.Max()];
        List<P> Way(P a, P z, double alt)                                            // helicopters: detour over the mountains -> direct (Reach checks the direct way)
        {
            var r = grid.Route(a, z, alt);
            if (!helo) return r;
            var q = r.Prepend(a).Append(z).ToList();
            return Enumerable.Range(1, q.Count - 1).Any(i => Math.Max(w.Th.Peak(q[i].X, q[i].Z, 3000), w.Th.Peak((q[i - 1].X + q[i].X) / 2, (q[i - 1].Z + q[i].Z) / 2, 3000)) + 300 > perf.Ceil) ? [] : r;
        }
        List<P> Merge(List<P> pts, P from, P to, double a, int n)                     // collapse A* points to at most n, replace the cheapest each time (load + length)
        {
            var l = pts.ToList();
            while (l.Count > n)
            {
                int mi = 0; double mc = double.MaxValue;
                for (int i = 0; i < l.Count; i++)
                {
                    var p = i == 0 ? from : l[i - 1];
                    var q2 = i == l.Count - 1 ? to : l[i + 1];
                    double c = grid.LegCost(p, q2, a);
                    if (c < mc) { mc = c; mi = i; }
                }
                l.RemoveAt(mi);
            }
            return l;
        }
        double Len(P from, List<P> pts, P to) { double d = Geo.Dist(from, pts.Count > 0 ? pts[0] : to); for (int i = 1; i < pts.Count; i++) d += Geo.Dist(pts[i - 1], pts[i]); return d + Geo.Dist(pts.Count > 0 ? pts[^1] : from, to); }
        List<P> inb = []; double altLeg = grid.Alts.Max();
        if (atk)
        {
            // altitude plans (Strike/SEAD/...): A* per altitude candidate; low level only where it beats the others (low level only when needed)
            List<P> best = []; double bs = double.MaxValue;
            foreach (double a in cand)
            {
                var path = Way(home, tgt, a);
                double score = Len(home, path, tgt) * (1 + (a == cand[0] ? 0.8 : a == cand[^1] ? 0 : 0.05));
                if (score < bs) { bs = score; best = path; altLeg = a; }
            }
            inb = Merge(best, home, tgt, altLeg, 2);   // waypoint budget: inbound navigation <= 2, the return leg mirrors the approach (<= 1)
        }
        else { altLeg = grid.Alts.Max(); inb = Way(home, tgt, altLeg); }
        var pts = new List<(P P, string Kind, string Name)>();
        foreach (var p in inb) pts.Add((p, "nav", ""));
        if (orbit)
        {
            var brgIn = Geo.Brg(pts.Count > 0 ? pts[^1].P : home, tgt);
            pts.Add((tgt, "orbit", f.Task == "CAS" ? "CAS station" : "Station"));
            double ob = (brgIn + 90) % 360;
            if (front is { } fp2) { double fb = Geo.Brg(tgt, fp2); ob = new[] { (fb + 90) % 360, (fb + 270) % 360 }.MinBy(c => grid.CostAt(Geo.Move(tgt, c, 25000), altLeg) + (Airframe.Helo(f.Type) ? w.Th.Peak(Geo.Move(tgt, c, 10000).X, Geo.Move(tgt, c, 10000).Z, 3000) : 0)); }   // leg parallel to the front, toward the calmer (helicopters: lower) side
            pts.Add((Geo.Move(tgt, ob, f.Task is "Tanker" ? 40000 : Airframe.Helo(f.Type) ? 10000 : 25000), "orbit2", "Station end"));
        }
        else if (f.Task == "CSAR") pts.Add((tgt, "target", "Pilot"));     // rescue: straight there, land, back
        else if (land != b) pts.Add((Geo.Move(tgt, Geo.Brg(tgt, pts.Count > 0 ? pts[^1].P : home), 15000), "target", "Approach"));
        else
        {
            var last = pts.Count > 0 ? pts[^1].P : home;
            double dl = Geo.Dist(last, tgt);
            // A* already found the inbound bearing, so the corner that carries it stays: dropping it (the old
            // case under 30 km) throws the axis back to the base bearing, and IP, breakout and the mirrored return leg
            // would cut straight through the site the route has just flown around. Inside the release ring the point is
            // only pushed out to the release range, never deleted.
            double ib = dl > 8000 ? Geo.Brg(tgt, last) : (Geo.Brg(tgt, home) + 30) % 360;   // approach to the target: the bearing of the way we came in on
            if (!CanSee(w.Th, Geo.Move(tgt, ib, 25000), altLeg, tgt, altLeg))               // no sight of the target: nearest visible bearing (30-degree grid)
                for (int i = 1; i <= 5; i++)
                {
                    double c1 = (ib + 30.0 * i + 360) % 360, c2 = (ib - 30.0 * i + 360) % 360;
                    if (CanSee(w.Th, Geo.Move(tgt, c1, 25000), altLeg, tgt, altLeg)) { ib = c1; break; }
                    if (CanSee(w.Th, Geo.Move(tgt, c2, 25000), altLeg, tgt, altLeg)) { ib = c2; break; }
                }
            var ip = Geo.Move(tgt, ib, 25000);
            if (dl < 25000 && pts.Count > 0) pts[^1] = (ip, "nav", "");   // A* flew into the release ring: keep the axis, push the point out
            if (pts.Count == 0) pts.Add((Geo.Lerp(home, ip, 0.4), "nav", ""));   // direct segment: one made-up push point
            var navIn = pts.Select(x => x.P).ToList();
            pts[^1] = (pts[^1].P, "push", "Push");
            if (Geo.Dist(pts[^1].P, ip) > 1000) pts.Add((ip, "ip", "IP"));        // release point is already in the chain: no second point
            pts.Add((tgt, "target", "Target"));
            var eg = Geo.Move(tgt, ib, 30000);     // breakout on the approach side: the return leg takes the same way
            pts.Add((eg, "egress", "Egress"));
            // return leg: the same way as the outbound (mirror image of the approach, without the push point) – no new A* (no detour around the map)
            foreach (var p in navIn.Take(navIn.Count - 1).Reverse()) pts.Add((p, "nav", ""));
        }
        if (!atk)
        {
            var outb = Way(pts[^1].P, lp, altLeg);
            foreach (var p in outb) pts.Add((p, "nav", ""));
            while (pts.Count > 8)   // waypoint budget: max 8 between takeoff and landing
            {
                int mi = -1; double mc = double.MaxValue;
                for (int i = 0; i < pts.Count; i++)
                {
                    if (pts[i].Kind != "nav") continue;
                    var a = i == 0 ? home : pts[i - 1].P;
                    var bb = i == pts.Count - 1 ? lp : pts[i + 1].P;
                    double c = grid.LegCost(a, bb, altLeg);
                    if (c < mc) { mc = c; mi = i; }
                }
                if (mi < 0) break;
                pts.RemoveAt(mi);
            }
        }
        double safe = 0;
        var prevP = home;
        foreach (var x in pts) { safe = Math.Max(safe, Math.Max(w.Th.Peak(x.P.X, x.P.Z, 3000), w.Th.Peak((prevP.X + x.P.X) / 2, (prevP.Z + x.P.Z) / 2, 3000))); prevP = x.P; }
        double cruise = Math.Max(alt, safe + 700);
        // One height for the whole attack run (push -> IP -> target -> breakout). The heights were chosen per waypoint, which
        // gave sawtooth profiles – dive to the IP, climb to the release point – that no jet flies inside the few
        // kilometres between them, and that Risk rated at the lower end of each mixed leg (a gifted
        // advantage for height the aircraft never has). Instead sum the grid costs (altitude band, radar horizon over the crest,
        // masking) over the attack points and fly the cheapest row as one run; only a clearly
        // cheaper row leaves the cruise altitude, so a route with nothing shooting at it stays high and fast.
        double atkAlt = Math.Max(altLeg, cruise);
        if (atk)
        {
            double Run(double a) => pts.Where(x => x.Kind is "push" or "ip" or "target" or "egress").Sum(x => grid.CostAt(x.P, a));
            double high = Run(atkAlt), best = high;
            foreach (double c in grid.Alts.Reverse())
            {
                double s = Run(c);
                if (s < high - 2 && s < best) { best = s; atkAlt = c; }
            }
        }
        var mtrs = new double[pts.Count];
        prevP = home;
        for (int i = 0; i < pts.Count; i++)
        {
            var p = pts[i].P;
            mtrs[i] = Math.Max(w.Th.Peak(p.X, p.Z, 3000), w.Th.Peak((prevP.X + p.X) / 2, (prevP.Z + p.Z) / 2, 3000)) + 300;
            prevP = p;
        }
        // One low-level pass holds one height over the highest crest it crosses: going down into every valley along the way
        // would demand climb flights no aircraft has in the few kilometres between the waypoints.
        double atkLow = mtrs.Where((m, i) => pts[i].Kind is "push" or "ip" or "target" or "egress").DefaultIfEmpty(0).Max();
        var spd = new double[pts.Count];
        var altF = new double[pts.Count];
        for (int i = 0; i < pts.Count; i++)
        {
            double a = atk && pts[i].Kind is "push" or "ip" or "target" or "egress" ? atkAlt : Math.Max(altLeg, cruise);
            bool lw = a < cruise && !helo;                                     // low: 300 m over the highest terrain of the segment (MTR), 0.85 x full throttle
            altF[i] = a == grid.Alts[0] && grid.Mtr ? atk ? atkLow : mtrs[i] : Math.Max(a, mtrs[i]);   // low = local MTR, not the global candidate
            spd[i] = lw ? v * 0.85 : v;
        }
        // times: arrival at target/station = TOT, before it backwards (speed per waypoint)
        int ti = pts.FindIndex(x => x.Kind is "target" or "orbit");
        var times = new DateTime[pts.Count];
        times[ti] = tot;
        for (int i = ti - 1; i >= 0; i--) times[i] = times[i + 1].AddSeconds(-Geo.Dist(pts[i].P, pts[i + 1].P) / spd[i]);
        for (int i = ti + 1; i < pts.Count; i++)
        {
            double sec = Geo.Dist(pts[i - 1].P, pts[i].P) / spd[i];
            if (pts[i].Kind == "orbit2") sec = Math.Max(sec, station > 0 ? station * 60 : 60 * 60);
            times[i] = times[i - 1].AddSeconds(sec);
        }
        if (orbit && station > 0)
        {
            int oi = pts.FindIndex(x => x.Kind == "orbit2");
            times[oi] = tot.AddMinutes(station);
            for (int i = oi + 1; i < pts.Count; i++) times[i] = times[i - 1].AddSeconds(Geo.Dist(pts[i - 1].P, pts[i].P) / spd[i]);
        }
        var t0 = (pts.Count > 0 ? times[0] : tot).AddSeconds(-Geo.Dist(home, pts[0].P) / spd[0] - 360);
        r.Add(new Wp { Name = b.Name, Kind = "start", X = b.X, Z = b.Z, Alt = elev, Spd = 0, T = t0 });
        int wpi = 0;   // navigation points get standard names (WP1, WP2, ...) in route order
        for (int i = 0; i < pts.Count; i++)
        {
            var p = pts[i].P;
            r.Add(new Wp { Name = pts[i].Name == "" ? $"WP{++wpi}" : pts[i].Name, Kind = pts[i].Kind, X = p.X, Z = p.Z, Alt = Math.Min(altF[i], cruise), Spd = spd[i], T = times[i] });
        }
        var lastT = times[^1].AddSeconds(Geo.Dist(pts[^1].P, lp) / spd[^1] + 300);
        r.Add(new Wp { Name = land.Name, Kind = "land", X = land.X, Z = land.Z, Alt = w.Th.Height(land.X, land.Z), Spd = v * 0.6, T = lastT });
        return r;
    }
    /// Line of sight a to b over the terrain (+2 m), sampled every 200 m.
    static bool CanSee(Theater th, P a, double altA, P b, double altB)
    {
        int n = Math.Max(1, (int)(Geo.Dist(a, b) / 200));
        for (int i = 1; i < n; i++)
        {
            double f = (double)i / n;
            var p = Geo.Lerp(a, b, f);
            if (th.Height(p.X, p.Z) + 2 > altA + (altB - altA) * f) return false;
        }
        return true;
    }
    /// Altitude plans for a segment: low = terrain + 300 m (MTR), medium = max(3,000, terrain + 300), cruise altitude = max(package, terrain + 700).
    /// Low level is only a candidate where it beats the others; never the preset.
    public static double[] Plans(World w, Obj b, P tgt, double alt, string type)
    {
        var home = new P(b.X, b.Z);
        double safe = 0;
        int n = Math.Max(1, (int)(Geo.Dist(home, tgt) / 5000));
        for (int i = 0; i <= n; i++) { var p = Geo.Lerp(home, tgt, (double)i / n); safe = Math.Max(safe, w.Th.Peak(p.X, p.Z, 3000)); }
        double lowA = safe + 300;
        return Airframe.Helo(type) ? [lowA] : [lowA, Math.Max(3000, lowA), Math.Max(alt, safe + 700)];
    }
}
