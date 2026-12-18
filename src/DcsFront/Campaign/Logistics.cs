namespace DcsFront;

/// Supply: production, depots, supply lines and convoys, plus the material flow that --balance reads.
static class Logistics
{
    // ---------- Logistics figures (calibration knobs) ----------
    public const double UnitMun = 100, UnitPol = 60;     // stock of a battalion at 100 %
    const double LineKm = 130000, LineRate = 0.07;       // supply line: reach (m of route), fill rate per hour right at the depot
    internal const double PolPerM = 1 / 350000.0;                 // fuel per m of march (full stock = 350 km)

    /// Material flow in t per side and post (diagnosis only: --balance).
    public static readonly Dictionary<string, double> Flow = []; public static void Fl(Side s, string k, double t) { if (t != 0) Flow[$"{s.Label()} {k}"] = Flow.GetValueOrDefault($"{s.Label()} {k}") + t; }

    static double Sup(World w, Side s) => s == w.Player ? 1 : w.SupplyPct / 100.0;   // enemy supply according to difficulty
    internal static double Ground(World w, Side s) => w.Units.Where(u => u.Side == s).Sum(u => u.Str * GroundWar.Pow[u.Kind]);
    // ---------- Depots and supply sources ----------
    /// Production: plant = halls, without power (power station < 30 %) only 40 %; port = overall condition
    static double Prod(Obj f) => f.Kind == OK.Factory ? f.P("Production halls") * (f.P("Power plant") < 0.3 ? 0.4 : 1) : f.Health;

    public static Obj? Depot(World w, Unit u, double maxCost) =>
        w.Objs.Where(o => o.Kind == OK.Depot && o.Side == u.Side && o.Health > 0.2 && o.Node >= 0 && Geo.Dist(o.X, o.Z, u.X, u.Z) < maxCost * 1.2)
              .Select(o => (o, p: FrontGeo.Path(w, u.Node, o.Node, u.Side, true, maxCost)))
              .Where(t => t.p != null).OrderBy(t => FrontGeo.PathLen(w, u.Node, t.p!)).Select(t => t.o).FirstOrDefault();

    internal static Obj? NearestDepot(World w, Unit u) => Depot(w, u, 120000);
    /// Supply line of a unit: next reachable depot with stock (empty ones only as a stopgap), route through own territory without destroyed bridges.
    static (Obj? Dp, List<int> Path) Source(World w, Unit u)
    {
        (Obj? Dp, List<int> Path, double Score) best = (null, [], double.MaxValue);
        foreach (var o in w.Objs.Where(o => o.Kind == OK.Depot && o.Side == u.Side && o.Health > 0.2 && o.Node >= 0 && Geo.Dist(o.X, o.Z, u.X, u.Z) < LineKm))
        {
            if (FrontGeo.Path(w, u.Node, o.Node, u.Side, true, LineKm * 2.5) is not { } p) continue;
            double len = FrontGeo.PathLen(w, u.Node, p);
            if (len > LineKm) continue;
            double score = len + (o.Stock < 20 ? 5e5 : 0) + (o.Fuel < 20 ? 5e5 : 0);
            if (score < best.Score) best = (o, p, score);
        }
        return (best.Dp, best.Path);
    }

    /// Send a load to a depot with room for exactly these goods (army depots first, the emptiest/nearest first): freight train over the track (up to max t),
    /// otherwise truck column (160 t) over the road.
    static bool Dispatch(World w, Side s, Obj? src, int node, double mun, double pol, double max)
    {
        var n0 = w.Nodes[node];
        var dps = w.Objs.Where(o => o.Kind == OK.Depot && o.Side == s && o.Health > 0.2 && (mun > 1 && o.Stock < o.Cap * 0.9 || pol > 1 && o.Fuel < o.Cap * 0.9))
            .OrderBy(o => o.Name.StartsWith("Army") ? 0 : 1)
            .ThenBy(o => (mun > 1 ? o.Stock : 0) / o.Cap + (pol > 1 ? o.Fuel : 0) / o.Cap + Geo.Dist(o.X, o.Z, n0.X, n0.Z) / 300000).ToList();
        foreach (bool rail in new[] { true, false })
            foreach (var d in dps)
            {
                if (FrontGeo.Path(w, node, d.Node, s, true, rail: rail) is not { } path) continue;
                double k = Math.Min(1, (rail ? max : 160) / Math.Max(1, mun + pol)), m = mun * k, p = pol * k;
                int n = (int)Math.Ceiling((m + p) / (rail ? 25 : 10));
                w.Convoys.Add(new Convoy { Id = w.NewId(), Side = s, From = src?.Id ?? -1, Origin = node, To = d.Id, Path = path, Tons = m, Fuel = p, Trucks = n, Trucks0 = n, X = w.Nodes[node].X, Z = w.Nodes[node].Z, Rail = rail });
                if (src != null) { src.Stock -= m; src.Fuel -= p; }
                return true;
            }
        return false;
    }
    /// The hourly supply round: feed-in from outside, production, columns to the front depots, consumption over the supply lines.
    internal static void Supply(World w)
    {
        // Ports: every morning a freighter comes in from sea as long as none is on its way – at the start of the war the first ones are already underway.
        foreach (var p in w.Objs.Where(o => o.Kind == OK.Port && o.Health > 0 && o.Side != Side.None && (w.Time.Hour == 6 || w.Time - w.Start <= TimeSpan.FromHours(1)) && !w.Convoys.Any(c => c.Ship && !c.Navy && c.Reinf < 0 && c.To == o.Id)))
        {
            if (Scenario.SeaGate(w, p) is not var (x, z, k)) { w.Log(p.Side, "supply", $"{p.Name}: no freighter – the port of origin is destroyed.", p.X, p.Z); continue; }
            if (w.S.Sea.Any(g => g.From == p.Name)) continue;                 // the port is itself the port of origin
            var (m, f) = w.S.Cargo(p); m *= k * Sup(w, p.Side); f *= k * Sup(w, p.Side);
            w.Convoys.Add(new Convoy { Id = w.NewId(), Side = p.Side, From = -1, To = p.Id, Tons = m, Fuel = f, Trucks = 8, Trucks0 = 8, X = x, Z = z, Ship = true });
            Fl(p.Side, "+ freighter", m + f);
        }
        // Feed-in from outside the map: at 05 and 17 one train per rail connection – only as long as the place is held.
        if (w.Time.Hour % 12 == 5)
            foreach (var (s, at, mun, pol) in w.S.Gates)
            {
                if (Scenario.Find(w, at) is not { } g) continue;
                if (g.Owner != s) { w.Log(s, "supply", $"Supply feed via {g.Name} cut – town in enemy hands.", g.X, g.Z); continue; }
                if (Dispatch(w, s, null, g.Id, mun * Sup(w, s), pol * Sup(w, s), 800)) Fl(s, "+ feed-in", (mun + pol) * Sup(w, s));
                else w.Log(s, "supply", $"Supply feed via {g.Name}: no route to a depot with space.", g.X, g.Z);
            }
        // Plants produce ammunition (max. 600 t in store), ports clear freighters. From 200 t the load moves on.
        foreach (var f in w.Objs.Where(o => o.Kind is OK.Factory or OK.Port && o.Health > 0))
        {
            if (f.Kind == OK.Factory)
            {
                double made = f.Output * Prod(f) * Sup(w, f.Side);
                Fl(f.Side, "+ production", made); Fl(f.Side, "- factory store full", Math.Max(0, f.Stock + made - 600));
                f.Stock = Math.Min(600, f.Stock + made);
            }
            if (f.Node < 0 || f.Stock + f.Fuel < 200 || w.Convoys.Any(c => c.From == f.Id)) continue;   // hinterland without road connection: the store stays
            if (!Dispatch(w, f.Side, f, f.Node, f.Stock, f.Fuel, 600) && w.Time.Hour % 6 == 0) w.Log(f.Side, "supply", $"{f.Name}: no onward shipment (route cut), stock {f.Stock + f.Fuel:0} t.", f.X, f.Z);
        }
        foreach (var ab in w.Objs.Where(o => o.Kind == OK.Airbase && o.Node < 0))   // airfields in the hinterland off the map: rail from the interior, up to 60 %
        {
            if (ab.BaseId < 0) { ab.Stock = ab.Fuel = ab.Cap; continue; }   // carriers: replenishment ships
            double m = Math.Clamp(ab.Cap * 0.6 - ab.Stock, 0, 5), p = Math.Clamp(ab.Cap * 0.6 - ab.Fuel, 0, 15);
            Fl(ab.Side, "+ hinterland airfields", m + p); ab.Stock += m; ab.Fuel += p;
        }
        // Truck columns: army depot → front depot / airfield. Depots in the main effort of an operation first and full (85 %), at most 3 columns per army depot at a time.
        var prio = w.Axes.Where(a => a.Op is "staging" or "attack").SelectMany(a => w.Units.Where(u => u.Side == a.OpSide && u.Axis == a.Id && u.Dp >= 0).Select(u => u.Dp)).ToHashSet();
        foreach (var t in w.Objs.Where(o => (o.Kind == OK.Depot && !o.Name.StartsWith("Army") || o.Kind == OK.Airbase && o.Node >= 0) && o.Health > 0.2)
                     .OrderByDescending(o => prio.Contains(o.Id)).ThenBy(o => Math.Min(o.Stock, o.Fuel) / Math.Max(1, o.Cap)).ToList())
        {
            double low = prio.Contains(t.Id) ? 0.85 : 0.6;
            if (t.Stock >= t.Cap * low && t.Fuel >= t.Cap * low || w.Convoys.Count(c => c.To == t.Id) >= (prio.Contains(t.Id) ? 2 : 1)) continue;
            Obj? src = null; List<int>? path = null;
            foreach (var s in w.Objs.Where(o => o.Kind == OK.Depot && o.Name.StartsWith("Army") && o.Side == t.Side && o.Health > 0.2 && o.Stock + o.Fuel > 400 && o.Id != t.Id
                                                && w.Convoys.Count(c => c.From == o.Id) < 3).OrderBy(o => Geo.Dist(o.X, o.Z, t.X, t.Z)))
                if ((path = FrontGeo.Path(w, s.Node, t.Node, t.Side, true)) != null) { src = s; break; }
            if (src == null || path == null) { if (w.Time.Hour % 6 == 0) w.Log(t.Side, "supply", $"{t.Name}: no supply route (bridge destroyed, cut off or army depots empty).", t.X, t.Z); continue; }
            double dm = Math.Max(0, t.Cap * 0.9 - t.Stock), dpol = Math.Max(0, t.Cap * 0.9 - t.Fuel), k = 160 / Math.Max(1, dm + dpol);
            double m = Math.Min(Math.Min(dm, dm * k), Math.Max(0, src.Stock - 150)), p = Math.Min(Math.Min(dpol, dpol * k), Math.Max(0, src.Fuel - 150));
            if (m + p < 20) continue;
            src.Stock -= m; src.Fuel -= p;
            int n = (int)Math.Ceiling((m + p) / 10);
            w.Convoys.Add(new Convoy { Id = w.NewId(), Side = t.Side, From = src.Id, Origin = src.Node, To = t.Id, Path = path, Tons = m, Fuel = p, Trucks = n, Trucks0 = n, X = src.X, Z = src.Z });
        }
        // Units: basic consumption, then supply over the supply line (output falls with route length, in rain and with a damaged depot)
        foreach (var u in w.Units.Where(u => !u.InDcs))
        {
            u.Supply = Math.Max(0, u.Supply - 0.004); u.Fuel = Math.Max(0, u.Fuel - 0.003);
            var (dp, path) = Source(w, u);
            u.Dp = dp?.Id ?? -1;
            if (dp == null)
            {
                u.Line = 0;
                if (u.Supply < 0.5 || u.Fuel < 0.4) u.Why = $"cut off – no depot reachable (ammo {u.Supply:P0}, fuel {u.Fuel:P0})";
                continue;
            }
            double len = FrontGeo.PathLen(w, u.Node, path);
            u.Line = Math.Clamp(1 - len / LineKm, 0, 1) * (w.Wx.Rain ? 0.8 : 1) * Math.Min(1, dp.Health / 0.6);
            double r = LineRate * u.Line;
            double am = Math.Max(0, Math.Min(Math.Min(r, 1 - u.Supply), dp.Stock / UnitMun)), ap = Math.Max(0, Math.Min(Math.Min(r, 1 - u.Fuel), dp.Fuel / UnitPol));
            u.Supply += am; u.Fuel += ap; dp.Stock -= am * UnitMun; dp.Fuel -= ap * UnitPol;
            Fl(u.Side, "- Truppenversorgung", am * UnitMun + ap * UnitPol);
            FrontGeo.FlowOn(w, u.Node, path, am * UnitMun + ap * UnitPol);
            if (u.Supply < 0.4 || u.Fuel < 0.3)
                u.Why = $"ammo {u.Supply:P0}, fuel {u.Fuel:P0}: " + (dp.Stock < 20 || dp.Fuel < 20 ? $"{dp.Name} empty" : $"{len / 1000:0} km supply route from {dp.Name}, line {u.Line:P0}");
        }
    }

    internal static void Deliver(World w, Convoy c)
    {
        var t = w.Objs.FirstOrDefault(o => o.Id == c.To);
        w.Convoys.Remove(c);
        if (c.Reinf >= 0) { CampaignOps.Spawn(w, c.Reinf, w.Nodes[t?.Node ?? (c.Path.Count > 0 ? c.Path[^1] : FrontGeo.StartNode(w, c))], c.Trucks / (double)Math.Max(1, c.Trucks0)); return; }
        if (t == null || t.Side != c.Side) { Fl(c.Side, "- transport lost", c.Tons + c.Fuel); return; }
        Fl(c.Side, "- store full on arrival", Math.Max(0, t.Stock + c.Tons - t.Cap) + Math.Max(0, t.Fuel + c.Fuel - t.Cap));
        t.Stock = Math.Min(t.Cap, t.Stock + c.Tons); t.Fuel = Math.Min(t.Cap, t.Fuel + c.Fuel);
        t.LastDeliv = w.Time;                                       // a port without deliveries for `Hours` is blockaded (campaign goal)
    }
}
