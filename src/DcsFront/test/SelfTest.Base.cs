// Base suite - setup, save/load, 72 h of war, routes, supply, weather, then the .miz
// Depends on: test/SelfTest.cs helpers, Scenario, Sim, Air, Web.

using System.Diagnostics;
using System.IO.Compression;
using System.Text.RegularExpressions;

namespace DcsFront;

static class BaseTest
{
    /// The full run: one 72 h war plus the mission file. Ends with MizTest, which writes and reads the .miz.
    internal static void Run(Theater th, Action<bool, string> check)
    {
        Era.Unknown.Clear();                                       // the era table has to date everything the order of battle can field
        foreach (var af in Airframe.Perfs.Keys) Era.Of(Airframe.Helo(af) ? "heli" : "plane", af);
        foreach (var p in Scenario.Templates.Values) foreach (var n in p) Era.Of("tech", n);
        foreach (var s in Scenario.Sams.Keys.Concat(Scenario.Specs.Keys)) Era.Of("sam", s);
        foreach (var cv in Scenario.Carriers.Keys) Era.Of("ship", cv);
        check(Era.Unknown.Count == 0, $"era table covers the catalogue ({Era.Count} rows, {Era.Unknown.Count} untabled{(Era.Unknown.Count > 0 ? ": " + string.Join(", ", Era.Unknown.Take(6)) : "")})");
        check(th.Payloads.GetValueOrDefault("F-14B")?.Count > 0, $"Loadouts F-14B: {th.Payloads.GetValueOrDefault("F-14B")?.Count ?? 0}");
        var hp = th.Payloads["FA-18C_hornet"];
        int same = hp.Count(p => Loadout.A2aCount(Theater.LoadName(p.Pylons.Select(y => y.Clsid))) == Loadout.A2aCount(p.Name) && Loadout.ArmCount(Theater.LoadName(p.Pylons.Select(y => y.Clsid))) == Loadout.ArmCount(p.Name));
        check(th.Stations("FA-18C_hornet").Count >= 9 && same >= hp.Count * 0.8, $"Loadout per station: F/A-18C {th.Stations("FA-18C_hornet").Count} stations, {same}/{hp.Count} loadouts recomputed equal (air-to-air, HARM)");
        foreach (var (type, task) in new[] { ("FA-18C_hornet", "CAP"), ("FA-18C_hornet", "Strike"), ("FA-18C_hornet", "SEAD"), ("FA-18C_hornet", "CAS"), ("F-14B", "CAP"), ("F-15ESE", "Strike"), ("A-10C_2", "CAS"), ("Su-25T", "CAS"), ("Su-27", "CAP"), ("Su-24M", "Strike"), ("Su-34", "OCA"), ("Su-30", "SEAD") })
        {
            var l = Loadout.ChooseLoad(th, type, task);
            Console.WriteLine($"       {type,-14} {task,-7} {l}  [A2A {Loadout.A2aCount(l)}, ARM {Loadout.ArmCount(l)}, effect {Loadout.Punch(l)}]");
        }

        var sw = Stopwatch.StartNew();
        var w = OrbatBuild.Create(th, 1);
        Console.WriteLine($"       setup {sw.ElapsedMilliseconds} ms: {w.Nodes.Count} places, {w.Edges.Count(e => !e.Rail)} roads, {w.Edges.Count(e => e.Rail)} rail lines, {w.Objs.Count} objects, {w.Units.Count} units, {w.Sqns.Count} squadrons");
        check(w.Axes.All(a => a.Keys.Count >= 4 && FrontGeo.Front(w, a) != null), "axes with a front");
        var seaObjs = w.Objs.Where(o => o.Kind is not (OK.Airbase or OK.Bridge or OK.Port) && th.Sea(o.X, o.Z)).Select(o => o.Name).ToList();
        check(seaObjs.Count == 0, "no objects in the sea " + string.Join(", ", seaObjs));   // bridges span rivers, airbases come from DCS, a harbour stands in its own roadstead
        // supply comes in at the field army's depot and at the places named as gates: everything of a side must stand on
        // a road or rail line leading back to one of them, over ground that side holds
        int[] Sources(Side s) => [.. w.Objs.Where(d => d.Side == s && d.Name.StartsWith("Army") && d.Node >= 0).Select(d => d.Node)
            .Concat(w.S.Gates.Where(g => g.S == s).Select(g => w.Nodes.FirstOrDefault(n => n.Name == g.At)?.Id ?? -1)).Where(n => n >= 0)];
        var cut = w.Objs.Where(o => o.Node >= 0 && o.Kind is OK.Depot or OK.Airbase or OK.Factory or OK.Port)
            .Where(o => !Sources(o.Side).Any(n => FrontGeo.Path(w, n, o.Node, o.Side, true) != null || FrontGeo.Path(w, n, o.Node, o.Side, true, rail: true) != null)).Select(o => o.Name).ToList();
        check(cut.Count == 0, "supply network connected " + string.Join(", ", cut));
        var json = w.ToJson();
        check(World.FromJson(json, th).ToJson() == json, $"save/load lossless ({json.Length / 1024} KB)");
        var sf = Path.Combine(Path.GetTempPath(), "DcsFront-Load.json");
        File.WriteAllText(sf, "{broken"); File.WriteAllText(sf + ".bak", json);
        check(Web.Load(sf)?.ToJson() == json && File.Exists(sf + ".broken"), "save unreadable -> backup loaded");
        // Start without a campaign (no auto-load any more): "New" and "Load" must not hang on an empty World
        var keepW = Web.W; Web.W = null!;
        string Menu(string p, string body) { try { Web.Api(p, System.Text.Json.Nodes.JsonNode.Parse(body)!, new System.Collections.Specialized.NameValueCollection()); return "ok"; } catch (Exception e) { return e is ArgumentException or InvalidOperationException ? e.Message : $"CRASH {e.GetType().Name}"; } }
        var uninstalled = Scenario.All.FirstOrDefault(x => !Theater.Installed(x.Map));
        string stMenu = Menu("state", "{}"), svMenu = Menu("saves", "{}"), loadMenu = Menu("load", "{\"File\":\"iran-run-7.json\"}");
        string newMenu = uninstalled == null ? "skipped" : Menu("new", $"{{\"Setup\":\"{uninstalled.Id}\"}}");
        check(Web.W == null && stMenu == "ok" && svMenu == "ok" && loadMenu == "Not a save file" && (uninstalled == null || newMenu.Contains("not installed")),
            $"Menu endpoints with no World in memory (load: {loadMenu}; new: {newMenu})");
        // every campaign owns one save file named after it: the name on disk is a slug, whatever the player types
        check(Web.Slug("Gulf, Iran – 2026") == "gulf-iran-2026" && Web.Slug(new string('x', 60)).Length == 40, "save name is slugged");
        Web.W = keepW;

        sw.Restart();
        for (int d = 1; d <= 3; d++) { War.Advance(w, w.Time.AddDays(1)); SelfTest.Report(w, d); }
        double perDay = sw.Elapsed.TotalSeconds / 3;
        check(perDay < 10, $"speed {perDay:0.00} s of compute per war day");
        check(w.Flights.All(f => double.IsFinite(f.X) && double.IsFinite(f.Z) && double.IsFinite(f.Alt)), "flight positions valid");
        // Route shape: the planner only sees the segment's bounding box grown by ThreatGrid.Margin (ThreatGrid), a
        // waypoint outside that box (plus one cell) left the planning - that is the detour around the map this checks. Flights whose
        // mission target was removed (Abort truncates the route) never had a segment planned; orders from the player window are a direct segment.
        double box = ThreatGrid.Margin + ThreatGrid.GC;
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
        check(wandering.Count == 0, $"route inside the planning box to the target (no tour around the map){(wandering.Count == 0 ? "" : " - " + string.Join(", ", wandering))}");
        check(w.Units.All(u => u.Str is >= 0 and <= 1 && u.Supply is >= 0 and <= 1.0001 && u.Fuel is >= 0 and <= 1.0001), "units inside the value range");
        check(w.Objs.Where(o => o.Kind is OK.Depot or OK.Airbase).All(o => o.Stock >= -0.01 && o.Stock <= o.Cap + 1 && o.Fuel >= -0.01 && o.Fuel <= o.Cap + 1), "depots inside the value range");
        check(Ev("staging") > 0 && Ev("attacks on axis") + Ev("Local attack") + Ev("calls off the attack") > 0, $"operations: {Ev("- staging")} deployments, {Ev("attacks on axis")} attacks on the axis, {Ev("Local attack")} local, {Ev("calls off the attack")} called off, {Ev("stalls")} come to a stall");
        check(w.Events.Any(e => e.Text.StartsWith("Troop train") || e.Text.StartsWith("Troopship")) && w.Events.Any(e => e.Text.StartsWith("Reinforcements:")),
            $"reinforcements arrive by rail/sea ({w.Events.Count(e => e.Text.StartsWith("Troop train") || e.Text.StartsWith("Troopship"))} transports, {w.Events.Count(e => e.Text.StartsWith("Reinforcements:"))} arrived)");
        SupplyTest.Run(th, check);
        check(w.Report.Count > 8 && w.Report[0].StartsWith("SITREP"), $"sitrep 06:00 ({w.Report.Count} lines): {w.Report.LastOrDefault()}");
        var days = w.News.GroupBy(n => n[..10]).ToList();
        check(days.Count >= 3 && days.All(d => d.Count() is >= 1 and <= 4) && w.News.All(n => n.Split('|').Length == 3), $"newspaper: {days.Count} editions, latest \"{string.Join(" / ", days[^1].Select(n => n.Split('|')[1]))}\"");
        var wk = World.FromJson(json, th); var wu = wk.Units.First(u => u.Kind == UK.Armor); GroundWar.Hit(wk, wu, 0.5);
        check(wk.Wrecks.Count == (int)(0.5 * wu.Veh) && wk.Wrecks.Count > 0 && wk.Wrecks.All(r => Geo.Dist(r.X, r.Z, wu.X, wu.Z) < 1500), $"wrecks stay in place ({wk.Wrecks.Count} of {wu.Veh} vehicles after 50 % loss, {w.Wrecks.Count} in the test war)");
        check(w.Events.Any(e => e.Text.StartsWith("CSAR:") || e.Text.Contains("taken prisoner")),
            $"CSAR: {w.Events.Count(e => e.Text.StartsWith("CSAR:"))} rescued, {w.Events.Count(e => e.Text.Contains("taken prisoner"))} captured, {w.Downed.Count} still missing");
        var up = OrbatBuild.Create(th, 3);
        up.Objs.RemoveAll(o => o.Decoy); up.Version = 2; OrbatBuild.Upgrade(up);
        check(w.Objs.Count(o => o.Decoy) == 4 && up.Objs.Count(o => o.Decoy) == 4 && up.Version == new World().Version,
            $"decoys (also in old saves): {w.Events.Count(e => e.Text.Contains("decoy"))} reports, {w.Objs.Count(o => o.Exposed)} exposed");
        check(w.Events.Count(e => e.Kind == "air") > 20, $"air combat happens ({w.Events.Count(e => e.Kind == "air")} air events)");
        check(w.Events.Any(e => e.Text.StartsWith("QRA ")), $"QRA pairs launch ({w.Events.Count(e => e.Text.StartsWith("QRA "))} QRA){(w.Over == "" ? "" : " - " + w.Over)}");
        var hb = w.Objs.First(o => o.Kind == OK.Airbase && o.Side == Side.Blue); var ht = w.Objs.First(o => o.Kind == OK.Airbase && o.Side == Side.Red);
        var lr = Routing.BuildRoute(w, new Flight { Type = "FA-18C_hornet", Task = "Strike" }, hb, new(ht.X, ht.Z), w.Time.AddHours(2), 7000, 0, new ThreatGrid(new(hb.X, hb.Z), new(ht.X, ht.Z), [new("Test-SAM", ht.X, ht.Z, 30000, 6)], Routing.Plans(w, hb, new(ht.X, ht.Z), 7000, "FA-18C_hornet"), w.Th));
        for (int h = 0; h < 12 && !w.Flights.Any(f => !f.Done && f.Side == Side.Blue && Loadout.Attack.Contains(f.Task)); h++) War.Advance(w, w.Time.AddHours(1));   // at night no attack may be planned
        var asx = w.Flights.Where(f => !f.Done).Select(f => Routing.Assess(w, f)).ToList();
        var k0 = w.Flights.First(f => !f.Done && f.Side == Side.Blue && Loadout.Attack.Contains(f.Task));
        Airframe.Perfs["ShortRange"] = new(220, 5, 9000);
        var kl = new Flight { Id = -1, Pkg = -1, Side = Side.Blue, Type = "ShortRange", Task = k0.Task, Callsign = "Clone 1", Route = k0.Route };
        w.Flights.Add(kl); var ka = Routing.Assess(w, kl); w.Flights.Remove(kl);
        check(ka.Any(s => s.id == "conflict" && s.status == "warn" && s.text.Contains(k0.Callsign)) && ka[0].id == "fuel" && ka[0].status != "ok", $"route check: {ka[0].text} · {ka[1].text}");
        var runs = new[] { lr }.Concat(w.Flights.Where(f => f.Route.Any(r => r.Kind == "ip") && f.Route.Any(r => r.Kind == "target")).Select(f => f.Route))
            .Select(r => r.Where(x => x.Kind is "push" or "ip" or "target" or "egress").ToList()).Where(a => a.Count > 1).ToList();
        bool OneRun(List<Wp> a) => a.Max(x => x.Alt) - a.Min(x => x.Alt) <= 1000;   // attack run at one altitude: no dive to the IP, no climb to the release point
        check(runs.Count > 1 && runs.All(OneRun) && lr.Max(r => r.Alt) >= 7000 && asx.All(a => a.Any(s => s.id == "conflict")),
            $"routes: attack run at one altitude ({runs.Count} runs, biggest step {runs.Max(a => a.Max(x => x.Alt) - a.Min(x => x.Alt)):0} m, target {lr.First(r => r.Kind == "target").Alt:0} m), {asx.Count(a => a.Any(s => s.id == "conflict" && s.status == "warn"))} of {asx.Count} flights with a conflict warning, {asx.Count(a => a.Any(s => s.text.Contains("TACAN")))} with a tanker warning");
        int Ev(string s) => w.Events.Count(e => e.Text.Contains(s));
        check(Ev("Weather front") > 0, $"weather fronts move through ({Ev("Weather front")}x, now {w.Wx.FrontKm:0} km west, {w.Wx.FrontKmh:0} km/h)");
        check(Ev("Commander") > 0 && Ev("relocates") > 0 && Ev("goes dark") + Ev("reported position") > 0, $"the picture reacts: {Ev("Commander")} phase changes, {Ev("relocates")} SAM relocations, {Ev("reported position")} attacks on empty ground, {Ev("goes dark")}x SAM dark before SEAD");
        var r6 = OrbatBuild.Create(th, 6, at: SelfTest.Dawn); int trains = 0, ships = 0; bool onRail = true; var fromPort = new HashSet<int>();
        bool RailPath(World x, int a, List<int> p) => p.All(n => { var e = FrontGeo.EdgeOf(x, a, n, true); a = n; return e != null; });
        check(FrontGeo.Path(r6, Scenario.Town(r6, "Batumi").Id, Scenario.Town(r6, "Tbilisi").Id, Side.Blue, true, rail: true) != null
            && FrontGeo.Path(r6, Scenario.Town(r6, "Nal'chik").Id, Scenario.Town(r6, "Vladikavkaz").Id, Side.Red, true, rail: true) != null,
            $"rail net: {r6.Edges.Count(e => e.Rail)} lines, {r6.Edges.Count(e => e.Rail && e.Bridge >= 0)} over bridges, Batumi-Tbilisi and Nalchik-Vladikavkaz passable");
        for (int h = 0; h < 12; h++)
        {
            War.Advance(r6, r6.Time.AddHours(1));
            trains = Math.Max(trains, r6.Convoys.Count(c => c.Rail)); ships = Math.Max(ships, r6.Convoys.Count(c => c.Ship));
            onRail &= r6.Convoys.Where(c => c.Rail).All(c => RailPath(r6, FrontGeo.StartNode(r6, c), c.Path));
            fromPort.UnionWith(r6.Convoys.Where(c => c.From >= 0 && r6.Objs.First(o => o.Id == c.From).Kind == OK.Port).Select(c => c.From));
        }
        check(trains > 0 && onRail, $"factories and ports send goods trains only over rails (up to {trains} at a time)");
        check(ships >= 3 && !r6.Convoys.Any(c => c.Ship && !c.Navy) && fromPort.Count > 0 && r6.Objs.Where(o => o.Kind == OK.Port && o.Name != "Port Sochi" && !r6.Events.Any(e => e.Text.Contains("bound for " + o.Name))).All(o => fromPort.Contains(o.Id)),   // sunk freighter: nothing left to send
            $"freighters call at Poti, Batumi and Sochi ({ships} underway, {r6.Convoys.Count(c => c.Ship && !c.Navy)} still at sea; on by rail: {string.Join(", ", r6.Objs.Where(o => fromPort.Contains(o.Id)).Select(o => $"{o.Name} {o.Health:0.00}"))}; without: {string.Join(", ", r6.Objs.Where(o => o.Kind == OK.Port && !fromPort.Contains(o.Id)).Select(o => $"{o.Name} {o.Health:0.00} {o.Stock:0}/{o.Fuel:0}"))})");
        var r10 = OrbatBuild.Create(th, 6); var r14 = OrbatBuild.Create(th, 6, at: new(14, 30, 0)); War.Advance(r10, r10.Time.AddHours(1));
        int s10 = r10.Convoys.Count(c => c.Ship && !c.Navy);
        check(r10.Start.Hour == 10 && r14.Start.TimeOfDay == new TimeSpan(14, 30, 0) && r14.Time == r14.Start && s10 >= 3,
            $"war start {r10.Start:HH:mm} (adjustable, e.g. {r14.Start:HH:mm}): {s10} freighters already underway (otherwise only from 06:00)");
        bool sea = r6.Objs.Where(o => o.Kind == OK.Port).All(p =>
        {
            return Scenario.SeaGate(r6, p) is not var (gx, gz, _) || Scenario.Lane(th, gx, gz, p.X, p.Z, 8000);
        });
        check(sea, "the freighters' sea lanes lie on the water");
        var cutR = OrbatBuild.Create(th, 6); var bz = cutR.Objs.First(o => o.Kind == OK.Bridge); bz.Health = 0;
        foreach (var e in cutR.Edges.Where(e => e.Rail)) e.Bridge = bz.Id;                     // whole rail net blocked
        for (int h = 0; h < 20; h++) { bz.Health = 0; War.Advance(cutR, cutR.Time.AddHours(1)); }   // the factory has ~200 t after ~17 h
        check(cutR.Convoys.Any(c => c.From >= 0 && cutR.Objs.First(o => o.Id == c.From).Kind == OK.Factory && !c.Rail) && !cutR.Convoys.Any(c => c.Rail && c.Path.Count > 0),
            "rail blocked: factories send truck convoys over the road");
        var g = OrbatBuild.Create(th, 4);
        War.Advance(g, g.Time.AddHours(3));
        bool Next(Flight f) => f.Status == "planned" && !f.Player && f.TargetKind == "obj" && Loadout.Attack.Contains(f.Task) && f.Takeoff > g.Time.AddMinutes(2);   // Recon stays on a destroyed target on purpose
        for (int i = 0; i < 8 && g.Flights.FirstOrDefault(Next) is null; i++) War.Advance(g, g.Time.AddHours(1));   // the next strike launch is still on the ground
        var mf = g.Flights.FirstOrDefault(Next);
        if (mf != null) { g.Objs.First(o => o.Id == mf.Target).Health = 0; War.Advance(g, g.Time.AddMinutes(1)); }
        check(mf?.Status == "cancelled", $"ATO cancels the attack on a destroyed target ({mf?.Callsign}: {mf?.Result})");

        var v = OrbatBuild.Create(th, 2);
        foreach (var k in v.Axes.SelectMany(x => x.Keys)) v.Nodes[k].Owner = Side.Blue;
        War.Advance(v, v.Time.AddHours(1));
        check(v.Over.Contains("Blue") && v.Events.Any(e => e.Kind == "war end"), $"victory condition: {v.Over}");

        var a = OrbatBuild.Create(th, 7); var b = OrbatBuild.Create(th, 7);
        War.Advance(a, a.Time.AddHours(14)); War.Advance(b, b.Time.AddHours(14));
        check(a.ToJson() == b.ToJson(), "deterministic (same seed = same course)");
        var c = World.FromJson(a.ToJson(), th);
        War.Advance(a, a.Time.AddHours(8)); War.Advance(c, c.Time.AddHours(8));
        check(a.ToJson() == c.ToJson(), "advancing after load identical");

        var t = OrbatBuild.Create(th, 3);
        foreach (var o in t.Objs.Where(o => o.Kind == OK.Bridge)) o.Health = 0;
        foreach (var o in t.Objs.Where(o => o.Kind == OK.Depot && !o.Name.StartsWith("Army"))) o.Stock = 100;
        War.Advance(t, t.Time.AddHours(2));
        bool ok = true;
        foreach (var cv in t.Convoys.Where(c => !c.Ship))
        {
            int prev = FrontGeo.StartNode(t, cv);
            foreach (var n in cv.Path)
            {
                var e = FrontGeo.EdgeOf(t, prev, n, cv.Rail);
                if (e != null && FrontGeo.Broken(e, t)) ok = false;
                prev = n;
            }
        }
        check(ok && t.Convoys.Count + t.Events.Count(e => e.Text.Contains("no supply route")) > 0, $"convoys avoid destroyed bridges ({t.Convoys.Count} underway, {t.Events.Count(e => e.Text.Contains("no supply route"))} reports without a route)");
        War.Advance(t, t.Time.AddHours(12));
        check(t.Events.Any(e => e.Text.Contains("by engineers")), $"engineers repair bridges ({t.Events.Count(e => e.Text.Contains("by engineers"))} of {t.Objs.Count(o => o.Kind == OK.Bridge)} passable again after 14 h)");

        var m = OrbatBuild.Create(th, 5, at: SelfTest.Dawn);
        War.Advance(m, m.Time.AddHours(3));
        var pf = m.Flights.Where(f => f.Side == Side.Blue && f.Status == "planned" && Sar.SqnOf(m, f).Player && Loadout.Attack.Contains(f.Task) && f.Route.Any(r => r.Kind == "target")
                && m.Objs.Any(o => o.Kind == OK.Airbase && o.BaseId > 0 && Geo.Dist(o.X, o.Z, f.Route[0].X, f.Route[0].Z) < 30000)
                && Mission.Fit(f, "cold", m.Time) == "cold")   // on a ramp, not on the carrier: the test reads the hardstand warehouse; and the mission build still starts it cold, not in the air
            .OrderBy(f => f.Type == "FA-18C_hornet" ? 0 : 1).ThenBy(f => f.Takeoff).FirstOrDefault();      // prefer the Hornet: test the cartridge with it
        check(pf != null, "a playable attack flight in the ATO");
        var cap = m.Flights.First(f => f.Status == "planned" && f.Route.Any(r => r.Kind == "orbit2"));
        TimeSpan Station(Flight f) { int i = f.Route.FindIndex(r => r.Kind == "orbit2"); return f.Route[i].T - f.Route[i - 1].T; }
        var st0 = Station(cap);
        Routing.SetRoute(cap, cap.Route.Skip(1).SkipLast(1).Select(r => new Wp { Name = r.Name, Kind = r.Kind, X = r.X + 3000, Z = r.Z, Alt = r.Alt, Spd = r.Spd }).ToList());   // as from the UI: without times
        check(Station(cap) == st0 && cap.Tot == cap.Route.First(r => r.Kind == "orbit").T, $"changing the route: station time stays ({st0.TotalMinutes:0} min)");
        if (pf != null) MizTest.Run(m, pf, check);
        SamTest.Run(check);
        PlanTest.Run(th, check);
        MixTest.Run(th, check);
        HeloTest.Run(th, check);
        LiftTest.Run(th, check);
        WarTest.Run(th, check);
        RetypeTest.Run(th, check);
        OobTest.Run(th, check);
        JtacTest.Run(th, check);
        MpTest.Run(th, check);
        EwTest.Run(th, check);
        NavyTest.Run(th, check);
        BdaTest.Run(th, check);
        CarrierTest.Run(check);
        LuaTest.Run(check);
        GulfTest.Run(check);
        SyriaTest.Run(check);
        AutoTest.Run(check);
    }
}
