using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace DcsFront;

static partial class Web
{
    internal static object? Api(string p, JsonNode j, System.Collections.Specialized.NameValueCollection q, string? you = null)
    {
        var cur = W;                                                                                                // null-guard on a local: the field itself is never null-compared in this method, so the analyzer keeps it non-null below
        if (cur == null && p is not ("static" or "state" or "saves" or "load" or "delete" or "new")) throw new ArgumentException("No campaign running");   // no campaign: menu endpoints only
        if (you != null)                                                // players: take and plan only their own flights, the host does everything else
        {
            Online[you] = DateTime.UtcNow;
            if (p is not ("static" or "state" or "assess" or "preview" or "take" or "offer" or "flight" or "drop")) throw new ArgumentException("Only the host can do that");
            if (p is "take" or "offer" && !W.Mp) throw new ArgumentException("The host has not switched to multiplayer yet");
        }
        switch (p)
        {
            case "static": return CampaignView.Static(W);
            case "state": return CampaignView.View(W, you, W == null ? 0 : Rate(W), acc, Lan);   // no campaign: the menu picture needs no clock
            case "preview": return MissionBoard.RoutePreview(W, (int)j["Off"]!, (int)j["Code"]!, (int)j["Element"]!);
            case "speed": W.Speed = Speeds.Contains((int)j["Speed"]!) ? (int)j["Speed"]! : 0; return null;
            case "advance":
                if (W.Mission != "") throw new InvalidOperationException("A DCS mission is running");
                skip = W.Time.AddMinutes(Math.Clamp((int)j["Minutes"]!, 1, 24 * 60)); return null;
            case "save": Save(); return null;
            case "saveas":                                                     // name the campaign: its save file follows the name
            {
                var nm = Slug((string)j["Name"]!);
                if (nm != W.Save && File.Exists(Path.Combine(SaveDir(), nm + ".json"))) throw new ArgumentException("Another campaign already has that name");
                var old = SaveFile;
                W.Save = nm; Save();
                if (old != SaveFile) foreach (var e in new[] { old, old + ".bak" }) if (File.Exists(e)) File.Delete(e);   // renamed, not copied: one file per campaign
                return null;
            }
            case "saves":
                var svd = SaveDir();                                            // before the first save the folder simply does not exist
                return (Directory.Exists(svd) ? Directory.GetFiles(svd, "*.json") : []).OrderByDescending(File.GetLastWriteTime)
                    .Select(f => { var (sc, tm, t0) = Peek(f); var sv = Scenario.Get(sc); return new { File = Path.GetFileName(f), Name = Path.GetFileNameWithoutExtension(f), Setup = sv.Name, Day = tm == default ? 0 : (int)(tm - t0).TotalDays + 1, T = File.GetLastWriteTime(f), Current = W != null && f == SaveFile }; });   // "current" only for what really runs in memory: an unloaded save is loadable
            case "load":
            {
                if (W != null && W.Mission != "") throw new InvalidOperationException("A DCS mission is running");
                var f = Path.Combine(SaveDir(), Path.GetFileName((string)j["File"]!));
                if (W != null && f == SaveFile) return null;                    // already running: nothing to do
                if (!f.EndsWith(".json") || !File.Exists(f)) throw new ArgumentException("Not a save file");
                var w = Load(f) ?? throw new ArgumentException("Save file is unreadable");
                W = w; W.Speed = 0; Save(); return null;                        // every campaign owns its file: switching needs no archiving
            }
            case "delete":
            {
                if (W != null && W.Mission != "") throw new InvalidOperationException("A DCS mission is running");
                var f = Path.Combine(SaveDir(), Path.GetFileName((string)j["File"]!));
                if (!f.EndsWith(".json") || !File.Exists(f)) throw new ArgumentException("Not a save file");
                foreach (var e in new[] { f, f + ".bak", f + ".tmp", f + ".broken" }) if (File.Exists(e)) File.Delete(e);   // every trace: a left .bak would resurrect a deleted campaign when the name is used again
                if (f == SaveFile) W = null!;                                       // the running campaign deleted: no campaign in service
                return null;
            }
            case "new":
            {
                if (W != null && W.Mission != "") throw new InvalidOperationException("A DCS mission is running");   // "New" straight after startup: no World in memory
                var set = Scenario.Get((string?)j["Setup"] ?? "caucasus");
                if (!Theater.Installed(set.Map)) throw new ArgumentException($"Map {set.Map} is not installed in DCS");
                var th = Theater.Get(set.Map);
                if (j["Sqns"] is JsonArray { Count: > 0 } qs)                                                 // air forces from the start dialog: the declaration's own squadrons, edited there
                {
                    var ship = (string?)j["Carrier"] ?? "";
                    // "no carrier" chosen: the deck flags mean nothing; a deck only takes what its flight deck can handle (the LHA the Harriers and the
                    // helicopters, the catapult ship the Hornets and the Tomcats), the rest of the ticked squadrons stay on land as the campaign built them
                    List<string> deck = ship.Length == 0 ? [] : [.. qs.Where(x => (bool?)x!["Carrier"] == true && Scenario.Deck(ship, (string?)x!["Type"] ?? ""))
                                                                    .Select(x => ((string?)x!["Name"])?.Trim() ?? "").Where(n => n.Length > 0)];
                    if (deck.Count > 2) throw new ArgumentException($"{deck.Count} squadrons embark on one carrier deck, two at most");
                    set = set with { Sqns = [.. qs.Select(x => Scenario.Sqn(set, th, x!))], CarrierSqns = [.. deck] };
                }
                TimeSpan? at = TimeSpan.TryParse((string?)j["Start"], out var tt) && tt >= TimeSpan.Zero && tt < TimeSpan.FromDays(1) ? tt : null;
                var seed = (int?)j["Seed"] ?? Environment.TickCount & 0xffff;
                W = OrbatBuild.Create(th, seed, set.Id, (string?)j["Carrier"] ?? "", set, at);
                W.Save = Slug($"{set.Id}-{seed:x}");            // one file per campaign: caucasus-3f7.json, renameable
                if (j["Side"] is { } sd) W.Player = (string)sd! == "Red" ? Side.Red : Side.Blue;
                W.Fog = (bool?)j["Fog"] ?? true;
                OrbatBuild.Difficulty(W, (int?)j["Air"] ?? 100, (int?)j["Ground"] ?? 100, (int?)j["Sam"] ?? 100, (int?)j["Skill"] ?? 0, (int?)j["Supply"] ?? 100);
                foreach (var (t, ps) in Profiles.All) if (ps.TryGetValue("Default", out var dk)) W.Kits[t] = Profiles.Copy(dk);   // the "Default" profile applies from the start
                Save(); return new { W.Save };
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
                var f = MissionBoard.TakeOffer(W, (string)j["Task"]!, (string)j["Kind"]!, (int)j["Target"]!, (int)j["Sqn"]!, (string)j["Elem"]!, (int)j["Core"]!);
                W.Log(W.Player, "ato", $"{W.Pkgs.First(p => p.Id == f.Pkg).Label} created (TOT {f.Tot:HH:mm}).");
                Take(f, you);
                return new { f.Id };
            }
            case "flight":
            {
                var f = Fl(j);
                if (f.Side != W.Player || f.Status != "planned" || you != null && (!f.Player || f.Owner != you)) throw new ArgumentException("Only your own planned flights can be changed");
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
                var pos = CampaignView.TargetPos(W, kind, id) ?? throw new ArgumentException("Target not on the map or not spotted");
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
                W.Log(W.Player, "player", $"{W.Pkgs.First(p => p.Id == fs[0].Pkg).Label}: {string.Join(", ", fs.Select(f => f.Callsign))} open for players ({fs.Sum(f => f.N)} client slots).");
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
            case "fly":
            {
                var r = Mission.Fly(W);
                Save();                                                       // persist the pre-sortie snapshot with the generated mission
                return r;
            }
            case "end": Bridge.End(W, "Mission ended by you"); Save(); return null;
        }
        throw new ArgumentException("unknown: " + p);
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
}
