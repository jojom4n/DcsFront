using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace DcsFront;

/// Engine host: clock, saving, local web server (localhost only, no admin rights) with fog of war.
static class Web
{
    public static World W = null!;
    public static readonly object L = new();
    static DateTime lastSave = DateTime.UtcNow;
    static double acc;
    static DateTime skip;                       // "+1 h": scrub ahead at 1024× instead of jumping (the map stays smooth)
    public static string SaveFile => Path.Combine(Program.Dir, "saves", "dcsfront.json");
    /// Newest save on disk (an archive counts too): "Continue" after startup takes that one, not just dcsfront.json
    static string NewestSave()
    {
        var d = Path.GetDirectoryName(SaveFile)!;
        var f = Directory.Exists(d) ? Directory.GetFiles(d, "dcsfront*.json").MaxBy(File.GetLastWriteTime) : null;
        return f == null ? "" : Path.GetFileName(f);
    }
    static readonly byte[] Blank = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");   // transparent 1×1 px: background used when no campaign is running
    static readonly string WebDir = Path.Combine(AppContext.BaseDirectory, "web");
    public static readonly int[] Speeds = [0, 1, 2, 4, 8, 16, 32, 64, 256, 1024];
    static int Port, Lan;                       // Lan: port for players on the network (0 = nobody invited)
    static readonly string Code = Random.Shared.Next(100000, 1000000).ToString();
    static readonly Dictionary<string, DateTime> Online = [];
    static string[] Ips = [];

    public static int Serve(int port)
    {
        var http = new HttpListener();
        http.Prefixes.Add($"http://localhost:{port}/");
        Port = port;
        try { http.Start(); }
        catch (HttpListenerException)
        {
            try       // already running? Same version: just open the surface. Older version: no takeover (stale web UI).
            {
                using var hc = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
                var staticJson = hc.GetStringAsync($"http://localhost:{port}/api/static").Result;
                if (staticJson.Contains("\"Lon0\"")) { Open(port); return 0; }
                if (staticJson.Contains("\"Speeds\""))
                {
                    Console.WriteLine($"An older DcsFront instance is still running on port {port} and would serve an outdated UI. Close its console window and start DcsFront again.");
                    Console.ReadLine();
                    return 1;
                }
            }
            catch { }
            Console.WriteLine($"Port {port} is in use by another program – DcsFront cannot start. Press Enter to close.");
            Console.ReadLine();
            return 1;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(SaveFile)!);
        W = null!;                                              // no auto-load of the last save: startup always shows the main menu, the war comes in through "Load save"
        AppDomain.CurrentDomain.ProcessExit += (_, _) => { lock (L) Save(); };
        new Thread(Clock) { IsBackground = true }.Start();
        Bridge.Start();
        Console.Title = "DcsFront";
        Console.WriteLine($"DcsFront is running: http://localhost:{port}/  (close this window to quit, progress is saved)");
        Open(port);
        while (true)
        {
            var ctx = http.GetContext();
            ThreadPool.QueueUserWorkItem(_ => Handle(ctx));
        }
    }

    static void Open(int port) { if (Program.Dev == null) Process.Start(new ProcessStartInfo($"http://localhost:{port}/") { UseShellExecute = true }); }

    /// Load a save; if it is broken (e.g. crash while writing), take the backup and move the broken one aside.
    public static World? Load(string? file = null)
    {
        file ??= SaveFile;
        foreach (var f in new[] { file, file + ".bak" })
            try { if (File.Exists(f)) { var w = World.FromJson(File.ReadAllText(f)); OrbatBuild.Upgrade(w); if (f != file && File.Exists(file)) File.Move(file, file + ".broken", true); return w; } }
            catch (Exception e) { Console.WriteLine($"Save {Path.GetFileName(f)} is unreadable ({e.Message})."); }
        return null;
    }

    public static void Save()
    {
        if (W == null) return;
        var tmp = SaveFile + ".tmp";
        File.WriteAllText(tmp, W.ToJson());
        if (File.Exists(SaveFile)) File.Copy(SaveFile, SaveFile + ".bak", true);
        File.Move(tmp, SaveFile, true);
        lastSave = DateTime.UtcNow;
    }

    /// A running war stays in the archive (before "New" and "Load")
    static void Archive() { if (File.Exists(SaveFile)) File.Copy(SaveFile, Path.Combine(Path.GetDirectoryName(SaveFile)!, $"dcsfront-{DateTime.Now:yyyy-MM-dd-HHmmss}.json"), true); }

    /// Clock rate for clock and map: DCS mission 0 (Bridge drives it, the map computes at 1×), scrubbing 1024×, otherwise as chosen
    static double Rate(World w) => w.Mission != "" ? 0 : skip > w.Time ? 1024 : w.Speed;

    static void Clock()
    {
        var sw = Stopwatch.StartNew();
        double last = 0;
        while (true)
        {
            Thread.Sleep(100);
            double now = sw.Elapsed.TotalSeconds, dt = now - last;
            last = now;
            lock (L)
            {
                if (W == null) continue;
                double speed = Rate(W);                                  // during a DCS mission Bridge drives the clock (DCS time)
                acc += dt * speed;
                for (int n = 0; acc >= 60 && n < 300; n++) { War.Advance(W, W.Time.AddMinutes(1)); acc -= 60; }
                if (acc >= 60) acc = 0;
                if ((DateTime.UtcNow - lastSave).TotalSeconds > 60) Save();
            }
        }
    }

    // ---------- HTTP ----------

    static void Handle(HttpListenerContext c)
    {
        var res = c.Response;
        try
        {
            var path = c.Request.Url!.AbsolutePath;
            if (!c.Request.IsLocal) { res.StatusCode = 403; res.Close(); return; }        // players reach us only through the Lan proxy
            string? you = null;
            if (c.Request.Headers["X-Dcsfront-Remote"] != null && path.StartsWith("/api/"))   // players: name + code of the host
            {
                you = Regex.Replace(Uri.UnescapeDataString(c.Request.Headers["X-Who"] ?? ""), @"[^\p{L}\p{N} _.-]", "").Trim();
                if (you.Length > 16) you = you[..16];
                if (you == "" || c.Request.Headers["X-Code"] != Code) { res.StatusCode = 403; Send(res, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("Join with your name and the host's code")); return; }
            }
            if (path.StartsWith("/api/"))
            {
                string body = c.Request.HasEntityBody ? new StreamReader(c.Request.InputStream, Encoding.UTF8).ReadToEnd() : "{}";
                var j = JsonNode.Parse(body.Length == 0 ? "{}" : body)!;
                string json;                                            // serialize inside the lock: View() is lazy, the clock mutates the lists
                lock (L) json = World.J(Api(path[5..], j, c.Request.QueryString, you) ?? new { ok = true });
                Send(res, "application/json", Encoding.UTF8.GetBytes(json));
            }
            else if (path == "/bg/sea.png") Send(res, "image/png", W?.Th.SeaMask() ?? Blank);
            else if (path.StartsWith("/tiles/"))
            {
                var p = path["/tiles/".Length..].Split('/', StringSplitOptions.RemoveEmptyEntries);
                if (W != null && p.Length == 4 && int.TryParse(p[1], out var z) && int.TryParse(p[2], out var tx)
                    && int.TryParse(Path.GetFileNameWithoutExtension(p[3]), out var ty) && Tiles.Tile(W.Th, p[0], z, tx, ty) is { } png)
                    Send(res, "image/png", png, "public, max-age=86400");          // tiles are immutable as long as the map does not change
                else { res.StatusCode = 404; res.Close(); }
            }
            else
            {
                var f = Path.GetFullPath(Path.Combine(WebDir, path == "/" ? "index.html" : path.TrimStart('/')));
                if (!f.StartsWith(WebDir) || !File.Exists(f)) { res.StatusCode = 404; res.Close(); return; }
                var type = Path.GetExtension(f) switch { ".html" => "text/html; charset=utf-8", ".js" or ".mjs" => "text/javascript; charset=utf-8", ".css" => "text/css; charset=utf-8", ".png" => "image/png", ".svg" => "image/svg+xml", ".geojson" => "application/geo+json", _ => "application/octet-stream" };
                Send(res, type, File.ReadAllBytes(f));
            }
        }
        catch (Exception e)
        {
            try { res.StatusCode = e is ArgumentException or InvalidOperationException ? 400 : 500; Send(res, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes(e.Message)); } catch { }
        }
    }

    static void Send(HttpListenerResponse r, string type, byte[] data, string cache = "no-store")
    {
        r.ContentType = type;
        r.Headers["Cache-Control"] = cache;
        r.ContentLength64 = data.Length;
        r.OutputStream.Write(data);
        r.Close();
    }

    /// Singleplayer: your pilot is missing behind enemy lines – wait for CSAR or start a new pilot
    static void Mia() { if (!W.Mp && Career.Active(W, W.Me) is { Status: "missing" } c) throw new ArgumentException($"{c.Rank} {c.Name} is MIA behind enemy lines – wait for CSAR or start a new pilot (Pilot window)"); }
    static void Take(Flight f, string? you, bool log = true)
    {
        foreach (var o in W.Flights.Where(o => !W.Mp || o.Done)) { o.Player = false; o.Owner = ""; }   // multiplayer: collect the flights, all in one mission
        f.Player = true; f.Owner = you ?? "";
        if (log) W.Log(W.Player, "player", $"{(you == null ? "You take" : you + " takes")} over {f.Callsign} ({f.Type}, {f.Task}), {(f.Status == "planned" ? $"takeoff {f.Takeoff:HH:mm}" : "airborne")}, TOT {f.Tot:HH:mm}.");
    }
    static Flight Fl(JsonNode j) => W.Flights.FirstOrDefault(f => f.Id == (int)j["Flight"]!) ?? throw new ArgumentException("Flight not found");

    internal static object? Api(string p, JsonNode j, System.Collections.Specialized.NameValueCollection q, string? you = null)
    {
        var cur = W;                                                                                                // null-guard on a local: the field itself is never null-compared in this method, so the analyzer keeps it non-null below
        if (cur == null && p is not ("static" or "state" or "saves" or "load" or "delete" or "new")) throw new ArgumentException("No campaign running");   // no campaign: menu endpoints only
        if (you != null)                                                // players: take and plan only their own flights, the host does everything else
        {
            Online[you] = DateTime.UtcNow;
            if (p is not ("static" or "state" or "assess" or "take" or "offer" or "flight" or "drop")) throw new ArgumentException("Only the host can do that");
            if (p is "take" or "offer" && !W.Mp) throw new ArgumentException("The host has not switched to multiplayer yet");
        }
        switch (p)
        {
            case "static": return Static();
            case "state": return View(you);
            case "speed": W.Speed = Speeds.Contains((int)j["Speed"]!) ? (int)j["Speed"]! : 0; return null;
            case "advance":
                if (W.Mission != "") throw new InvalidOperationException("A DCS mission is running");
                skip = W.Time.AddMinutes(Math.Clamp((int)j["Minutes"]!, 1, 24 * 60)); return null;
            case "save": Save(); return null;
            case "saves":
                var svd = Path.GetDirectoryName(SaveFile)!;                       // before the first save the folder simply does not exist
                return (Directory.Exists(svd) ? Directory.GetFiles(svd, "dcsfront*.json") : []).OrderByDescending(File.GetLastWriteTime)
                    .Select(f => new { File = Path.GetFileName(f), T = File.GetLastWriteTime(f), Current = W != null && f == SaveFile });   // "current" only for what really runs in memory: an unloaded save is loadable
            case "load":
            {
                if (W != null && W.Mission != "") throw new InvalidOperationException("A DCS mission is running");
                var f = Path.Combine(Path.GetDirectoryName(SaveFile)!, Path.GetFileName((string)j["File"]!));
                if (W != null && f == SaveFile) return null;                    // already running: nothing to do
                if (!Path.GetFileName(f).StartsWith("dcsfront") || !f.EndsWith(".json")) throw new ArgumentException("Not a save file");
                var w = Load(f) ?? throw new ArgumentException("Save file is unreadable");
                if (W != null) { Save(); Archive(); }                           // war running: save first, then archive
                else if (f != SaveFile && File.Exists(SaveFile)) Archive();     // archive over the unloaded save: the old one survives as an archive
                W = w; W.Speed = 0; Save(); return null;
            }
            case "delete":
            {
                if (W != null && W.Mission != "") throw new InvalidOperationException("A DCS mission is running");
                var f = Path.Combine(Path.GetDirectoryName(SaveFile)!, Path.GetFileName((string)j["File"]!));
                if (!Path.GetFileName(f).StartsWith("dcsfront") || !f.EndsWith(".json") || !File.Exists(f)) throw new ArgumentException("Not a save file");
                if (f == SaveFile)
                {
                    foreach (var e in new[] { f, f + ".bak", f + ".tmp", f + ".broken" }) if (File.Exists(e)) File.Delete(e);   // every trace: the .bak must not resurrect the war
                    W = null!; return null;                                        // campaign deleted: no campaign in service
                }
                File.Delete(f); return null;
            }
            case "new":
            {
                if (W != null && W.Mission != "") throw new InvalidOperationException("A DCS mission is running");   // "New" straight after startup: no World in memory
                var set = Scenario.Get((string?)j["Setup"] ?? "caucasus");
                if (!Theater.Installed(set.Map)) throw new ArgumentException($"Map {set.Map} is not installed in DCS");
                var th = Theater.Get(set.Map);
                Archive();
                if (j["Sqns"] is JsonArray qs) set = set with { Sqns = [.. qs.Select(x => Scenario.Sqn(set, x!))] };   // air forces from the start dialog
                TimeSpan? at = TimeSpan.TryParse((string?)j["Start"], out var tt) && tt >= TimeSpan.Zero && tt < TimeSpan.FromDays(1) ? tt : null;
                W = OrbatBuild.Create(th, (int?)j["Seed"] ?? Environment.TickCount & 0xffff, set.Id, (string?)j["Carrier"] ?? "", set, at);
                if (j["Side"] is { } sd) W.Player = (string)sd! == "Red" ? Side.Red : Side.Blue;
                W.Fog = (bool?)j["Fog"] ?? true;
                OrbatBuild.Difficulty(W, (int?)j["Air"] ?? 100, (int?)j["Ground"] ?? 100, (int?)j["Sam"] ?? 100, (int?)j["Skill"] ?? 0, (int?)j["Supply"] ?? 100);
                foreach (var (t, ps) in Profiles.All) if (ps.TryGetValue("Default", out var dk)) W.Kits[t] = Profiles.Copy(dk);   // the "Default" profile applies from the start
                Save(); return null;
            }
            case "take":
            {
                var f = Fl(j);
                if (f.Side != W.Player || !Sar.SqnOf(W, f).Player) throw new ArgumentException("This aircraft type is not playable");
                if (f.Status is not ("planned" or "airborne" or "on task")) throw new ArgumentException($"Flight is {f.Status} – can no longer be taken over");
                if (W.Mission != "") throw new InvalidOperationException("A DCS mission is running");
                if (you != null && f.Player && f.Owner != "" && f.Owner != you) throw new ArgumentException($"{f.Owner} already has {f.Callsign}");
                Mia();
                Take(f, you);
                return null;
            }
            case "offer":                                               // new task from the list: create the package and take it
            {
                if (W.Mission != "") throw new InvalidOperationException("A DCS mission is running");
                Mia();
                var f = MissionBoard.TakeOffer(W, (string)j["Task"]!, (string)j["Kind"]!, (int)j["Target"]!, (int)j["Sqn"]!);
                W.Log(W.Player, "ato", $"{W.Pkgs.First(p => p.Id == f.Pkg).Name} created (TOT {f.Tot:HH:mm}).");
                Take(f, you);
                return new { f.Id };
            }
            case "flight":
            {
                var f = Fl(j);
                if (f.Side != W.Player || f.Status != "planned" || you != null && (!f.Player || f.Owner != you)) throw new ArgumentException("Only your own planned flights can be changed");
                if (j["Sqn"] is { } sq) Packages.Swap(W, f, (int)sq!);
                if (j["Type"] is { } ty) Airframe.Retype(W, f, (string)ty!);
                if (j["Start"] is { } st) f.Start = (string)st!;
                if (j["Part"] is { } pt) f.Part = (int)pt!;
                if (j["N"] is { } nn)                                   // make the formation smaller/bigger: empty seats stay in the squadron
                {
                    f.N = f.Alive = Math.Clamp((int)nn!, 1, Math.Min(4, f.N + Stations.Free(W, Sar.SqnOf(W, f))));
                    var c = (f.Crew == "" ? "P" : f.Crew).PadRight(f.N, 'K')[..f.N];
                    f.Crew = c.Contains('P') ? c : "P" + c[1..];
                }
                if (j["Crew"] is { } cr)
                {
                    var c = ((string)cr!).ToUpperInvariant();
                    if (c.Length != f.N || c.Any(ch => ch is not ('P' or 'K')) || !c.Contains('P')) throw new ArgumentException("Crew: player or AI per aircraft, at least one player");
                    f.Crew = c;
                }
                if (j["Load"] is { } ld) { f.Load = (string)ld!; f.Pyl = null; }
                if (j["Pyl"] is JsonObject py)                          // change one station: the rest stays as it was
                {
                    var pyl = MissionAir.Pylons(W, f).ToDictionary(x => x.Num, x => x.Clsid);
                    var sts = W.Th.Stations(f.Type);
                    foreach (var (k, v) in py)
                    {
                        int num = int.Parse(k); var id = (string?)v ?? "";
                        if (id != "" && !(sts.GetValueOrDefault(num)?.Contains(id) ?? false)) throw new ArgumentException($"Station {num}: {Theater.Wpn(id).Name} does not fit there");
                        pyl[num] = id;
                    }
                    f.Pyl = pyl;
                    f.Load = Theater.LoadName(pyl.OrderBy(x => x.Key).Select(x => x.Value).Where(x => x != ""));
                }
                if (j["Load"] != null || j["Pyl"] != null || j["N"] != null) { f.Missiles = Loadout.A2aCount(f.Load) * f.N; f.Arm = Loadout.ArmCount(f.Load) * f.N; }
                if (j["Tot"] is { } tt) { f.Tot = DateTime.Parse((string)tt!); Routing.Retime(f); }
                if (j["Wps"] is JsonArray wps)
                    Routing.SetRoute(f, wps.Select(x => new Wp { Name = (string?)x!["Name"] ?? "", Kind = (string?)x["Kind"] ?? "nav", X = (double)x["X"]!, Z = (double)x["Z"]!, Alt = (double)x["Alt"]!, Spd = (double)x["Spd"]! }).ToList());
                return Routing.Assess(W, f);
            }
            case "assess": return Routing.Assess(W, W.Flights.First(f => f.Id == int.Parse(q["id"]!)));
            case "kit":                                                 // player equipment per type
            {
                var type = (string)j["Type"]!;
                var (_, chaff, flare) = MissionEnv.Tanks.GetValueOrDefault(type, (5000, 60, 60));
                if (j["Reset"] != null) { W.Kits.Remove(type); return null; }
                if (j["Save"] is { } sv)                                // profile: current equipment under a name, valid for all campaigns
                {
                    var n = ((string)sv!).Trim();
                    if (n == "" || n.Length > 24) throw new ArgumentException("Profile name: 1–24 characters");
                    (Profiles.All.TryGetValue(type, out var ps) ? ps : Profiles.All[type] = [])[n] = Profiles.Copy(W.KitOf(type));
                    Profiles.Write(); return null;
                }
                if (j["Load"] is { } lp) { W.Kits[type] = Profiles.Copy(Profiles.All.GetValueOrDefault(type)?.GetValueOrDefault((string)lp!) ?? throw new ArgumentException("Profile not found")); return null; }
                if (j["Drop"] is { } dp) { Profiles.All.GetValueOrDefault(type)?.Remove((string)dp!); Profiles.Write(); return null; }
                var k = W.Kits.TryGetValue(type, out var o) ? o : W.Kits[type] = new Kit();
                int I(string n, int lo, int hi) => Math.Clamp((int)j[n]!, lo, hi);
                if (j["Chaff"] != null) k.Chaff = I("Chaff", 0, chaff + flare);
                if (j["Flare"] != null) k.Flare = I("Flare", 0, chaff + flare);
                if (j["Chaff"] != null || j["Flare"] != null)          // one dispenser: together no more than the basic fit
                {
                    if (k.Chaff < 0) k.Chaff = chaff; if (k.Flare < 0) k.Flare = flare;
                    if (k.Chaff + k.Flare > chaff + flare) { if (j["Chaff"] != null) k.Flare = chaff + flare - k.Chaff; else k.Chaff = chaff + flare - k.Flare; }
                }
                if (j["Gun"] != null) k.Gun = I("Gun", 0, 100);
                if (j["Fuel"] != null) k.Fuel = I("Fuel", 10, 100);
                if (j["Hmd"] != null) k.Hmd = I("Hmd", 0, 2);
                if (j["Ripple"] != null) k.Ripple = (bool)j["Ripple"]!;
                if (j["AltBaro"] != null) k.AltBaro = I("AltBaro", 0, 50000);
                if (j["AltRdr"] != null) k.AltRdr = I("AltRdr", 0, 5000);
                if (j["Tacan"] != null)
                {
                    var t = ((string)j["Tacan"]!).Trim().ToUpperInvariant();
                    if (t != "" && !System.Text.RegularExpressions.Regex.IsMatch(t, @"^([1-9]|[1-9]\d|1[01]\d|12[0-6])[XY]$")) throw new ArgumentException("TACAN: channel 1–126 and X or Y, e.g. 44X");
                    k.Tacan = t;
                }
                if (j["Cmds"] is JsonObject cm)
                    foreach (var (prog, v) in cm)
                    {
                        if (!MissionDtc.CmdsProgs.Contains(prog) || v is not JsonArray a || a.Count != 4) throw new ArgumentException("Unknown ALE-47 program");
                        double D(int i, double lo, double hi) => Math.Clamp((double)a[i]!, lo, hi);
                        k.Cmds[prog] = [D(0, 0, 6), D(1, 1, 24), Math.Round(D(2, 0.25, 5) * 4) / 4, D(3, 0, 6)];
                    }
                if (j["Comm"] is JsonObject co)
                    foreach (var (key, v) in co)
                    {
                        if (!System.Text.RegularExpressions.Regex.IsMatch(key, @"^[12]-([1-9]|1\d|20)$")) throw new ArgumentException("Unknown channel");
                        if (v == null) { k.Comm.Remove(key); continue; }
                        var fq = (double)v["F"]!;
                        if (fq is < 30 or > 400) throw new ArgumentException("Frequency 30–400 MHz");
                        k.Comm[key] = new Ch { F = Math.Round(fq, 3), N = ((string?)v["N"] ?? "").Trim() is var n && n.Length > 14 ? n[..14] : n };
                    }
                return null;
            }
            case "package":
            {
                var kind = (string)j["Kind"]!; int id = (int)j["Target"]!; var task = (string)j["Task"]!;
                if (!Loadout.Attack.Contains(task)) throw new ArgumentException("Unknown mission type");
                var pos = kind switch
                {
                    "obj" => W.Objs.Where(o => o.Id == id).Select(o => ThreatModel.Seen(W, W.Player, o)).First(),
                    "unit" => W.Intel(W.Player).TryGetValue($"U{id}", out var s) ? new P(s.X, s.Z) : throw new ArgumentException("Unit not spotted"),
                    _ => throw new ArgumentException("Unknown target type"),
                };
                var pk = Packages.Package(W, W.Player, task, kind, id, pos, "Commander's order", (int?)j["Sqn"]);
                if (pk == null) throw new ArgumentException("No suitable squadron available (range, readiness, night)");
                W.Log(W.Player, "ato", $"{pk.Name} created (TOT {pk.Tot:HH:mm}).");
                return new { pk.Id };
            }
            case "mp":
                W.Mp = (bool)j["Mp"]!;
                if (!W.Mp && j["Flight"] is { } keep) foreach (var o in W.Flights) o.Player = o.Id == (int)keep!;   // singleplayer: one flight only
                return null;
            case "me": W.Me = ((string?)j["Name"] ?? "").Trim(); return null;
            case "newpilot":                                            // singleplayer: pilot retires, next sortie = a new pilot
                if (Career.Active(W, W.Me) is { } rc) { rc.Status = "retired"; rc.Cur = null; W.Downed.RemoveAll(d => d.Pilot == ~rc.Id); W.Log(rc.Side, "player", $"{rc.Rank} {rc.Name} retires after {rc.Sorties} sorties. Next sortie: a new pilot."); }
                return null;
            case "perf": W.Perf = Math.Clamp((int)j["Perf"]!, 0, 2); return null;
            case "drop":                                                // multiplayer: take the flight out of the mission, the AI flies it
            {
                if (W.Mission != "") throw new InvalidOperationException("A DCS mission is running");
                var f = Fl(j);
                if (you != null && f.Owner != you) throw new ArgumentException("Not your flight");
                if (you == null) f.Player = false;                      // a player only frees the seat, someone else can take it
                f.Owner = "";
                return null;
            }
            case "takepkg":                                             // multiplayer: release a whole package as client seats, players pick the flights
            {
                if (W.Mission != "") throw new InvalidOperationException("A DCS mission is running");
                var fs = W.Flights.Where(f => f.Pkg == (int)j["Pkg"]! && f.Side == W.Player && f.Status is "planned" or "airborne" or "on task"
                    && W.Sqns.FirstOrDefault(q => q.Id == f.Sqn)?.Player == true).ToList();
                if (fs.Count == 0) throw new ArgumentException("No playable flights in this package");
                W.Mp = true;
                foreach (var f in fs) { Take(f, null, false); f.Crew = new string('P', f.N); }
                W.Log(W.Player, "player", $"{W.Pkgs.First(p => p.Id == fs[0].Pkg).Name}: {string.Join(", ", fs.Select(f => f.Callsign))} open for players ({fs.Sum(f => f.N)} client slots).");
                return null;
            }
            case "invite": Invite(); return null;
            case "tacview":                                             // open the newest Tacview recording since the mission
            {
                var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Tacview");
                var since = File.Exists(W.MissionFile) ? File.GetLastWriteTime(W.MissionFile) : DateTime.MinValue;
                var f = Directory.Exists(dir) ? new DirectoryInfo(dir).GetFiles("*.acmi").Where(x => x.LastWriteTime > since).MaxBy(x => x.LastWriteTime) : null;
                if (f == null) throw new ArgumentException("No Tacview recording of this mission in Documents\\Tacview – is Tacview installed and recording?");
                Process.Start(new ProcessStartInfo(f.FullName) { UseShellExecute = true });
                return null;
            }
            case "phase": W.CmdOf(W.Player).Set = Math.Clamp((int)j["Phase"]!, 0, 4); MissionPlan.Commander(W, W.Player); return null;
            case "truce":                                               // accept the AI ceasefire offer = end of war along the front
                if (W.Truce == "") return null;
                if ((bool)j["Accept"]!) { (W.Over, W.Speed) = ($"Ceasefire – the war ends along the current front line. {W.Truce}", 0); W.Log(Side.None, "war end", W.Over); }
                else W.Log(W.Player, "ato", "Ceasefire offer rejected – the war goes on.");
                W.Truce = ""; return null;
            case "prio":
            {
                var c = W.CmdOf(W.Player);
                if (j["Task"] is { } tk) { var t = (string)tk!; if (!Loadout.Attack.Contains(t)) throw new ArgumentException("Unknown mission type"); c.Prio[t] = Math.Clamp((int)j["V"]!, 0, 2); }
                if (j["Focus"] is { } fc) c.Focus = Math.Clamp((int)fc!, -1, W.Axes.Count - 1);
                W.Log(W.Player, "ato", "Commander: priorities " + string.Join(", ", Loadout.Attack.Select(a => $"{a} {new[] { "off", "normal", "high" }[c.Prio.GetValueOrDefault(a, 1)]}")) + (c.Focus >= 0 ? $", main effort {W.Axes[c.Focus].Name}" : "") + ".");
                return null;
            }
            case "fly": return Mission.Fly(W);
            case "end": Bridge.End(W, "Mission ended by you"); Save(); return null;
        }
        throw new ArgumentException("unknown: " + p);
    }

    // ---------- Data for the surface ----------

    static object Static()
    {
        var setups = Scenario.All.Select(x => new { x.Id, x.Map, MapName = Theater.Def(x.Map).Name, x.Name, x.Text, x.BlueText, x.RedText, Installed = Theater.Installed(x.Map),
            Play = x.Sqns.Select(q => q.Type).Where(Airframe.Flyable).Distinct(), Cv = x.Cv.Lat != 0, Sqns = x.Sqns.Select(q => new { Side = q.S.ToString(), q.Type, q.Name, q.N }) });
        if (W == null) return new   // no campaign: catalogue for the menu only, no war data
        {
            Map = new { Lon0 = 0.0, FE = 0.0, FN = 0.0 }, MapName = "", Scen = "", Setup = "",
            Setups = setups,
            Types = Scenario.All.SelectMany(x => x.Sqns.Select(q => q.Type)).Distinct().Select(t => new { Type = t, Fly = Airframe.Flyable(t) }),
            Supercarrier = Theater.Supercarrier,
            Nodes = Array.Empty<object>(), Edges = Array.Empty<object>(), Axes = Array.Empty<object>(), Bases = Array.Empty<object>(),
            Terrain = new { X0 = 0.0, Z0 = 0.0, X1 = 0.0, Z1 = 0.0 },
            Tiles = new { dem = new { MinZoom = 0, MaxZoom = 0 }, img = (object?)null }, MapId = "", Tile = Tiles.Size,
            Speeds, Targeting.Phases,
            Loads = new Dictionary<string, List<object>>(),
            Stations = new Dictionary<string, Dictionary<int, string>>(),
            Wpn = new Dictionary<string, object[]>(),
            Tanks = new Dictionary<string, object>(),
            Cmds = MissionDtc.CmdsProgs,
            Parts = new Dictionary<string, List<string>>(),
            Variants = new Dictionary<string, List<string>>(),
        };
        return new
        {
            Map = new { W.Th.Map.Lon0, W.Th.Map.FE, W.Th.Map.FN },   // TM parameters of the map (web/geo.js) – theatre-agnostic (auto maps too)
            MapName = W.Th.Map.Name, W.Scen, Setup = W.S.Name,
            Setups = setups,
            Types = Airframe.Perfs.Where(kv => W.Th.Payloads.GetValueOrDefault(kv.Key)?.Count > 0 || kv.Value.Roles is "AWACS" or "Tanker" or "Transport" || Airframe.Cabin(kv.Key))   // selectable: has loadouts in DCS (or no weapons)
                .Select(kv => new { Type = kv.Key, Fly = Airframe.Flyable(kv.Key) }),
            Supercarrier = Theater.Supercarrier,
            Nodes = W.Nodes.Select(n => new { n.Id, n.Name, n.X, n.Z, n.Size, n.Key }),
            Edges = W.Edges.Select(e => new { e.A, e.B, e.Pass, e.Bridge, e.Rail, e.Snow }),
            Axes = W.Axes.Select(a => new { a.Name, a.Keys }),
            Bases = W.Th.Bases.Select(b => new { b.Id, b.Name, b.X, b.Z, b.RwyHdg, b.Rwy }),
            Terrain = new { X0 = W.Th.HX0 - W.Th.HH * W.Th.HCell, Z0 = W.Th.HZ0, X1 = W.Th.HX0, Z1 = W.Th.HZ0 + W.Th.HW * W.Th.HCell },   // height grid: the frame every basemap shares
            Tiles = TileMeta(), MapId = W.Th.Map.Id, Tile = Tiles.Size,
            Speeds, Targeting.Phases,
            Loads = Playable.ToDictionary(t => t, t => W.Th.Payloads.GetValueOrDefault(t, []).Select(p => new { p.Name, Pyl = p.Pylons.ToDictionary(y => y.Num, y => y.Clsid) })),
            Stations = Playable.ToDictionary(t => t, W.Th.Stations),
            Wpn = Playable.SelectMany(t => W.Th.Stations(t).Values.SelectMany(v => v)).Concat(Playable.SelectMany(t => W.Th.Payloads.GetValueOrDefault(t, [])).SelectMany(p => p.Pylons.Select(y => y.Clsid)))
                .Distinct().ToDictionary(id => id, id => new object[] { Theater.Wpn(id).Name, Theater.Wpn(id).N }),
            Tanks = Playable.ToDictionary(t => t, t => { var k = MissionEnv.Tanks.GetValueOrDefault(t, (5000, 60, 60)); return new { k.Fuel, k.Chaff, k.Flare }; }),
            Cmds = MissionDtc.CmdsProgs,
            Parts = Scenario.Parts.ToDictionary(kv => kv.Key.ToString(), kv => kv.Value.Select(p => p.Name)),
            Variants = Playable.ToDictionary(t => t, t => Airframe.Variants(W.Th, t)),
        };
    }
    static object TileMeta()
    {
        var (img, dem) = Tiles.Meta(W.Th);
        return new { dem = new { dem.MinZoom, dem.MaxZoom }, img = img is { } i ? new { i.MinZoom, i.MaxZoom, Bnd = PicBnd() } : null };
    }
    /// The picture's frame in lon/lat as its four corners counter-clockwise (SW, SE, NE, NW). The DCS picture
    /// is axis-aligned in map metres, so in lon/lat it is a skewed quadrilateral, not a box: client overlays
    /// (country names) clip to this exact shape and never sit over sea outside the painted edges.
    static object PicBnd()
    {
        var (x0, z0, x1, z1) = W.Th.PicBox!.Value;
        var (la0, lo0) = Geo.ToLL(x0, z0); var (la1, lo1) = Geo.ToLL(x0, z1);
        var (la2, lo2) = Geo.ToLL(x1, z1); var (la3, lo3) = Geo.ToLL(x1, z0);
        return new[] { new[] { lo0, la0 }, new[] { lo1, la1 }, new[] { lo2, la2 }, new[] { lo3, la3 } };
    }
    static IEnumerable<string> Playable => W.Sqns.Select(q => q.Type).Where(Airframe.Flyable).SelectMany(t => Airframe.Variants(W.Th, t)).Distinct();   // every type with a cockpit in this campaign (New/Load reloads the page)

    /// Picture of the player's side: own forces complete, enemy only as far as recon shows.
    /// Inviting players: forward from the network to the local server (HttpListener on the network would need admin rights)
    static void Invite()
    {
        if (Lan > 0) return;
        var l = new TcpListener(Program.Dev != null ? IPAddress.Loopback : IPAddress.Any, Port + 2);   // dev test: no firewall prompt
        try { l.Start(); } catch (SocketException) { throw new ArgumentException($"Port {Port + 2} is in use – cannot invite players"); }
        Lan = Port + 2;
        Ips = System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()       // without Hyper-V/WSL switches and addresses without DHCP (169.254)
            .Where(n => n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up && !n.Name.StartsWith("vEthernet"))
            .SelectMany(n => n.GetIPProperties().UnicastAddresses).Select(u => u.Address)
            .Where(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a) && !a.ToString().StartsWith("169.254.")).Select(a => a.ToString()).ToArray();
        new Thread(() => { while (true) { var c = l.AcceptTcpClient(); ThreadPool.QueueUserWorkItem(_ => Relay(c)); } }) { IsBackground = true }.Start();
    }

    /// One request per connection: host header on localhost, the "player" tag (one sent by the client is discarded), response back
    static void Relay(TcpClient c)
    {
        try
        {
            using (c) using (var up = new TcpClient("127.0.0.1", Port))
            {
                NetworkStream a = c.GetStream(), b = up.GetStream();
                if (ReadHead(a) is not { } rq) return;
                b.Write(Rewrite(rq.Head, $"Host: localhost:{Port}", "X-Dcsfront-Remote: 1", "Connection: close")); b.Write(rq.Body);
                _ = a.CopyToAsync(b);                                   // rest of the body
                if (ReadHead(b) is not { } rs) return;
                a.Write(Rewrite(rs.Head, "Connection: close")); a.Write(rs.Body);
                b.CopyTo(a);
            }
        }
        catch { }
    }
    static (string Head, byte[] Body)? ReadHead(NetworkStream s)
    {
        var buf = new byte[32768]; int n = 0;
        while (n < buf.Length && s.Read(buf, n, buf.Length - n) is var r && r > 0)
        {
            n += r;
            int i = buf.AsSpan(0, n).IndexOf("\r\n\r\n"u8);
            if (i >= 0) return (Encoding.Latin1.GetString(buf, 0, i), buf[(i + 4)..n]);
        }
        return null;
    }
    static byte[] Rewrite(string head, params string[] set) => Encoding.Latin1.GetBytes(string.Join("\r\n",
        head.Split("\r\n").Where((l, i) => i == 0 || !Regex.IsMatch(l, @"^(host|connection|keep-alive|x-dcsfront-[\w-]*)\s*:", RegexOptions.IgnoreCase)).Concat(set)) + "\r\n\r\n");

    static object View(string? you = null)
    {
        if (W == null) return new { Nowar = true, You = you ?? "", Save = NewestSave() };   // "Save": the newest save on disk that "Continue" picks up
        var w = W; var me = w.Player; var know = w.Intel(me);
        bool Mine(Side s) => s == me || !w.Fog;
        Sight? K(string k) => know.GetValueOrDefault(k);
        return new
        {
            w.Time, w.Start, w.Speed, Rate = w.MissionLive ? 1 : Rate(w), Acc = Math.Round(acc, 1), Player = me, w.Fog, w.Wx, w.Mission, w.MissionLive, w.MissionFile, w.MissionStart, w.Debrief, w.Sorties, w.Name, w.Over, w.Esc, w.Truce, w.Mp, w.Perf, w.History, You = you ?? "",
            Online = Online.Where(kv => kv.Value > DateTime.UtcNow.AddSeconds(-10)).Select(kv => kv.Key), Invite = you == null && Lan > 0 ? new { Port = Lan, Code, Ips } : null, Cmd = w.CmdOf(me),
            Owners = w.Nodes.Select(n => (int)n.Owner),
            Fronts = w.Axes.Select(a => Sim.Front(w, a) is var (r, b) ? new[] { r, b } : null),
            Line = Sim.Line(w).Select(p => new { p.Side, p.X, p.Z }),
            Units = w.Units.Select(u =>
            {
                var s = Mine(u.Side) ? null : K($"U{u.Id}");
                if (!Mine(u.Side) && s == null) return null;
                return new
                {
                    u.Id, u.Name, u.Side, u.Kind, u.Template, Veh = u.Veh,
                    X = s?.X ?? u.X, Z = s?.Z ?? u.Z, Str = s?.Str ?? u.Str,
                    Supply = s == null ? u.Supply : -1, Fuel = s == null ? u.Fuel : -1, Line = s == null ? u.Line : -1, Morale = s == null ? u.Morale : -1, Dig = s == null ? u.Dig : -1,
                    Order = s == null ? u.Order : "", Why = s == null ? u.Why : $"{s.Src}", Seen = s?.T, Axis = s == null ? u.Axis : -1, Dp = s == null ? u.Dp : -1,
                    Path = s == null ? (u.Next >= 0 ? new[] { u.Next } : []).Concat(u.Path) : [],
                };
            }).Where(x => x != null),
            Objs = w.Objs.Select(o =>
            {
                var s = Mine(o.Side) ? null : K($"O{o.Id}");
                if (!Mine(o.Side) && s == null) return null;
                return new
                {
                    o.Id, o.Name, o.Kind, o.Side, X = s?.X ?? o.X, Z = s?.Z ?? o.Z, o.Sys, o.BaseId, o.Value,
                    Health = s?.Str ?? o.Health, Stock = s == null ? o.Stock : -1, Fuel = s == null ? o.Fuel : -1, Flow = s == null ? o.Flow : -1, o.Cap, Range = o.Range, o.MinRange, o.MaxAlt, o.MinAlt, o.IsIR,
                    Missiles = s == null ? o.Missiles : -1, Seen = s?.T, Src = s?.Src ?? "", Claim = s?.Claim ?? false, Parts = s == null ? o.Parts : s.Parts,
                    Arms = s == null && o.Kind == OK.Airbase ? Loadout.Stores(w, o) : null, ArmsFull = s == null && o.Kind == OK.Airbase ? Loadout.Full(w, o) : null, Quiet = s == null && o.QuietUntil > w.Time, Decoy = s == null && o.Decoy,
                };
            }).Where(x => x != null),
            Sqns = w.Sqns.Select(q => Mine(q.Side)
                ? new { q.Id, q.Name, q.Type, q.Side, q.Country, q.Base, Ac = q.Ac, q.Size, q.Lost, Repair = q.Repair.Count, q.Roles, q.Player, Pilots = q.Pilots }
                : new { q.Id, q.Name, q.Type, q.Side, q.Country, q.Base, Ac = -1, q.Size, Lost = -1, Repair = -1, q.Roles, Player = false, Pilots = new List<Pilot>() }),
            Flights = w.Flights.Where(f => f.Status != "cancelled").Select(f =>
            {
                var s = Mine(f.Side) ? null : K($"F{f.Id}");
                if (!Mine(f.Side) && (s == null || s.T < w.Time.AddMinutes(-3) || !AirCombat.Up(f))) return null;
                return s == null
                    ? new { f.Id, f.Pkg, f.Side, f.Type, f.Callsign, f.Task, f.N, f.Alive, f.Status, f.Load, f.Pyl, f.Crew, f.Start, f.Why, f.Result, f.Takeoff, f.Land, f.Tot, f.X, f.Z, f.Alt, f.Freq, f.Tacan, f.Missiles, f.Arm, f.Player, f.InDcs, f.Sqn, f.Target, f.TargetKind, f.Part, f.Owner, Route = (object)f.Route.Select(p => new { p.Name, p.Kind, p.X, p.Z, p.Alt, p.Spd, p.T, Gnd = w.Th.Height(p.X, p.Z) }).ToList(), Src = "" }
                    : new { f.Id, Pkg = -1, f.Side, Type = "?", Callsign = "Contact", Task = "?", N = (int)s.Str, Alive = (int)s.Str, Status = "", Load = "", Pyl = (Dictionary<int, string>?)null, Crew = "", Start = "", Why = "", Result = "", Takeoff = s.T, Land = s.T, Tot = s.T, s.X, s.Z, f.Alt, Freq = 0.0, Tacan = 0, Missiles = -1, Arm = -1, Player = false, InDcs = false, Sqn = -1, Target = -1, TargetKind = "", Part = -1, Owner = "", Route = (object)new List<Wp>(), s.Src };
            }).Where(x => x != null),
            Pkgs = w.Pkgs.Where(p => p.Side == me).Select(p => new { p.Id, p.Target, p.Side, p.Name, p.Task, p.TargetKind, p.Why, p.Tot, p.Flights, Stars = ThreatModel.Stars(w, p) }),
            Convoys = w.Convoys.Select(c =>
            {
                var s = Mine(c.Side) ? null : K($"C{c.Id}");
                if (!Mine(c.Side) && s == null) return null;
                return new { c.Id, c.Side, c.Rail, c.Ship, c.Navy, Range = Sim.NavyRange(c), Types = c.Types.Take(s == null ? c.Trucks : (int)s.Str), Missiles = s == null && c.Navy ? c.Missiles : -1, Sim.Kind(c).What, Troops = c.Reinf >= 0 && s == null ? w.S.Reinf[c.Reinf].Name : "", X = s?.X ?? c.X, Z = s?.Z ?? c.Z, Trucks = s == null ? c.Trucks : (int)s.Str,
                    Tons = s == null ? c.Tons : -1, Fuel = s == null ? c.Fuel : -1, To = s == null ? Sim.ObjName(w, c.To) : "?", Path = s == null ? c.Path.Skip(c.Leg) : [] };
            }).Where(x => x != null),
            Ops = w.Axes.Select(a => new { a.Id, a.Name, Op = a.Op != "" && (a.OpSide == me || !w.Fog || a.Warned || a.Op != "staging") ? a.Op : "", a.OpSide, a.OpSince }),
            Gates = w.S.Gates.Where(g => Mine(g.S)).Select(g => new { g.At, Open = Scenario.Find(w, g.At)?.Owner == g.S, Tons = g.Mun + g.Pol }),
            Events = w.Events.Where(e => e.Side == me || e.Side == Side.None || !w.Fog).TakeLast(400),
            Threats = ThreatModel.Threats(w, me, 3000).Select(t => t.Name),
            w.Report, Downed = w.Downed.Count(d => d.Side == me), w.Logbook, w.Me,
            w.Kits, Profiles = Profiles.All.ToDictionary(p => p.Key, p => p.Value.Keys.Order().ToList()), Offers = w.Over == "" ? MissionBoard.Offers(w).Select(o => new { o.Task, o.Kind, o.Id, o.Sqn, o.Type, o.Name, o.Why, o.Nm, o.Tot, o.X, o.Z, Stars = ThreatModel.StarsOffer(w, o) }) : [], Plans = w.Flights.Where(f => f.Player && !f.Done && f.Side == me).ToDictionary(pf => pf.Id.ToString(), pf =>
                new { Comm = new[] { MissionComms.Comm(w, pf, 1), MissionComms.Comm(w, pf, 2) }, Cmds = MissionDtc.Cmds(w), Alt = new[] { MissionDtc.AltWarn(w).Baro, MissionDtc.AltWarn(w).Rdr }, Tacan = MissionComms.TacanOf(w, pf), Dtc = MissionDtc.DtcName(), Home = MissionAir.Home(w, pf).Name }),
        };
    }
}
