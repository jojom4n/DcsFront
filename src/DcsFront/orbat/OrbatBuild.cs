using System.Text.Json.Nodes;

namespace DcsFront;

/// Puts the order of battle on the map: the world from a Setup (Create), the graph of places and tracks,
/// the objects, units and squadrons, and the retrofits of older saves (Upgrade). Data and queries live in
/// Scenario, the name pools in Callsigns. Depends on: Scenario, Callsigns, Model, Geo, GroundWar.Snapshot.
static class OrbatBuild
{
    /// Naval war: one surface group per side off its own most important port (Caucasus: Moskwa group against US cruisers, Gulf: Iranian missile boats).
    static void AddNavy(World w)
    {
        foreach (var s in new[] { Side.Red, Side.Blue })
        {
            var home = w.Objs.Where(o => o.Kind == OK.Port && o.Side == s).MaxBy(o => o.Value);
            if (home == null || Scenario.Offshore(w, home) is not { } p) continue;
            var (name, types, ssm) = s == Side.Blue ? ("Blue Surface Group", new[] { "TICONDEROG", "PERRY", "PERRY" }, 16)
                : w.Map == "PersianGulf" ? ("IRIN Missile Boat Group", new[] { "MOLNIYA", "MOLNIYA", "MOLNIYA" }, 8) : (w.Map == "Caucasus" ? "Black Sea Fleet SAG" : w.Map == "Syria" ? "Russian Mediterranean Squadron" : "Red Surface Group", new[] { "MOSCOW", "REZKY", "ALBATROS" }, 16);
            var c = new Convoy { Id = w.NewId(), Side = s, From = -1, To = home.Id, Ship = true, Navy = true, Name = name, Types = [.. types], Trucks = types.Length, Trucks0 = types.Length, Missiles = ssm, Ssm = ssm, X = p.X, Z = p.Z };
            w.Convoys.Add(c);
            w.Intel(s.Enemy())[$"C{c.Id}"] = new Sight { X = p.X, Z = p.Z, T = w.Time, Src = "Pre-war intel", Str = c.Trucks };   // berth known
        }
    }

    /// Bring saves of older versions up to date (idempotent): ports, fuel, snow passes, tracks.
    public static void Upgrade(World w)
    {
        foreach (var p in w.Objs.Where(o => o.Kind == OK.Port && o.Cap == 0)) { p.Cap = 1500; p.Output = 0; }   // ports live off freighters
        if (w.Version < 2)
        {
            foreach (var o in w.Objs.Where(o => o.Kind is OK.Depot or OK.Airbase or OK.Port)) o.Fuel = Math.Min(o.Cap, o.Stock);
            foreach (var o in w.Objs.Where(o => o.Kind == OK.Factory)) o.Output = Scenario.FactoryOutput;
            w.Version = 2;
        }
        if (w.Version < 3) { AddDecoys(w); w.Version = 3; }
        if (w.Version < 4) { PrewarIntel(w); w.Version = 4; }
        if (w.Version < 6)                                                  // retrofit new squadrons (helicopters, transports) if their place is still in own hands; grounded pilots get Ids
        {
            foreach (var d in w.S.Sqns.Where(d => w.Sqns.All(q => q.Name != d.Name) && w.Base(d.Base) is { } b && b.Side == d.S)) AddSqn(w, d);
            foreach (var d in w.Downed.Where(d => d.Id == 0)) d.Id = w.NewId();
            w.Version = 6;
        }
        if (w.Version < 7) w.Version = 7;
        if (w.Version < 8) { AddNavy(w); w.Version = 8; }
        if (w.Version < 9) { w.Esc = 2; AddTels(w); w.Version = 9; }       // wars in progress: no cap retrofitted afterwards
        if (w.Version < 10) w.Version = 10;                               // campaign goals: an old save simply carries the empty goal list
        foreach (var e in w.Edges.Where(e => e.Pass))
            e.Snow = new[] { w.Nodes[e.A].Name, w.Nodes[e.B].Name } is var n && w.S.Snow.Any(p => n.Contains(p.A) && n.Contains(p.B));
        if (w.Edges.Any(e => e.Rail) || w.S.Rail.Length == 0) return;
        var seen = new HashSet<(int, int)>();
        foreach (var line in w.S.Rail)
            for (int i = 1; i < line.Length; i++)
            {
                var a = Scenario.Find(w, line[i - 1]); var b = Scenario.Find(w, line[i]);   // the rail table is the map's, the road network only the war's band
                if (a == null || b == null) continue;
                if (!seen.Add((Math.Min(a.Id, b.Id), Math.Max(a.Id, b.Id)))) continue;
                double d = Geo.Dist(a.X, a.Z, b.X, b.Z) * 1.15;                // the track winds
                var e = new Edge { Id = w.Edges.Count, A = a.Id, B = b.Id, Len = d, Cost = d, Rail = true };
                var br = w.Objs.Where(o => o.Kind == OK.Bridge).Select(o => (o, d: Geo.SegDist(new P(o.X, o.Z), new P(a.X, a.Z), new P(b.X, b.Z)))).Where(t => t.d < 2500).OrderBy(t => t.d).FirstOrDefault();
                if (br.o != null) e.Bridge = br.o.Id;                          // river crosses road and rail: one bridge blocks both
                w.Edges.Add(e);
            }
        w.Link();
    }

    // ---------- ground forces (all maps) ----------

    public static World Create(Theater th, int seed = 1, string id = "caucasus", string carrier = "", Setup? custom = null, TimeSpan? at = null)
    {
        var set = custom ?? Scenario.Get(id);
        Geo.Use(th.Map);
        var w = new World { Th = th, S = set, Scen = set.Id, Map = set.Map, Name = set.Name, Seed = seed, DeadlineDays = set.DeadlineDays,
            Goals = [.. set.Objectives.Select(o => new Goal { Kind = o.Kind, Target = o.Target, For = o.For, Hours = o.Hours })], RngState = unchecked(0x2545F4914F6CDD1DL ^ (seed * (long)0x9E3779B97F4A7C15UL)) };
        if (at is { } t) w.Time = w.Start = w.Start.Date + t;                // time of the start of the war from the start dialog
        BuildGraph(w);
        BuildAxes(w);
        BuildObjects(w);
        AddDecoys(w);
        Hold(w);
        PrewarIntel(w);
        AddNavy(w);
        AddTels(w);
        w.Esc = set.Axes.Length == 0 ? 1 : 0;                           // pure air/sea war: industry free from the start
        Upgrade(w);
        BuildUnits(w);
        if (Scenario.Carriers.ContainsKey(carrier) && set.Cv.Lat != 0)            // carrier: station at sea, no target (value 0), supplied by supply ships
        {
            var (cx, cz) = Geo.ToXZ(set.Cv.Lat, set.Cv.Lon);
            w.Objs.Add(new Obj { Id = w.NewId(), Kind = OK.Airbase, Name = Scenario.Carriers[carrier].Name, Side = Side.Blue, X = cx, Z = cz, BaseId = -1, Sys = carrier, Stock = 2000, Fuel = 2000, Cap = 2000 });
        }
        BuildAir(w);
        GroundWar.Snapshot(w);
        w.Log(Side.None, "start", set.Start);
        return w;
    }

    static void BuildGraph(World w)
    {
        var th = w.Th;
        var keys = w.S.Axes.SelectMany(a => a.Keys).Concat(w.S.Objs.Select(o => o.At)).Concat(w.S.Passes.SelectMany(p => new[] { p.A, p.B }))
            .Concat(w.S.Oob.Select(o => o.At)).Concat(w.S.Reinf.Select(r => r.At)).Concat(w.S.Decoys.Select(d => d.At)).ToHashSet();
        var gates = w.S.Gates.Select(g => g.At).ToHashSet();          // feed-in from outside the map: by definition beyond the combat band, still a station
        var hinter = w.S.Rail.Where(l => l.Any(n => gates.Contains(n))).SelectMany(l => l).ToHashSet();   // its trains run over the whole line to the front
        var cand = th.Towns.Where(t => (w.S.InWar(t.X, t.Z) || gates.Contains(t.Name) || hinter.Contains(t.Name))
            && (keys.Contains(t.Name) || gates.Contains(t.Name) || hinter.Contains(t.Name) || !th.Water(t.X, t.Z)) && Scenario.Owner(w, t.X, t.Z) != Side.None)
            .OrderByDescending(t => keys.Contains(t.Name) || gates.Contains(t.Name) || hinter.Contains(t.Name) ? 1e9 : t.Light).ToList();
        foreach (var t in cand)
        {
            if (w.Nodes.Any(n => n.Name == t.Name && keys.Contains(t.Name))) continue;
            if (!keys.Contains(t.Name) && w.Nodes.Any(n => Geo.Dist(n.X, n.Z, t.X, t.Z) < 6500)) continue;
            w.Nodes.Add(new Node { Id = w.Nodes.Count, Name = t.Name, X = t.X, Z = t.Z, Size = t.Light, Owner = Scenario.Owner(w, t.X, t.Z) });
        }
        var seen = new HashSet<(int, int)>();
        foreach (var n in w.Nodes)
            foreach (var m in w.Nodes.Where(m => m != n).OrderBy(m => Geo.Dist(n.X, n.Z, m.X, m.Z)).Take(5))
            {
                double d = Geo.Dist(n.X, n.Z, m.X, m.Z);
                if (d > 32000 || !seen.Add((Math.Min(n.Id, m.Id), Math.Max(n.Id, m.Id)))) continue;
                if (Terrain(th, n, m) is { } cost) w.Edges.Add(new Edge { Id = w.Edges.Count, A = n.Id, B = m.Id, Len = d, Cost = cost });
            }
        foreach (var (a, b, name) in w.S.Passes)
        {
            // the pass belongs to the map, not to every front: outside the band the war holds no station there
            if (w.Nodes.FirstOrDefault(n => n.Name == a) is not { } na || w.Nodes.FirstOrDefault(n => n.Name == b) is not { } nb) continue;
            double d = Geo.Dist(na.X, na.Z, nb.X, nb.Z);
            w.Edges.Add(new Edge { Id = w.Edges.Count, A = na.Id, B = nb.Id, Len = d * 1.3, Cost = d * 3, Pass = true });
        }
        w.Link();
        // connectivity: join separate parts at the shortest passable point
        while (true)
        {
            var comp = Components(w);
            if (comp.Distinct().Count() <= 1) break;
            var main = comp.GroupBy(c => c).MaxBy(g => g.Count())!.Key;
            var best = (d: double.MaxValue, a: -1, b: -1);
            foreach (var n in w.Nodes.Where(n => comp[n.Id] != main))
                foreach (var m in w.Nodes.Where(m => comp[m.Id] == main))
                {
                    double d = Geo.Dist(n.X, n.Z, m.X, m.Z);
                    if (d < best.d) best = (d, n.Id, m.Id);
                }
            var (na2, nb2) = (w.Nodes[best.a], w.Nodes[best.b]);
            w.Edges.Add(new Edge { Id = w.Edges.Count, A = na2.Id, B = nb2.Id, Len = best.d, Cost = (Terrain(th, na2, nb2) ?? best.d * 4) });
            w.Link();
        }
    }

    /// Movement cost of an edge (m, weighted by gradient) or null when impassable (summit/sea).
    static double? Terrain(Theater th, Node a, Node b)
    {
        double d = Geo.Dist(a.X, a.Z, b.X, b.Z), climb = 0, prev = th.Height(a.X, a.Z);
        int n = Math.Max(2, (int)(d / 700)), water = 0;
        for (int i = 1; i <= n; i++)
        {
            double f = (double)i / n, x = a.X + (b.X - a.X) * f, z = a.Z + (b.Z - a.Z) * f;
            if (th.Clipped(x, z)) return null;
            double h = th.Height(x, z);
            if (h < 1 && th.Sea(x, z)) water++;
            climb += Math.Abs(h - prev);
            prev = h;
        }
        if (water > n * 0.25) return null;
        return d * (1 + climb / d * 12);
    }

    static int[] Components(World w)
    {
        var c = Enumerable.Repeat(-1, w.Nodes.Count).ToArray();
        int k = 0;
        foreach (var s in w.Nodes)
        {
            if (c[s.Id] >= 0) continue;
            var st = new Stack<int>([s.Id]);
            c[s.Id] = k;
            while (st.Count > 0)
            {
                int v = st.Pop();
                foreach (var e in w.Nodes[v].Adj)
                {
                    int o = w.Edges[e].Other(v);
                    if (c[o] < 0) { c[o] = k; st.Push(o); }
                }
            }
            k++;
        }
        return c;
    }

    static void BuildAxes(World w)
    {
        foreach (var (name, push, keys) in w.S.Axes)
            w.Axes.Add(new Axis { Id = w.Axes.Count, Name = name, Push = push, Keys = keys.Select(k => Scenario.Town(w, k).Id).ToList() });
        var all = w.Axes.SelectMany(a => a.Keys).Distinct().ToList();
        foreach (var n in all.Count == 0 ? [] : w.Nodes)
        {
            var k = all.MinBy(id => Geo.Dist(n.X, n.Z, w.Nodes[id].X, w.Nodes[id].Z));
            if (Geo.Dist(n.X, n.Z, w.Nodes[k].X, w.Nodes[k].Z) < 28000) n.Key = k;
        }
        foreach (var id in all) w.Nodes[id].Key = id;
    }

    static void AddDecoys(World w)
    {
        foreach (var (s, at, name, sys) in w.S.Decoys)
        {
            var t = Scenario.Town(w, at);
            var (x, z) = Scenario.Near(w, t.X, t.Z, 6000);
            var sam = Scenario.Sams[sys];
            var o = new Obj { Id = w.NewId(), Kind = OK.Sam, Name = name, Side = s, X = x, Z = z, Node = t.Id, Value = 1, Sys = sys, Decoy = true, Missiles = sam.Missiles };
            if (Scenario.Specs.TryGetValue(sys, out var sp)) { o.Range = sp.MaxKm * 1000; o.Ring = sp.RingKm * 1000; o.MinRange = sp.MinKm * 1000; o.MaxAlt = sp.MaxAlt; o.MinAlt = sp.MinAlt; o.IsIR = sp.IR; }
            w.Objs.Add(o);
        }
    }

    /// Prewar recon: the enemy knows the peacetime positions of the air defence (decoys too). Knowing them forces a displacement (Sim) –
    /// from then on the sighting shows nothing until radar warning, recon or BDA renews it.
    static void PrewarIntel(World w)
    {
        foreach (var o in w.Objs.Where(o => o.Kind == OK.Sam && o.Health > 0))
            w.Intel(o.Side.Enemy()).TryAdd($"O{o.Id}", new Sight { X = o.X, Z = o.Z, T = w.Time, Src = "Pre-war intel", Str = o.Health });
    }

    /// Opening position after the first fights: held places change side together with their surroundings and targets; the loser's air defence there is gone.
    static void Hold(World w)
    {
        var ids = new HashSet<int>();
        foreach (var (at, s) in w.S.Held)
        {
            var t = Scenario.Find(w, at);                    // outside the band or merged into a nearer place: nothing changes hands there, say so instead of dying
            if (t == null) { Console.WriteLine($"       held {at}: not a place of this road network, ignored"); continue; }
            foreach (var n in w.Nodes.Where(n => n.Id == t.Id || n.Key == t.Id)) { n.Owner = s; ids.Add(n.Id); }
        }
        w.Objs.RemoveAll(o => ids.Contains(o.Node) && o.Kind is OK.Sam or OK.Ewr && o.Side != w.Nodes[o.Node].Owner);
        foreach (var o in w.Objs)
            if (o.Kind == OK.Bridge) { var e = w.Edges[o.Edge]; if (w.Nodes[e.A].Owner == w.Nodes[e.B].Owner) o.Side = w.Nodes[e.A].Owner; }
            else if (ids.Contains(o.Node)) o.Side = w.Nodes[o.Node].Owner;
        foreach (var o in w.Objs.Where(o => o.Kind == OK.Sam && o.Range <= 40000))   // short/medium battery that already reaches the new front: it has displaced (large-range systems keep their distance and stay)
        {
            double Gap(double x, double z) => w.Nodes.Where(n => n.Owner == o.Side.Enemy()).Min(n => Geo.Dist(n.X, n.Z, x, z));
            if (ids.Count == 0 || Gap(o.X, o.Z) >= o.Range) continue;
            if (w.Nodes.Where(n => n.Owner == o.Side && Gap(n.X, n.Z) > o.Range + 3000).MinBy(n => Geo.Dist(n.X, n.Z, o.X, o.Z)) is { } to)
                ((o.X, o.Z), o.Node) = (Scenario.Near(w, to.X, to.Z, 2000), to.Id);
        }
    }

    /// Missile launchers (Scud/MLRS): standing spread out in the area, prefer to fire at night, change position after every shot (RocketWar.Launchers).
    static void AddTels(World w)
    {
        foreach (var (s, at, n, sys) in w.S.Tels)
        {
            var t = Scenario.Find(w, at);
            var tw = t == null ? w.Th.Towns.FirstOrDefault(x => x.Name == at) : null;
            if (t == null && tw == null || t != null && t.Owner != s) continue;
            for (int i = 0; i < n; i++)
            {
                var (x, z) = Scenario.Near(w, t?.X ?? tw!.X, t?.Z ?? tw!.Z, 10000);
                w.Objs.Add(new Obj { Id = w.NewId(), Kind = OK.Tel, Name = $"{sys} launcher {at}-{i + 1}", Side = s, X = x, Z = z, Node = t?.Id ?? -1, Value = 4, Sys = sys, Missiles = 6 });
            }
        }
    }

    static void BuildObjects(World w)
    {
        foreach (var b in w.Th.Bases.Where(b => !w.S.Neutral.Contains(b.Id)))
        {
            var side = w.S.BlueBases.Contains(b.Id) ? Side.Blue : Side.Red;
            var node = w.S.InWar(b.X, b.Z) ? w.Nodes.MinBy(n => Geo.Dist(n.X, n.Z, b.X, b.Z)) : null;
            w.Objs.Add(new Obj { Id = w.NewId(), Kind = OK.Airbase, Name = b.Name, Side = side, X = b.X, Z = b.Z, BaseId = b.Id, Node = node?.Id ?? -1, Value = 4, Stock = 600, Fuel = 1200, Cap = 2000 });
        }
        foreach (var (k, s, at, name, value, sys) in w.S.Objs)
        {
            var t = w.Nodes.FirstOrDefault(n => n.Name == at);                // hinterland (not in the road network): target without ground connection
            var tw = t == null ? w.Th.Towns.FirstOrDefault(n => n.Name == at) ?? throw new Exception("Scenario.Town missing on the map: " + at) : null;
            var (x, z) = k == OK.Port ? (t?.X ?? tw!.X, t?.Z ?? tw!.Z)      // the harbour is the place itself, water included: the sea lane runs to it and must not be bent inland
                : Scenario.Near(w, t?.X ?? tw!.X, t?.Z ?? tw!.Z, t == null ? 1500 : k == OK.Sam ? 6000 : k == OK.Ewr ? 4000 : 2500);
            var o = new Obj { Id = w.NewId(), Kind = k, Name = name, Side = s, X = x, Z = z, Node = t?.Id ?? -1, Value = value, Sys = sys };
            if (k == OK.Depot) { o.Cap = name.StartsWith("Army") ? 4000 : 2000; o.Stock = o.Fuel = o.Cap * 0.6; }
            if (k == OK.Factory) o.Output = Scenario.FactoryOutput;
            if (Scenario.Sams.TryGetValue(sys, out var sam)) o.Missiles = sam.Missiles;
            if (k == OK.Ewr) { o.Range = 250000; o.MaxAlt = 30000; }
            else if (k == OK.Sam && Scenario.Specs.TryGetValue(sys, out var sp)) { o.Range = sp.MaxKm * 1000; o.Ring = sp.RingKm * 1000; o.MinRange = sp.MinKm * 1000; o.MaxAlt = sp.MaxAlt; o.MinAlt = sp.MinAlt; o.IsIR = sp.IR; }
            w.Objs.Add(o);
        }
        foreach (var (name, lat, lon) in w.S.Bridges)
        {
            var (x, z) = Geo.ToXZ(lat, lon);
            var e = w.Edges.Where(e => e.Bridge < 0).MinBy(e => Geo.SegDist(new P(x, z), new P(w.Nodes[e.A].X, w.Nodes[e.A].Z), new P(w.Nodes[e.B].X, w.Nodes[e.B].Z)))!;
            var side = w.Nodes[e.A].Owner == w.Nodes[e.B].Owner ? w.Nodes[e.A].Owner : Scenario.Owner(w, x, z);
            var o = new Obj { Id = w.NewId(), Kind = OK.Bridge, Name = name, Side = side, X = x, Z = z, Edge = e.Id, Node = e.A, Value = 3 };
            e.Bridge = o.Id;
            w.Objs.Add(o);
        }
    }

    static void BuildUnits(World w)
    {
        foreach (var (s, k, ax, role, at, tpl, name) in w.S.Oob)
        {
            var n = Scenario.Town(w, at);
            var f = w.S.Held.Length > 0 && role == "front" && ax >= 0 ? FrontGeo.Front(w, w.Axes[ax]) : null;
            if (n.Owner != s)                                               // place already lost (opening position): front units to the new front, otherwise nearest own place
                n = f is { } fb ? w.Nodes[s == Side.Red ? fb.R : fb.B] : w.Nodes.Where(m => m.Owner == s).MinBy(m => Geo.Dist(m.X, m.Z, n.X, n.Z))!;
            else if (f is { } fr && s == Side.Red && k != UK.Art) n = w.Nodes[fr.R];   // the attacker has already advanced
            Scenario.NewUnit(w, s, k, ax, role, n, tpl, name);
        }
    }

    static void BuildAir(World w) { foreach (var d in w.S.Sqns) AddSqn(w, d); }

    /// Difficulty like the campaign options in BMS, relative to the player's enemy: squadron strength, ground strength (above 100 %: own
    /// units are weaker, more than full is not possible), air defence (below 100 %: fewer sites, above: more missiles), pilot skill, supply.
    public static void Difficulty(World w, int air, int ground, int sam, int skill, int supply)
    {
        var e = w.Player.Enemy();
        (w.AirPct, w.GroundPct, w.SamPct, w.SkillAdj, w.SupplyPct) = (air, ground, sam, skill, supply);
        foreach (var q in w.Sqns.Where(q => q.Side == e && q.Roles.Any(r => r is not ("AWACS" or "Tanker" or "Transport" or "CSAR"))))
        {
            q.Ac = q.Size = Math.Max(2, (int)Math.Round(q.Size * air / 100.0));
            while (q.Pilots.Count < q.Ac + 2) q.Pilots.Add(new Pilot { Name = Scenario.PilotName(w, e, q.Country), Skill = 1 + (int)(w.Rnd() * 2.2) });
        }
        foreach (var p in w.Sqns.Where(q => q.Side == e).SelectMany(q => q.Pilots)) p.Skill = Math.Clamp(p.Skill + skill, 0, 3);
        foreach (var u in w.Units) u.Str = Math.Clamp(u.Side == e ? u.Str * ground / 100.0 : ground > 100 ? u.Str * 100.0 / ground : u.Str, 0.2, 1);
        var sams = w.Objs.Where(o => o.Side == e && o.Kind == OK.Sam && !o.Decoy).OrderBy(o => o.Value).ThenBy(o => o.Id).ToList();
        if (sam < 100)
            foreach (var o in sams.Take((int)Math.Round(sams.Count * (100 - sam) / 100.0))) { w.Objs.Remove(o); w.Intel(w.Player).Remove($"O{o.Id}"); }
        else foreach (var o in sams) o.Missiles = (int)Math.Round(o.Missiles * sam / 100.0);
        w.History.Clear(); GroundWar.Snapshot(w);
    }

    static void AddSqn(World w, (Side S, string Country, string Type, string Name, int Base, int N, string Roles) d)
    {
        var (s, country, type, name, baseId, n, roles) = d;
        var b = s == Side.Blue && (w.S.CarrierSqns.Length == 0 || w.S.CarrierSqns.Contains(name, StringComparer.OrdinalIgnoreCase))
                && w.Objs.FirstOrDefault(o => o.Kind == OK.Airbase && o.BaseId < 0) is { } cv && Scenario.Deck(cv.Sys, type) && w.Sqns.Count(q => q.Base == cv.Id) < 2 ? cv   // the deck takes what its flight deck can handle, two squadrons at most
            : w.Base(baseId) ?? Home(w, s, type, roles);
        if (b.Side != s) b = w.Objs.Where(o => o.Kind == OK.Airbase && o.Side == s && o.BaseId > 0).MinBy(o => Geo.Dist(o.X, o.Z, b.X, b.Z)) ?? b;   // place already lost (opening position)
        var q = new Sqn { Id = w.NewId(), Side = s, Country = country, Type = type, Name = name, Base = b.Id, Ac = n, Size = n, Roles = roles.Split(','), Cs = s == Side.Blue ? 1 + w.Sqns.Count(x => x.Side == Side.Blue) : 0 };
        for (int i = 0; i < n + 2; i++)
        {
            q.Pilots.Add(new Pilot { Name = Scenario.PilotName(w, s, country), Skill = Math.Clamp(1 + (int)(w.Rnd() * 2.2) + (s != w.Player ? w.SkillAdj : 0), 0, 3) });
        }
        w.Sqns.Add(q);
    }

    /// Place for a squadron with no given one (added at the start): at an own squadron of the same type with a shared role, otherwise the place with the fewest squadrons.
    static Obj Home(World w, Side s, string type, string roles) =>
        w.Sqns.Where(q => q.Side == s && Airframe.Helo(q.Type) == Airframe.Helo(type) && q.Roles.Intersect(roles.Split(',')).Any())
            .Select(q => w.Objs.FirstOrDefault(o => o.Id == q.Base)).FirstOrDefault(o => o is { BaseId: > 0 } && o.Side == s)
        ?? w.Objs.Where(o => o.Kind == OK.Airbase && o.Side == s && o.BaseId > 0).MinBy(o => w.Sqns.Count(q => q.Base == o.Id))!;

    /// New squadron arrives: on its own place if it is still own and usable, otherwise on the own place with the most squadrons
    public static void Arrive(World w, (int H, Side S, string Country, string Type, string Name, int Base, int N, string Roles) a)
    {
        var b = w.Base(a.Base) is { } b0 && b0.Side == a.S && b0.Health > 0.3 ? b0
            : w.Objs.Where(o => o.Kind == OK.Airbase && o.Side == a.S && o.BaseId > 0 && o.Health > 0.3).MaxBy(o => w.Sqns.Count(q => q.Base == o.Id));
        if (b == null) return;
        int n = a.S != w.Player ? Math.Max(2, (int)Math.Round(a.N * w.AirPct / 100.0)) : a.N;
        AddSqn(w, (a.S, a.Country, a.Type, a.Name, b.BaseId, n, a.Roles));
        w.Log(a.S, "air", $"Reinforcements: {a.Name} ({n} {a.Type}) arrives at {w.Base(w.Sqns[^1].Base)?.Name ?? b.Name} and joins the air war.", b.X, b.Z);
    }
}
