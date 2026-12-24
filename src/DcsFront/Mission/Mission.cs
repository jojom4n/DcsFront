using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DcsFront;

/// Mission generation: the context one mission build shares (ids, groups,
/// spawn schedule, notes) and the small json helpers every writer uses.

    internal sealed class Ctx(World w, Flight f, DateTime t0)
    {
        public readonly World W = w;
        public Flight F = f;                                                // player flight currently being built (multiplayer: one after the other)
        public List<Flight> Mine = [f];                                     // all player flights of the mission
        public readonly DateTime T0 = t0;
        public int Gid, Uid;
        public readonly List<(Side S, string Country, string Cat, Dictionary<string, object?> G)> Groups = [];
        public readonly Dictionary<string, int> Gids = [];                 // "F12", "U5", "O7", "C9" -> groupId (targets for AI tasks)
        public List<(string Name, double X, double Z, double Alt, DateTime T)> Wps = [];            // route of F as in DCS (WP 0 = start)
        public readonly List<string> Notes = [];
        public List<Flight> Ai = [];                                        // AI flights in the mission
        public readonly List<object?> Trains = [];                          // freight trains the script puts on tracks
        public readonly List<object?> Spawn = [];                           // schedule: groups the script spawns in the bubble around the player
        public readonly List<object?> Smoke = [], Craters = [];             // smoke (burning wrecks, depots, combat at the front), runway craters
        public string? Awacs;
        public int Cv;                                                      // unitId of the carrier (take-off/landing via linkUnit)
        public readonly Dictionary<string, List<(string T, P P)>> Elems = [];   // target elements per site/installation at their place in the mission (target sheet)
        public readonly List<Dictionary<string, object?>> Seats = [];      // crew seats of F (cartridge)
        public double Sec(DateTime t) => Math.Round((t - T0).TotalSeconds);
        /// schedule entry: appears as soon as its scheduled position is closer than r to the player (dep = target that appears with it).
        public Dictionary<string, object?> Dyn(string country, string cat, Dictionary<string, object?> g, string key, double r, string? dep = null)
        {
            var e = Mission.D(("n", g["name"]), ("k", key), ("c", Mission.Countries[country]), ("cat", cat switch { "plane" => 0, "helicopter" => 1, "ship" => 3, _ => 2 }), ("r", Math.Round(r)), ("dep", dep), ("g", g));
            Spawn.Add(e);
            return e;
        }
        public void Add(Side s, string country, string cat, Dictionary<string, object?> g)
        {
            if (g.GetValueOrDefault("route") is Dictionary<string, object?> r && r.GetValueOrDefault("points") is List<object?> { Count: > 0 } p && p[0] is Dictionary<string, object?> first)
                first["ETA_locked"] = true;                                 // mission editor: first waypoint = start time, locked (otherwise "no waypoints with a locked time")
            Groups.Add((s, country, cat, g));
        }
    }

/// Mission generator: the taken-over flight + everything relevant along its route as a .miz (mission editor format, version 20).
/// Names for the return channel (Bridge): flight "F{id} Callsign", aircraft "F{id}-n", unit "U{id}-n", site "O{id}-n-r|l|x"
/// (radar/launcher/other), building "O{id}-k/number", convoy "C{id}-k/number", parked aircraft "Q{squadron}-k".
static class Mission
{
    public static string Dir => Program.Dev != null ? Path.Combine(Program.Dev, "Missions") : Path.Combine(Program.SavedGames, "Missions", "Campaign");

    // bubble around the player (calibration buttons): schedule window h, air 100 NM, ground 40 NM, cap on active units (performance test in DCS)
    internal const int Window = 8;
    internal const double AirR = 185200, MidR = 111120, HeloR = 55560, GroundR = 55560;   // 100 / 60 / 30 / 30 NM
    internal static readonly int[] MaxGround = [150, 300, 500], MaxAir = [24, 40, 64];    // simultaneously in DCS per performance level (World.Perf): vehicles/ships, AI aircraft
    /// DCS country ids (Scripts\Database\db_countries.lua)
    internal static readonly Dictionary<string, int> Countries = new() { ["Russia"] = 0, ["USA"] = 2, ["Georgia"] = 16, ["Iran"] = 34, ["Oman"] = 73, ["United Arab Emirates"] = 74, ["Syria"] = 47, ["Israel"] = 15, ["Turkey"] = 3, ["Jordan"] = 59, ["UK"] = 4 };
    /// All DCS country ids (Scripts\Database\db_countries.lua): the editor lists as neutrals those that stand in no coalition.
    internal static readonly int[] AllCountryIds = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31, 32, 33, 34, 35, 36, 37, 38, 39, 40, 41, 42, 43, 44, 45, 46, 47, 48, 49, 50, 51, 52, 53, 54, 55, 56, 57, 58, 59, 60, 61, 62, 63, 64, 65, 66, 67, 68, 69, 70, 71, 72, 73, 74, 75, 76, 77, 78, 79, 80, 81, 82, 83, 84, 85, 86, 87, 88, 89, 90, 91, 92];
    internal static readonly Dictionary<string, string> TplCountry = new() { ["RU"] = "Russia", ["GE"] = "Georgia", ["IR"] = "Iran", ["AE"] = "United Arab Emirates", ["SY"] = "Syria", ["IL"] = "Israel", ["TR"] = "Turkey", ["JO"] = "Jordan" };
    public static readonly string[] Skill = ["Average", "Good", "High", "Excellent"];
    internal static string Cat(string type) => Airframe.Helo(type) ? "helicopter" : "plane";
    internal static double Above(string type) => Airframe.Helo(type) ? 100 : 500;          // appearing in the air: above the terrain


    internal static Dictionary<string, object?> D(params (string K, object? V)[] kv) { var d = new Dictionary<string, object?>(); foreach (var (k, v) in kv) d[k] = v; return d; }
    internal static List<object?> L(params object?[] items) => [.. items];

    /// Build the mission for the taken-over flight; fast-forward to the mission start beforehand. Old campaign missions in the folder are deleted.
    public static object Fly(World w, string? dir = null)
    {
        if (w.Mission != "") throw new InvalidOperationException("A DCS mission is already running – end it first");
        var mine = w.Flights.Where(f => f.Player && !f.Done).Take(w.Mp ? 16 : 1).ToList();      // multiplayer: all chosen flights in one mission
        if (mine.Count == 0) throw new ArgumentException("Take over a flight first");
        w.LastSeen = SeenSnapshot.Take(w);                         // baseline for "since your last sortie"; the next Fly replaces it
        var starts = mine.ToDictionary(f => f, f => f.Status == "planned" ? Fit(f, f.Start, w.Time) : "air start");   // too tight for a cold start: next faster start type
        var late = mine.Where(m => m.Status == "planned" && starts[m] != m.Start)
            .Select(m => $"{m.Callsign}: takeoff {m.Takeoff:HH:mm} – too late for a {m.Start} start, {starts[m]} instead (move the TOT for more time).").ToList();
        DateTime T(Flight f) => StartAt(f, starts[f], w.Time);
        var t0 = mine.Min(T);                                             // the mission begins with the earliest flight
        if (t0 < w.Time) t0 = w.Time;
        t0 = t0.AddTicks(-(t0.Ticks % TimeSpan.TicksPerMinute));
        foreach (var m in mine) m.InDcs = true;                           // when fast-forwarding, do not keep flying abstractly
        try { War.Advance(w, t0); } finally { foreach (var m in mine) m.InDcs = false; }
        foreach (var m in mine)
        {
            if (m.Done || m.Status == "cancelled") throw new ArgumentException($"{m.Callsign} has been cancelled in the meantime: " + m.Result);
            if (starts[m] == "air start" && T(m) > t0.AddMinutes(10)) starts[m] = "cold";   // starts clearly later: waits at the place
            if (m.Status == "planned" && !FlightOps.Launch(w, m)) throw new ArgumentException($"{m.Callsign} cannot launch: " + m.Result);
        }
        var f = mine[0];

        // schedule for 8 h: AI flights that come near the player route at air-bubble distance, ground troops/sites/convoy in the area.
        // The mission script spawns them only in the bubble around the player (DCS reports SPAWN/OUT); until then the campaign computes them abstractly.
        var x = new Ctx(w, f, t0) { Mine = mine };
        x.Notes.AddRange(late);
        var lines = mine.Select(m => m.Route.Select(r => new P(r.X, r.Z)).ToList()).ToList();
        var end = t0.AddHours(Window);
        double Near(Flight c)
        {
            double m = double.MaxValue;
            for (var t = t0; t <= end; t = t.AddMinutes(3))
                if (t >= c.Takeoff && t <= c.Land) { var a = Routing.PosAt(c, t); foreach (var o in mine) { var b = Routing.PosAt(o, t); m = Math.Min(m, Geo.Dist(a.X, a.Z, b.X, b.Z)); } }
            return m;
        }
        var ai = w.Flights.Where(c => !mine.Contains(c) && !c.Done && c.Status != "cancelled" && c.Land > t0.AddMinutes(10) && c.Takeoff < end)
            .Select(c => (c, d: Near(c))).Select(t => (t.c, t.d, p: mine.Any(m => m.Pkg == t.c.Pkg) ? 0 : t.c.Side == f.Side && t.c.Task is "AWACS" or "Tanker" ? 1
                : t.c.Side != f.Side && t.c.Task is "CAP" or "Sweep" or "Escort" && t.d < AirR ? 2 : t.d < AirR ? 3 : 9))
            .Where(t => t.p < 9).OrderBy(t => t.p).ThenBy(t => t.d).Take(80).Select(t => t.c).ToList();
        x.Ai = ai;

        var hot = ai.Concat(mine).Where(c => c.Target >= 0).Select(c => (c.TargetKind, c.Target)).ToHashSet();
        double Dist(double px, double pz) { var p = new P(px, pz); double m = double.MaxValue; foreach (var line in lines) for (int i = 1; i < line.Count; i++) m = Math.Min(m, Geo.SegDist(p, line[i - 1], line[i])); return m; }
        var units = w.Units.Where(u => Dist(u.X, u.Z) < GroundR + 25000 || hot.Contains(("unit", u.Id)) || hot.Contains(("node", u.Node))).ToList();
        var sites = w.Objs.Where(o => o.Kind is OK.Sam or OK.Ewr or OK.Tel && o.Health > 0.3 && (Dist(o.X, o.Z) < GroundR + 25000 + (o.Kind == OK.Sam ? o.Range : 0) || hot.Contains(("obj", o.Id)))).ToList();
        var objs = w.Objs.Where(o => Scenario.Statics.ContainsKey(o.Kind) && !(o.Kind == OK.Airbase && o.BaseId <= 0) && (Dist(o.X, o.Z) < 25000 || hot.Contains(("obj", o.Id)))).ToList();
        var convoys = w.Convoys.Where(c => Dist(c.X, c.Z) < GroundR + 25000 + FrontGeo.NavyRange(c) || hot.Contains(("convoy", c.Id))).ToList();
        var parked = w.Objs.Where(o => o.Kind == OK.Airbase && o.Side != f.Side && hot.Contains(("obj", o.Id))).ToList();

        foreach (var m in mine) x.Gids[$"F{m.Id}"] = ++x.Gid;
        MissionAir.Carrier(x);
        var pages = new List<Page>();
        foreach (var m in mine)                                           // per player flight: group, briefing, kneeboard, cartridge
        {
            x.F = m; x.Wps = []; x.Seats.Clear();
            var (hb, st) = MissionTasks.Player(x, starts[m]);
            var (brief, task, card, data, lineup) = MissionBrief.Brief(x, st, hb);
            string? dn = null, dtc = null;
            if (MissionDtc.DtcTypes.Contains(m.Type))
            {
                dn = pages.Any(o => o.DtcName != null) ? $"Campaign-F{m.Id}" : "Campaign";       // ponytail: further flights with a cartridge get their own name, not yet proven in DCS
                if (MissionDtc.Dtc(x, dn) is { } dj)
                {
                    dtc = dj;
                    foreach (var u in x.Seats) u["DTC"] = D(("AutoLoad", true), ("Cartridges", L(D(("name", dn), ("default", true)))));
                }
            }
            pages.Add(new(m, hb, st, brief, task, card, data, lineup, MissionBrief.MapPage(x), dn, dtc));
        }
        x.F = f;
        Build(x, ai, units, sites, convoys);
        MissionComms.Facs(x);
        int li = 0;
        foreach (var p in FrontGeo.Line(w).Where(p => Dist(p.X, p.Z) < GroundR + 25000)) MissionGround.Post(x, p, ++li);
        foreach (var o in objs) MissionGround.Buildings(x, o);
        foreach (var o in parked) MissionGround.Parked(x, o);

        // traces of the war: wrecks (stay where they are), smoke, runway craters on damaged places (not at your own start place)
        int wi = 0;
        foreach (var k in w.Wrecks.Where(k => Dist(k.X, k.Z) < GroundR && !k.Type.Contains("manpad")).TakeLast(50))
            x.Add(k.Side, k.Side == Side.Red ? w.S.RedC : w.S.BlueC, "static", MissionGround.Static(x, $"W{++wi}", k.Type, MissionGround.StaticCat(k.Type), new P(k.X, k.Z), k.Hdg * Math.PI / 180, true, false));
        foreach (var k in w.Wrecks.Where(k => k.T > t0.AddHours(-3) && Dist(k.X, k.Z) < GroundR).TakeLast(8)) x.Smoke.Add(D(("x", Math.Round(k.X)), ("z", Math.Round(k.Z)), ("p", 1)));
        foreach (var o in w.Objs.Where(o => o.Kind is OK.Depot or OK.Factory or OK.Port && o.Health < 0.5 && Dist(o.X, o.Z) < GroundR).Take(4))
            x.Smoke.Add(D(("x", Math.Round(o.X)), ("z", Math.Round(o.Z)), ("p", o.Health < 0.25 ? 3 : 6)));
        foreach (var a in w.Axes.Where(a => a.Op == "attack"))
            if (FrontGeo.Front(w, a) is var (rf, bf))
                foreach (var n in new[] { w.Nodes[rf], w.Nodes[bf] }.Where(n => Dist(n.X, n.Z) < GroundR)) x.Smoke.Add(D(("x", Math.Round(n.X + 800)), ("z", Math.Round(n.Z)), ("p", 7)));
        foreach (var o in w.Objs.Where(o => o.Kind == OK.Airbase && o.BaseId > 0 && o.P("Runway") < 0.7 && !pages.Any(pg => pg.Home.Id == o.BaseId) && Dist(o.X, o.Z) < GroundR + 50000))
        {
            var b = w.Th.Bases.First(b => b.Id == o.BaseId);
            int n = Math.Min(5, (int)Math.Ceiling((0.7 - o.P("Runway")) * 8));
            for (int i = 0; i < n; i++) { var p = Geo.Move(new P(b.X, b.Z), b.RwyHdg, (i - (n - 1) / 2.0) * 300); x.Craters.Add(D(("x", Math.Round(p.X)), ("z", Math.Round(p.Z)))); }
        }
        x.Awacs = w.Flights.FirstOrDefault(c => c.Side == f.Side && c.Task == "AWACS" && !c.Done && c.Status != "cancelled" && c.Land > t0)?.Callsign;

        var token = Guid.NewGuid().ToString("N")[..10];
        dir ??= Dir;
        Directory.CreateDirectory(dir);
        foreach (var old in Directory.GetFiles(dir, "*.miz")) File.Delete(old);      // keep only the current campaign mission
        var path = Path.Combine(dir, $"Campaign {t0:yyyy-MM-dd HHmm} {f.Callsign}{(mine.Count > 1 ? $" +{mine.Count - 1}" : "")}.miz");
        WriteMiz(x, token, path, pages);
        using (var zip = ZipFile.OpenRead(path))
            w.MissionKneeboard = [.. zip.Entries.Where(e => e.FullName.StartsWith("KNEEBOARD/IMAGES/", StringComparison.Ordinal)).Select(e => e.FullName).OrderBy(n => n, StringComparer.Ordinal)];

        foreach (var m in mine) m.InDcs = true;                           // schedule groups only once SPAWN comes from DCS
        foreach (var o in objs) o.InDcs = true;
        (w.MissionGids, w.MissionGid, w.MissionUid, w.MissionSeq, w.MissionMsg) = (x.Gids, x.Gid, x.Uid, 0, t0);
        Cmds(true);
        w.Mission = token; w.MissionStart = t0; w.MissionLive = false; w.MissionFile = path; w.Speed = 0;
        w.DcsNotes.Clear(); w.Debrief.Clear(); w.Sorties.Clear(); w.MapEvents.Clear();
        foreach (var pf in w.Flights.Where(x => mine.Any(m => m.Pkg == x.Pkg)))   // debrief: state of the targets of the player packages beforehand
            w.DcsNotes.Add($"tgt:F{pf.Id}={(Loadout.TgtState(w, pf) ?? -1).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)}");
        foreach (var c in mine.Concat(ai)) for (int n = 1; n <= c.Pilots.Count; n++) w.DcsNotes.Add($"pilot:F{c.Id}-{n}={c.Pilots[n - 1]}");
        foreach (var pg in pages.Where(pg => pg.Start == "air start")) for (int n = 1; n <= pg.F.Alive; n++) w.DcsNotes.Add($"takeoff:F{pg.F.Id}-{n}");
        if (w.Mp) Cmd("load.miz", path);                                  // multiplayer: the hook loads the mission onto the running server
        w.Log(w.Player, "dcs", $"DCS mission created: {Path.GetFileName(path)} – start {t0:HH:mm}{(mine.Count > 1 ? $", {mine.Count} player flights" : "")}, schedule {Window} h: {ai.Count} flights, {units.Count} units, {sites.Count} sites, {convoys.Count} transports. Load it in DCS and fly.");
        return new { File = path, Start = t0, x.Notes, Flights = ai.Count, Units = units.Count, Sites = sites.Count };
    }

    /// Mission start for a flight per start type
    internal static DateTime StartAt(Flight f, string start, DateTime now) => start switch
    {
        "cold" => f.Takeoff.AddMinutes(-25), "hot" => f.Takeoff.AddMinutes(-10), "runway" => f.Takeoff.AddMinutes(-2),
        _ => f.Status == "planned" ? f.Takeoff.AddMinutes(8) : now,
    };

    /// Start type for which the time to start still suffices (cold 25 min, hot 10, runway 2), otherwise the next faster one
    public static string Fit(Flight f, string start, DateTime now) =>
        new[] { "cold", "hot", "runway", "air start" }.SkipWhile(s => s != start).FirstOrDefault(s => s == "air start" || StartAt(f, s, now) >= now) ?? "air start";

    /// Build schedule groups. Group ids in advance, because escort and attack refer to them.
    internal static void Build(Ctx x, List<Flight> ai, List<Unit> units, List<Obj> sites, List<Convoy> convoys)
    {
        foreach (var k in ai.Select(c => $"F{c.Id}").Concat(units.Select(u => $"U{u.Id}")).Concat(sites.Select(o => $"O{o.Id}")).Concat(convoys.Select(c => $"C{c.Id}")))
            if (!x.Gids.ContainsKey(k)) x.Gids[k] = ++x.Gid;
        foreach (var c in ai) MissionAir.AiFlight(x, c);
        foreach (var u in units) MissionGround.Ground(x, u);
        foreach (var o in sites) MissionGround.Site(x, o);
        foreach (var c in convoys) MissionGround.Convoy(x, c);
    }

    // ---------- live commands (hook) ----------
    // The app drops Lua commands in %TEMP%\DcsFront-Cmd, the hook Saved Games\DCS\Scripts\Hooks\DcsFrontHook.lua executes them in the mission script
    // (DCSFRONT.cmd). Without the hook it stays at the schedule from the .miz; after 5 min without acknowledgement (CMD) the app no longer drops anything.

    public static string CmdDir = Program.Dev != null ? Path.Combine(Program.Dev, "Cmd") : Path.Combine(Path.GetTempPath(), "DcsFront-Cmd");
    public static void Cmds(bool clear)
    {
        Directory.CreateDirectory(CmdDir);
        if (clear) foreach (var f in Directory.GetFiles(CmdDir)) File.Delete(f);
    }
    /// Command to the hook: name.lua runs in the mission script, load.miz contains the path of the mission the server should load.
    public static void Cmd(string name, string code)
    {
        Cmds(false);
        var file = Path.Combine(CmdDir, name);
        File.WriteAllText(file + ".tmp", code);
        File.Move(file + ".tmp", file, true);
    }

    /// Every minute (T from DCS): push in new flights, units, sites and transports near the player, remove finished ones.
    public static void Sync(World w)
    {
        var mine = w.Flights.Where(f => f.Player && f.InDcs).ToList();
        if (w.Mission == "" || !w.MissionLive || mine.Count == 0) return;
        var pf = mine[0];
        if (w.MissionSeq > 0 && w.Time > w.MissionStart.AddMinutes(5) && !w.DcsNotes.Contains("hook")) return;
        var x = new Ctx(w, pf, w.MissionStart) { Mine = mine, Gid = w.MissionGid, Uid = w.MissionUid };
        foreach (var (k, v) in w.MissionGids) x.Gids[k] = v;
        bool New(string k) => !x.Gids.ContainsKey(k);
        double Me(double px, double pz) => mine.Min(m => Geo.Dist(px, pz, m.X, m.Z));
        var ai = w.Flights.Where(c => !c.Done && c.Status != "cancelled" && New($"F{c.Id}") && c.Takeoff < w.Time.AddHours(1) && c.Land > w.Time.AddMinutes(10)
            && c.Route.Any(r => Me(r.X, r.Z) < AirR + 50000)).ToList();
        var units = w.Units.Where(u => New($"U{u.Id}") && Me(u.X, u.Z) < GroundR + 25000).ToList();
        var sites = w.Objs.Where(o => o.Kind is OK.Sam or OK.Ewr or OK.Tel && o.Health > 0.3 && New($"O{o.Id}") && Me(o.X, o.Z) < GroundR + 25000 + (o.Kind == OK.Sam ? o.Range : 0)).ToList();
        var convoys = w.Convoys.Where(c => New($"C{c.Id}") && Me(c.X, c.Z) < GroundR + 25000 + FrontGeo.NavyRange(c)).ToList();
        Build(x, ai, units, sites, convoys);
        MissionComms.Facs(x);
        foreach (var t in x.Trains.Cast<Dictionary<string, object?>>())
            if (x.Spawn.Cast<Dictionary<string, object?>>().FirstOrDefault(e => Equals(e["n"], t["g"])) is { } e) e["train"] = t;
        bool Gone(string k) => int.Parse(k[1..]) is var id && k[0] switch
        {
            'F' => w.Flights.FirstOrDefault(f => f.Id == id) is not { Done: false } f || f.Status == "cancelled",
            'U' => !w.Units.Any(u => u.Id == id),
            'L' => false,                                               // base: stays until the end of the mission
            'O' => w.Objs.FirstOrDefault(o => o.Id == id) is not { Health: >= 0.3 },
            _ => !w.Convoys.Any(c => c.Id == id),
        };
        var del = w.MissionGids.Keys.Where(k => !mine.Any(m => k == $"F{m.Id}") && !w.DcsNotes.Contains("del:" + k) && Gone(k)).ToList();
        var msg = w.Events.Where(e => e.T > w.MissionMsg && (e.Side == pf.Side || e.Side == Side.None) && e.Kind is "front" or "supply" or "situation")   // situation on the radio
            .TakeLast(3).Select(e => (object?)$"SITREP {e.T:HH:mm}: {e.Text}").ToList();
        if (w.MissionSeq > 0 && x.Spawn.Count == 0 && del.Count == 0 && msg.Count == 0) return;
        (w.MissionGids, w.MissionGid, w.MissionUid, w.MissionMsg) = (x.Gids, x.Gid, x.Uid, w.Time);
        w.DcsNotes.AddRange(del.Select(k => "del:" + k));
        foreach (var c in ai) for (int n = 1; n <= c.Pilots.Count; n++) w.DcsNotes.Add($"pilot:F{c.Id}-{n}={c.Pilots[n - 1]}");
        var code = Lua.Write("DCSFRONT_CMD", D(("seq", ++w.MissionSeq), ("add", x.Spawn), ("del", del.Cast<object?>().ToList()), ("msg", msg)))
            + $"if DCSFRONT and DCSFRONT.token == {Lua.Quote(w.Mission)} and DCSFRONT.cmd then DCSFRONT.cmd(DCSFRONT_CMD) end\n";
        Cmd($"{w.MissionSeq:00000}.lua", code);
    }

    public static string Role(string type)
    {
        var t = type.ToLowerInvariant();
        return t.Contains(" ln") || t.Contains("_ln") || t.Contains("volhov") ? "l"
            : t.Contains(" sr") || t.Contains(" tr") || t.Contains(" str") || t.Contains("radar") || t.Contains("ewr") || t is "fps-117" or "hawk cwar" or "tor 9a331" or "snr_75v" ? "r" : "x";
    }

    internal static string[] Keys => MissionGround.Splash == null ? ["ResKey_1", "ResKey_2"] : ["ResKey_1", "ResKey_2", "ResKey_3"];

    /// Top-level entries `theatre` + `options`: the mission editor writes them into every mission, the MP server rejects
    /// the file without them (SP ignores them). Options = fixed minimal block (campaign = realistic: fuel/weapons),
    /// aircraft-dependent sections (VR/Graphics/Sound) are set by the editor on the first save.
    internal const string Options = """
options =
{
    ["playerName"] = "DcsFront",
    ["miscellaneous"] =
    {
        ["chat_window_at_start"] = true,
        ["f11_free_camera"] = true,
        ["f10_awacs"] = true,
        ["accidental_failures"] = false,
        ["autologin"] = true,
        ["f5_nearest_ac"] = true,
        ["launcher"] = true,
    }, -- end of ["miscellaneous"]
    ["difficulty"] =
    {
        ["fuel"] = true,
        ["map"] = true,
        ["weapons"] = true,
        ["permitCrash"] = true,
        ["immortal"] = false,
        ["birds"] = 0,
        ["reports"] = true,
        ["easyFlight"] = false,
        ["tips"] = true,
        ["labels"] = 4,
        ["units"] = "metric",
    }, -- end of ["difficulty"]
    ["format"] = 1,
}
""";

    internal static void WriteMiz(Ctx x, string token, string path, List<Page> pages)
    {
        var splash = MissionGround.Splash;
        if (splash == null && Program.Opt("Splash")) x.W.Log(x.W.Player, "ato", $"Splash Damage script missing ({Path.Combine(Program.Dir, "scripts")}\\Splash_Damage_*.lua) – mission built without it.");
        var mine = pages.Select(pg => pg.F).ToList();
        var tmp = path + ".tmp";
        using (var zip = ZipFile.Open(tmp, ZipArchiveMode.Create))
        {
            void Put(string name, byte[] data) { using var s = zip.CreateEntry(name).Open(); s.Write(data); }
            void Text(string name, string s) => Put(name, new UTF8Encoding(false).GetBytes(s));
            Text("mission", Lua.Write("mission", MissionEnv.MissionNode(x, pages[0].Home)));
            Text("warehouses", Lua.Write("warehouses", MissionEnv.Warehouses(x.W, MissionEnv.Demand(x), MissionEnv.WsMap())));
            Text("l10n/DEFAULT/dictionary", Lua.Write("dictionary", D(("DictKey_descriptionText_1", pages[0].Brief), ("DictKey_descriptionBlueTask_2", string.Join("\n\n", pages.Select(pg => pg.Task))),
                ("DictKey_descriptionRedTask_3", ""), ("DictKey_descriptionNeutralsTask_5", ""), ("DictKey_sortie_4", string.Join(", ", mine.Select(m => $"{m.Callsign} – {m.Task}"))))));
            var res = D(("ResKey_1", "DcsFrontData.lua"), ("ResKey_2", "DcsFront.lua"));
            if (splash != null) { res["ResKey_3"] = Path.GetFileName(splash); Put("l10n/DEFAULT/" + Path.GetFileName(splash), File.ReadAllBytes(splash)); }
            Text("l10n/DEFAULT/mapResource", Lua.Write("mapResource", res));
            Text("theatre", x.W.Th.Map.Id);
            Text("options", Options);
            var gone = x.W.Objs.Where(o => o.Kind == OK.Bridge && o.Health < 0.3).Select(o => (object?)D(("x", Math.Round(o.X)), ("z", Math.Round(o.Z)))).ToArray();
            Text("l10n/DEFAULT/DcsFrontData.lua", Lua.Write("DCSFRONT", D(("token", token), ("bridges", L(gone)), ("trains", x.Trains),   // blow up destroyed bridges, put trains on the track
                    ("player", $"F{mine[0].Id}-1"), ("max", MaxGround[Math.Clamp(x.W.Perf, 0, 2)]), ("maxAir", MaxAir[Math.Clamp(x.W.Perf, 0, 2)]), ("spawn", x.Spawn),                                              // schedule + bubble
                    ("side", mine[0].Side == Side.Red ? 1 : 2), ("mp", x.W.Mp),
                    ("jam", L([.. x.W.Flights.Where(f => f.Task == "Jammer" && x.Gids.ContainsKey($"F{f.Id}")).Select(f => (object?)D(("n", MissionTasks.Gn(f)), ("s", f.Side == Side.Red ? 1 : 2)))])),   // jammers: IADS only sees within burn-through
                    ("homes", pages.ToDictionary(pg => $"F{pg.F.Id}", pg => (object?)D(("ad", pg.Home.Id), ("x", Math.Round(pg.Home.X)), ("z", Math.Round(pg.Home.Z)), ("c", Countries[Sar.SqnOf(x.W, pg.F).Country])))),   // multiplayer: AI flies abandoned aircraft home
                    ("awacs", x.Awacs), ("smoke", x.Smoke), ("craters", x.Craters),
                    ("wh", x.W.WhStart.ToDictionary(kv => kv.Key, kv => (object?)L([.. kv.Value.Keys.Where(k => k.Contains('@')).Select(k => (object?)L([.. k.Split('@')[1].Split(',').Select(s => (object?)int.Parse(s))]))]))))));   // base stock for reporting back
            Text("l10n/DEFAULT/DcsFront.lua", Lua.MissionScript());
            if (x.W.Report.Count > 0) Put("KNEEBOARD/IMAGES/Campaign-0-Situation.png", MissionBrief.TextPage(x.W.Report));
            for (int i = 0; i < pages.Count; i++)                                // several flights: pages with callsigns, all see all
            {
                var pre = pages.Count == 1 ? "Campaign" : $"Campaign-{i + 1} {pages[i].F.Callsign}";
                Put($"KNEEBOARD/IMAGES/{pre}-1-Mission.png", MissionBrief.TextPage(pages[i].Card));
                Put($"KNEEBOARD/IMAGES/{pre}-2-Map.png", pages[i].Map);
                Put($"KNEEBOARD/IMAGES/{pre}-3-Data.png", MissionBrief.TextPage(pages[i].Data));
                Put($"KNEEBOARD/IMAGES/{pre}-4-Lineup.png", MissionBrief.TextPage(pages[i].Lineup));
                if (MissionBrief.TargetPage(x, pages[i].F) is { } tp) Put($"KNEEBOARD/IMAGES/{pre}-5-Target.png", tp);
                if (pages[i].Dtc != null) Text($"DTC/{pages[i].DtcName}.dtc", pages[i].Dtc!);   // cartridge as from the mission editor (unit.DTC refers to it)
            }
        }
        File.Move(tmp, path, true);
    }
}
