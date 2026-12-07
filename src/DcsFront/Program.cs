using System.Diagnostics;
using System.IO.Compression;
using System.Text.RegularExpressions;

namespace DcsFront;

static class Program
{
    public static readonly string? Dev = Environment.GetEnvironmentVariable("DCSFRONT_DEV");   // developer run: own data folder, no browser
    /// Optional parts chosen in the setup ({app}\options.ini, e.g. "Splash=0"); without the file (developer, tests) everything is on.
    public static bool Opt(string key) => !(File.Exists(Path.Combine(AppContext.BaseDirectory, "options.ini"))
        && File.ReadLines(Path.Combine(AppContext.BaseDirectory, "options.ini")).Any(l => l.Trim().Equals(key + "=0", StringComparison.OrdinalIgnoreCase)));
    public static string Dir => Dev ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DcsFront");
    public static string SavedGames => new[] { "DCS", "DCS.openbeta" }.Select(n => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Saved Games", n))
        .FirstOrDefault(Directory.Exists) ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Saved Games", "DCS");

    static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        if (args.Contains("--test")) return Test(Theater.Get("Caucasus"), args.Contains("gulf"));
        if (args.Contains("--balance")) { var set = Scenario.All.FirstOrDefault(s => args.Contains(s.Id)) ?? Scenario.Caucasus; Balance(Theater.Get(set.Map), args.Select(a => int.TryParse(a, out var n) ? n : 0).FirstOrDefault(n => n > 0, 7), [1, 2, 3, 4], set.Id); return 0; }
        return Web.Serve(Dev == null ? 8642 : 8643);     // 8787 is taken here by the Foundry companion; developer run next to the installed version
    }

    /// Developer tool: run several seeds for n days, print the per-day and per-side averages.
    static void Balance(Theater th, int days, int[] seeds, string id = "caucasus")
    {
        var rows = new Dictionary<(int D, Side S), List<double[]>>();
        var over = new List<string>();
        foreach (var seed in seeds)
        {
            var w = Scenario.Create(th, seed, id);
            var prev = new Dictionary<Side, (double Sorties, double Lost)>();
            for (int d = 1; d <= days; d++)
            {
                var t0 = w.Time;
                Sim.Advance(w, w.Time.AddDays(1));
                var ev = w.Events.Where(e => e.T > t0).ToList();
                foreach (var s in new[] { Side.Red, Side.Blue })
                {
                    var qs = w.Sqns.Where(q => q.Side == s).ToList();
                    double sorties = qs.Sum(q => q.Pilots.Sum(p => p.Sorties)), lost = qs.Sum(q => q.Lost);
                    var (ps, pl) = prev.GetValueOrDefault(s);
                    prev[s] = (sorties, lost);
                    var l = ev.Where(e => e.Side == s && e.Kind == "loss").ToList();
                    var us = w.Units.Where(u => u.Side == s).ToList();
                    (rows.TryGetValue((d, s), out var r) ? r : rows[(d, s)] = []).Add([
                        qs.Sum(q => q.Ac + q.Repair.Count), sorties - ps, lost - pl,
                        l.Count(e => e.Text.Contains("air combat")), l.Count(e => e.Text.Contains("(SA-") || e.Text.Contains("Patriot") || e.Text.Contains("Hawk") || e.Text.Contains("NASAMS")), l.Count(e => e.Text.Contains("air defense")),
                        w.Objs.Count(o => o.Side == s && o.Kind == OK.Sam && o.Health > 0.3 && o.Missiles > 0),
                        us.Count, us.Count == 0 ? 0 : us.Average(u => u.Str), us.Count == 0 ? 0 : us.Average(u => u.Supply), us.Count == 0 ? 0 : us.Average(u => u.Fuel),
                        ev.Count(e => e.Kind == "front" && e.Text.Contains($"captured by {s.Label()}")),
                        w.Nodes.Count(n => n.Owner == s && n.Key == n.Id),
                        w.Objs.Where(o => o.Side == s && o.Kind == OK.Depot).Sum(o => o.Stock), w.Objs.Where(o => o.Side == s && o.Kind == OK.Depot).Sum(o => o.Fuel),
                        w.Objs.Where(o => o.Side == s && o.Kind == OK.Airbase && o.Node >= 0).Sum(o => o.Fuel),
                        ev.Count(e => e.Text.StartsWith($"{s.Label()} attacks on axis") || e.Text.StartsWith($"Local attack by {s.Label()}"))]);
                }
                if (w.Over != "") { over.Add($"seed {seed}, day {d}: {w.Over}"); break; }
            }
            double Econ(Side s) { var l = w.Objs.Where(o => o.Side == s && o.Kind is OK.Port or OK.Factory or OK.Depot or OK.Cp).ToList(); return l.Sum(o => o.Value * o.Health) / Math.Max(0.01, l.Sum(o => o.Value)); }
            Console.WriteLine($"seed {seed}: economy Red {Econ(Side.Red):P0} Blue {Econ(Side.Blue):P0}, missiles {w.Events.Count(e => e.Text.StartsWith("Missile impact"))} hits, {w.Events.Count(e => e.Text.StartsWith("Missile attack"))} intercepted");
            Console.WriteLine($"seed {seed} - operations and front:");
            foreach (var e in w.Events.Where(e => e.Kind == "front" && (e.Text.Contains("axis") || e.Text.Contains("captured") || e.Text.Contains("surrenders"))))
                Console.WriteLine($"  {(e.T - w.Start).TotalHours,5:0} h  {e.Text}");
            if (seed != seeds[0]) continue;
            Console.WriteLine($"seed {seed} at the end - depots and badly supplied units:");
            foreach (var o in w.Objs.Where(o => o.Kind is OK.Depot or OK.Factory or OK.Port).OrderBy(o => o.Side))
                Console.WriteLine($"  {o.Side.Label(),-5} {o.Name,-28} condition {o.Health,4:P0}  ammo {o.Stock,5:0} t  fuel {o.Fuel,5:0} t{(w.Convoys.Any(c => c.From == o.Id) ? "  (transport underway)" : "")}");
            foreach (var u in w.Units.Where(u => u.Supply < 0.6 || u.Fuel < 0.5)) Console.WriteLine($"  {u.Side.Label(),-5} {u.Name,-40} ammo {u.Supply,4:P0} fuel {u.Fuel,4:P0} {u.Why}");
            foreach (var o in w.Objs.Where(o => o.Kind == OK.Bridge).OrderByDescending(o => o.Flow).Take(5)) Console.WriteLine($"  bridge {o.Name,-28} {o.Flow,6:0} t/day  condition {o.Health:P0}");
        }
        Console.WriteLine("Day Side  A/C  sorties lost (air/SAM/AAA)  SAM  units strength ammo fuel  taken key  depot-ammo fuel ramp-fuel attacks");
        foreach (var ((d, s), l) in rows.OrderBy(k => k.Key.D).ThenBy(k => k.Key.S))
        {
            double M(int i) => l.Average(r => r[i]);
            Console.WriteLine($"{d,3} {s.Label(),-5} {M(0),4:0} {M(1),8:0} {M(2),5:0.0} ({M(3):0.0}/{M(4):0.0}/{M(5):0.0}) {M(6),9:0.0} {M(7),5:0.0} {M(8),6:P0} {M(9),4:P0} {M(10),5:P0} {M(11),8:0.0} {M(12),9:0.0} {M(13),9:0} {M(14),5:0} {M(15),11:0} {M(16),8:0.0}  (n={l.Count})");
        }
        foreach (var o in over) Console.WriteLine(o);
        Console.WriteLine("Material flow t/day (mean):");
        foreach (var (k, v) in Sim.Flow.OrderBy(k => k.Key)) Console.WriteLine($"  {k,-32} {v / days / seeds.Length,7:0}");
    }

    // ---------- Self-test: setup, save/load, determinism, 72 h of war, bridges, speed ----------

    static int Test(Theater th, bool gulfOnly = false)
    {
        int fail = 0;
        void Check(bool ok, string what) { Console.WriteLine((ok ? "OK    " : "ERROR ") + what); if (!ok) fail++; }
        if (gulfOnly) { SamTest(Check); GulfTest(Check); return fail; }
        if (Environment.GetCommandLineArgs().Contains("supply")) { SupplyTest(th, Check); return fail; }
        if (Environment.GetCommandLineArgs().Contains("plan")) { PlanTest(th, Check); return fail; }
        if (Environment.GetCommandLineArgs().Contains("bda")) { BdaTest(th, Check); return fail; }
        if (Environment.GetCommandLineArgs().Contains("heli")) { HeloTest(th, Check); LiftTest(th, Check); SwapTest(th, Check); OobTest(th, Check); JtacTest(th, Check); return fail; }
        if (Environment.GetCommandLineArgs().Contains("carrier")) { CarrierTest(Check); return fail; }
        if (Environment.GetCommandLineArgs().Contains("mp")) { MpTest(th, Check); return fail; }
        if (Environment.GetCommandLineArgs().Contains("ew")) { EwTest(th, Check); return fail; }
        if (Environment.GetCommandLineArgs().Contains("navy")) { NavyTest(th, Check); return fail; }
        if (Environment.GetCommandLineArgs().Contains("auto")) { AutoTest(Check); return fail; }
        if (Environment.GetCommandLineArgs().Contains("mix")) { MixTest(th, Check); return fail; }
        if (Environment.GetCommandLineArgs().Contains("syria")) { SyriaTest(Check); return fail; }
        if (Environment.GetCommandLineArgs().Contains("war")) { WarTest(th, Check); return fail; }

        Check(th.Payloads.GetValueOrDefault("F-14B")?.Count > 0, $"Loadouts F-14B: {th.Payloads.GetValueOrDefault("F-14B")?.Count ?? 0}");
        var hp = th.Payloads["FA-18C_hornet"];
        int same = hp.Count(p => Air.A2aCount(Theater.LoadName(p.Pylons.Select(y => y.Clsid))) == Air.A2aCount(p.Name) && Air.ArmCount(Theater.LoadName(p.Pylons.Select(y => y.Clsid))) == Air.ArmCount(p.Name));
        Check(th.Stations("FA-18C_hornet").Count >= 9 && same >= hp.Count * 0.8, $"Loadout per station: F/A-18C {th.Stations("FA-18C_hornet").Count} stations, {same}/{hp.Count} loadouts recomputed equal (air-to-air, HARM)");
        foreach (var (type, task) in new[] { ("FA-18C_hornet", "CAP"), ("FA-18C_hornet", "Strike"), ("FA-18C_hornet", "SEAD"), ("FA-18C_hornet", "CAS"), ("F-14B", "CAP"), ("F-15ESE", "Strike"), ("A-10C_2", "CAS"), ("Su-25T", "CAS"), ("Su-27", "CAP"), ("Su-24M", "Strike"), ("Su-34", "OCA"), ("Su-30", "SEAD") })
        {
            var l = Air.ChooseLoad(th, type, task);
            Console.WriteLine($"       {type,-14} {task,-7} {l}  [A2A {Air.A2aCount(l)}, ARM {Air.ArmCount(l)}, effect {Air.Punch(l)}]");
        }

        var sw = Stopwatch.StartNew();
        var w = Scenario.Create(th, 1);
        Console.WriteLine($"       setup {sw.ElapsedMilliseconds} ms: {w.Nodes.Count} places, {w.Edges.Count(e => !e.Rail)} roads, {w.Edges.Count(e => e.Rail)} rail lines, {w.Objs.Count} objects, {w.Units.Count} units, {w.Sqns.Count} squadrons");
        Check(w.Axes.All(a => a.Keys.Count >= 4 && Sim.Front(w, a) != null), "axes with a front");
        var seaObjs = w.Objs.Where(o => o.Kind is not (OK.Airbase or OK.Bridge) && th.Sea(o.X, o.Z)).Select(o => o.Name).ToList();
        Check(seaObjs.Count == 0, "no objects in the sea " + string.Join(", ", seaObjs));   // bridges span rivers, airbases come from DCS
        var cut = w.Objs.Where(o => o.Node >= 0 && o.Kind is OK.Depot or OK.Airbase or OK.Factory or OK.Port)
            .Where(o => !w.Objs.Any(d => d.Side == o.Side && d.Name.StartsWith("Army") && Sim.Path(w, d.Node, o.Node, o.Side, true) != null)).Select(o => o.Name).ToList();
        Check(cut.Count == 0, "supply network connected " + string.Join(", ", cut));
        var json = w.ToJson();
        Check(World.FromJson(json, th).ToJson() == json, $"save/load lossless ({json.Length / 1024} KB)");
        var sf = Path.Combine(Path.GetTempPath(), "DcsFront-Load.json");
        File.WriteAllText(sf, "{broken"); File.WriteAllText(sf + ".bak", json);
        Check(Web.Load(sf)?.ToJson() == json && File.Exists(sf + ".broken"), "save unreadable -> backup loaded");
        // Start without a campaign (no auto-load any more): "New" and "Load" must not hang on an empty World
        var keepW = Web.W; Web.W = null!;
        string Menu(string p, string body) { try { Web.Api(p, System.Text.Json.Nodes.JsonNode.Parse(body)!, new System.Collections.Specialized.NameValueCollection()); return "ok"; } catch (Exception e) { return e is ArgumentException or InvalidOperationException ? e.Message : $"CRASH {e.GetType().Name}"; } }
        var uninstalled = Scenario.All.FirstOrDefault(x => !Theater.Installed(x.Map));
        string stMenu = Menu("state", "{}"), svMenu = Menu("saves", "{}"), loadMenu = Menu("load", "{\"File\":\"dcsfront-none.json\"}");
        string newMenu = uninstalled == null ? "skipped" : Menu("new", $"{{\"Setup\":\"{uninstalled.Id}\"}}");
        Check(Web.W == null && stMenu == "ok" && svMenu == "ok" && loadMenu.Contains("unreadable") && (uninstalled == null || newMenu.Contains("not installed")),
            $"Menu endpoints with no World in memory (load: {loadMenu}; new: {newMenu})");
        Web.W = keepW;

        sw.Restart();
        for (int d = 1; d <= 3; d++) { Sim.Advance(w, w.Time.AddDays(1)); Report(w, d); }
        double perDay = sw.Elapsed.TotalSeconds / 3;
        Check(perDay < 10, $"speed {perDay:0.00} s of compute per war day");
        Check(w.Flights.All(f => double.IsFinite(f.X) && double.IsFinite(f.Z) && double.IsFinite(f.Alt)), "flight positions valid");
        // Route shape: the planner only sees the segment's bounding box grown by ThreatGrid.Margin (ThreatGrid), a
        // waypoint outside that box (plus one cell) left the planning - that is the detour around the map this checks. Flights whose
        // mission target was removed (Abort truncates the route) never had a segment planned; orders from the player window are a direct segment.
        double box = Air.ThreatGrid.Margin + Air.GC;
        var wandering = w.Flights.Where(f => !f.Route.Any(r => r.Name == "Divert")).Select(f =>
        {
            var tgt = f.Route.FirstOrDefault(r => r.Kind is "target" or "orbit");
            if (tgt == null) return (Km: 0.0, Msg: "");
            var a = f.Route[0]; var z = f.Route[^1];
            double x0 = Math.Min(Math.Min(a.X, tgt.X), z.X) - box, x1 = Math.Max(Math.Max(a.X, tgt.X), z.X) + box;
            double z0 = Math.Min(Math.Min(a.Z, tgt.Z), z.Z) - box, z1 = Math.Max(Math.Max(a.Z, tgt.Z), z.Z) + box;
            var off = f.Route.Where(r => r.X < x0 || r.X > x1 || r.Z < z0 || r.Z > z1).ToList();
            if (off.Count == 0) return (Km: 0.0, Msg: "");
            double far = off.Max(r => Math.Max(Math.Max(x0 - r.X, r.X - x1), Math.Max(z0 - r.Z, r.Z - z1)));
            return (Km: far, Msg: $"{f.Callsign} {f.Task}: {off.Count} of {f.Route.Count} waypoints outside the planning box, " +
                                       $"{far / 1000:0} km beyond {box / 1000:0} km ({string.Join(",", off.Select(r => r.Kind))} " +
                                       $"{string.Join(",", off.Select(r => $"{Geo.Dist(r.X, r.Z, tgt.X, tgt.Z) / 1000:0} km to the target"))})");
        }).Where(t => t.Msg != "").OrderByDescending(t => t.Km).Take(4).Select(t => t.Msg).ToList();
        Check(wandering.Count == 0, $"route inside the planning box to the target (no tour around the map){(wandering.Count == 0 ? "" : " - " + string.Join(", ", wandering))}");
        Check(w.Units.All(u => u.Str is >= 0 and <= 1 && u.Supply is >= 0 and <= 1.0001 && u.Fuel is >= 0 and <= 1.0001), "units inside the value range");
        Check(w.Objs.Where(o => o.Kind is OK.Depot or OK.Airbase).All(o => o.Stock >= -0.01 && o.Stock <= o.Cap + 1 && o.Fuel >= -0.01 && o.Fuel <= o.Cap + 1), "depots inside the value range");
        Check(Ev("staging") > 0 && Ev("attacks on axis") + Ev("Local attack") + Ev("calls off the attack") > 0, $"operations: {Ev("- staging")} deployments, {Ev("attacks on axis")} attacks on the axis, {Ev("Local attack")} local, {Ev("calls off the attack")} called off, {Ev("stalls")} come to a stall");
        Check(w.Events.Any(e => e.Text.StartsWith("Troop train") || e.Text.StartsWith("Troopship")) && w.Events.Any(e => e.Text.StartsWith("Reinforcements:")),
            $"reinforcements arrive by rail/sea ({w.Events.Count(e => e.Text.StartsWith("Troop train") || e.Text.StartsWith("Troopship"))} transports, {w.Events.Count(e => e.Text.StartsWith("Reinforcements:"))} arrived)");
        SupplyTest(th, Check);
        Check(w.Report.Count > 8 && w.Report[0].StartsWith("SITREP"), $"sitrep 06:00 ({w.Report.Count} lines): {w.Report.LastOrDefault()}");
        var days = w.News.GroupBy(n => n[..10]).ToList();
        Check(days.Count >= 3 && days.All(d => d.Count() is >= 1 and <= 4) && w.News.All(n => n.Split('|').Length == 3), $"newspaper: {days.Count} editions, latest \"{string.Join(" / ", days[^1].Select(n => n.Split('|')[1]))}\"");
        var wk = World.FromJson(json, th); var wu = wk.Units.First(u => u.Kind == UK.Armor); Sim.Hit(wk, wu, 0.5);
        Check(wk.Wrecks.Count == (int)(0.5 * wu.Veh) && wk.Wrecks.Count > 0 && wk.Wrecks.All(r => Geo.Dist(r.X, r.Z, wu.X, wu.Z) < 1500), $"wrecks stay in place ({wk.Wrecks.Count} of {wu.Veh} vehicles after 50 % loss, {w.Wrecks.Count} in the test war)");
        Check(w.Events.Any(e => e.Text.StartsWith("CSAR:") || e.Text.Contains("taken prisoner")),
            $"CSAR: {w.Events.Count(e => e.Text.StartsWith("CSAR:"))} rescued, {w.Events.Count(e => e.Text.Contains("taken prisoner"))} captured, {w.Downed.Count} still missing");
        var up = Scenario.Create(th, 3);
        up.Objs.RemoveAll(o => o.Decoy); up.Version = 2; Scenario.Upgrade(up);
        Check(w.Objs.Count(o => o.Decoy) == 4 && up.Objs.Count(o => o.Decoy) == 4 && up.Version == new World().Version,
            $"decoys (also in old saves): {w.Events.Count(e => e.Text.Contains("decoy"))} reports, {w.Objs.Count(o => o.Exposed)} exposed");
        Check(w.Events.Count(e => e.Kind == "air") > 20, $"air combat happens ({w.Events.Count(e => e.Kind == "air")} air events)");
        Check(w.Events.Any(e => e.Text.StartsWith("QRA ")), $"QRA pairs launch ({w.Events.Count(e => e.Text.StartsWith("QRA "))} QRA){(w.Over == "" ? "" : " - " + w.Over)}");
        var hb = w.Objs.First(o => o.Kind == OK.Airbase && o.Side == Side.Blue); var ht = w.Objs.First(o => o.Kind == OK.Airbase && o.Side == Side.Red);
        var lr = Air.BuildRoute(w, new Flight { Type = "FA-18C_hornet", Task = "Strike" }, hb, new(ht.X, ht.Z), w.Time.AddHours(2), 7000, 0, new Air.ThreatGrid(new(hb.X, hb.Z), new(ht.X, ht.Z), [new("Test-SAM", ht.X, ht.Z, 30000, 6)], Air.Plans(w, hb, new(ht.X, ht.Z), 7000, "FA-18C_hornet"), w.Th));
        for (int h = 0; h < 12 && !w.Flights.Any(f => !f.Done && f.Side == Side.Blue && Air.Attack.Contains(f.Task)); h++) Sim.Advance(w, w.Time.AddHours(1));   // at night no attack may be planned
        var asx = w.Flights.Where(f => !f.Done).Select(f => Air.Assess(w, f)).ToList();
        var k0 = w.Flights.First(f => !f.Done && f.Side == Side.Blue && Air.Attack.Contains(f.Task));
        Air.Perfs["ShortRange"] = new(220, 5, 9000);
        var kl = new Flight { Id = -1, Pkg = -1, Side = Side.Blue, Type = "ShortRange", Task = k0.Task, Callsign = "Clone 1", Route = k0.Route };
        w.Flights.Add(kl); var ka = Air.Assess(w, kl); w.Flights.Remove(kl);
        Check(ka.Any(s => s.StartsWith("⚠ Conflict") && s.Contains(k0.Callsign)) && ka[0].StartsWith("⚠ Fuel"), $"route check: {ka[0]} · {ka[1]}");
        var runs = new[] { lr }.Concat(w.Flights.Where(f => f.Route.Any(r => r.Kind == "ip") && f.Route.Any(r => r.Kind == "target")).Select(f => f.Route))
            .Select(r => r.Where(x => x.Kind is "push" or "ip" or "target" or "egress").ToList()).Where(a => a.Count > 1).ToList();
        bool OneRun(List<Wp> a) => a.Max(x => x.Alt) - a.Min(x => x.Alt) <= 1000;   // attack run at one altitude: no dive to the IP, no climb to the release point
        Check(runs.Count > 1 && runs.All(OneRun) && lr.Max(r => r.Alt) >= 7000 && asx.All(a => a.Any(s => s.Contains("onflict"))),
            $"routes: attack run at one altitude ({runs.Count} runs, biggest step {runs.Max(a => a.Max(x => x.Alt) - a.Min(x => x.Alt)):0} m, target {lr.First(r => r.Kind == "target").Alt:0} m), {asx.Count(a => a.Any(s => s.StartsWith("⚠ Conflict")))} of {asx.Count} flights with a conflict warning, {asx.Count(a => a.Any(s => s.Contains("TACAN")))} with a tanker warning");
        int Ev(string s) => w.Events.Count(e => e.Text.Contains(s));
        Check(Ev("Weather front") > 0, $"weather fronts move through ({Ev("Weather front")}x, now {w.Wx.FrontKm:0} km west, {w.Wx.FrontKmh:0} km/h)");
        Check(Ev("Commander") > 0 && Ev("relocates") > 0 && Ev("goes dark") + Ev("reported position") > 0, $"the picture reacts: {Ev("Commander")} phase changes, {Ev("relocates")} SAM relocations, {Ev("reported position")} attacks on empty ground, {Ev("goes dark")}x SAM dark before SEAD");
        var r6 = Scenario.Create(th, 6, at: Dawn); int trains = 0, ships = 0; bool onRail = true; var fromPort = new HashSet<int>();
        bool RailPath(World x, int a, List<int> p) => p.All(n => { var e = Sim.EdgeOf(x, a, n, true); a = n; return e != null; });
        Check(Sim.Path(r6, Scenario.Town(r6, "Batumi").Id, Scenario.Town(r6, "Tbilisi").Id, Side.Blue, true, rail: true) != null
            && Sim.Path(r6, Scenario.Town(r6, "Nal'chik").Id, Scenario.Town(r6, "Vladikavkaz").Id, Side.Red, true, rail: true) != null,
            $"rail net: {r6.Edges.Count(e => e.Rail)} lines, {r6.Edges.Count(e => e.Rail && e.Bridge >= 0)} over bridges, Batumi-Tbilisi and Nalchik-Vladikavkaz passable");
        for (int h = 0; h < 12; h++)
        {
            Sim.Advance(r6, r6.Time.AddHours(1));
            trains = Math.Max(trains, r6.Convoys.Count(c => c.Rail)); ships = Math.Max(ships, r6.Convoys.Count(c => c.Ship));
            onRail &= r6.Convoys.Where(c => c.Rail).All(c => RailPath(r6, Sim.StartNode(r6, c), c.Path));
            fromPort.UnionWith(r6.Convoys.Where(c => c.From >= 0 && r6.Objs.First(o => o.Id == c.From).Kind == OK.Port).Select(c => c.From));
        }
        Check(trains > 0 && onRail, $"factories and ports send goods trains only over rails (up to {trains} at a time)");
        Check(ships >= 3 && !r6.Convoys.Any(c => c.Ship && !c.Navy) && fromPort.Count > 0 && r6.Objs.Where(o => o.Kind == OK.Port && o.Name != "Port Sochi" && !r6.Events.Any(e => e.Text.Contains("bound for " + o.Name))).All(o => fromPort.Contains(o.Id)),   // sunk freighter: nothing left to send
            $"freighters call at Poti, Batumi and Sochi ({ships} underway, {r6.Convoys.Count(c => c.Ship && !c.Navy)} still at sea; on by rail: {string.Join(", ", r6.Objs.Where(o => fromPort.Contains(o.Id)).Select(o => $"{o.Name} {o.Health:0.00}"))}; without: {string.Join(", ", r6.Objs.Where(o => o.Kind == OK.Port && !fromPort.Contains(o.Id)).Select(o => $"{o.Name} {o.Health:0.00} {o.Stock:0}/{o.Fuel:0}"))})");
        var r10 = Scenario.Create(th, 6); var r14 = Scenario.Create(th, 6, at: new(14, 30, 0)); Sim.Advance(r10, r10.Time.AddHours(1));
        int s10 = r10.Convoys.Count(c => c.Ship && !c.Navy);
        Check(r10.Start.Hour == 10 && r14.Start.TimeOfDay == new TimeSpan(14, 30, 0) && r14.Time == r14.Start && s10 >= 3,
            $"war start {r10.Start:HH:mm} (adjustable, e.g. {r14.Start:HH:mm}): {s10} freighters already underway (otherwise only from 06:00)");
        bool sea = r6.Objs.Where(o => o.Kind == OK.Port).All(p =>
        {
            return Scenario.SeaGate(r6, p) is not var (gx, gz, _) || Scenario.Lane(th, gx, gz, p.X, p.Z, 8000);
        });
        Check(sea, "the freighters' sea lanes lie on the water");
        var cutR = Scenario.Create(th, 6); var bz = cutR.Objs.First(o => o.Kind == OK.Bridge); bz.Health = 0;
        foreach (var e in cutR.Edges.Where(e => e.Rail)) e.Bridge = bz.Id;                     // whole rail net blocked
        for (int h = 0; h < 20; h++) { bz.Health = 0; Sim.Advance(cutR, cutR.Time.AddHours(1)); }   // the factory has ~200 t after ~17 h
        Check(cutR.Convoys.Any(c => c.From >= 0 && cutR.Objs.First(o => o.Id == c.From).Kind == OK.Factory && !c.Rail) && !cutR.Convoys.Any(c => c.Rail && c.Path.Count > 0),
            "rail blocked: factories send truck convoys over the road");
        var g = Scenario.Create(th, 4);
        Sim.Advance(g, g.Time.AddHours(3));
        var mf = g.Flights.FirstOrDefault(f => f.Status == "planned" && !f.Player && f.TargetKind == "obj" && f.Takeoff > g.Time.AddMinutes(2));
        if (mf != null) { g.Objs.First(o => o.Id == mf.Target).Health = 0; Sim.Advance(g, g.Time.AddMinutes(1)); }
        Check(mf?.Status == "cancelled", $"ATO cancels the attack on a destroyed target ({mf?.Callsign}: {mf?.Result})");

        var v = Scenario.Create(th, 2);
        foreach (var k in v.Axes.SelectMany(x => x.Keys)) v.Nodes[k].Owner = Side.Blue;
        Sim.Advance(v, v.Time.AddHours(1));
        Check(v.Over.Contains("Blue") && v.Events.Any(e => e.Kind == "war end"), $"victory condition: {v.Over}");

        var a = Scenario.Create(th, 7); var b = Scenario.Create(th, 7);
        Sim.Advance(a, a.Time.AddHours(14)); Sim.Advance(b, b.Time.AddHours(14));
        Check(a.ToJson() == b.ToJson(), "deterministic (same seed = same course)");
        var c = World.FromJson(a.ToJson(), th);
        Sim.Advance(a, a.Time.AddHours(8)); Sim.Advance(c, c.Time.AddHours(8));
        Check(a.ToJson() == c.ToJson(), "advancing after load identical");

        var t = Scenario.Create(th, 3);
        foreach (var o in t.Objs.Where(o => o.Kind == OK.Bridge)) o.Health = 0;
        foreach (var o in t.Objs.Where(o => o.Kind == OK.Depot && !o.Name.StartsWith("Army"))) o.Stock = 100;
        Sim.Advance(t, t.Time.AddHours(2));
        bool ok = true;
        foreach (var cv in t.Convoys.Where(c => !c.Ship))
        {
            int prev = Sim.StartNode(t, cv);
            foreach (var n in cv.Path)
            {
                var e = Sim.EdgeOf(t, prev, n, cv.Rail);
                if (e != null && Sim.Broken(e, t)) ok = false;
                prev = n;
            }
        }
        Check(ok && t.Convoys.Count + t.Events.Count(e => e.Text.Contains("no supply route")) > 0, $"convoys avoid destroyed bridges ({t.Convoys.Count} underway, {t.Events.Count(e => e.Text.Contains("no supply route"))} reports without a route)");
        Sim.Advance(t, t.Time.AddHours(12));
        Check(t.Events.Any(e => e.Text.Contains("by engineers")), $"engineers repair bridges ({t.Events.Count(e => e.Text.Contains("by engineers"))} of {t.Objs.Count(o => o.Kind == OK.Bridge)} passable again after 14 h)");

        var m = Scenario.Create(th, 5, at: Dawn);
        Sim.Advance(m, m.Time.AddHours(3));
        var pf = m.Flights.Where(f => f.Side == Side.Blue && f.Status == "planned" && Air.SqnOf(m, f).Player && f.Route.Any(r => r.Kind == "target"))
            .OrderBy(f => f.Type == "FA-18C_hornet" ? 0 : 1).ThenBy(f => f.Takeoff).FirstOrDefault();      // prefer the Hornet: test the cartridge with it
        Check(pf != null, "a playable attack flight in the ATO");
        var cap = m.Flights.First(f => f.Status == "planned" && f.Route.Any(r => r.Kind == "orbit2"));
        TimeSpan Station(Flight f) { int i = f.Route.FindIndex(r => r.Kind == "orbit2"); return f.Route[i].T - f.Route[i - 1].T; }
        var st0 = Station(cap);
        Air.SetRoute(cap, cap.Route.Skip(1).SkipLast(1).Select(r => new Wp { Name = r.Name, Kind = r.Kind, X = r.X + 3000, Z = r.Z, Alt = r.Alt, Spd = r.Spd }).ToList());   // as from the UI: without times
        Check(Station(cap) == st0 && cap.Tot == cap.Route.First(r => r.Kind == "orbit").T, $"changing the route: station time stays ({st0.TotalMinutes:0} min)");
        if (pf != null) MizTest(m, pf, Check);
        SamTest(Check);
        PlanTest(th, Check);
        MixTest(th, Check);
        HeloTest(th, Check);
        LiftTest(th, Check);
        WarTest(th, Check);
        SwapTest(th, Check);
        OobTest(th, Check);
        JtacTest(th, Check);
        MpTest(th, Check);
        EwTest(th, Check);
        NavyTest(th, Check);
        BdaTest(th, Check);
        CarrierTest(Check);
        LuaTest(Check);
        GulfTest(Check);
        SyriaTest(Check);
        AutoTest(Check);

        Console.WriteLine(fail == 0 ? "ALL OK" : $"{fail} ERRORS");
        return fail == 0 ? 0 : 1;
    }

    /// Target mix as in BMS: over three days both sides also hit factories, bridges, depots, ports, command posts and ramps, not only SAMs and troops.
    /// Mechanics tests with windows from 05:00 (freighters 06, trains 05/17, daily balance 06) - the campaign itself starts at 10 by default.
    static readonly TimeSpan Dawn = TimeSpan.FromHours(5);

    static void MixTest(Theater th, Action<bool, string> check)
    {
        var w = Scenario.Create(th, 7, at: Dawn);
        var seen = new Dictionary<int, string>();
        for (int h = 0; h < 72; h++)
        {
            Sim.Advance(w, w.Time.AddHours(1));
            foreach (var p in w.Pkgs.Where(p => !seen.ContainsKey(p.Id) && Air.Attack.Contains(p.Task)))
                seen[p.Id] = p.TargetKind == "obj" && w.Objs.FirstOrDefault(o => o.Id == p.Target) is { } o ? o.Kind.ToString() : p.Task;
        }
        var mix = seen.Values.GroupBy(v => v).ToDictionary(g => g.Key, g => g.Count());
        int strat = new[] { "Factory", "Bridge", "Depot", "Port", "Cp", "Ewr", "Airbase" }.Sum(k => mix.GetValueOrDefault(k));
        check(new[] { "Factory", "Bridge", "Depot", "Cp" }.All(mix.ContainsKey) && strat >= seen.Count * 0.3,
            $"target mix 3 days: {seen.Count} attacks, {strat} strategic - {string.Join(", ", mix.OrderByDescending(k => k.Value).Select(k => $"{k.Key} {k.Value}"))}");
        // force curve, new squadrons, pilots gain experience, aces
        int Ev(string s) => w.Events.Count(e => e.Text.Contains(s));
        var q = w.Sqns.First(x => x.Side == Side.Red && x.Roles.Contains("CAP"));
        for (int i = 0; i < 5; i++) Air.Credit(w, q, 0);
        check(w.History.Count == 3 && w.History[^1].RedS < w.History[0].RedS && w.Sqns.Any(x => x.Name == "44th FS Vampire Bats") && w.Sqns.Any(x => x.Name == "277th Bomber Regiment")
              && Ev("gains experience") > 0 && Ev("is now an ace") > 0,
            $"curve {string.Join(" -> ", w.History.Select(h => $"{h.BlueG:0}:{h.RedG:0} ground / {h.BlueA}:{h.RedA} air / {h.BlueS}:{h.RedS} SAM"))}; new squadrons {Ev("joins the air war")}, " +
            $"promotions {Ev("gains experience")}, aces {Ev("is now an ace")} ({w.Events.Last(e => e.Text.Contains("is now an ace")).Text})");
        // difficulty: enemy (Red) half the air force and air defence, ground 150 % (own side weaker), recruits, half the supply
        var n = Scenario.Create(th, 7); var d = Scenario.Create(th, 7);
        Scenario.Difficulty(d, 50, 150, 50, -1, 50);
        int Ac(World x, Side s) => x.Sqns.Where(s2 => s2.Side == s && s2.Roles.Contains("CAP")).Sum(s2 => s2.Ac);
        double G(World x, Side s) => x.Units.Where(u => u.Side == s).Sum(u => u.Str);
        double Sk(World x) => x.Sqns.Where(s2 => s2.Side == Side.Red).SelectMany(s2 => s2.Pilots).Average(p => p.Skill);
        int Sams(World x) => x.Objs.Count(o => o.Side == Side.Red && o.Kind == OK.Sam && !o.Decoy);
        check(Ac(d, Side.Red) < Ac(n, Side.Red) * 0.6 && G(d, Side.Blue) < G(n, Side.Blue) * 0.75 && Sams(d) < Sams(n) * 0.6 && Sk(d) < Sk(n) && Ac(d, Side.Blue) == Ac(n, Side.Blue) && d.History.Count == 1,
            $"difficulty: red fighters {Ac(n, Side.Red)} -> {Ac(d, Side.Red)}, blue ground strength {G(n, Side.Blue):0.0} -> {G(d, Side.Blue):0.0}, red SAMs {Sams(n)} -> {Sams(d)}, skill {Sk(n):0.00} -> {Sk(d):0.00}");
    }

    /// Syria: ramps from the taxiway nets, sides by borders (Lebanon neutral), four axes, two days of war, mission with Syria/Israel/Turkey.
    static void SyriaTest(Action<bool, string> check)
    {
        if (!Theater.Installed("Syria")) { Console.WriteLine("       (Syria map not installed - skipped)"); return; }
        var set = Scenario.All.First(s => s.Map == "Syria");
        var w = Scenario.Create(Theater.Get("Syria"), 1, set.Id);
        string Side0(int id) => w.Base(id)?.Side.Label() ?? "neutral";
        check(Side0(7) == "Red" && Side0(21) == "Red" && Side0(30) == "Blue" && Side0(16) == "Blue" && Side0(6) == "neutral" && w.Units.All(u => w.Nodes[u.Node].Owner == u.Side) && w.Axes.All(a => Sim.Front(w, a) != null)
              && !Scenario.All.Any(s => s.Id == "auto-Syria"),
            $"{set.Name}: {w.Th.Bases.Count} ramps (Damascus {Side0(7)}, Hmeimim {Side0(21)}, Ramat David {Side0(30)}, Incirlik {Side0(16)}, Beirut {Side0(6)}), {w.Nodes.Count} places, {w.Objs.Count} targets, {w.Units.Count} units, {w.Sqns.Count} squadrons, axes {string.Join(", ", w.Axes.Select(a => $"{a.Name} {(Sim.Front(w, a) is var (r, b) ? w.Nodes[r].Name + "/" + w.Nodes[b].Name : "-")}"))}");
        var sw = Stopwatch.StartNew();
        Sim.Advance(w, w.Time.AddDays(2));
        check(w.Over == "" && w.Events.Count(e => e.Kind == "front") > 10 && w.Sqns.Where(q => q.Country == "Turkey").Any(q => q.Pilots[0].Name.Split(' ')[^1] is "Yilmaz" or "Kaya" or "Demir" or "Sahin" or "Celik" or "Yildiz" or "Aydin" or "Ozturk" or "Arslan" or "Dogan" or "Kilic" or "Aslan" or "Cetin" or "Kurt" or "Koc" or "Ozdemir"),
            $"{set.Name}: two days in {sw.Elapsed.TotalSeconds:0.0} s, {w.Events.Count(e => e.Kind == "air")} air events, {w.Events.Count(e => e.Kind == "front")} front reports, e.g. {w.Events.LastOrDefault(e => e.Kind == "front")?.Text}{(w.Over == "" ? "" : " - " + w.Over)}");
        var pf = w.Flights.Where(f => f.Side == Side.Blue && f.Status == "planned" && Air.SqnOf(w, f).Player && f.Task is not ("Antiship" or "CAS") && Air.Attack.Contains(f.Task) && f.Route.Any(r => r.Kind == "target")).MinBy(f => f.Takeoff)
            ?? (Air.Offers(w).FirstOrDefault(o => o.Task is not ("CAS" or "CAP" or "Antiship")) is { } of ? Air.TakeOffer(w, of.Task, of.Kind, of.Id, of.Sqn) : null);
        if (pf == null) { check(false, $"{set.Name}: no playable attack flight"); return; }
        pf.Player = true; pf.Start = "cold";
        var dir = Path.Combine(Path.GetTempPath(), "DcsFront-TestSyria");
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        Directory.CreateDirectory(dir);
        Miz.Fly(w, dir);
        using var z = ZipFile.OpenRead(Directory.GetFiles(dir, "*.miz")[0]);
        string Entry(string n) { using var rd = new StreamReader(z.GetEntry(n)!.Open()); return rd.ReadToEnd(); }
        var (ms, data) = (Entry("mission"), Entry("l10n/DEFAULT/DcsFrontData.lua"));
        var types = new[] { "Merkava_Mk4", "leopard-2A4", "Challenger2", "T155_Firtina", "BMP-1", "T-55" }.Where(data.Contains).ToList();
        check(ms.Contains("\"Syria\"") && ms.Contains("[2] = 47") && ms.Contains("[3] = 3") && types.Count > 0,
            $"{set.Name}: mission built ({pf.Callsign} {pf.Type} {pf.Task} from {w.Objs.First(o => o.Id == Air.SqnOf(w, pf).Base).Name}, ground units {string.Join(", ", types)})");
        Theater.Get("Caucasus");
    }

    /// Persian Gulf: build every start layout, run two days, build one mission. Then Caucasus again (the projection is global).
    /// War start: short- and medium-range SAMs (decoys too) do not stand on the border - their ring reaches at most 10 km past the front.
    /// Roll-back: the first DEAD packages go at SAMs near the front, not deep ones under the umbrella; fighters on the route = fighter sweep.
    static void PlanTest(Theater th, Action<bool, string> check)
    {
        var dead = new List<string>(); int deep = 0, sweeps = 0, cas = 0, front = 0, seadOn = 0, seadShort = 0;
        foreach (var seed in new[] { 1, 2, 3 })
        {
            var w = Scenario.Create(th, seed); var seen = new HashSet<int>();
            for (int h = 0; h < 16; h++) { Sim.Advance(w, w.Time.AddMinutes(30)); front += Over(w, seen, f => f.Task == "CAS"); }
            var blue = w.Nodes.Where(n => n.Owner == Side.Blue).ToList();
            foreach (var p in w.Pkgs.Where(p => p.Side == Side.Blue && p.Task == "DEAD").OrderBy(p => p.Id).Take(2))
            {
                var o = w.Objs.First(o => o.Id == p.Target);
                double d = blue.Min(n => Geo.Dist(n.X, n.Z, o.X, o.Z)) / 1000;
                dead.Add($"{o.Name} {d:0} km"); if (d > 70) deep++;
            }
            sweeps += w.Flights.Count(f => f.Task == "Sweep" && f.Pkg >= 0 && w.Pkgs.Any(p => p.Id == f.Pkg && p.Task != "Sweep"));
            cas += w.Flights.Count(f => f.Side == Side.Blue && f.Task == "CAS");
            foreach (var f in w.Flights.Where(f => f.Task == "CAS" && f.TargetKind == "node" && f.Route.Any(r => r.Kind == "orbit2")))   // aborted ones have no station left
            {
                var sd = w.Flights.FirstOrDefault(x => x.Pkg == f.Pkg && x.Task == "SEAD");
                if (sd == null) continue;
                seadOn++;
                if (sd.Route.FirstOrDefault(r => r.Kind == "orbit2") is not { } e || e.T < f.Route.First(r => r.Kind == "orbit2").T) seadShort++;
            }
        }
        check(dead.Count > 0 && deep == 0, $"roll-back: first DEAD targets near the front ({string.Join(", ", dead)}); fighter sweeps ahead of packages {sweeps}, CAS flights Blue {cas}");
        // commander priorities: DEAD off, CAS high, axis 0 as effort -> no new DEAD packages, attacks closer to the effort's front
        var pw = Scenario.Create(th, 2); var bc = pw.CmdOf(Side.Blue);
        var basew = Scenario.Create(th, 2);
        bc.Prio["DEAD"] = 0; bc.Prio["CAS"] = 2; bc.Focus = 0;
        int ids0 = pw.Pkgs.Count == 0 ? 0 : pw.Pkgs.Max(x => x.Id);
        Sim.Advance(pw, pw.Time.AddHours(8)); Sim.Advance(basew, basew.Time.AddHours(8));
        double Near0(World x) { var l = x.Pkgs.Where(k => k.Side == Side.Blue && Air.Attack.Contains(k.Task) && k.Id > ids0 && k.Name.Contains("Package")).Select(k => x.Flights.Where(f => f.Pkg == k.Id).Select(f => f.Route.FirstOrDefault(r => r.Kind is "target" or "orbit")).FirstOrDefault(r => r != null)).Where(r => r != null).ToList();
            return Sim.Front(x, x.Axes[0]) is var (rf, bf) && l.Count > 0 ? l.Average(r => Geo.Dist(x.Nodes[bf].X, x.Nodes[bf].Z, r!.X, r.Z) < 60000 ? 1.0 : 0) : 0; }   // share inside the effort circle (Weight: 60 km)
        double Share(World x, string t) => (double)x.Pkgs.Count(k => k.Side == Side.Blue && k.Task == t) / Math.Max(1, x.Pkgs.Count(k => k.Side == Side.Blue && Air.Attack.Contains(k.Task)));
        int deadN = pw.Pkgs.Count(k => k.Side == Side.Blue && k.Task == "DEAD" && k.Id > ids0);
        double casN = Share(pw, "CAS"), casB = Share(basew, "CAS");
        check(deadN == 0 && casN >= casB && Near0(pw) >= Near0(basew), $"priorities: DEAD off -> {deadN} DEAD packages, CAS up -> {casN:P0} of the attacks CAS (without {casB:P0}), effort {pw.Axes[0].Name}: {Near0(pw):P0} of the targets within 60 km of the front (without {Near0(basew):P0})");
        check(cas > 0 && front == 0 && seadShort == 0, $"CAS station this side of the front ({front} beyond it), SEAD over the whole station at {seadOn} CAS packages ({seadShort} too short)");
    }

    /// Helicopters: squadrons (old saves retrofitted), CAS low on one's own side without SEAD, mission with the "helicopter" group;
    /// shot-down pilot -> CSAR task of the rescue squadron -> rescued (or the rescue itself is shot down).
    /// New CAS flights with a hold point beyond the front - checked right after planning (after that the front can move).
    static int Over(World w, HashSet<int> seen, Func<Flight, bool> which) =>
        w.Flights.Count(f => which(f) && f.TargetKind == "node" && f.Route.FirstOrDefault(r => r.Kind == "orbit") is { } o && seen.Add(f.Id) && Air.OwnerAt(w, o.X, o.Z) != f.Side);

    /// Start layout counter-attack, war phases (ROE), air assault, ally, Scud hunt.
    static void WarTest(Theater th, Action<bool, string> check)
    {
        var w = Scenario.Create(th, 1, "caucasus-counter");
        string Own(string t) => Scenario.Town(w, t).Owner.Label();
        check(Own("Zugdidi") == "Red" && Own("Gori") == "Red" && w.Units.All(u => w.Nodes[u.Node].Owner == u.Side) && w.Axes.All(a => Sim.Front(w, a) != null) && w.Objs.Count(o => o.Kind == OK.Tel) >= 4,
            $"start layout {w.S.Name}: Zugdidi {Own("Zugdidi")}, Gori {Own("Gori")}, {w.Objs.Count(o => o.Kind == OK.Tel)} launchers");
        var fac = w.Objs.First(o => o.Kind == OK.Factory);
        bool before = Sim.Roe(w, fac);
        Sim.Escalate(w, 1, "Test");
        check(!before && Sim.Roe(w, fac) && w.Events.Any(e => e.Text.StartsWith("Escalation")), "war phases: factories a target only from phase 2");
        var ax = w.Axes[0];
        (ax.Op, ax.OpSide, w.Time) = ("attack", Side.Blue, w.Time.Date.AddHours(10));
        for (int i = 0; i < 300 && !w.Flights.Any(f => f.TargetKind == "drop"); i++) Air.Assault(w, Side.Blue);
        var lf = w.Flights.FirstOrDefault(f => f.TargetKind == "drop" && f.Task == "Transport");
        if (lf != null) Sim.Drop(w, lf);
        check(lf != null && w.Nodes[lf.Target].Owner == Side.Blue && w.Units.Any(u => u.Name.StartsWith("Air assault")),
            $"air assault: {lf?.Callsign} ({lf?.Type}) at {(lf != null ? w.Nodes[lf.Target].Name : "-")}, {w.Flights.Count(f => f.TargetKind == "drop")} flights in the package");
        Sim.Escalate(w, 2, "Test");
        Sim.Advance(w, w.Time.AddHours(24));
        var launch = w.Events.FirstOrDefault(e => e.Text.Contains("launcher") && e.Text.StartsWith("Missile"));
        check(w.JoinBlue >= 0 && w.Events.Any(e => e.Text.Contains("Turkish 1st Armored")) && launch != null,
            $"ally from hour {w.JoinBlue}, Turkey moves in; launchers: {launch?.Text ?? "no launch"}");
        check(w.Pkgs.Any(p => p.Side == Side.Blue && p.TargetKind == "obj" && w.Objs.Any(o => o.Id == p.Target && o.Kind == OK.Tel)),
            $"Scud hunt: {w.Pkgs.Count(p => p.Side == Side.Blue && p.TargetKind == "obj" && w.Objs.Any(o => o.Id == p.Target && o.Kind == OK.Tel))} packages against launchers");
    }

    /// Air transport: short on a front ramp -> the transporter flies over from its home ramp, lands there, the cargo arrives; a playable C-130J lands at the target ramp in the mission.
    static void LiftTest(Theater th, Action<bool, string> check)
    {
        var w = Scenario.Create(th, 3);
        var dst = w.Objs.First(o => o.Kind == OK.Airbase && o.BaseId == 23);   // Senaki: front ramp with squadrons
        dst.Stock = dst.Fuel = 40;
        Sim.Advance(w, w.Time.AddHours(1));
        var lf = w.Flights.FirstOrDefault(f => f.Task == "Transport" && f.Target == dst.Id);
        var land = lf?.Route[^1];
        Sim.Advance(w, w.Time.AddHours(4));
        var ev = w.Events.FirstOrDefault(e => e.Text.StartsWith("Airlift") && e.Text.Contains(dst.Name));
        check(lf != null && land != null && Geo.Dist(land.X, land.Z, dst.X, dst.Z) < 1 && lf.Route.Any(x => x.Kind == "target") && ev != null,
            $"airlift: {lf?.Callsign} ({lf?.Type}) from {lf?.Route[0].Name} to {dst.Name}, lands there - {ev?.Text ?? lf?.Result}");
        var c = Scenario.Create(th, 3);
        var cd = c.Objs.First(o => o.Kind == OK.Airbase && o.BaseId == 23); cd.Stock = cd.Fuel = 40;
        Sim.Advance(c, c.Time.AddMinutes(30));
        if (c.Flights.FirstOrDefault(f => f.Task == "Transport" && f.Type == "C-130J-30" && !f.Done) is not { } pf) { check(false, "airlift: no C-130J flight planned"); return; }
        pf.Player = true;
        var dir = Path.Combine(Path.GetTempPath(), "DcsFront-Lift");
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        Directory.CreateDirectory(dir);
        Miz.Fly(c, dir);
        using var z = ZipFile.OpenRead(Directory.GetFiles(dir, "*.miz")[0]);
        using var rd = new StreamReader(z.GetEntry("mission")!.Open()); var ms = rd.ReadToEnd();
        var dest = c.Objs.First(o => o.Id == pf.Target);
        check(ms.Contains("C-130J-30") && Regex.IsMatch(ms, $"\"airdromeId\"\\]\\s*=\\s*{dest.BaseId}\\b"), $"mission with a playable C-130J {pf.Callsign}: landing at {dest.Name} (ramp {dest.BaseId})");
    }

    /// Switch pattern: a planned flight goes to the F-16C - same task and TOT, route from its ramp, mission with the F-16C as player.
    /// BDA: attacks report unconfirmed (pilots overestimate), the AI then plans photo recon, which confirms the true state.
    static void BdaTest(Theater th, Action<bool, string> check)
    {
        var w = Scenario.Create(th, 4);
        Sim.Advance(w, w.Time.AddHours(24));
        var claims = w.Intel(Side.Blue).Count(k => k.Value.Claim);
        var recon = w.Flights.Where(f => f.Task == "Recon").ToList();
        var photos = w.Events.Where(e => e.Text.Contains(" recon: Photos of ")).ToList();
        var ok = w.Intel(Side.Blue).Where(k => k.Value.Src.StartsWith("Recon ") && k.Key[0] == 'O').All(k => !k.Value.Claim);   // photo = confirmed (after that repairs count)
        check(claims + photos.Count > 0 && recon.Count > 0 && photos.Count > 0 && ok,
            $"BDA: {claims} unconfirmed reports open, {recon.Count} recon flights, {photos.Count} confirmed - e.g. {photos.FirstOrDefault()?.Text}");

        // parts (features): the runway closes the ramp, shelter hits cost aircraft, runway repaired first, DCS buildings -> part
        var p = Scenario.Create(th, 5);
        var ab = p.Objs.First(o => o.Kind == OK.Airbase && o.BaseId > 0 && p.Sqns.Any(q => q.Base == o.Id && q.Ac > 4));
        int ac = p.Sqns.Where(q => q.Base == ab.Id).Sum(q => q.Ac);
        var rwy = Air.HitPart(p, ab, 0, 0.8);
        bool shut = !Air.Open(ab) && ab.Health > 0.6 && Air.AutoPart(p, ab) == 1;
        var shl = Air.HitPart(p, ab, 1, 0.9);
        int lost = ac - p.Sqns.Where(q => q.Base == ab.Id).Sum(q => q.Ac);
        double fuel0 = ab.Fuel;
        Air.HitPart(p, ab, 3, 1);
        for (int i = 0; i < 3; i++) ab.Fix(0.06);
        bool first = Air.Open(ab, 0.35) && ab.P("Shelters") < 0.2;
        ab.Health = ab.Health;                                                    // the setter spreads nothing when unchanged
        var dp = p.Objs.First(o => o.Kind == OK.Depot);
        double s0 = dp.Stock;
        p.Mission = "tok"; p.MissionStart = p.Time.Date;
        Bridge.Feed(p, [$"DCSFRONT|tok|DEAD|{(p.Time - p.Time.Date).TotalSeconds:0}|O{dp.Id}-1/{Scenario.Statics[OK.Depot].Length}|{dp.X:0}|{dp.Z:0}"]);
        p.Mission = "";
        check(shut && lost > 0 && fuel0 > 0 && ab.Fuel < fuel0 * 0.5 && first && dp.P("Warehouses") < 0.8 && dp.P("Fuel tanks") > 0.9 && dp.Stock < s0,
            $"parts: {ab.Name} {rwy} -> closed, {shl}; fuel farm burning, runway repaired first (open after 3 h, shelters {ab.P("Shelters"):P0}); DCS building 1 -> warehouses {dp.P("Warehouses"):P0}");

        // weapon stores: without guided weapons the AI flies free-fall bombs, the player has to reconfigure; landing brings missiles back, resupply every hour
        var a = Scenario.Create(th, 6, at: Dawn);
        string Ag(Flight f) => Air.Need(f.Load).Keys.FirstOrDefault(k => !k.StartsWith("AAM")) ?? "";   // air-to-ground class of the loadout
        List<Flight> Cands() => a.Flights.Where(f => f.Status == "planned" && Ag(f) != "" && f.Takeoff > a.Time.AddMinutes(20)).ToList();
        Sim.Advance(a, a.Time.AddHours(4));
        for (int i = 0; i < 16 && Cands().Count < 2; i++) Sim.Advance(a, a.Time.AddMinutes(30));
        var sf = Cands();
        check(sf.Count >= 2, $"weapons: {sf.Count} planned flights with air-to-ground weapons");
        if (sf.Count < 2) return;
        var (ai, pl) = (sf[0], sf[1]);
        string c1 = Ag(ai), c2 = Ag(pl);
        var ib = a.Objs.First(o => o.Id == Air.SqnOf(a, ai).Base);
        Air.Stores(a, ib)[c1] = 0; Air.Stores(a, a.Objs.First(o => o.Id == Air.SqnOf(a, pl).Base))[c2] = 0;
        pl.Player = true;
        string l0 = ai.Load;
        bool aiOk = Air.Launch(a, ai), plOk = Air.Launch(a, pl);
        var cap = a.Flights.First(f => f.Status == "planned" && f.Task == "CAP" && Air.A2aCount(f.Load) > 0);   // unfired missiles come back
        var cb = a.Objs.First(o => o.Id == Air.SqnOf(a, cap).Base);
        int aam = Air.Stores(a, cb).Where(kv => kv.Key.StartsWith("AAM")).Sum(kv => kv.Value);
        Air.Launch(a, cap); int out_ = aam - Air.Stores(a, cb).Where(kv => kv.Key.StartsWith("AAM")).Sum(kv => kv.Value);
        cap.Missiles -= 2; Air.LandFlight(a, cap);
        int back = Air.Stores(a, cb).Where(kv => kv.Key.StartsWith("AAM")).Sum(kv => kv.Value) - (aam - out_);
        bool kept = !plOk && pl.Status == "planned" && pl.Result.Contains($"{c2} 0/");
        string pr = pl.Result;
        Sim.Advance(a, a.Time.AddMinutes(61));
        check((aiOk ? !Air.Need(ai.Load).ContainsKey(c1) : ai.Status == "cancelled" && ai.Result.Contains(c1)) && kept
              && out_ > 2 && back == out_ - 2 && Air.Stores(a, ib)[c1] > 0,
            $"weapons: AI without {c1}: {(aiOk ? $"{l0} -> {ai.Load}" : ai.Result)}; player without {c2}: \"{pr}\", flight stays planned; CAP launches with {out_} air-to-air, 2 fired, {back} back; resupply {c1} {Air.Stores(a, ib)[c1]}");
    }

    static void SwapTest(Theater th, Action<bool, string> check)
    {
        var w = Scenario.Create(th, 3);
        Sim.Advance(w, w.Time.AddMinutes(30));
        var q = w.Sqns.First(q => q.Type == "F-16C_50" && q.Side == Side.Blue);
        var fly = w.Sqns.Where(x => x.Side == Side.Blue && x.Player).Select(x => x.Type).Distinct().ToList();
        foreach (var f in w.Flights.Where(f => f.Side == Side.Blue && f.Status == "planned" && f.Sqn != q.Id && q.Roles.Contains(f.Task == "DEAD" ? "Strike" : f.Task)).ToList())
        {
            var (old, tot, load) = (f.Type, f.Tot, f.Load);
            try { Air.Swap(w, f, q.Id); } catch (ArgumentException) { continue; }
            var b = w.Objs.First(o => o.Id == q.Base);
            f.Player = true;
            var dir = Path.Combine(Path.GetTempPath(), "DcsFront-Swap");
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(dir);
            Miz.Fly(w, dir);
            using var z = ZipFile.OpenRead(Directory.GetFiles(dir, "*.miz")[0]);
            using var rd = new StreamReader(z.GetEntry("mission")!.Open()); var ms = rd.ReadToEnd();
            check(f.Type == "F-16C_50" && f.Tot == tot && Geo.Dist(f.Route[0].X, f.Route[0].Z, b.X, b.Z) < 1 && f.Load != "" && ms.Contains("F-16C_50") && fly.Contains("F-16C_50") && fly.Contains("A-10C_2"),
                $"switch pattern: {f.Callsign} {f.Task} {old} -> F-16C from {b.Name}, TOT {tot:HH:mm} stays, {load} -> {f.Load}; flyable: {fly.Count} patterns");
            var t = w.Flights.First(x => x.Type == "F-14B" && x.Status == "planned");
            var (tr, tl) = (t.Route, t.Load);
            Air.Retype(w, t, "F-14A-135-GR");
            bool bad = false; try { Air.Retype(w, t, "F-16C_50"); } catch (ArgumentException) { bad = true; }
            check(t.Type == "F-14A-135-GR" && t.Route == tr && t.Load != "" && bad && Air.Variants(th, "Su-25T").Contains("Su-25") && Air.Variants(th, "F-14B").Length == 5,
                $"variant: {t.Callsign} F-14B -> F-14A, route stays, {tl} -> {t.Load}; F-16C refused; variants: {string.Join(", ", new[] { "F-14B", "A-10C_2", "Su-25T", "MiG-29S", "Su-27" }.Select(x => string.Join("/", Air.Variants(th, x))))}");
            var (ai, g) = (w.Flights.First(x => x.Side == Side.Blue && x.Status == "planned" && !x.Player && x.Sqn != q.Id && x != t), w.Flights.Last(x => x.Side == Side.Blue && x.Status == "planned" && !x.Player && x.Sqn != q.Id && x != t));
            Air.Swap(w, ai, q.Id);
        q.Ac = w.Flights.Where(x => x.Sqn == q.Id && x.Status == "planned").Sum(x => x.N);   // squadron fully booked
            var before = w.Flights.Where(x => x.Sqn == q.Id && x.Status == "planned" && !x.Player).ToList();
            g.Player = true;
            Air.Swap(w, g, q.Id);
            var moved = before.FirstOrDefault(x => !w.Flights.Contains(x) || x.Sqn != q.Id);
            check(ai != g && g.Sqn == q.Id && moved != null && Air.Free(w, q) >= 0,
                $"replan to free: {g.Callsign} {g.Task} takes the fully booked {q.Name}, {moved?.Callsign} {moved?.Task} -> {(moved == null ? "-" : w.Flights.Contains(moved) ? Air.SqnOf(w, moved).Name : "cancelled")}");
            return;
        }
        check(false, "switch pattern: no flight found for the F-16C");
    }

    /// Multiplayer: the host releases a package, each player takes one flight and may only change their own
    static void MpTest(Theater th, Action<bool, string> check)
    {
        var w = Web.W = Scenario.Create(th, 5);
        Sim.Advance(w, w.Time.AddMinutes(30));
        var pk = w.Flights.Where(f => f.Side == w.Player && f.Status == "planned" && w.Sqns.First(q => q.Id == f.Sqn).Player).GroupBy(f => f.Pkg).MaxBy(g => g.Count());
        if (pk == null || pk.Count() < 2) { check(false, "multiplayer: no package with two playable flights"); return; }
        var q0 = new System.Collections.Specialized.NameValueCollection();
        string Try(string p, string json, string? you) { try { Web.Api(p, System.Text.Json.Nodes.JsonNode.Parse(json)!, q0, you); return "ok"; } catch (ArgumentException e) { return e.Message; } }
        string early = Try("take", $"{{\"Flight\":{pk.First().Id}}}", "Alice");
        Try("takepkg", $"{{\"Pkg\":{pk.Key}}}", null);
        var (a, b) = (pk.First(), pk.Skip(1).First());
        string ta = Try("take", $"{{\"Flight\":{a.Id}}}", "Alice"), tb = Try("take", $"{{\"Flight\":{a.Id}}}", "Bob"), tb2 = Try("take", $"{{\"Flight\":{b.Id}}}", "Bob");
        string ea = Try("flight", $"{{\"Flight\":{a.Id},\"Start\":\"hot\"}}", "Alice"), eb = Try("flight", $"{{\"Flight\":{b.Id},\"Start\":\"hot\"}}", "Alice"), sp = Try("speed", "{\"Speed\":4}", "Alice");
        string da = Try("drop", $"{{\"Flight\":{a.Id}}}", "Alice");
        check(early != "ok" && w.Mp && pk.All(f => f.Player && f.Crew == new string('P', f.N)) && ta == "ok" && tb.Contains("Alice") && tb2 == "ok" && b.Owner == "Bob"
              && ea == "ok" && a.Start == "hot" && eb != "ok" && b.Start != "hot" && sp != "ok" && w.Speed == 0 && da == "ok" && a.Player && a.Owner == "",
            $"multiplayer: package {pk.Key} open ({pk.Count()} flights, all client); before \"{early}\"; Bob on Alice's flight \"{tb}\"; Alice on Bob's flight \"{eb}\"; speed \"{sp}\"; Alice releases -> open");
        // dedicated server: the mission runs in another profile - its dcs.log carries the token
        var dir = Directory.CreateTempSubdirectory("DcsFront-Logs").FullName;
        string[] logs = [Path.Combine(dir, "client.log"), Path.Combine(dir, "server.log"), Path.Combine(dir, "old.log")];
        w.Mission = "tok42";
        File.WriteAllText(logs[0], "INFO EDCORE\n"); File.WriteAllText(logs[1], new string('x', 2 << 20) + "\nSCRIPTING: DCSFRONT|tok42|START|21600\n"); File.WriteAllText(logs[2], "DCSFRONT|tok41|START|1\n");
        var found = Bridge.Find(w, logs[0], logs);
        w.Mission = "tok43";
        check(found == logs[1] && Bridge.Find(w, logs[0], logs) == null && Bridge.Find(w, logs[1], logs) == null, $"dedicated server: dcs.log with the token found ({Path.GetFileName(found ?? "-")}), foreign/old missions not");
        Directory.Delete(dir, true);
    }

    /// Jammer: SAM shoots at 45 % of its range - not with a jammer in the package (burn-through 40 %); packages get jammers
    static void EwTest(Theater th, Action<bool, string> check)
    {
        var w = Scenario.Create(th, 7); Sim.Advance(w, w.Time.AddMinutes(30));
        var o = w.Objs.Where(o => o.Kind == OK.Sam && o.Side == Side.Red && o.Range > 30000).MaxBy(o => o.Range);
        var bl = w.Flights.Where(f => f.Side == Side.Blue && f.Sqn >= 0).Take(2).ToList();
        if (o == null || bl.Count < 2) { check(false, "EW: no SAMs or flights"); return; }
        foreach (var f in w.Flights) f.Done = true;
        int Shots(bool jam)
        {
            int n = 0;
            for (int i = 0; i < 80; i++)
            {
                o.Health = 1; o.Missiles = 8; o.QuietUntil = DateTime.MinValue; o.InDcs = false; o.Decoy = false;
                foreach (var (f, task, d) in new[] { (bl[0], "Escort", o.Range * 0.45), (bl[1], jam ? "Jammer" : "Recon", o.Range * 1.3) })
                {
                    var p = Geo.Move(new P(o.X, o.Z), 90, d);
                    f.Done = false; f.Status = "airborne"; f.Task = task; f.Alive = f.N = 2; f.Missiles = 0; f.Arm = 0; f.InDcs = false; f.Busy = DateTime.MinValue; f.X = p.X; f.Z = p.Z; f.Alt = 7000;
                }
                Air.Engage(w); n += 8 - o.Missiles;
            }
            return n;
        }
        int free = Shots(false), jammed = Shots(true);
        var w2 = Scenario.Create(th, 7);
        Sim.Advance(w2, w2.Time.AddHours(8));
        var js = w2.Flights.Where(f => f.Task == "Jammer").ToList();
        check(free > 0 && jammed == 0 && js.Count > 0 && js.All(f => f.Load != "" && f.Route.Any(r => r.Kind == "orbit")),
            $"EW: {o.Sys} at {o.Range * 0.45 / 1000:0} km - without jammer {free} shots, with jammer {jammed}; 8 h of war: {js.Count} jammer flights, e.g. {js.FirstOrDefault()?.Type} \"{js.FirstOrDefault()?.Load}\"");
    }

    /// Naval war: one formation per side at sea; blockade sinks freighters; the anti-ship package fires outside the ship's air defence and sinks ships; ship air defence shoots
    static void NavyTest(Theater th, Action<bool, string> check)
    {
        var w = Scenario.Create(th, 7);
        var fl = w.Convoys.Where(c => c.Navy).ToList();
        var red = fl.FirstOrDefault(c => c.Side == Side.Red);
        check(fl.Count == 2 && red != null && fl.All(c => th.Water(c.X, c.Z)), $"sea: {string.Join(", ", fl.Select(c => $"{c.Name} ({string.Join("/", c.Types)}, air defence {Sim.NavyRange(c) / 1000:0} km, {c.Missiles} AShM)"))}");
        if (red == null) return;
        var fr = new Convoy { Id = w.NewId(), Side = Side.Blue, From = -1, To = w.Objs.First(o => o.Kind == OK.Port && o.Side == Side.Blue).Id, Tons = 300, Fuel = 300, Trucks = 8, Trucks0 = 8, Ship = true };
        w.Convoys.Add(fr);
        int h = 0;
        for (; h < 12 && w.Convoys.Contains(fr); h++)
        {
            fr.X = red.X + 20000; fr.Z = red.Z;
            w.Intel(Side.Red)[$"C{fr.Id}"] = new Sight { X = fr.X, Z = fr.Z, T = w.Time, Src = "test", Str = 8 };
            Sim.Patrol(w, red, 1);
        }
        check(!w.Convoys.Contains(fr) && w.Events.Any(e => e.Kind == "sea" && e.Text.Contains("sunk by " + red.Name)), $"blockade: freighter sunk after {h} h, {red.Name} still {red.Missiles} AShM");
        var hq = w.Sqns.First(q => q.Side == Side.Blue && q.Type == "FA-18C_hornet");
        var pk = Air.Package(w, Side.Blue, "Antiship", "convoy", red.Id, new P(red.X, red.Z), "test", hq.Id);
        var core = pk == null ? null : w.Flights.FirstOrDefault(f => f.Pkg == pk.Id && f.Task == "Antiship");
        var tp = core?.Route.FirstOrDefault(r => r.Kind == "target");
        double sd = tp == null ? 0 : Geo.Dist(tp.X, tp.Z, red.X, red.Z);
        check(core != null && tp != null && Air.Need(core.Load).ContainsKey("AShM") && sd > Sim.NavyRange(red), $"anti-ship package: {core?.N}x {core?.Type} \"{core?.Load}\", launch {sd / 1000:0} km before {red.Name}");
        if (core == null || tp == null) return;
        int n0 = red.Trucks, sunk = 0;
        for (int i = 0; i < 20; i++)
        {
            red.Trucks = n0; if (!w.Convoys.Contains(red)) w.Convoys.Add(red);
            core.Alive = core.N; core.X = tp.X; core.Z = tp.Z; core.Status = "on task";
            Air.Strike(w, core); sunk += n0 - red.Trucks;
        }
        check(sunk > 0 && sunk < 20 * n0, $"anti-ship strike: 20 attacks -> {sunk} ships sunk");
        red.Trucks = n0; if (!w.Convoys.Contains(red)) w.Convoys.Add(red);
        foreach (var f in w.Flights) f.Done = true;
        foreach (var o in w.Objs.Where(o => o.Kind == OK.Sam)) o.Missiles = 0;
        var bl = w.Flights.First(f => f.Side == Side.Blue && f.Sqn >= 0 && f != core);
        int lost = 0;
        for (int i = 0; i < 200; i++)
        {
            var p = Geo.Move(new P(red.X, red.Z), 90, Sim.NavyRange(red) * 0.5);
            bl.Done = false; bl.Status = "airborne"; bl.Task = "Escort"; bl.Alive = bl.N = 2; bl.InDcs = false; bl.Busy = DateTime.MinValue; bl.X = p.X; bl.Z = p.Z; bl.Alt = 6000;
            Air.Engage(w); lost += 2 - bl.Alive;
        }
        check(lost > 0, $"ship air defence {red.Name}: {lost} kills in 200 minutes");
        var w2 = Scenario.Create(th, 7);
        Sim.Advance(w2, w2.Time.AddDays(2));
        var see = w2.Events.Where(e => e.Kind == "sea").ToList();
        int ash = w2.Events.Count(e => e.Kind == "air" && e.Text.Contains(" attacks ") && e.Text.Contains(" anti-ship missiles"));
        check(ash > 0 && see.Count > 0, $"2 days of war: {ash} anti-ship attacks, {see.Count} sea events, e.g. \"{see.LastOrDefault()?.Text}\"; fleets: {string.Join(", ", w2.Convoys.Where(c => c.Navy).Select(c => $"{c.Name} {c.Trucks} ships/{c.Missiles} AShM"))}");
    }

    /// Air forces from the start dialog: swap patterns, add and remove a squadron - roles, ramp, planning.
    static void OobTest(Theater th, Action<bool, string> check)
    {
        var set = Scenario.Get("caucasus");
        int sw = Array.FindIndex(set.Sqns, q => q.S == Side.Blue && Air.Flyable(q.Type) && !Air.Helo(q.Type) && q.Roles.Contains("CAP")), rm = Array.FindIndex(set.Sqns, q => q.S == Side.Red && q.Roles.Contains("CAP"));
        var js = new System.Text.Json.Nodes.JsonArray();
        for (int i = 0; i < set.Sqns.Length; i++)
            if (i != rm) js.Add(new System.Text.Json.Nodes.JsonObject { ["Side"] = set.Sqns[i].S.ToString(), ["Type"] = i == sw ? "AV8BNA" : set.Sqns[i].Type, ["Name"] = set.Sqns[i].Name, ["N"] = set.Sqns[i].N, ["I"] = i });
        js.Add(new System.Text.Json.Nodes.JsonObject { ["Side"] = "Blue", ["Type"] = "Ka-50_3", ["Name"] = "", ["N"] = 30, ["I"] = -1 });
        var w = Scenario.Create(th, 1, set.Id, "", set with { Sqns = [.. js.Select(x => Scenario.Sqn(set, x!))] });
        var (av, ka) = (w.Sqns.First(q => q.Type == "AV8BNA"), w.Sqns.First(q => q.Type == "Ka-50_3"));
        var kb = w.Objs.First(o => o.Id == ka.Base);
        Sim.Advance(w, w.Time.AddHours(6));
        var f = w.Flights.FirstOrDefault(f => f.Sqn == av.Id);
        bool bad; try { Scenario.Sqn(set, new System.Text.Json.Nodes.JsonObject { ["Type"] = "X-99" }); bad = false; } catch (ArgumentException) { bad = true; }
        check(av.Player && !av.Roles.Contains("CAP") && av.Roles.Contains("CAS") && ka.Size == 24 && ka.Name == "Ka-50_3 Squadron" && kb.Side == Side.Blue && kb.BaseId > 0
              && w.Sqns.Count(q => q.Side == Side.Red) == set.Sqns.Count(q => q.S == Side.Red) - 1 && f != null && th.Payloads["AV8BNA"].Count > 0 && bad,
            $"start dialog: {set.Sqns[sw].Type} -> AV-8B ({string.Join(",", av.Roles)}), Ka-50 III at {kb.Name} ({ka.Size}), Red -1 squadron, AV-8B flight {f?.Task} {f?.Load}, {th.Payloads.Count(kv => kv.Value.Count > 0)} patterns with loadouts");
    }

    /// Player CAS flight: JTAC at the line of contact with sight of the target, blue also an MQ-9 as FAC(A), radio channel – both recognised by name and FAC task.
    static void JtacTest(Theater th, Action<bool, string> check)
    {
        var w = Scenario.Create(th, 1, "caucasus");
        if (Air.Offers(w).FirstOrDefault(o => o.Task == "CAS") is not { } of) { check(false, "JTAC: no CAS offer"); return; }
        var pf = Air.TakeOffer(w, of.Task, of.Kind, of.Id, of.Sqn);
        pf.Player = true; pf.Start = "cold";
        var dir = Path.Combine(Path.GetTempPath(), "DcsFront-TestJtac");
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        Miz.Fly(w, dir);
        var j = Miz.JtacOf(w, pf);
        using var z = ZipFile.OpenRead(Directory.GetFiles(dir, "*.miz")[0]);
        using var rd = new StreamReader(z.GetEntry("mission")!.Open());
        var ms = rd.ReadToEnd();
        check(j != null && Miz.Los(th, j.Pos, j.Tgt) && ms.Contains($"\"JTAC {j.Cs}\"") && ms.Contains($"\"FACA {j.Faca}\"") && ms.Contains("\"AFAC\"") && ms.Contains("\"FAC\"") && ms.Contains("\"MQ-9 Reaper\"")
              && Miz.Comm(w, pf, 1).Any(c => c.N == "JTAC " + j.Cs && c.F == Miz.JtacF),
            $"CAS {pf.Callsign}: JTAC {j?.Cs} {(j == null ? 0 : Geo.Dist(j.Pos.X, j.Pos.Z, j.Tgt.X, j.Tgt.Z) / 1000):0.0} km before {w.Nodes[pf.Target].Name} with sight, FAC(A) {j?.Faca} MQ-9, {Miz.JtacF} AM channel {Miz.Comm(w, pf, 1).FindIndex(c => c.N.StartsWith("JTAC")) + 1}");
    }

    static void HeloTest(Theater th, Action<bool, string> check)
    {
        var w = Scenario.Create(th, 1);
        var hs = w.Sqns.Where(q => Air.Helo(q.Type)).ToList();
        var old = World.FromJson(w.ToJson(), th); old.Sqns.RemoveAll(q => Air.Helo(q.Type)); old.Version = 4; Scenario.Upgrade(old);
        check(hs.Count >= 5 && old.Sqns.Count(q => Air.Helo(q.Type)) == hs.Count && th.Payloads["AH-64D_BLK_II"].Count > 0,
            $"helicopter squadrons: {string.Join(", ", hs.Select(q => q.Type).Distinct())}; old save retrofitted");
        List<Flight> hc = []; int over = 0; var seen = new HashSet<int>();
        foreach (var seed in new[] { 1, 2, 3 })
        {
            var x = seed == 1 ? w : Scenario.Create(th, seed);
            for (int h = 0; h < 16; h++) { Sim.Advance(x, x.Time.AddMinutes(30)); over += Over(x, seen, f => Air.Helo(f.Type) && f.Task == "CAS"); }
            hc = x.Flights.Where(f => Air.Helo(f.Type) && f.Task == "CAS" && f.Route.Any(r => r.Kind == "orbit")).ToList();
            w = x;
            if (hc.Count > 0) break;
        }
        int high = hc.Count(f => f.Route.Max(r => r.Alt) > 4000);                                   // not over the main ridge
        int sead = w.Flights.Count(x => x.Task == "SEAD" && hc.Any(f => f.Pkg == x.Pkg));
        check(hc.Count > 0 && over + high + sead == 0, $"helicopter CAS: {hc.Count} flights ({string.Join(", ", hc.Select(f => f.Type).Distinct())}) low ({high} above 4000 m) on one's own side ({over} beyond it), without SEAD ({sead})");
        if (hc.Where(f => !f.Done).OrderBy(f => Air.SqnOf(w, f).Player ? 0 : 1).FirstOrDefault() is { } pf)
        {
            pf.Player = true;
            var dir = Path.Combine(Path.GetTempPath(), "DcsFront-Heli");
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(dir);
            Miz.Fly(w, dir);
            using var z = ZipFile.OpenRead(Directory.GetFiles(dir, "*.miz")[0]);
            using var rd = new StreamReader(z.GetEntry("mission")!.Open()); var ms = rd.ReadToEnd();
            check(ms.Contains("[\"helicopter\"]") && ms.Contains(pf.Type), $"mission with a playable helicopter {pf.Callsign} ({pf.Type}) as group \"helicopter\"");
        }
        var c = Scenario.Create(th, 2);
        var en = c.Nodes[Sim.Front(c, c.Axes[0])!.Value.R];
        var dq = c.Sqns.First(q => q.Side == Side.Blue && q.Type == "F-16C_50");
        var dn = new Downed { Id = c.NewId(), Side = Side.Blue, Sqn = dq.Id, Pilot = 0, X = en.X, Z = en.Z, T = c.Time };
        dq.Pilots[0].Status = "missing"; c.Downed.Add(dn);
        Sim.Advance(c, c.Time.AddHours(1));
        var cf = c.Flights.FirstOrDefault(f => f.Task == "CSAR" && f.Target == dn.Id);
        Sim.Advance(c, c.Time.AddHours(3));
        var pn = dq.Pilots[0];
        check(cf != null && Air.Helo(cf.Type) && (pn.Status == "active" && cf.Result.Contains("rescued") || cf.Alive < cf.N),
            $"CSAR task: {cf?.Callsign} ({cf?.Type}) to {pn.Name} at {en.Name} - {pn.Status}, {cf?.Result}");
    }

    /// Carrier: on the open sea, out of range of red SAMs, navy aboard; mission: launch from the deck (linkUnit), TACAN/ICLS, supercarrier with link 4.
    static void CarrierTest(Action<bool, string> check)
    {
        foreach (var set in Scenario.All.Where(s => s.Cv.Lat != 0 && Theater.Installed(s.Map)).GroupBy(s => s.Map).Select(g => g.First()))
            foreach (var type in new[] { "CVN_75", "Stennis" })
            {
                var th = Theater.Get(set.Map);
                var w = Scenario.Create(th, 3, set.Id, type);
                var cv = w.Objs.First(o => o.Kind == OK.Airbase && o.BaseId < 0);
                double sam = w.Objs.Where(o => o.Side == Side.Red && o.Kind == OK.Sam).Min(o => Geo.Dist(o.X, o.Z, cv.X, cv.Z) - o.Range) / 1000;
                var navy = w.Sqns.Where(q => q.Base == cv.Id).Select(q => q.Type).ToList();
                Sim.Advance(w, w.Time.AddHours(3));
                var of = Air.Offers(w).FirstOrDefault(o => o.Kind != "station" && w.Sqns.First(q => q.Id == o.Sqn).Base == cv.Id);   // like the player: task from the list
                var pf = of == null ? null : Air.TakeOffer(w, of.Task, of.Kind, of.Id, of.Sqn);
                string ms = "";
                if (pf != null)
                {
                    pf.Player = true; pf.Start = "cold";
                    var dir = Path.Combine(Path.GetTempPath(), "DcsFront-TestCv");
                    if (Directory.Exists(dir)) Directory.Delete(dir, true);
                    Directory.CreateDirectory(dir);
                    Miz.Fly(w, dir);
                    using var z = ZipFile.OpenRead(Directory.GetFiles(dir, "*.miz")[0]);
                    using var r = new StreamReader(z.GetEntry("mission")!.Open()); ms = r.ReadToEnd();
                    w.Mission = "";
                }
                check(th.Water(cv.X, cv.Z) && sam > 20 && navy.Contains("FA-18C_hornet") && navy.Contains("F-14B") && pf != null
                      && ms.Contains($"\"{type}\"") && ms.Contains("\"linkUnit\"") && ms.Contains("\"parking_id\"") && ms.Contains("\"TakeOffParking\"") && ms.Contains("ActivateICLS") && ms.Contains("ActivateLink4") == (type != "Stennis"),
                    $"carrier {set.Map} {type}: at sea, {sam:0} km outside the red SAM rings, aboard {string.Join(", ", navy.Distinct())}, player flight {pf?.Callsign} {pf?.Type} from the deck");
            }
    }

    /// Mission script and hook: check the Lua syntax with the Lua of the DCS installation (binluae.exe); skipped without DCS.
    static void LuaTest(Action<bool, string> check)
    {
        var luae = Path.Combine(Theater.FindDcs(), "bin", "luae.exe");
        if (!File.Exists(luae)) { check(true, "Lua syntax: luae.exe of the DCS installation missing - not checked"); return; }
        var chk = Path.Combine(Path.GetTempPath(), "DcsFront-chk.lua");
        File.WriteAllText(chk, "for i = 1, #arg do local f, e = loadfile(arg[i]) print(f and 'OK' or ('ERROR ' .. tostring(e))) end");
        var files = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "mod"), "*.lua");
        using var p = Process.Start(new ProcessStartInfo(luae, string.Join(" ", files.Prepend(chk).Select(f => $"\"{f}\""))) { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true })!;
        var o = p.StandardOutput.ReadToEnd(); p.WaitForExit(20000);
        check(o.Split('\n').Count(l => l.StartsWith("OK")) == files.Length, $"Lua syntax ({files.Length} files, Lua from DCS): " + o.Replace("\r", "").Replace("\n", " ").Trim());
        var bub = Path.Combine(Path.GetTempPath(), "DcsFront-bubble.lua");
        File.WriteAllText(bub, BubbleLua);
        using var q = Process.Start(new ProcessStartInfo(luae, $"\"{bub}\" \"{Path.Combine(AppContext.BaseDirectory, "mod", "DcsFront.lua")}\"") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true })!;
        var bo = q.StandardOutput.ReadToEnd().Replace("\r", "").Trim(); q.WaitForExit(20000);
        var last = bo.Split('\n')[^1].Split('|');
        check(last[0] == "OK" && !bo.Contains("ERROR schedule"), last.Length > 1 ? last[1] + (bo.Contains("ERROR schedule") ? " · " + bo : "") : "bubble test: " + bo);
        var ct = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "tests", "campaigntest.lua"));   // repo: script with DCS stand-ins
        if (!File.Exists(ct)) return;
        using var r = Process.Start(new ProcessStartInfo(luae, $"\"{ct}\" \"{Path.Combine(AppContext.BaseDirectory, "mod", "DcsFront.lua")}\"") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true })!;
        var ro = r.StandardOutput.ReadToEnd().Replace("\r", "").Trim(); r.WaitForExit(20000);
        check(ro.EndsWith("ALL OK"), "mission script with DCS stand-ins (bubble, trains, hook, multiplayer, IADS): " + string.Join(" · ", ro.Split('\n').Where(l => !l.StartsWith("DCSFRONT"))));
        using var h = Process.Start(new ProcessStartInfo(luae, $"\"{Path.Combine(Path.GetDirectoryName(ct)!, "hooktest.lua")}\" \"{Path.Combine(AppContext.BaseDirectory, "mod", "DcsFrontHook.lua")}\"") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true })!;
        var ho = h.StandardOutput.ReadToEnd().Replace("\r", "").Trim(); h.WaitForExit(20000);
        check(ho.EndsWith("ALL OK"), "hook with DCS stand-ins (commands, multiplayer client/server, weapon list): " + ho);
    }

    /// Bubble logic of the mission script with DCS stand-ins (call: luae bubble.lua DcsFront.lua).
    const string BubbleLua = """
-- Bubble logic of mod/DcsFront.lua with DCS stand-ins: player at 0/0, ground groups 5-50 km, air groups 20-180 km.
-- Expected: the next one first, budget ground 300 vehicles / air 40 aircraft. Call: luae bubble.lua ../mod/DcsFront.lua
local T, sched, groups, spawned = 0, {}, {}, {}
local function auto() return setmetatable({}, { __index = function() return auto() end, __call = function() return nil end }) end
setmetatable(_G, { __index = function(_, k) return auto() end })
timer = { getTime = function() return T end, getAbsTime = function() return T end,
  scheduleFunction = function(f, a, t) sched[#sched + 1] = { f = f, a = a, t = t } return #sched end, removeFunction = function() end }
env = { info = function(s) local n = s:match("|SPAWN|%d+|([^|]+)|") if n then spawned[#spawned + 1] = n end end, error = print, warning = print }
local player = { isExist = function() return true end, getPoint = function() return { x = 0, y = 3000, z = 0 } end,
  getGroup = function() return { getID = function() return 1 end } end, getName = function() return "F1-1" end }
coalition = { side = { NEUTRAL = 0, RED = 1, BLUE = 2 }, getGroups = function() return {} end, getPlayers = function() return { player } end,
  addGroup = function(c, cat, g)
    local us = {}
    for _, u in ipairs(g.units) do us[#us + 1] = { isExist = function() return true end, getLife = function() return 1 end,
      getPoint = function() return { x = u.x, y = 0, z = u.y } end, getName = function() return u.name end } end
    groups[g.name] = { isExist = function() return true end, getUnits = function() return us end, getSize = function() return #us end,
      getName = function() return g.name end, destroy = function() groups[g.name] = nil end }
  end }
Group = { getByName = function(n) return groups[n] end, Category = { AIRPLANE = 0, HELICOPTER = 1, GROUND = 2, SHIP = 3, TRAIN = 4 } }
Unit = { getByName = function() return nil end }
land = { getHeight = function() return 0 end }

local S = {}
local function entry(k, cat, d, n, r)
  local units = {}
  for i = 1, n do units[i] = { name = k .. "-" .. i, x = d + i, y = 0 } end
  S[#S + 1] = { n = k .. " Test", k = k, c = 2, cat = cat, r = r,
    g = { name = k .. " Test", route = { points = { { x = d, y = 0, alt = 3000, ETA = 0, task = { params = { tasks = {} } } }, { x = d + 1000, y = 0, alt = 3000, ETA = 7200, task = { params = { tasks = {} } } } } }, units = units } }
end
for i = 10, 1, -1 do entry("U" .. i, 2, i * 5000, 40, 55560) end           -- far ones first in the list: the order must not matter
for i = 12, 1, -1 do entry("F" .. i, 0, i * 15000, 4, 185200) end
DCSFRONT = { token = "t", side = 2, player = "F1-1", max = 300, maxAir = 40, spawn = S }

dofile(arg[1])
T = 5
for _, s in ipairs(sched) do if s.t <= T then local ok, err = pcall(s.f, s.a, T) if not ok then print("ERROR schedule: " .. tostring(err)) end end end
local have = {}
for _, n in ipairs(spawned) do have[n:match("^(%a%d+)")] = true end
local ok = true
for i = 1, 8 do ok = ok and have["U" .. i] == true end                       -- 7x40 = 280 < 300 -> the 8th still comes, then full
for i = 9, 10 do ok = ok and not have["U" .. i] end
for i = 1, 10 do ok = ok and have["F" .. i] == true end                      -- 10x4 = 40
for i = 11, 12 do ok = ok and not have["F" .. i] end
print((ok and "OK" or "ERROR") .. "|bubble in the mission script (DCS stand-ins): " .. #spawned .. " groups created, ground U1-U8, air F1-F10 - the next one first, budget 300 vehicles / 40 aircraft")
""";

    static void SamTest(Action<bool, string> check)
    {
        foreach (var set in Scenario.All.Where(s => Theater.Installed(s.Map)))
        {
            var w = Scenario.Create(Theater.Get(set.Map), 1, set.Id);
            var near = w.Objs.Where(o => o.Kind == OK.Sam && o.Ring <= 40000)
                .Select(o => (o.Name, Over: o.Ring - w.Nodes.Where(n => n.Owner == o.Side.Enemy()).Select(n => Geo.Dist(n.X, n.Z, o.X, o.Z)).DefaultIfEmpty(1e9).Min()))
                .Where(t => t.Over > 0).Select(t => $"{t.Name} +{t.Over / 1000:0} km").ToList();
            check(near.Count == 0, $"{set.Name}: SAMs not on the border {string.Join(", ", near)}");
            var sea = w.Objs.Where(o => o.Kind is not (OK.Airbase or OK.Bridge) && Theater.Get(set.Map).Sea(o.X, o.Z)).Select(o => o.Name).ToList();
            check(sea.Count == 0, $"{set.Name}: no objects in the sea {string.Join(", ", sea)}");
        }
    }

    static void GulfTest(Action<bool, string> check)
    {
        if (!Theater.Installed("PersianGulf")) { Console.WriteLine("       (Persian Gulf map not installed - skipped)"); return; }
        var th = Theater.Get("PersianGulf");
        foreach (var set in Scenario.All.Where(s => s.Map == "PersianGulf"))
        {
            var w = Scenario.Create(th, 1, set.Id);
            string Side0(string n) => w.Objs.First(o => o.Name == n).Side.Label();
            check(Side0("Bandar Abbas Intl") == "Red" && Side0("Al Dhafra AFB") == "Blue" && w.Units.All(u => w.Nodes[u.Node].Owner == u.Side) && w.Axes.All(a => Sim.Front(w, a) != null),
                $"{set.Name}: {w.Nodes.Count} places, {w.Objs.Count} objects ({w.Objs.Count(o => o.Node < 0)} in the rear), {w.Units.Count} units, {w.Sqns.Count} squadrons, {w.Axes.Count} axes with a front");
            var dry = w.Objs.Where(p => p.Kind == OK.Port && !set.Sea.Any(g => g.From == p.Name) && Scenario.SeaGate(w, p) is var (gx, gz, _) && !Scenario.Lane(th, gx, gz, p.X, p.Z)).Select(p => p.Name)
                .Concat(set.Sea.Where(g => !th.Water(g.X, g.Z)).Select(g => $"inflow {g.X:0}/{g.Z:0}")).ToList();
            int nv0 = w.Convoys.Count(c => c.Navy);
            var sw = Stopwatch.StartNew();
            Sim.Advance(w, w.Time.AddDays(2));
            check(dry.Count == 0 && w.Over == "" && w.Flights.All(f => double.IsFinite(f.X) && double.IsFinite(f.Z)) && w.Events.Count(e => e.Kind == "air") > 10 && w.Events.Any(e => e.Text.Contains("Freighter") || e.Kind == "logistik"),
                $"{set.Name}: two days in {sw.Elapsed.TotalSeconds:0.0} s, {w.Events.Count(e => e.Kind == "air")} air events, {w.Events.Count(e => e.Kind == "front")} front reports{(w.Over == "" ? "" : " - " + w.Over)}{(dry.Count == 0 ? "" : ", sea route over land: " + string.Join(", ", dry))}");
            check(nv0 == 2 && w.Convoys.Where(c => c.Navy).All(c => th.Water(c.X, c.Z)),
                $"{set.Name}: {nv0} fleet units, after 2 days: {string.Join(", ", w.Convoys.Where(c => c.Navy).Select(c => $"{c.Name} {c.Trucks} ships/{c.Missiles} FK"))}, {w.Events.Count(e => e.Kind == "sea")} sea events");
            if (set != Gulf.Landing) continue;
            var m = Scenario.Create(th, 5, set.Id); Sim.Advance(m, m.Time.AddHours(3));
            var pf = m.Flights.Where(f => f.Side == Side.Blue && f.Status == "planned" && Air.SqnOf(m, f).Player && f.Route.Any(r => r.Kind == "target")).MinBy(f => f.Takeoff)
                ?? (Air.Offers(m).FirstOrDefault(o => o.Task is not ("CAS" or "CAP" or "Antiship")) is { } of ? Air.TakeOffer(m, of.Task, of.Kind, of.Id, of.Sqn) : null);   // the AI happened not to plan one: take it from the task list
            if (pf == null) { check(false, "Gulf: a playable strike flight"); continue; }
            pf.Player = true; pf.Start = "cold";
            var dir = Path.Combine(Path.GetTempPath(), "DcsFront-TestGolf");
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(dir);
            Miz.Fly(m, dir);
            using var z = ZipFile.OpenRead(Directory.GetFiles(dir, "*.miz")[0]);
            using var r = new StreamReader(z.GetEntry("mission")!.Open()); var ms = r.ReadToEnd();
            var sp = Miz.Splash;
            check(ms.Contains("\"PersianGulf\"") && ms.Contains("\"Iran\"") && ms.Contains("\"United Arab Emirates\"") && !ms.Contains("\"Russia\"")
                  && ms.Contains("ResKey_3") == (sp != null) && (sp == null || z.GetEntry("l10n/DEFAULT/" + Path.GetFileName(sp)) != null),
                $"Gulf: mission built ({pf.Callsign} {pf.Type} {pf.Task}, theater PersianGulf, Iran vs UAE/USA, {z.Entries.Count} files, splash damage {(sp == null ? "missing" : Path.GetFileName(sp))})");
        }
        Theater.Get("Caucasus");
    }

    /// Further maps without their own start layout: projection and places computed from the installation - checked against the curated values for Caucasus and Gulf.
    /// Generated start layout on both maps: build it up, compute two days, build one mission.
    static void AutoTest(Action<bool, string> check)
    {
        static Dictionary<int, (double X, double Z, string Name)> Bs(MapDef m) => m.Bases.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split(';'))
            .ToDictionary(f => int.Parse(f[0]), f => (double.Parse(f[2]), double.Parse(f[3]), f[1]));
        foreach (var map in new[] { "Caucasus", "PersianGulf" }.Where(Theater.Installed))
        {
            var hand = Theater.Maps[map];
            var auto = Auto.MakeDef(map, Path.Combine(Theater.FindDcs(), @"Mods\terrains", map));
            if (auto == null) { check(false, $"{map}: map data from the installation not readable"); continue; }
            var (hb, ab) = (Bs(hand), Bs(auto));
            Geo.Use(hand);
            var off = ab.Where(kv => hb.ContainsKey(kv.Key)).Select(kv => Geo.Dist(kv.Value.X, kv.Value.Z, hb[kv.Key].X, hb[kv.Key].Z)).ToList();
            check(auto.Lon0 == hand.Lon0 && Math.Abs(auto.FE - hand.FE) < 30 && Math.Abs(auto.FN - hand.FN) < 30 && off.Count >= hb.Count * 0.7 && off.Count(d => d < 4000) >= off.Count * 0.9,
                $"{map} from the installation: meridian {auto.Lon0}, offset {auto.FE - hand.FE:0}/{auto.FN - hand.FN:0} m, {ab.Count} places ({off.Count} known, {off.Count(d => d < 4000)} under 4 km, max {off.DefaultIfEmpty().Max() / 1000:0.0} km), e.g. {string.Join(", ", ab.Values.Take(3).Select(b => b.Name))}");
        }
        foreach (var map in new[] { "Caucasus", "PersianGulf" }.Where(Theater.Installed).Concat(Auto.Maps()))
        {
            var th = Theater.Get(map);
            var set = Auto.For(th);
            var w = Scenario.Create(th, 3, set.Id);
            int sides = w.Objs.Where(o => o.Kind == OK.Airbase).Select(o => o.Side).Distinct().Count();
            check(sides == 2 && w.Sqns.Select(q => q.Side).Distinct().Count() == 2 && w.Units.All(u => w.Nodes[u.Node].Owner == u.Side) && w.Axes.All(a => Sim.Front(w, a) != null) && w.Objs.Count(o => o.Kind == OK.Sam) >= 6,
                $"{set.Name}: {w.Nodes.Count} places, {w.Axes.Count} axes ({string.Join(", ", w.Axes.Select(a => a.Name))}), {w.Units.Count} units, {w.Objs.Count} targets, {w.Sqns.Count} squadrons at {w.Sqns.Select(q => q.Base).Distinct().Count()} places, ports {w.Objs.Count(o => o.Kind == OK.Port)}, sea routes {set.Sea.Length}");
            var sw = Stopwatch.StartNew();
            Sim.Advance(w, w.Time.AddDays(2));
            check(w.Over == "" && w.Flights.All(f => double.IsFinite(f.X) && double.IsFinite(f.Z)) && w.Events.Count(e => e.Kind == "air") > 10,
                $"{set.Name}: two days in {sw.Elapsed.TotalSeconds:0.0} s, {w.Events.Count(e => e.Kind == "air")} air events, {w.Events.Count(e => e.Kind == "front")} front reports{(w.Over == "" ? "" : " - " + w.Over)}");
            var pf = w.Flights.Where(f => f.Side == Side.Blue && f.Status == "planned" && Air.SqnOf(w, f).Player && f.Task is not ("Antiship" or "CAS") && Air.Attack.Contains(f.Task) && f.Route.Any(r => r.Kind == "target")).MinBy(f => f.Takeoff)
                ?? (Air.Offers(w).FirstOrDefault(o => o.Task is not ("CAS" or "CAP" or "Antiship")) is { } of ? Air.TakeOffer(w, of.Task, of.Kind, of.Id, of.Sqn) : null);
            if (pf == null) { check(false, $"{set.Name}: no playable strike flight"); continue; }
            pf.Player = true; pf.Start = "cold";
            var dir = Path.Combine(Path.GetTempPath(), "DcsFront-TestAuto");
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(dir);
            Miz.Fly(w, dir);
            using var z = ZipFile.OpenRead(Directory.GetFiles(dir, "*.miz")[0]);
            using var r = new StreamReader(z.GetEntry("mission")!.Open()); var ms = r.ReadToEnd();
            check(ms.Contains($"\"{map}\"") && ms.Contains("\"Russia\"") && ms.Contains("\"USA\""), $"{set.Name}: mission built ({pf.Callsign} {pf.Type} {pf.Task} from {w.Objs.First(o => o.Id == Air.SqnOf(w, pf).Base).Name})");
        }
        Theater.Get("Caucasus");
    }

    /// Supply at work: blockade, pocket without fuel, feed from the map edge, snow on the passes.
    static void SupplyTest(Theater th, Action<bool, string> check)
    {
        // Western blockade: Red at Gali has shot itself out (20 %). Without a blockade the supply line refills within 24 h;
        // with the Gumista and Kodori bridges destroyed and the Ochamchira/Sukhumi depots nearly empty only the slow mountain detour gets through. Front frozen.
        double Run(bool cut)
        {
            var w = Scenario.Create(th, 8);
            foreach (var a in w.Axes) a.Pause = w.Time.AddDays(9);
            w.CmdRed.NextOp = w.CmdBlue.NextOp = w.Time.AddDays(9);
            var br = w.Objs.Where(o => o.Name.StartsWith("Gumista") || o.Name.StartsWith("Kodori")).ToList();
            if (cut) foreach (var o in w.Objs.Where(o => o.Side == Side.Red && o.Kind == OK.Depot && (o.Name.Contains("Ochamchira") || o.Name.Contains("Sukhumi")))) { o.Stock = 10; o.Fuel = 10; }
            int gali = Scenario.Town(w, "Gali").Id;
            var f = w.Units.Where(u => u.Side == Side.Red && u.Node == gali).ToList();
            foreach (var u in f) u.Supply = 0.2;
            for (int h = 0; h < 24; h++) { if (cut) foreach (var b in br) b.Health = 0; Sim.Advance(w, w.Time.AddHours(1)); }
            return f.Average(u => u.Supply);
        }
        double cm = Run(true), nm = Run(false);
        check(cm < nm - 0.3 && nm > 0.8, $"Western blockade: Red at Gali after 24 h ammunition {cm:P0} (bridges destroyed, only the mountain detour), without blockade {nm:P0}");

        var k = Scenario.Create(th, 9);
        var u0 = k.Units.First(u => u.Side == Side.Red && u.Role == "reserve");
        var dest = k.Nodes.Where(n => n.Owner == Side.Red && Geo.Dist(n.X, n.Z, u0.X, u0.Z) > 30000).MinBy(n => Geo.Dist(n.X, n.Z, u0.X, u0.Z))!;
        u0.Fuel = 0; var (x0, z0) = (u0.X, u0.Z);
        Sim.Order(k, u0, dest.Id, "redeploy", "Test");
        for (int h = 0; h < 24; h++) { foreach (var o in k.Objs.Where(o => o.Side == Side.Red && o.Kind == OK.Depot)) o.Health = 0.1; Sim.Advance(k, k.Time.AddHours(1)); }
        var red = k.Units.Where(u => u.Side == Side.Red).ToList();
        check(red.All(u => u.Line == 0) && red.Average(u => u.Supply) < 0.95 && Geo.Dist(u0.X, u0.Z, x0, z0) < 3000 && u0.Fuel == 0 && u0.Why.Contains("fuel 0 %"),
            $"Without a depot: Red cut off (ammunition avg {red.Average(u => u.Supply):P0}), a unit without fuel stays put: {u0.Why}");

        var g = Scenario.Create(th, 10);
        Scenario.Town(g, "Golovinka").Owner = Side.Blue;
        Sim.Advance(g, g.Time.Date.AddHours(17).AddMinutes(10));             // trains depart at 17:00
        bool mv = g.Convoys.Any(c => c.Origin == Scenario.Town(g, "Mineral'nye Vody").Id), ru = g.Convoys.Any(c => c.Rail && c.Origin == Scenario.Town(g, "Rustavi").Id && c.From < 0),
             gv = g.Events.Any(e => e.Text.Contains("Supply feed via Golovinka cut"));
        check(mv && ru && gv, $"feed from the map edge (train, truck when the rail is destroyed), cut when the town falls (Mineralnye Vody {mv} {string.Join("", g.Convoys.Where(c => c.Origin == Scenario.Town(g, "Mineral'nye Vody").Id).Select(c => c.Rail ? "train" : "truck"))}, Rustavi {ru}, Golovinka {gv})");

        g.Wx.SnowUntil = g.Time.AddHours(5); g.Wx.Snow = true;
        bool closed = Sim.Path(g, Scenario.Town(g, "Kazbegi").Id, Scenario.Town(g, "Pasanauri").Id, Side.Blue, true) is not { } sp || !sp.Contains(Scenario.Town(g, "Pasanauri").Id) || sp.Count > 1;
        g.Wx.Snow = false;
        check(closed && Sim.Path(g, Scenario.Town(g, "Kazbegi").Id, Scenario.Town(g, "Pasanauri").Id, Side.Blue, true) is [_], "snow closes the cross pass, open again afterwards");

        var ow = Scenario.Create(th, 11); Sim.Advance(ow, ow.Time.AddHours(3));
        var offers = Air.Offers(ow);
        var of = offers.FirstOrDefault(o => o.Kind != "station");
        var tf = of == null ? null : Air.TakeOffer(ow, of.Task, of.Kind, of.Id, of.Sqn);
        var cs = Air.Offers(ow).FirstOrDefault(o => o.Kind == "station");
        var cf = cs == null ? null : Air.TakeOffer(ow, "CAP", "station", cs.Id, cs.Sqn);
        check(offers.Select(o => o.Type).Distinct().Count() >= 3 && tf?.Sqn == of!.Sqn && tf.Task == of.Task && tf.Status == "planned" && cf?.Task == "CAP" && cf.Takeoff > ow.Time
              && Air.Offers(ow).Where(o => o.Kind == of.Kind && o.Id == of.Id).All(o => o.Why.Contains("second strike")),
            $"task list: {offers.Count} tasks ({string.Join(", ", offers.Select(o => o.Type).Distinct())}), {of?.Task} {of?.Name} created as {tf?.Callsign}, CAP {cf?.Callsign}");
    }

    /// Mission generator + return channel without DCS: build the .miz and check it, then feed in the DCS reports.
    static void MizTest(World m, Flight pf, Action<bool, string> check)
    {
        pf.Player = true; pf.Start = "cold";
        var dir = Path.Combine(Path.GetTempPath(), "DcsFront-Test");
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "alt.miz"), "alt");
        var gone = m.Objs.Last(o => o.Kind == OK.Bridge);
        gone.Health = 0;
        var r1 = pf.Route[1]; var fz = m.Objs.First(o => o.Name == "Plant Zestafoni"); var tf = m.Objs.First(o => o.Name == "Army Depot Tbilisi");
        m.Convoys.Add(new Convoy { Id = m.NewId(), Side = Side.Blue, From = -1, To = m.Objs.First(o => o.Name == "Port Poti").Id, Tons = 600, Trucks = 8, X = r1.X, Z = r1.Z, Ship = true, InDcs = true });
        m.Convoys.Add(new Convoy { Id = m.NewId(), Side = Side.Blue, From = fz.Id, To = tf.Id, Path = Sim.Path(m, fz.Node, tf.Node, Side.Blue, true, rail: true)!, Tons = 300, Trucks = 12, X = r1.X, Z = r1.Z, Rail = true, InDcs = true });
        m.Wrecks.Add(new Wreck { Type = "T-72B", X = r1.X, Z = r1.Z, T = m.Time, Side = Side.Red });
        Sim.Report(m);
        var one = m.Th.Stations(pf.Type).First(s => s.Value.Count > 1);          // own stores + equipment as in the plan
        pf.Pyl = Miz.Pylons(m, pf).ToDictionary(p => p.Num, p => p.Clsid); pf.Pyl[one.Key] = one.Value[^1];
        pf.Load = Theater.LoadName(pf.Pyl.Values);
        m.Kits[pf.Type] = new Kit { Chaff = 33, Flare = 27, Gun = 50, Comm = { ["1-7"] = new Ch { F = 255.5, N = "TEST" } }, Cmds = { ["MAN_1"] = [2, 3, 0.5, 1] } };
        var snap = m.ToJson();                                                   // for the multiplayer run below
        var sw = Stopwatch.StartNew();
        Miz.Fly(m, dir);
        var miz = Directory.GetFiles(dir, "*.miz");
        check(miz.Length == 1 && Path.GetFileName(miz[0]) != "alt.miz", $"mission written in {sw.ElapsedMilliseconds} ms, old one deleted: {Path.GetFileName(miz.FirstOrDefault())}");
        var x = Path.Combine(dir, "x");
        ZipFile.ExtractToDirectory(miz[0], x);
        var mission = File.ReadAllText(Path.Combine(x, "mission"));
        int groups = Regex.Matches(mission, @"\[""groupId""\]").Count;
        check(Lua.Parse(mission).ContainsKey("mission") && mission.Contains("\"Player\"") && groups > 5, $"mission readable: player flight + {groups - 1} further groups, {mission.Length / 1024} KB");
        var mm = (Dictionary<string, object?>)Lua.Parse(mission)["mission"]!;
        int neutralIds = Lua.Arr<object>(Lua.Get(Lua.Get(mm, "coalitions"), "neutrals")!).Count();
        check(Lua.Num(mm, "version") == 23 && Lua.Get(Lua.Get(mm, "coalition"), "neutrals") is Dictionary<string, object?>
              && Lua.Get(Lua.Get(mm, "groundControl"), "isPilotControlVehicles") is false && Lua.Get(Lua.Get(mm, "trig"), "custom") is Dictionary<string, object?>
              && mm.ContainsKey("pictureFileNameServer") && mm.ContainsKey("descriptionNeutralsTask") && !mm.ContainsKey("usedModules")
              && neutralIds == 92 - m.S.BlueIds.Length - m.S.RedIds.Length,
            $"MP structure as in the mission editor: version 23, groundControl, coalitions.neutrals ({neutralIds} = 92 - {m.S.BlueIds.Length} blue - {m.S.RedIds.Length} red), trig.custom, pictureFileNameServer, without usedModules");
        var gl = new List<object?>();
        void Walk(object? o) { if (o is not Dictionary<string, object?> d) return; if (d.ContainsKey("groupId")) gl.Add(d); else foreach (var v in d.Values) Walk(v); }
        Walk(Lua.Parse(mission)["mission"]);
        int loose = gl.Count(g => Lua.Get(Lua.Get(Lua.Get(g, "route"), "points"), "1") is { } p && Lua.Get(p, "ETA_locked") is not true);
        check(gl.Count > 5 && loose == 0, $"mission editor: first waypoint with a fixed time ({gl.Count} groups, {loose} without)");
        var data = Lua.Parse(File.ReadAllText(Path.Combine(x, "l10n", "DEFAULT", "DcsFrontData.lua")));
        check(Lua.Arr<Dictionary<string, object?>>(Lua.Get(data.GetValueOrDefault("DCSFRONT"), "bridges")).Any(b => Math.Abs(Lua.Num(b, "x") - gone.X) < 1), $"destroyed bridge {gone.Name} gets blown up in DCS");
        var spawn = Lua.Arr<Dictionary<string, object?>>(Lua.Get(data.GetValueOrDefault("DCSFRONT"), "spawn"));
        string Key(Dictionary<string, object?> e) => e["k"] as string ?? "";
        var ship = m.Convoys.First(c => c.Ship && c.InDcs); var rail = m.Convoys.First(c => c.Rail && c.InDcs);
        check(spawn.Any(e => Key(e) == $"C{ship.Id}" && Lua.Num(e, "cat") == 3) && spawn.Any(e => Key(e) == $"C{rail.Id}") && Lua.Arr<Dictionary<string, object?>>(Lua.Get(data.GetValueOrDefault("DCSFRONT"), "trains")).Any(),
            "schedule: freighter as a ship group, freight train for the rail script");
        var mates = m.Flights.Where(o => o.Pkg == pf.Pkg && o != pf && !o.Done).ToList();
        double late = spawn.Where(e => Key(e).StartsWith('F')).Select(e => Lua.Num(Lua.Get(Lua.Get(Lua.Get(e, "g"), "route"), "points") is var p ? Lua.Get(p, "1") : null, "ETA")).DefaultIfEmpty().Max();
        check(mates.All(o => spawn.Any(e => Key(e) == $"F{o.Id}")) && late > (pf.Land - m.MissionStart).TotalSeconds && !gl.Any(g => Lua.Get(g, "name") is string n && Regex.IsMatch(n, @"^[FUOC]\d+ ") && n != $"F{pf.Id} {pf.Callsign}") && spawn.Any(e => Key(e).StartsWith('U')),
            $"schedule: {spawn.Count(e => Key(e).StartsWith('F'))} flights (the last one appears after {late / 3600:0.0} h, past one's own landing, package complete), {spawn.Count(e => Key(e).StartsWith('U'))} units, {spawn.Count(e => Key(e).StartsWith('O'))} sites, {spawn.Count(e => Key(e).StartsWith('C'))} transports - only in the bubble");
        var sams = spawn.Where(e => Key(e).StartsWith('O') && m.Objs.First(o => $"O{o.Id}" == Key(e)).Kind == OK.Sam).ToList();
        check(sams.Count > 0 && sams.All(e => Lua.Num(e, "iads") > 0) && sams.Any(e => Lua.Arr<object>(Lua.Get(e, "net")).Any()),
            $"IADS: {sams.Count} SAM sites with range, network e.g. {string.Join(",", sams.Select(e => Lua.Arr<object>(Lua.Get(e, "net"))).FirstOrDefault(l => l.Any()) ?? [])}");
        var t5 = new Flight { Takeoff = DateTime.Today.AddMinutes(5), Status = "planned" };
        check(Miz.Fit(t5, "cold", DateTime.Today) == "runway" && Miz.Fit(t5, "hot", DateTime.Today.AddMinutes(-6)) == "hot", "start type: takeoff in 5 min -> runway instead of cold, with 11 min it stays hot");
        var line = Sim.Line(m);
        check(line.Count(p => p.Side == Side.Red) > 5 && line.Count(p => p.Side == Side.Blue) > 5 && spawn.Any(e => Key(e).StartsWith('L')),
            $"security line: {line.Count} strongpoints at the front, {spawn.Count(e => Key(e).StartsWith('L'))} of them in the mission");
        bool tsheet = pf.TargetKind is "obj" or "unit" or "convoy";
        check(new[] { "0-Situation", "1-Mission", "2-Map", "3-Data", "4-Lineup" }.Concat(tsheet ? ["5-Target"] : []).All(p => File.Exists(Path.Combine(x, "KNEEBOARD", "IMAGES", $"Campaign-{p}.png"))),
            $"kneeboard: situation report, mission, threat map, data card, lineup{(tsheet ? ", target sheet" : "")} ({pf.Task} {pf.TargetKind})");
        check(Geo.MgrsLL(48.8583, 2.2945).StartsWith("31U DQ 482") && Geo.MgrsLL(48.8583, 2.2945).Contains(" 119"), $"MGRS: Eiffel Tower {Geo.MgrsLL(48.8583, 2.2945)} (should be 31U DQ 48251 11932)");
        check(gl.Any(g => Lua.Get(g, "name") as string == "W1" && Lua.Get(g, "dead") is true), "wreck on the route lies as a destroyed vehicle in the mission");
        var me = Lua.Get(Lua.Get(gl.First(g => Lua.Get(g, "name") as string == $"F{pf.Id} {pf.Callsign}"), "units"), "1");
        var pay = Lua.Get(me, "payload");
        check(Lua.Num(pay, "chaff") == 33 && Lua.Num(pay, "flare") == 27 && Lua.Num(pay, "gun") == 50 && Lua.Tabs(Lua.Get(pay, "pylons")).Any(y => Lua.Str(y, "CLSID") == one.Value[^1])
              && (pf.Type is "Su-25T" || Lua.Num(Lua.Get(Lua.Get(Lua.Get(me, "Radio"), "1"), "channels"), "7") == 255.5),
            $"planning in the mission: station {one.Key} = {Theater.Wpn(one.Value[^1]).Name}, chaff/flares/gun, own radio channel 7");
        // Hardstand: kerosene = campaign stock + what the departing element takes along; weapons only limited by the hook's weapon list, otherwise unlimited
        var pg = gl.First(g => Lua.Get(g, "name") as string == $"F{pf.Id} {pf.Callsign}");
        int hid = (int)Lua.Num(Lua.Get(Lua.Get(Lua.Get(pg, "route"), "points"), "1"), "airdromeId");
        var hw = Lua.Get(Lua.Get(Lua.Parse(File.ReadAllText(Path.Combine(x, "warehouses")))["warehouses"], "airports"), hid.ToString());
        var ho = m.Base(hid)!;
        double want = Math.Round(ho.Fuel + Lua.Tabs(Lua.Get(pg, "units")).Sum(u => Lua.Num(Lua.Get(u, "payload"), "fuel")) / 1000, 1);
        var fake = m.Th.Payloads.Values.SelectMany(l => l).SelectMany(p => p.Pylons).Select(p => p.Clsid).Distinct().Select((c, i) => (c, i)).ToDictionary(t => t.c, t => ($"4,4,7,{t.i}", 1));
        var pyl = Miz.Pylons(m, pf).GroupBy(p => p.Clsid).ToDictionary(g => g.Key, g => g.Count() * pf.Alive);
        var dem = new Dictionary<int, (Dictionary<string, int> Pyl, double Fuel)> { [hid] = (pyl, 12000) };
        Dictionary<string, object?> Ap(Dictionary<string, (string Ws, int N)>? map) => (Dictionary<string, object?>)((Dictionary<int, object?>)Miz.Warehouses(m, dem, map)["airports"]!)[hid]!;
        var lim = Ap(fake);
        int Amt(string c) => ((List<object?>)lim["weapons"]!).Cast<Dictionary<string, object?>>().Where(e => string.Join(",", (List<object?>)e["wsType"]!) == fake[c].Item1).Sum(e => (int)e["initialAmount"]!);
        var cc = pyl.Keys.FirstOrDefault(c => Air.Need(Theater.Wpn(c).Name).Count > 0);
        var cls = cc == null ? null : Air.Need(Theater.Wpn(cc).Name).Keys.First();
        var miss = new Dictionary<string, (string Ws, int N)>(fake); miss.Remove(pyl.Keys.First());
        check(Lua.Num(Lua.Get(hw, "jet_fuel"), "InitFuel") == want && Lua.Get(hw, "unlimitedFuel") is false && lim["unlimitedMunitions"] is false && cc != null
              && Amt(cc) == Math.Max(0, Air.Stores(m, ho).GetValueOrDefault(cls!)) + pyl[cc] && Ap(miss)["unlimitedMunitions"] is true && Ap(null)["unlimitedMunitions"] is true
              && (double)((Dictionary<string, object?>)lim["jet_fuel"]!)["InitFuel"]! == Math.Round(ho.Fuel + 12, 1),
            $"hardstand {ho.Name}: kerosene {want} t (stock + element), {Theater.Wpn(cc ?? "").Name} {(cc == null ? 0 : Amt(cc))} = {cls} stock + {(cc == null ? 0 : pyl[cc])} aboard; unknown station / without weapon list -> unlimited");
        if (pf.Type == "FA-18C_hornet")
        {
            var dtc = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(x, "DTC", "Campaign.dtc")))!;
            int mez = dtc["data"]!["SA"]!["MEZ_THRTS"]!.AsArray().Count, flot = dtc["data"]!["SA"]!["FAOR_FLOT"]!["FLOT"]!.AsArray().Count;
            int stpt = dtc["data"]!["WYPT"]!["NAV_PTS"]!.AsArray().Count, tacan = dtc["data"]!["TCN"]!.AsArray().Count;
            check(mission.Contains("[\"DTC\"]") && (double)dtc["data"]!["COMM"]!["COMM1"]!["Channel_1"]!["frequency"]! == pf.Freq && flot > 0
                  && (string?)dtc["data"]!["COMM"]!["COMM1"]!["Channel_7"]!["name"] == "TEST" && (double)dtc["data"]!["ALR67"]!["CMDS"]!["CMDSProgramSettings"]!["MAN_1"]!["Chaff"]!["Quantity"]! == 2
                  && stpt > 0 && tacan > 0 && (int)dtc["data"]!["WYPT"]!["NAV_SETTINGS"]!["Home_Waypoint"]!["FPAS_HOME_WP"]! > 0
                  && File.ReadAllText(Path.Combine(x, "theatre")) == m.Th.Map.Id && File.Exists(Path.Combine(x, "options")),
                $"F/A-18C cartridge in the mission: radio with names, ALE-47 programmes, {stpt} steering points, {tacan} TACANs, {mez} threat rings, {flot} FLOT lines; theatre/options for MP");
        }
        var luae = Path.Combine(m.Th.Dcs, "bin", "luae.exe");
        if (File.Exists(luae))
        {
            File.WriteAllText(Path.Combine(dir, "check.lua"), "for i = 1, #arg do assert(loadfile(arg[i])) end print('LUA OK')");
            var psi = new ProcessStartInfo(luae) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            psi.ArgumentList.Add(Path.Combine(dir, "check.lua"));
            foreach (var f in new[] { "mission", "warehouses", "l10n/DEFAULT/dictionary", "l10n/DEFAULT/mapResource", "l10n/DEFAULT/DcsFrontData.lua", "l10n/DEFAULT/DcsFront.lua" })
                psi.ArgumentList.Add(Path.Combine(x, f));
            using var p = Process.Start(psi)!;
            var o = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
            p.WaitForExit();
            check(o.Contains("LUA OK"), "DCS Lua (luae.exe) reads all mission files" + (o.Contains("LUA OK") ? "" : ": " + o.Trim()));
        }

        int t0 = (int)(m.MissionStart - m.MissionStart.Date).TotalSeconds;
        string Ln(int dt, string kind, string rest = "") => $"2026-10-12 06:00:00.000 INFO    SCRIPTING (Main): DCSFRONT|{m.Mission}|{kind}|{t0 + dt}{(rest == "" ? "" : "|" + rest)}";
        var site = spawn.Select(e => Key(e)).Where(k => k.StartsWith('O')).Select(k => m.Objs.First(o => o.Id == int.Parse(k[1..]))).FirstOrDefault(o => o.Kind == OK.Sam);
        var unit = spawn.Select(e => Key(e)).Where(k => k.StartsWith('U')).Select(k => m.Units.First(u => u.Id == int.Parse(k[1..]))).FirstOrDefault();
        var bridge = m.Objs.First(o => o.Kind == OK.Bridge);
        double hs = site?.Health ?? 0, hu = unit?.Str ?? 0, hb = bridge.Health;
        var lines = new List<string> { Ln(0, "START"), "DCSFRONT|anderes|END|1", Ln(1400, "BIRTH", $"F{pf.Id}-1|Testpilot"), Ln(1500, "TAKEOFF", $"F{pf.Id}-1"), Ln(2000, "POS", $"F{pf.Id} {pf.Callsign}|{pf.Route[2].X:0}|{pf.Route[2].Z:0}|6000") };
        if (site != null) lines.Add(Ln(2100, "SPAWN", $"O{site.Id} {site.Name}|6"));
        if (unit != null) lines.Add(Ln(2100, "SPAWN", $"U{unit.Id} {unit.Name}|4"));
        Bridge.Feed(m, lines);
        bool spawned = (site?.InDcs ?? true) && (unit?.InDcs ?? true);
        lines.Clear();
        if (site != null) lines.Add(Ln(2400, "DEAD", $"O{site.Id}-1-r|{site.X:0}|{site.Z:0}"));
        if (unit != null) lines.AddRange([Ln(2490, "KILL", $"F{pf.Id}-1|U{unit.Id}-1|Mk_82"), Ln(2500, "DEAD", $"U{unit.Id}-1|{unit.X:0}|{unit.Z:0}"), Ln(2600, "OUT", $"U{unit.Id} {unit.Name}|3|{unit.X:0}|{unit.Z:0}")]);
        var foe = m.Flights.First(f => f.Side != pf.Side);
        lines.AddRange([Ln(2550, "KILL", $"F{pf.Id}-1|F{foe.Id}-1|AIM_120C"), Ln(2560, "KILL", $"F{pf.Id}-1|F{foe.Id}-2|AIM_9X")]);
        lines.Add(Ln(2600, "IMPACT", $"Mk_84|{bridge.X:0}|{bridge.Z:0}|429.0"));
        Bridge.Feed(m, lines);
        check(spawned && (unit == null || !unit.InDcs) && (site?.InDcs ?? true), "bubble: SPAWN hands over to DCS, OUT back to the campaign");
        // Live commands: the first tick lays down a command for the hook (ping + new), receipt CMD = hook present
        Miz.CmdDir = Path.Combine(dir, "cmd");
        var gone2 = m.Convoys.First(c => c.Ship && c.InDcs);
        m.Convoys.Remove(gone2);                                                 // freighter arrived -> remove from DCS
        Bridge.Feed(m, [Ln(2700, "T")]);
        var cmd = Directory.Exists(Miz.CmdDir) ? Directory.GetFiles(Miz.CmdDir, "*.lua") : [];
        var ctext = cmd.Length == 1 ? File.ReadAllText(cmd[0]) : "";
        Bridge.Feed(m, [Ln(2701, "CMD", "1|0|1")]);
        check(ctext.Contains($"DCSFRONT.token == \"{m.Mission}\"") && ctext.Contains($"\"C{gone2.Id}\"") && m.DcsNotes.Contains("hook"),
            $"live command for the hook: {cmd.Length} file, removes the arrived freighter, receipt recognised");
        // F10 -> campaign: situation, JTAC at the front, pop-up target (divert); after landing the next sortie with the same airframe
        string Last() { var l = Directory.GetFiles(Miz.CmdDir, "*.lua").Order().ToList(); return l.Count == 0 ? "" : File.ReadAllText(l[^1]); }
        var fr0 = Sim.Front(m, m.Axes[0])!.Value; (pf.X, pf.Z) = (m.Nodes[fr0.B].X, m.Nodes[fr0.B].Z);   // over one's own front
        Bridge.Feed(m, [Ln(2710, "MENU", $"F{pf.Id}-1|situation")]); var c1 = Last();
        Bridge.Feed(m, [Ln(2720, "MENU", $"F{pf.Id}-1|jtac")]); var c2 = Last();
        Bridge.Feed(m, [Ln(2730, "MENU", $"F{pf.Id}-1|tasks")]); var c3 = Last();
        var dk = Regex.Match(c3, "\\[\"k\"\\] = \"(D:[^\"]+)\"").Groups[1].Value;
        Bridge.Feed(m, [Ln(2740, "MENU", $"F{pf.Id}-1|pick|{dk}")]); var c4 = Last();
        check(c1.Contains("[\"say\"]") && c2.Contains("[\"smoke\"]") && c2.Contains("{POS}") && dk != "" && pf.Task == dk.Split(':')[1] && c4.Contains("[\"mark\"]"),
            $"F10 campaign: situation, JTAC with smoke and coordinates, pop-up target {dk} taken over ({pf.Task} {Air.TargetName(m, pf.TargetKind, pf.Target)})");
        // A helicopter lands in the terrain beside a shot-down pilot: picked up, does not count as a landing; the situation names him with smoke
        var ty0 = pf.Type; pf.Type = "UH-1H";
        var dq = Air.SqnOf(m, pf); var dn = new Downed { Id = m.NewId(), Side = pf.Side, Sqn = dq.Id, Pilot = 0, X = pf.X + 3000, Z = pf.Z, T = m.Time };
        dq.Pilots[0].Status = "missing"; m.Downed.Add(dn);
        Bridge.Feed(m, [Ln(2750, "MENU", $"F{pf.Id}-1|situation")]); var c5 = Last();
        Bridge.Feed(m, [Ln(2760, "LAND", $"F{pf.Id}-1||{dn.X + 200:0}|{dn.Z:0}")]);
        check(c5.Contains("Pilot down") && c5.Contains("[\"smoke\"]") && !m.Downed.Contains(dn) && dq.Pilots[0].Status == "active" && !m.DcsNotes.Contains($"land:F{pf.Id}-1"),
            $"CSAR in the cockpit: situation names {dq.Pilots[0].Name} with smoke, landing 200 m beside him picks him up (does not count as a landing at the airfield)");
        pf.Type = ty0;
        lines.Clear();
        for (int n = 1; n <= pf.Alive; n++) lines.Add(Ln(4800, "LAND", $"F{pf.Id}-{n}|Kutaisi"));
        Bridge.Feed(m, lines);
        var hb0 = m.Objs.First(o => o.Id == Air.SqnOf(m, pf).Base); (pf.X, pf.Z) = (hb0.X, hb0.Z);
        Bridge.Feed(m, [Ln(4810, "MENU", $"F{pf.Id}-1|next")]);
        var nk = Regex.Match(Last(), "\\[\"k\"\\] = \"(N:[^\"]+)\"").Groups[1].Value;
        int nfl = m.Flights.Count;
        Bridge.Feed(m, [Ln(4820, "MENU", $"F{pf.Id}-1|pick|{nk}")]);
        var nf = m.Flights.Skip(nfl).FirstOrDefault(f => f.Player);
        Bridge.Feed(m, [Ln(4900, "TAKEOFF", $"F{pf.Id}-1"), Ln(6900, "POS", $"F{pf.Id} {pf.Callsign}|{hb0.X + 5000:0}|{hb0.Z:0}|3000"), Ln(7000, "LAND", $"F{pf.Id}-1|Kutaisi"), Ln(7100, "END")]);
        check(nk != "" && nf != null && nf.Callsign == pf.Callsign && nf.N == 1 && nf.Status == "landed" && Math.Abs(nf.X - hb0.X - 5000) < 1 && pf.Status == "landed",
            $"next sortie after landing: {nk} -> {nf?.Callsign} ({nf?.Task}, 1 aircraft) takes off again and lands ({nf?.Status})");
        check(m.Mission == "" && !m.Flights.Any(f => f.InDcs) && !m.Units.Any(u => u.InDcs) && !m.Objs.Any(o => o.InDcs), "mission end: everything back in the campaign");
        check(m.Time >= m.MissionStart.AddMinutes(80), $"war clock followed DCS up to {m.Time:HH:mm}");
        check(pf.Status == "landed", $"player flight landed ({pf.Status})");
        check(site == null || site.Health < hs, $"SAM radar destruction taken over ({(site == null ? "no SAM in the mission" : $"{hs:P0} -> {site.Health:P0}")})");
        check(unit == null || unit.Str < hu || !m.Units.Contains(unit), "vehicle loss taken over");
        check(bridge.Health < hb, $"bomb hit on {bridge.Name}: {hb:P0} -> {bridge.Health:P0}");
        check(m.Debrief.Any(d => d.Contains("Testpilot boards")), "player name in the debriefing");
        var tp = m.Logbook.FirstOrDefault(c => c.Name == "Testpilot");
        check(m.Me == "Testpilot" && tp is { Sorties: 2, Air: 2, Status: "active" } && tp.Book[1].Ground == (unit != null ? 1 : 0) && tp.Book[1].Result == "landed at Kutaisi" && Math.Abs(tp.Book[1].Hours - 0.9) < 0.05
              && tp.Medals.Any(x => x.StartsWith("Distinguished Flying Cross")) && tp.Cur == null,
            $"logbook: {tp?.Rank} {tp?.Name}, {tp?.Sorties} sorties {tp?.Hours:0.0} h, {tp?.Air} air/{tp?.Ground} ground, medals: {string.Join(", ", tp?.Medals ?? [])}");

        // Shot down over enemy territory: missing -> CSAR rescues; then killed -> next sortie with a new pilot
        var cw = World.FromJson(snap, m.Th); var cf = cw.Flights.First(f => f.Id == pf.Id); var cq = Air.SqnOf(cw, cf);
        Miz.Fly(cw, dir);
        int ct0 = (int)(cw.MissionStart - cw.MissionStart.Date).TotalSeconds;
        string Cn(int dt, string kind, string rest) => $"DCSFRONT|{cw.Mission}|{kind}|{ct0 + dt}|{rest}";
        var enemy = cw.Nodes.First(n => n.Owner == cf.Side.Enemy()); var cfoe = cw.Flights.First(f => f.Side != cf.Side);
        int slot = cf.Pilots[0];
        Bridge.Feed(cw, [Cn(0, "START", ""), Cn(100, "BIRTH", $"F{cf.Id}-1|Maverick"), Cn(200, "TAKEOFF", $"F{cf.Id}-1"), Cn(900, "EJECT", $"F{cf.Id}-1"),
            Cn(901, "KILL", $"F{cfoe.Id}-1|F{cf.Id}-1|R-77"), Cn(902, "DEAD", $"F{cf.Id}-1|{enemy.X:0}|{enemy.Z:0}")]);
        var mav = cw.Logbook.First(c => c.Name == "Maverick"); var dm = cw.Downed.FirstOrDefault(d => d.Pilot == ~mav.Id);
        check(mav.Status == "missing" && dm != null && Air.PilotOf(cw, dm) == mav && mav.Medals.Any(x => x.StartsWith("Purple Heart")) && mav.Book[0].Result.Contains("MIA") && cq.Pilots[slot].Status == "active",
            $"shot down over enemy territory: {mav.Name} missing, CSAR case created, Purple Heart, squadron pilot of the airfield stays ({cq.Pilots[slot].Status}) - {mav.Book[0].Result}");
        Air.Saved(cw, dm!, "test rescue");
        bool home = mav.Status == "active";
        if (cf.Alive > 0)
        {
            Bridge.Feed(cw, [Cn(1000, "BIRTH", $"F{cf.Id}-2|Maverick"), Cn(1100, "TAKEOFF", $"F{cf.Id}-2"), Cn(1500, "PILOTDEAD", $"F{cf.Id}-2"), Cn(1501, "DEAD", $"F{cf.Id}-2|{enemy.X:0}|{enemy.Z:0}"),
                Cn(1600, "BIRTH", $"F{cf.Id}-3|Maverick")]);
        }
        check(home && (cf.Alive == 0 && cf.N < 2 || mav.Status == "KIA" && cw.Logbook.Count(c => c.Name == "Maverick") == 2 && cw.Events.Any(e => e.Text.Contains("KIA after"))),
            $"CSAR brings {mav.Name} home, later killed ({mav.Status}) -> new pilot in the logbook ({cw.Logbook.Count(c => c.Name == "Maverick")} entries)");
        foreach (var d in m.Debrief) Console.WriteLine("       " + d);

        // Single player aborts before takeoff: the flight stays planned and can be flown again right away
        var ab = World.FromJson(snap, m.Th);
        var af = ab.Flights.Where(f => f.Side == ab.Player && f.Status == "planned" && Air.SqnOf(ab, f).Player && f.Takeoff > ab.Time.AddMinutes(30)).MinBy(f => f.Takeoff)!;
        foreach (var f in ab.Flights) f.Player = false;
        af.Player = true; af.Start = "cold";
        Miz.Fly(ab, dir);
        int at0 = (int)(ab.MissionStart - ab.MissionStart.Date).TotalSeconds;
        var (wid, w0) = ab.WhStart.First(kv => kv.Value.Keys.Any(k => k.Contains('@')));          // warehouse reconciliation: DCS reports 5 t of kerosene and 3 weapons less than planned
        var wo = ab.Base(wid)!; var wk = w0.Keys.First(k => k.Contains('@')); var wc = wk.Split('@')[0];
        double wf = wo.Fuel; int wa = Air.Stores(ab, wo).GetValueOrDefault(wc);
        Bridge.Feed(ab, [$"DCSFRONT|{ab.Mission}|START|{at0}", $"DCSFRONT|{ab.Mission}|WH|{at0 + 5}|{wid}|{(w0["fuel"] - 5) * 1000:0}|{wk.Split('@')[1]}={w0[wk] - 3}", $"DCSFRONT|{ab.Mission}|END|{at0 + 10}"]);
        check(ab.Mission == "" && af.Status == "planned" && af.Player && !af.InDcs, $"abort before takeoff: {af.Callsign} stays planned ({af.Status})");
        check(Math.Abs(wf - 5 - wo.Fuel) < 0.01 && Air.Stores(ab, wo).GetValueOrDefault(wc) == Math.Max(0, wa - 3) && ab.WhStart.Count == 0,
            $"warehouse reconciliation {wo.Name}: kerosene {wf:0.#} -> {wo.Fuel:0.#} t (-5), {wc} {wa} -> {Air.Stores(ab, wo).GetValueOrDefault(wc)} (-3)");

        // After-action review: player flight takes off, target hit hard, one ground kill -> grade "success" with a timeline
        var db = World.FromJson(snap, m.Th); Flight? sf = null;
        foreach (var id in db.Flights.Where(f => f.Side == db.Player && f.Status == "planned" && Air.SqnOf(db, f).Player && f.TargetKind == "obj" && f.Task != "Recon" && f.Takeoff > db.Time.AddMinutes(3)).OrderBy(f => f.Takeoff).Select(f => f.Id).Take(6).ToList())
        {
            db = World.FromJson(snap, m.Th); sf = db.Flights.First(f => f.Id == id);
            foreach (var f in db.Flights) f.Player = false;
            sf.Player = true; sf.Start = "runway";
            try { Miz.Fly(db, dir); break; } catch (ArgumentException) { sf = null; }   // airfield meanwhile closed (course of the war): next flight
        }
        if (sf == null) check(false, "after-action review: no player flight with a target object");
        else
        {
            int dt0 = (int)(db.MissionStart - db.MissionStart.Date).TotalSeconds;
            Bridge.Feed(db, [$"DCSFRONT|{db.Mission}|START|{dt0}", $"DCSFRONT|{db.Mission}|TAKEOFF|{dt0 + 60}|F{sf.Id}-1", $"DCSFRONT|{db.Mission}|KILL|{dt0 + 600}|F{sf.Id}-1|U{db.Units.First(u => u.Side != sf.Side).Id}-1|GBU-12"]);
            db.Objs.First(o => o.Id == sf.Target).Health = 0.1;
            Bridge.Feed(db, [$"DCSFRONT|{db.Mission}|END|{dt0 + 900}"]);
            var r = db.Sorties.FirstOrDefault(x => x.Flight == sf.Id);
            check(r is { Grade: 0, Ground: 1, Player: true } && r.Log.Any(l => l.Contains("takes off")) && db.News.LastOrDefault()?.Contains(sf.Callsign) == true && db.Sorties.All(x => db.Flights.First(f => f.Id == x.Flight).Pkg == sf.Pkg),
                $"after-action review: {sf.Callsign} {sf.Task} -> {(r == null ? "no grade" : $"{new[] { "success", "partial", "failure" }[r.Grade]}: {r.Why}, {r.Log.Count} reports")}; package: {db.Sorties.Count} flights graded");
        }

        // Multiplayer: seats as client per the crew, AI on the rest, no Player seat
        var mp = World.FromJson(snap, m.Th); var mf = mp.Flights.First(f => f.Id == pf.Id);
        check(mp.Pkgs.Count > 0 && mp.Pkgs.All(p => Air.Stars(mp, p) is >= 1 and <= 4), $"difficulty: {mp.Pkgs.Count} packages -> {string.Join(", ", mp.Pkgs.Select(p => Air.Stars(mp, p)))} stars");
        mp.Mp = true; mf.N = mf.Alive = 2; mf.Crew = "KP";
        var mf2 = mp.Flights.Where(f => f.Side == Side.Blue && f.Status == "planned" && Air.SqnOf(mp, f).Player && f.Id != mf.Id && f.Takeoff < mf.Takeoff.AddHours(2)).MaxBy(f => f.Takeoff);   // second flight taking off later
        if (mf2 != null) { mf2.Player = true; mf2.Crew = new string('P', mf2.N); mf2.Tot = mf2.Tot.AddMinutes(60); Air.Retime(mf2); }   // takes off 1 h later: seat only then
        Miz.Fly(mp, dir);
        using var z = ZipFile.OpenRead(Directory.GetFiles(dir, "*.miz")[0]);
        string Entry(string n) { using var r = new StreamReader(z.GetEntry(n)!.Open()); return r.ReadToEnd(); }
        var mg = new List<object?>(); void Walk2(object? o) { if (o is not Dictionary<string, object?> d) return; if (d.ContainsKey("groupId")) mg.Add(d); else foreach (var v in d.Values) Walk2(v); }
        Walk2(Lua.Parse(Entry("mission"))["mission"]);
        var mu = Lua.Tabs(Lua.Get(mg.First(g => Lua.Get(g, "name") as string == $"F{mf.Id} {mf.Callsign}"), "units")).Select(u => Lua.Str(u, "skill")).ToList();
        check(mu.Count == 2 && mu[0] is not ("Client" or "Player") && mu[1] == "Client" && !Entry("mission").Contains("\"Player\"") && Entry("l10n/DEFAULT/DcsFrontData.lua").Contains("[\"mp\"] = true"),
            $"multiplayer: crew KP -> aircraft 1 AI ({mu.FirstOrDefault()}), aircraft 2 client seat");
        var load = Path.Combine(Miz.CmdDir, "load.miz");
        check(File.Exists(load) && File.ReadAllText(load) == mp.MissionFile, "multiplayer: the hook loads the new mission on the server");
        if (mf2 != null)
        {
            var g2 = mg.FirstOrDefault(g => Lua.Get(g, "name") as string == $"F{mf2.Id} {mf2.Callsign}");
            var m2 = Lua.Tabs(Lua.Get(g2, "units")).Select(u => Lua.Str(u, "skill")).ToList();
            double st2 = Lua.Num(g2, "start_time");
        string act = Lua.Str(Lua.Tabs(Lua.Get(Lua.Get(g2, "route"), "points")).First(), "action");   // the slot has to leave the preparation time of the start type the mission actually uses
            double off = act switch { "From Parking Area" => -25, "From Parking Area Hot" => -10, "From Runway" => -2, _ => double.NaN };
            double due = double.IsNaN(off) ? 0 : (mf2.Takeoff.AddMinutes(off) - mp.MissionStart).TotalSeconds;
            if (due <= 600) due = 0;   // a slot in the first ten minutes: the squadron is already on the apron when the mission opens
            var cd = Entry("l10n/DEFAULT/DcsFrontData.lua");
            check(m2.Count == mf2.Alive && m2.All(s => s == "Client") && cd.Contains($"[\"F{mf.Id}\"]") && cd.Contains($"[\"F{mf2.Id}\"]") && Entry("l10n/DEFAULT/dictionary").Contains(mf2.Callsign)
                  && z.Entries.Any(e => e.FullName.StartsWith("KNEEBOARD/IMAGES/Campaign-") && e.FullName.EndsWith($" {mf2.Callsign}-1-Mission.png")) && Math.Abs(st2 - due) < 61,
                $"multiplayer: two player flights in one mission ({mf.Callsign}, {mf2.Callsign} {m2.Count}x client), home airfields, kneeboard per flight, start after {st2 / 60:0} min ({act}, due after {due / 60:0} min)");
        }
        // Multiplayer end: the human in aircraft 2 lands -> all landed -> mission evaluated; a never-crewed second flight goes back to the squadron
        int mt0 = (int)(mp.MissionStart - mp.MissionStart.Date).TotalSeconds;
        string Mn(int dt, string kind, string rest) => $"DCSFRONT|{mp.Mission}|{kind}|{mt0 + dt}|{rest}";
        Bridge.Feed(mp, [Mn(0, "START", ""), Mn(600, "BIRTH", $"F{mf.Id}-2|Max"), Mn(900, "TAKEOFF", $"F{mf.Id}-1"), Mn(920, "TAKEOFF", $"F{mf.Id}-2"), Mn(3000, "LAND", $"F{mf.Id}-2|Kutaisi"), Mn(3400, "T", "")]);   // 5 min of run-on for "next sortie"
        check(mp.Mission == "" && File.Exists(Path.Combine(Miz.CmdDir, "ende.lua")) && mf.Status != "cancelled" && (mf2 == null || mf2.Status == "cancelled" && mf2.Result == "Player did not take off"),
            $"multiplayer: all players landed -> mission evaluated, AI wingman keeps flying ({mf.Status}), empty flight back to the squadron ({mf2?.Status})");
    }

    static void Report(World w, int day)
    {
        Console.WriteLine($"--- day {day}: {w.Time:dd.MM. HH:mm}, weather clouds {w.Wx.Cloud:P0}{(w.Wx.Rain ? " rain" : "")}");
        foreach (var ax in w.Axes)
        {
            string Side(int n) => string.Join(" ", w.Units.Where(u => u.Node == n && u.Next < 0).Select(u => $"{u.Kind}/{u.Order}/{Sim.Power(u):0.00}"));
            Console.WriteLine($"       {ax.Name,-18} front: {(Sim.Front(w, ax) is var (r, b) ? $"{w.Nodes[r].Name} [{Side(r)}] | {w.Nodes[b].Name} [{Side(b)}]" : "broken through")}");
        }
        foreach (var s in new[] { Side.Red, Side.Blue })
        {
            var us = w.Units.Where(u => u.Side == s).ToList();
            var qs = w.Sqns.Where(q => q.Side == s).ToList();
            var fl = w.Flights.Where(f => f.Side == s).ToList();
            Console.WriteLine($"       {s.Label(),-5} {us.Count} units avg strength {us.Average(u => u.Str):P0} avg supply {us.Average(u => u.Supply):P0} | aircraft {qs.Sum(q => q.Ac)} serviceable, {qs.Sum(q => q.Lost)} lost | flights {fl.Count(f => f.Status == "landed")} landed, {fl.Count(f => !f.Done)} open | depots {w.Objs.Where(o => o.Side == s && o.Kind == OK.Depot).Sum(o => o.Stock):0} t ({string.Join(", ", w.Objs.Where(o => o.Side == s && o.Kind == OK.Depot).Select(o => $"{o.Name.Split(' ')[^1]} {o.Stock:0}"))})");
        }
        foreach (var g in w.Flights.GroupBy(f => (f.Side, f.Task)).OrderBy(g => g.Key.Side).ThenBy(g => g.Key.Task))
            Console.Write($"{g.Key.Side.Label()[0]}:{g.Key.Task} {g.Count()}  ");
        Console.WriteLine();
        var today = w.Events.Where(e => e.T > w.Time.AddHours(-24)).ToList();
        foreach (var s in new[] { Side.Red, Side.Blue })
        {
            var l = today.Where(e => e.Side == s && e.Kind == "loss").ToList();
            Console.WriteLine($"       losses {s.Label()}: air combat {l.Count(e => e.Text.Contains("air combat"))}, SAM {l.Count(e => e.Text.Contains("(SA-") || e.Text.Contains("Patriot") || e.Text.Contains("Hawk") || e.Text.Contains("NASAMS"))}, flak {l.Count(e => e.Text.Contains("air defense"))}"
                + $" | SAM {w.Objs.Count(o => o.Side == s && o.Kind == OK.Sam && o.Health > 0.3 && o.Missiles > 0)}/{w.Objs.Count(o => o.Side == s && o.Kind == OK.Sam)} ready to fire, {w.Objs.Count(o => o.Side == s && o.Kind == OK.Sam && o.Health > 0.3 && o.Missiles == 0)} empty"
                + $" | airfields: {string.Join(", ", w.Objs.Where(o => o.Kind == OK.Airbase && o.Side == s && w.Sqns.Any(q => q.Base == o.Id)).Select(o => $"{o.Name.Split('-')[0]} {o.Health:P0}/{o.Stock:0}t"))}");
        }
        foreach (var e in w.Events.Where(e => e.T > w.Time.AddHours(-24) && e.Kind is "front" or "loss").TakeLast(6)) Console.WriteLine($"       {e.T:HH:mm} {e.Text}");
    }
}
