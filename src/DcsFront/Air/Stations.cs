    /// Sea target attack only with anti-ship missiles (Harpoon, Kh-31A, Kh-35, Kh-22) in the loadout of the pattern
namespace DcsFront;

/// Stations and bases: where the orbiting flights stand (CAP over the front, AWACS
/// and tanker tracks), which airfield a squadron flies from and whether it can.

record Station(string Name, P Pos, double Alt, string Task, bool Night = false, string Zone = "")   // Name: the track as the campaign declares it (its identity); Zone: what the crew reads - the place it guards
{
    public string Show => Zone == "" ? Name : Zone;
}

static class Stations
{
    public static string TargetName(World w, string kind, int id) => kind switch { "obj" or "lift" => Intel.ObjName(w, id), "unit" => w.Units.FirstOrDefault(u => u.Id == id)?.Name ?? "Unit", "node" or "drop" => w.Nodes[id].Name, "convoy" => w.Convoys.FirstOrDefault(c => c.Id == id) is { Navy: true } c ? c.Name : "Convoy", _ => "" };
    internal static HashSet<(string, int)> Targeted(World w, Side s) => w.Pkgs.Where(p => p.Side == s && p.Flights.Any(id => w.Flights.FirstOrDefault(f => f.Id == id) is { Done: false })).Select(p => (p.TargetKind, p.Target)).ToHashSet();
    /// De-duplication band (BMS): a live own package with the same task that already flies within
    /// similarNm of this position at about the same time (tasks.txt). Returns it, otherwise null.
    internal static Pkg? Similar(World w, Side s, P pos, string task, DateTime tot)
    {
        if (!Tasks.All.TryGetValue(task, out var r) || r.SimilarNm <= 0) return null;
        foreach (var p in w.Pkgs.Where(p => p.Side == s && p.Task == task && !p.TargetKind.StartsWith("station:")
                                            && p.Flights.Any(id => w.Flights.FirstOrDefault(f => f.Id == id) is { Done: false })))
            if (Math.Abs((p.Tot - tot).TotalMinutes) <= r.SimilarMin
                && w.Flights.Where(f => f.Pkg == p.Id && !f.Done).Any(f => f.Route.Any(wp => Geo.Dist(wp.X, wp.Z, pos.X, pos.Z) <= r.SimilarNm * 1852)))
                return p;
        return null;
    }
    internal static DateTime OrbitEnd(Flight f) => f.Route.LastOrDefault(r => r.Kind == "orbit2")?.T ?? f.Tot;
    /// CAP: over own front position on an axis (30 km back) or fixed (start layout); Night = held at night too. Never inside the screen of known SAMs.
    internal static IEnumerable<Station> CapStations(World w, Side s)
    {
        foreach (var st in RawCaps(w, s))
        {
            var p = Clear(w, s, st.Pos, st.Alt);
            yield return st with { Pos = p, Zone = Place(w, p, st.Name) };
        }
    }
    internal static IEnumerable<Station> RawCaps(World w, Side s)
    {
        var at = new List<P>();
        foreach (var (name, ax, night, side, x, z) in w.S.Caps)
        {
            if (ax < 0) { if (side == s) { at.Add(new P(x, z)); yield return new Station(name, new(x, z), 8000, "CAP", night); } continue; }
            if (ax >= w.Axes.Count || FrontGeo.Front(w, w.Axes[ax]) is not var (rf, bf)) continue;
            var own = w.Nodes[s == Side.Red ? rf : bf]; var en = w.Nodes[s == Side.Red ? bf : rf];
            double brg = Geo.Brg(new P(en.X, en.Z), new P(own.X, own.Z));
            var p = Geo.Move(new P(own.X, own.Z), brg, 30000);
            at.Add(p);
            yield return new Station(name, p, 8000, "CAP", night);
        }
        // the deck is an airfield like any other: its own CAP, unless a declared track already covers the water here
        foreach (var cv in w.Objs.Where(o => o.Kind == OK.Airbase && o.BaseId < 0 && o.Side == s && o.Health > 0.3))
            if (at.All(p => Geo.Dist(p.X, p.Z, cv.X, cv.Z) > 40000))
                yield return new Station($"CAP {cv.Name}", new(cv.X, cv.Z), 8000, "CAP", true);
    }
    /// What a station is called in an order: the nearest place worth naming - the biggest settlement within 60 km
    /// counts, so a track over the hills reads "CAP Senaki" and not the hamlet beside it. Over open water the
    /// declared name stays (Hormuz, the carrier).
    static string Place(World w, P p, string fallback)
    {
        var near = w.Nodes.Select(n => (n.Name, n.Size, D: Geo.Dist(n.X, n.Z, p.X, p.Z))).Where(x => x.D < 60000).ToList();
        if (near.Count == 0) return fallback;
        return near.Where(x => x.Size >= near.Max(x => x.Size) * 0.4).OrderBy(x => x.D).First().Name;
    }

    internal static IEnumerable<Station> SupportStations(World w, Side s) => w.S.Support.Where(t => t.S == s).Select(t => new Station(t.Name, Clear(w, s, new(t.X, t.Z), t.Alt), t.Alt, t.Task));

    /// Push a station out of the rings of known SAM sites (5 km clearance): fighters, AWACS and tankers do not orbit inside the enemy screen.
    internal static P Clear(World w, Side s, P p, double alt)
    {
        var th = ThreatModel.Threats(w, s, alt);
        for (int i = 0; i < 8 && th.FirstOrDefault(t => Geo.Dist(t.X, t.Z, p.X, p.Z) < t.R + 5000) is { } t; i++)
            p = Geo.Move(new P(t.X, t.Z), Geo.Brg(new P(t.X, t.Z), p), t.R + 5000);
        return p;
    }

    public static int Free(World w, Sqn q) => q.Ac - w.Flights.Where(f => f.Sqn == q.Id && f.Status == "planned").Sum(f => f.N);   // Ac = aircraft on the ground, launched ones are already deducted
    internal static Obj BaseOf(World w, Sqn q) => w.Objs.First(o => o.Id == q.Base);
    /// ai: the AI keeps two aircraft per playable squadron standing for the player task list.
    internal static bool Usable(World w, Sqn q, int n, bool ai = true) { var b = BaseOf(w, q); return FlightOps.Open(b) && b.Side == q.Side && b.Fuel > Loadout.PolOf(q.Type) * n && b.Stock > 0.4 * n && Free(w, q) >= n + (ai && q.Player ? 2 : 0); }
}
