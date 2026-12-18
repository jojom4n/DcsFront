// Miz suite - the generated .miz: groups, schedule, kneeboard, DTC - MizTest
// Depends on: test/SelfTest.cs helpers and the engine components under test.
// Self-test suite of the campaign engine; run with --test (see test/SelfTest.cs).

using System.Diagnostics;
using System.IO.Compression;
using System.Text.RegularExpressions;

namespace DcsFront;

static class MizTest
{
    internal static void Run(World m, Flight pf, Action<bool, string> check)
    {
        pf.Player = true; pf.Start = "cold";
        var dir = Path.Combine(Path.GetTempPath(), "DcsFront-Test");
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "alt.miz"), "alt");
        var gone = m.Objs.Last(o => o.Kind == OK.Bridge);
        gone.Health = 0;
        // a plant that ships by rail, its army depot and one of the side's harbours - as this campaign file places them
        var tf = m.Objs.First(o => o.Side == Side.Blue && o.Name.StartsWith("Army") && m.Objs.Any(f => f.Side == Side.Blue && f.Kind == OK.Factory
            && FrontGeo.Path(m, f.Node, o.Node, Side.Blue, true, rail: true) is { Count: > 0 }));
        var fz = m.Objs.First(o => o.Side == Side.Blue && o.Kind == OK.Factory && FrontGeo.Path(m, o.Node, tf.Node, Side.Blue, true, rail: true) is { Count: > 0 });
        var r1 = pf.Route[1];
        m.Convoys.Add(new Convoy { Id = m.NewId(), Side = Side.Blue, From = -1, To = m.Objs.First(o => o.Kind == OK.Port && o.Side == Side.Blue).Id, Tons = 600, Trucks = 8, X = r1.X, Z = r1.Z, Ship = true, InDcs = true });
        m.Convoys.Add(new Convoy { Id = m.NewId(), Side = Side.Blue, From = fz.Id, To = tf.Id, Path = FrontGeo.Path(m, fz.Node, tf.Node, Side.Blue, true, rail: true)!, Tons = 300, Trucks = 12, X = r1.X, Z = r1.Z, Rail = true, InDcs = true });
        m.Wrecks.Add(new Wreck { Type = "T-72B", X = r1.X, Z = r1.Z, T = m.Time, Side = Side.Red });
        Intel.Report(m);
        var one = m.Th.Stations(pf.Type).First(s => s.Value.Count > 1);          // own stores + equipment as in the plan
        pf.Pyl = MissionAir.Pylons(m, pf).ToDictionary(p => p.Num, p => p.Clsid); pf.Pyl[one.Key] = one.Value[^1];
        pf.Load = Theater.LoadName(pf.Pyl.Values);
        m.Kits[pf.Type] = new Kit { Chaff = 33, Flare = 27, Gun = 50, Comm = { ["1-7"] = new Ch { F = 255.5, N = "TEST" } }, Cmds = { ["MAN_1"] = [2, 3, 0.5, 1] } };
        var snap = m.ToJson();                                                   // for the multiplayer run below
        var sw = Stopwatch.StartNew();
        Mission.Fly(m, dir);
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
        // the next rotation of a track opens when the one before it lands, so the schedule keeps feeding while the player is airborne
        check(mates.All(o => spawn.Any(e => Key(e) == $"F{o.Id}")) && late > (pf.Takeoff - m.MissionStart).TotalSeconds
              && !gl.Any(g => Lua.Get(g, "name") is string n && Regex.IsMatch(n, @"^[FUOC]\d+ ") && n != $"F{pf.Id} {pf.Callsign}") && spawn.Any(e => Key(e).StartsWith('U')),
              $"schedule: {spawn.Count(e => Key(e).StartsWith('F'))} flights (the last one appears after {late / 3600:0.0} h, past one's own takeoff, package complete), {spawn.Count(e => Key(e).StartsWith('U'))} units, {spawn.Count(e => Key(e).StartsWith('O'))} sites, {spawn.Count(e => Key(e).StartsWith('C'))} transports - only in the bubble");
        var sams = spawn.Where(e => Key(e).StartsWith('O') && m.Objs.First(o => $"O{o.Id}" == Key(e)).Kind == OK.Sam).ToList();
        check(sams.Count > 0 && sams.All(e => Lua.Num(e, "iads") > 0) && sams.Any(e => Lua.Arr<object>(Lua.Get(e, "net")).Any()),
            $"IADS: {sams.Count} SAM sites with range, network e.g. {string.Join(",", sams.Select(e => Lua.Arr<object>(Lua.Get(e, "net"))).FirstOrDefault(l => l.Any()) ?? [])}");
        var t5 = new Flight { Takeoff = DateTime.Today.AddMinutes(5), Status = "planned" };
        check(Mission.Fit(t5, "cold", DateTime.Today) == "runway" && Mission.Fit(t5, "hot", DateTime.Today.AddMinutes(-6)) == "hot", "start type: takeoff in 5 min -> runway instead of cold, with 11 min it stays hot");
        var line = FrontGeo.Line(m);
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
              && (MissionComms.Radios(m, pf) == null || Lua.Num(Lua.Get(Lua.Get(Lua.Get(me, "Radio"), "1"), "channels"), "7") == 255.5),   // only the cockpits with written radio presets carry the channel
            $"planning in the mission: station {one.Key} = {Theater.Wpn(one.Value[^1]).Name}, chaff/flares/gun, own radio channel 7");
        // Hardstand: kerosene = campaign stock + what the departing element takes along; weapons only limited by the hook's weapon list, otherwise unlimited
        var pg = gl.First(g => Lua.Get(g, "name") as string == $"F{pf.Id} {pf.Callsign}");
        int hid = (int)Lua.Num(Lua.Get(Lua.Get(Lua.Get(pg, "route"), "points"), "1"), "airdromeId");
        var hw = Lua.Get(Lua.Get(Lua.Parse(File.ReadAllText(Path.Combine(x, "warehouses")))["warehouses"], "airports"), hid.ToString());
        var ho = m.Base(hid)!;
        double want = Math.Round(ho.Fuel + Lua.Tabs(Lua.Get(pg, "units")).Sum(u => Lua.Num(Lua.Get(u, "payload"), "fuel")) / 1000, 1);
        // every store the mission can put on a hardstand: the payload tables plus what the station rack of this type holds
        var fake = m.Th.Payloads.Values.SelectMany(l => l).SelectMany(p => p.Pylons).Select(p => p.Clsid)
            .Concat(m.Th.Stations(pf.Type).SelectMany(s => s.Value)).Distinct().Select((c, i) => (c, i)).ToDictionary(t => t.c, t => ($"4,4,7,{t.i}", 1));
        var pyl = MissionAir.Pylons(m, pf).GroupBy(p => p.Clsid).ToDictionary(g => g.Key, g => g.Count() * pf.Alive);
        var dem = new Dictionary<int, (Dictionary<string, int> Pyl, double Fuel)> { [hid] = (pyl, 12000) };
        Dictionary<string, object?> Ap(Dictionary<string, (string Ws, int N)>? map) => (Dictionary<string, object?>)((Dictionary<int, object?>)MissionEnv.Warehouses(m, dem, map)["airports"]!)[hid]!;
        var lim = Ap(fake);
        int Amt(string c) => ((List<object?>)lim["weapons"]!).Cast<Dictionary<string, object?>>().Where(e => string.Join(",", (List<object?>)e["wsType"]!) == fake[c].Item1).Sum(e => (int)e["initialAmount"]!);
        var cc = pyl.Keys.FirstOrDefault(c => Loadout.Need(Theater.Wpn(c).Name).Count > 0);
        var cls = cc == null ? null : Loadout.Need(Theater.Wpn(cc).Name).Keys.First();
        var miss = new Dictionary<string, (string Ws, int N)>(fake); miss.Remove(pyl.Keys.First());
        check(Lua.Num(Lua.Get(hw, "jet_fuel"), "InitFuel") == want && Lua.Get(hw, "unlimitedFuel") is false && lim["unlimitedMunitions"] is false && cc != null
              && Amt(cc) == Math.Max(0, Loadout.Stores(m, ho).GetValueOrDefault(cls!)) + pyl[cc] && Ap(miss)["unlimitedMunitions"] is true && Ap(null)["unlimitedMunitions"] is true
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
        Mission.CmdDir = Path.Combine(dir, "cmd");
        var gone2 = m.Convoys.First(c => c.Ship && c.InDcs);
        m.Convoys.Remove(gone2);                                                 // freighter arrived -> remove from DCS
        Bridge.Feed(m, [Ln(2700, "T")]);
        var cmd = Directory.Exists(Mission.CmdDir) ? Directory.GetFiles(Mission.CmdDir, "*.lua") : [];
        var ctext = cmd.Length == 1 ? File.ReadAllText(cmd[0]) : "";
        Bridge.Feed(m, [Ln(2701, "CMD", "1|0|1")]);
        check(ctext.Contains($"DCSFRONT.token == \"{m.Mission}\"") && ctext.Contains($"\"C{gone2.Id}\"") && m.DcsNotes.Contains("hook"),
            $"live command for the hook: {cmd.Length} file, removes the arrived freighter, receipt recognised");
        // F10 -> campaign: situation, JTAC at the front, pop-up target (divert); after landing the next sortie with the same airframe
        string Last() { var l = Directory.GetFiles(Mission.CmdDir, "*.lua").Order().ToList(); return l.Count == 0 ? "" : File.ReadAllText(l[^1]); }
        var fr0 = FrontGeo.Front(m, m.Axes[0])!.Value; (pf.X, pf.Z) = (m.Nodes[fr0.B].X, m.Nodes[fr0.B].Z);   // over one's own front
        Bridge.Feed(m, [Ln(2710, "MENU", $"F{pf.Id}-1|situation")]); var c1 = Last();
        Bridge.Feed(m, [Ln(2720, "MENU", $"F{pf.Id}-1|jtac")]); var c2 = Last();
        Bridge.Feed(m, [Ln(2730, "MENU", $"F{pf.Id}-1|tasks")]); var c3 = Last();
        var dk = Regex.Match(c3, "\\[\"k\"\\] = \"(D:[^\"]+)\"").Groups[1].Value;
        Bridge.Feed(m, [Ln(2740, "MENU", $"F{pf.Id}-1|pick|{dk}")]); var c4 = Last();
        check(c1.Contains("[\"say\"]") && c2.Contains("[\"smoke\"]") && c2.Contains("{POS}") && dk != "" && pf.Task == dk.Split(':')[1] && c4.Contains("[\"mark\"]"),
            $"F10 campaign: situation, JTAC with smoke and coordinates, pop-up target {dk} taken over ({pf.Task} {Stations.TargetName(m, pf.TargetKind, pf.Target)})");
        // A helicopter lands in the terrain beside a shot-down pilot: picked up, does not count as a landing; the situation names him with smoke
        var ty0 = pf.Type; pf.Type = "UH-1H";
        var dq = Sar.SqnOf(m, pf); var dn = new Downed { Id = m.NewId(), Side = pf.Side, Sqn = dq.Id, Pilot = 0, X = pf.X + 3000, Z = pf.Z, T = m.Time };
        dq.Pilots[0].Status = "missing"; m.Downed.Add(dn);
        Bridge.Feed(m, [Ln(2750, "MENU", $"F{pf.Id}-1|situation")]); var c5 = Last();
        Bridge.Feed(m, [Ln(2760, "LAND", $"F{pf.Id}-1||{dn.X + 200:0}|{dn.Z:0}")]);
        check(c5.Contains("Pilot down") && c5.Contains("[\"smoke\"]") && !m.Downed.Contains(dn) && dq.Pilots[0].Status == "active" && !m.DcsNotes.Contains($"land:F{pf.Id}-1"),
            $"CSAR in the cockpit: situation names {dq.Pilots[0].Name} with smoke, landing 200 m beside him picks him up (does not count as a landing at the airfield)");
        pf.Type = ty0;
        lines.Clear();
        for (int n = 1; n <= pf.Alive; n++) lines.Add(Ln(4800, "LAND", $"F{pf.Id}-{n}|Kutaisi"));
        Bridge.Feed(m, lines);
        var hb0 = m.Objs.First(o => o.Id == Sar.SqnOf(m, pf).Base); (pf.X, pf.Z) = (hb0.X, hb0.Z);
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
        var cw = World.FromJson(snap, m.Th); var cf = cw.Flights.First(f => f.Id == pf.Id); var cq = Sar.SqnOf(cw, cf);
        Mission.Fly(cw, dir);
        int ct0 = (int)(cw.MissionStart - cw.MissionStart.Date).TotalSeconds;
        string Cn(int dt, string kind, string rest) => $"DCSFRONT|{cw.Mission}|{kind}|{ct0 + dt}|{rest}";
        var enemy = cw.Nodes.First(n => n.Owner == cf.Side.Enemy()); var cfoe = cw.Flights.First(f => f.Side != cf.Side);
        int slot = cf.Pilots[0];
        Bridge.Feed(cw, [Cn(0, "START", ""), Cn(100, "BIRTH", $"F{cf.Id}-1|Maverick"), Cn(200, "TAKEOFF", $"F{cf.Id}-1"), Cn(900, "EJECT", $"F{cf.Id}-1"),
            Cn(901, "KILL", $"F{cfoe.Id}-1|F{cf.Id}-1|R-77"), Cn(902, "DEAD", $"F{cf.Id}-1|{enemy.X:0}|{enemy.Z:0}")]);
        var mav = cw.Logbook.First(c => c.Name == "Maverick"); var dm = cw.Downed.FirstOrDefault(d => d.Pilot == ~mav.Id);
        check(mav.Status == "missing" && dm != null && Sar.PilotOf(cw, dm) == mav && mav.Medals.Any(x => x.StartsWith("Purple Heart")) && mav.Book[0].Result.Contains("MIA") && cq.Pilots[slot].Status == "active",
            $"shot down over enemy territory: {mav.Name} missing, CSAR case created, Purple Heart, squadron pilot of the airfield stays ({cq.Pilots[slot].Status}) - {mav.Book[0].Result}");
        Sar.Saved(cw, dm!, "test rescue");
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
        // Warehouse reconciliation only sees weapon stock when the hook's weapon list is in the data folder (the hook writes it at DCS start): the self-test lays down its own and restores the folder afterwards
        string wsh = Path.Combine(Program.Dir, "Weapons-wsType.txt"); string? wsv = File.Exists(wsh) ? File.ReadAllText(wsh) : null;
        File.WriteAllText(wsh, string.Join("\n", fake.Select(kv => $"{kv.Key};{kv.Value.Item1.Replace(",", ";")};{kv.Value.Item2}")));
        var ab = World.FromJson(snap, m.Th);
        var af = ab.Flights.Where(f => f.Side == ab.Player && f.Status == "planned" && Sar.SqnOf(ab, f).Player && f.Takeoff > ab.Time.AddMinutes(30)).MinBy(f => f.Takeoff)!;
        foreach (var f in ab.Flights) f.Player = false;
        af.Player = true; af.Start = "cold";
        try
        {
            Mission.Fly(ab, dir);
            int at0 = (int)(ab.MissionStart - ab.MissionStart.Date).TotalSeconds;
            var wq = ab.WhStart.Where(kv => kv.Value.Keys.Any(k => k.Contains('@'))).ToList();   // the hook only reports weapon stock when its weapon list reached the data folder
            if (wq.Count == 0) check(false, "warehouse reconciliation: DCS reports no weapon stock");
            else
            {
                var (wid, w0) = wq[0]; var wo = ab.Base(wid)!; var wk = w0.Keys.First(k => k.Contains('@')); var wc = wk.Split('@')[0];
                double wf = wo.Fuel; int wa = Loadout.Stores(ab, wo).GetValueOrDefault(wc);
                Bridge.Feed(ab, [$"DCSFRONT|{ab.Mission}|START|{at0}", $"DCSFRONT|{ab.Mission}|WH|{at0 + 5}|{wid}|{(w0["fuel"] - 5) * 1000:0}|{wk.Split('@')[1]}={w0[wk] - 3}", $"DCSFRONT|{ab.Mission}|END|{at0 + 10}"]);
                check(ab.Mission == "" && af.Status == "planned" && af.Player && !af.InDcs, $"abort before takeoff: {af.Callsign} stays planned ({af.Status})");
                check(Math.Abs(wf - 5 - wo.Fuel) < 0.01 && Loadout.Stores(ab, wo).GetValueOrDefault(wc) == Math.Max(0, wa - 3) && ab.WhStart.Count == 0,
                    $"warehouse reconciliation {wo.Name}: kerosene {wf:0.#} -> {wo.Fuel:0.#} t (-5), {wc} {wa} -> {Loadout.Stores(ab, wo).GetValueOrDefault(wc)} (-3)");
            }
        }
        finally { if (wsv == null) File.Delete(wsh); else File.WriteAllText(wsh, wsv); }

        // After-action review: player flight takes off, target hit hard, one ground kill -> grade "success" with a timeline
        var db = World.FromJson(snap, m.Th); Flight? sf = null;
        foreach (var id in db.Flights.Where(f => f.Side == db.Player && f.Status == "planned" && Sar.SqnOf(db, f).Player && f.TargetKind == "obj" && f.Task != "Recon" && f.Takeoff > db.Time.AddMinutes(3)).OrderBy(f => f.Takeoff).Select(f => f.Id).Take(6).ToList())
        {
            db = World.FromJson(snap, m.Th); sf = db.Flights.First(f => f.Id == id);
            foreach (var f in db.Flights) f.Player = false;
            sf.Player = true; sf.Start = "runway";
            try { Mission.Fly(db, dir); break; } catch (ArgumentException) { sf = null; }   // airfield meanwhile closed (course of the war): next flight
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
            check(r is { Before: >= 0, Damage: >= 0 } && (r.Up == "" || r.Up.Length == 5) && (r.Land == "" || r.Land.Length == 5),
                $"structured debrief: target {r?.Before:P0} -> {r?.After:P0} (damage {r?.Damage:P0}), times: up '{r?.Up}' land '{r?.Land}'");
        }

        // Multiplayer: seats as client per the crew, AI on the rest, no Player seat
        var mp = World.FromJson(snap, m.Th); var mf = mp.Flights.First(f => f.Id == pf.Id);
        check(mp.Pkgs.Count > 0 && mp.Pkgs.All(p => ThreatModel.Stars(mp, p) is >= 1 and <= 4), $"difficulty: {mp.Pkgs.Count} packages -> {string.Join(", ", mp.Pkgs.Select(p => ThreatModel.Stars(mp, p)))} stars");
        mp.Mp = true; mf.N = mf.Alive = 2; mf.Crew = "KP";
        var mf2 = mp.Flights.Where(f => f.Side == Side.Blue && f.Status == "planned" && Sar.SqnOf(mp, f).Player && f.Id != mf.Id && f.Takeoff < mf.Takeoff.AddHours(2)).MaxBy(f => f.Takeoff);   // second flight taking off later
        if (mf2 != null) { mf2.Player = true; mf2.Crew = new string('P', mf2.N); mf2.Tot = mf2.Tot.AddMinutes(60); Routing.Retime(mf2); }   // takes off 1 h later: seat only then
        Mission.Fly(mp, dir);
        using var z = ZipFile.OpenRead(Directory.GetFiles(dir, "*.miz")[0]);
        string Entry(string n) { using var r = new StreamReader(z.GetEntry(n)!.Open()); return r.ReadToEnd(); }
        var mg = new List<object?>(); void Walk2(object? o) { if (o is not Dictionary<string, object?> d) return; if (d.ContainsKey("groupId")) mg.Add(d); else foreach (var v in d.Values) Walk2(v); }
        Walk2(Lua.Parse(Entry("mission"))["mission"]);
        var mu = Lua.Tabs(Lua.Get(mg.First(g => Lua.Get(g, "name") as string == $"F{mf.Id} {mf.Callsign}"), "units")).Select(u => Lua.Str(u, "skill")).ToList();
        check(mu.Count == 2 && mu[0] is not ("Client" or "Player") && mu[1] == "Client" && !Entry("mission").Contains("\"Player\"") && Entry("l10n/DEFAULT/DcsFrontData.lua").Contains("[\"mp\"] = true"),
            $"multiplayer: crew KP -> aircraft 1 AI ({mu.FirstOrDefault()}), aircraft 2 client seat");
        var load = Path.Combine(Mission.CmdDir, "load.miz");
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
        check(mp.Mission == "" && File.Exists(Path.Combine(Mission.CmdDir, "ende.lua")) && mf.Status != "cancelled" && (mf2 == null || mf2.Status == "cancelled" && mf2.Result == "Player did not take off"),
            $"multiplayer: all players landed -> mission evaluated, AI wingman keeps flying ({mf.Status}), empty flight back to the squadron ({mf2?.Status})");
    }
}
