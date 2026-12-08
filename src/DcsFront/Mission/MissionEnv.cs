using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;


namespace DcsFront;

/// Environment of the mission: weather, warehouses, fuel demand, nearest base, mission options.
static class MissionEnv
{

    // fuel (kg, full internal), chaff, flares
    public static readonly Dictionary<string, (double Fuel, int Chaff, int Flare)> Tanks = new()
    {
        ["FA-18C_hornet"] = (4900, 60, 60), ["F-14B"] = (7348, 140, 60), ["F-15ESE"] = (10245, 120, 60), ["F-16C_50"] = (3249, 60, 60),
        ["F-15C"] = (6103, 120, 60), ["A-10C_2"] = (5029, 240, 120), ["Su-25T"] = (3790, 128, 128), ["Su-25"] = (2835, 128, 128),
        ["Su-27"] = (9400, 96, 96), ["MiG-29S"] = (3500, 30, 30), ["Su-30"] = (9400, 96, 96), ["MiG-31"] = (15500, 0, 0),
        ["Su-24M"] = (11700, 96, 96), ["Su-34"] = (12100, 96, 96), ["Tu-22M3"] = (50000, 48, 48),
        ["A-50"] = (70000, 192, 192), ["E-3A"] = (65000, 120, 60), ["KC135MPRS"] = (90700, 120, 60), ["KC-135"] = (90700, 120, 60),
        ["C-130J-30"] = (19692, 120, 120), ["C-130"] = (20830, 120, 60), ["C-17A"] = (132405, 120, 60), ["IL-76MD"] = (80000, 96, 96), ["An-26B"] = (5500, 0, 96),
        ["AH-64D_BLK_II"] = (1140, 30, 60), ["Mi-24P"] = (1701, 0, 192), ["AH-1W"] = (1250, 30, 30), ["UH-1H"] = (631, 0, 60), ["Mi-8MT"] = (1929, 0, 128),
        ["F-14A-135-GR"] = (7348, 140, 60), ["F-14A-135-GR-Early"] = (7348, 140, 60), ["F-14A-95-GR"] = (7348, 140, 60), ["F-14BU"] = (7348, 140, 60),
        ["F-4E-45MC"] = (5510, 120, 30), ["AV8BNA"] = (3519, 120, 60), ["M-2000C"] = (3165, 234, 64), ["JF-17"] = (2325, 36, 32), ["Mirage-F1EE"] = (3246, 30, 15), ["Mirage-F1CE"] = (3246, 30, 15), ["Mirage-F1M-EE"] = (3246, 30, 15),
        ["MiG-21Bis"] = (2280, 18, 32), ["AJS37"] = (4476, 0, 0), ["MiG-29 Fulcrum"] = (3376, 30, 30), ["A-10C"] = (5029, 240, 120), ["Su-33"] = (9500, 96, 96), ["Ka-50"] = (1450, 0, 128), ["Ka-50_3"] = (1450, 0, 128),
        ["SA342M"] = (416, 0, 0), ["SA342L"] = (416, 0, 0), ["SA342Mistral"] = (416, 0, 0), ["SA342Minigun"] = (416, 0, 0), ["OH58D"] = (334, 0, 0), ["CH-47Fbl1"] = (3891, 120, 120),
        ["L-39ZA"] = (980, 0, 0), ["L-39C"] = (980, 0, 0), ["C-101CC"] = (1796, 0, 0), ["C-101EB"] = (1796, 0, 0), ["MB-339A"] = (626, 0, 0), ["MB-339APAN"] = (626, 0, 0), ["F-86F Sabre"] = (1282, 0, 0), ["MiG-15bis"] = (1172, 0, 0), ["MiG-19P"] = (1800, 0, 0), ["F-4E"] = (5510, 120, 60), ["MiG-29A"] = (3376, 30, 30), ["MiG-29G"] = (3376, 30, 30), ["A-10A"] = (5029, 240, 120), ["J-11A"] = (9400, 96, 96), ["F-5E-3"] = (2046, 30, 15), ["Mirage 2000-5"] = (3160, 112, 16),
    };
    internal static readonly HashSet<string> Warehouse = [".Ammunition depot", "Warehouse", "Tank", "Tank 2", "Tank 3"];

    // ---------- flights ----------

    internal static Base BaseAt(World w, double px, double pz) => w.Objs.FirstOrDefault(o => o.Kind == OK.Airbase && o.BaseId < 0 && Geo.Dist(o.X, o.Z, px, pz) < 5000) is { } cv
        ? new Base(-1, cv.Name, cv.X, cv.Z, 20, w.Wx.WindDir, "") : w.Th.Bases.MinBy(b => Geo.Dist(b.X, b.Z, px, pz))!;   // id -1 = carrier

    internal static Dictionary<string, object?> MissionNode(Ctx x, Base home)
    {
        var t0 = x.T0;
        Dictionary<string, object?> Coal(Side s)
        {
            var countries = x.Groups.Where(g => g.S == s).GroupBy(g => g.Country).Select(cg =>
            {
                var d = Mission.D(("id", Mission.Countries[cg.Key]), ("name", cg.Key));
                foreach (var cat in cg.GroupBy(g => g.Cat)) d[cat.Key] = Mission.D(("group", cat.Select(g => (object?)g.G).ToList()));
                return (object?)d;
            }).ToList();
            var bull = s == Side.Blue ? x.W.S.BullBlue : x.W.S.BullRed;
            return Mission.D(("name", s == Side.Blue ? "blue" : "red"), ("bullseye", Mission.D(("x", bull.X), ("y", bull.Z))), ("nav_points", Mission.D()), ("country", countries));
        }
        var res = Mission.D(("actions", Mission.D()), ("conditions", Mission.D()), ("func", Mission.D()));
        var zero = Mission.D(("blue", 0), ("neutrals", 0), ("red", 0));
        var blue = new HashSet<int>(x.W.S.BlueIds);
        var red = new HashSet<int>(x.W.S.RedIds);
        return Mission.D(
            ("coalition", Mission.D(("blue", Coal(Side.Blue)), ("neutrals", Mission.D(("bullseye", Mission.D(("x", 0), ("y", 0))), ("country", Mission.D()), ("name", "neutrals"), ("nav_points", Mission.D()))), ("red", Coal(Side.Red)))),
            ("coalitions", Mission.D(("blue", x.W.S.BlueIds.Select(i => (object?)i).ToList()), ("neutrals", Mission.AllCountryIds.Where(i => !blue.Contains(i) && !red.Contains(i)).Cast<object?>().ToList()), ("red", x.W.S.RedIds.Select(i => (object?)i).ToList()))),
            ("currentKey", 0),
            ("date", Mission.D(("Day", t0.Day), ("Month", t0.Month), ("Year", t0.Year))),
            ("descriptionText", "DictKey_descriptionText_1"), ("descriptionBlueTask", "DictKey_descriptionBlueTask_2"),
            ("descriptionRedTask", "DictKey_descriptionRedTask_3"), ("descriptionNeutralsTask", "DictKey_descriptionNeutralsTask_5"),
            ("sortie", "DictKey_sortie_4"), ("maxDictId", 5),
            ("failures", Mission.D()), ("forcedOptions", Mission.D()), ("goals", Mission.D()),
            ("groundControl", Mission.D(("isPilotControlVehicles", false),
                ("passwords", Mission.D(("artillery_commander", Mission.D()), ("forward_observer", Mission.D()), ("instructor", Mission.D()), ("observer", Mission.D()))),
                ("roles", Mission.D(("artillery_commander", zero), ("forward_observer", zero), ("instructor", zero), ("observer", zero))))),
            ("map", Mission.D(("centerX", home.X), ("centerY", home.Z), ("zoom", 1000000))),
            ("pictureFileNameB", Mission.D()), ("pictureFileNameN", Mission.D()), ("pictureFileNameR", Mission.D()), ("pictureFileNameServer", Mission.D()), ("requiredModules", Mission.D()),
            ("result", Mission.D(("offline", res), ("blue", res), ("red", res), ("total", 0))),
            ("start_time", (int)(t0 - t0.Date).TotalSeconds), ("theatre", x.W.Th.Map.Id),
            ("trig", Mission.D(("actions", Mission.L(string.Concat(Mission.Keys.Select(k => $"a_do_script_file(getValueResourceByKey(\"{k}\"));")))),
                ("conditions", Mission.L("return(true)")), ("custom", Mission.D()), ("customStartup", Mission.D()), ("events", Mission.D()), ("flag", Mission.L(true)), ("func", Mission.D()),
                ("funcStartup", Mission.L("if mission.trig.conditions[1]() then mission.trig.actions[1]() end")))),
            ("triggers", Mission.D(("zones", Mission.D()))),
            ("trigrules", Mission.L(Mission.D(("actions", Mission.L([.. Mission.Keys.Select(k => (object?)Mission.D(("file", k), ("predicate", "a_do_script_file")))])),
                ("colorItem", "0xffffffff"), ("comment", "DcsFront: data + feedback + Splash Damage"), ("eventlist", ""), ("predicate", "triggerStart"), ("rules", Mission.D())))),
            ("version", 23), ("weather", Weather(x.W.Wx)));
    }

    internal static Dictionary<string, object?> Weather(Weather x)
    {
        int dens = (int)Math.Round(Math.Clamp(x.Cloud, 0, 1) * 10);
        if (x.Rain) dens = Math.Max(dens, 9);
        double to = (x.WindDir + 180) % 360;                      // DCS stores the direction the wind blows to
        return Mission.D(("atmosphere_type", 0), ("type_weather", 0), ("name", "Campaign"), ("modifiedTime", true), ("qnh", Math.Round(x.Qnh)), ("season", Mission.D(("temperature", Math.Round(x.Temp)))),
            ("clouds", Mission.D(("base", Math.Round(x.Base)), ("density", dens), ("thickness", Math.Round(200 + x.Cloud * 1800)), ("iprecptns", x.Rain ? 1 : 0))),
            ("visibility", Mission.D(("distance", Math.Min(80000, x.Vis)))), ("fog", Mission.D(("thickness", 0), ("visibility", 0))), ("enable_fog", false),
            ("enable_dust", false), ("dust_density", 0), ("groundTurbulence", 0), ("halo", Mission.D(("preset", "auto"))), ("cyclones", Mission.D()),
            ("wind", Mission.D(("atGround", Mission.D(("dir", Math.Round(to)), ("speed", Math.Round(x.Wind, 1)))),
                       ("at2000", Mission.D(("dir", Math.Round((to + 15) % 360)), ("speed", Math.Round(x.Wind * 1.8, 1)))),
                       ("at8000", Mission.D(("dir", Math.Round((to + 30) % 360)), ("speed", Math.Round(x.Wind * 3, 1)))))));
    }

    /// CLSID -> (wsType of the weapon "a,b,c,d", weapons per station). The hook writes the list once per DCS start from the DCS database, cancelled here. null = never ran.
    public static Dictionary<string, (string Ws, int N)>? WsMap()
    {
        string tmp = Path.Combine(Path.GetTempPath(), "DcsFront-Weapons.txt"), keep = Path.Combine(Program.Dir, "Weapons-wsType.txt");
        try { if (File.Exists(tmp) && (!File.Exists(keep) || File.GetLastWriteTimeUtc(tmp) > File.GetLastWriteTimeUtc(keep))) { Directory.CreateDirectory(Program.Dir); File.Copy(tmp, keep, true); } }
        catch (IOException) { } catch (UnauthorizedAccessException) { }
        if (!File.Exists(keep)) return null;
        var m = new Dictionary<string, (string, int)>();
        foreach (var p in File.ReadLines(keep).Select(l => l.Split(';')).Where(p => p.Length == 6)) m[p[0]] = (string.Join(",", p[1..5]), int.TryParse(p[5], out var n) ? n : 1);
        return m.Count > 0 ? m : null;
    }

    /// What ground-starting flights of the mission take per place: stations (CLSID -> number) and kerosene (kg)
    internal static Dictionary<int, (Dictionary<string, int> Pyl, double Fuel)> Demand(Ctx x)
    {
        var d = new Dictionary<int, (Dictionary<string, int>, double)>();
        foreach (var (_, _, cat, g) in x.Groups.Where(t => t.Cat is "plane" or "helicopter"))
        {
            if (g["route"] is not Dictionary<string, object?> r || r["points"] is not List<object?> { Count: > 0 } p || p[0] is not Dictionary<string, object?> p0 || p0.GetValueOrDefault("airdromeId") is not int id) continue;
            var (pyl, fuel) = d.TryGetValue(id, out var e) ? e : ([], 0.0);
            foreach (var u in ((List<object?>)g["units"]!).Cast<Dictionary<string, object?>>())
            {
                var pay = (Dictionary<string, object?>)u["payload"]!;
                foreach (var s in ((Dictionary<int, object?>)pay["pylons"]!).Values.Cast<Dictionary<string, object?>>()) { var c = (string)s["CLSID"]!; pyl[c] = pyl.GetValueOrDefault(c) + 1; }
                fuel += (double)pay["fuel"]!;
            }
            d[id] = (pyl, fuel);
        }
        return d;
    }

    /// Base stock like the campaign: kerosene = stock, weapons = class stock per weapon the squadrons there can load (+ what starting flights take).
    /// Without a weapon list (hook never ran) or with an unknown station the ammunition stays unlimited – otherwise aircraft would stand there without weapons.
    public static Dictionary<string, object?> Warehouses(World w, Dictionary<int, (Dictionary<string, int> Pyl, double Fuel)> demand, Dictionary<string, (string Ws, int N)>? map)
    {
        var ap = new Dictionary<int, object?>();
        w.WhStart = []; w.WhLast = []; w.WhUsed = [];
        foreach (var b in w.Th.Bases)
        {
            var o = w.Base(b.Id);
            var (pyl, fuel) = demand.TryGetValue(b.Id, out var e) ? e : ([], 0.0);
            var amt = new Dictionary<string, int>();
            var start = new Dictionary<string, double> { ["fuel"] = Math.Max(0, o?.Fuel ?? 0) };
            bool known = map != null && o != null;
            if (known)
            {
                foreach (var (c, n) in pyl) if (map!.TryGetValue(c, out var m)) amt[m.Ws] = amt.GetValueOrDefault(m.Ws) + n * m.N; else known = false;
                var stock = Loadout.Stores(w, o!);
                int ac = w.Sqns.Where(q => q.Base == o!.Id).Sum(q => q.Ac);
                var seen = new HashSet<string>();
                foreach (var q in w.Sqns.Where(q => q.Base == o!.Id))
                    foreach (var (_, c) in w.Th.Payloads.GetValueOrDefault(q.Type)?.SelectMany(p => p.Pylons) ?? [])
                        if (map!.TryGetValue(c, out var m) && seen.Add(m.Ws))      // ponytail: class stock counts for every weapon of the class (AIM-120 and AIM-7 each full), feedback comes via start/landing
                        {
                            if (Loadout.Need(Theater.Wpn(c).Name).Keys.FirstOrDefault() is { } k) amt[m.Ws] = amt.GetValueOrDefault(m.Ws) + (int)(start[$"{k}@{m.Ws}"] = Math.Max(0, stock.GetValueOrDefault(k)));
                            else amt[m.Ws] = amt.GetValueOrDefault(m.Ws) + 2 * ac;      // tanks/pods: 2 per aircraft
                        }
            }
            if (o != null) w.WhStart[b.Id] = known ? start : new() { ["fuel"] = start["fuel"] };
            var weapons = known ? Mission.L([.. amt.Where(kv => kv.Value > 0).Select(kv => (object?)Mission.D(("wsType", Mission.L([.. kv.Key.Split(',').Select(s => (object?)int.Parse(s))])), ("initialAmount", kv.Value)))]) : Mission.L();
            ap[b.Id] = Mission.D(("coalition", o?.Side switch { Side.Blue => "BLUE", Side.Red => "RED", _ => "NEUTRAL" }),
                ("unlimitedAircrafts", true), ("unlimitedFuel", o == null), ("unlimitedMunitions", !known),
                ("OperatingLevel_Air", 10), ("OperatingLevel_Eqp", 10), ("OperatingLevel_Fuel", 10), ("aircrafts", Mission.D()), ("weapons", weapons),
                ("allowHotStart", false), ("dynamicCargo", false), ("dynamicSpawn", false),
                ("diesel", Mission.D(("InitFuel", 100))), ("gasoline", Mission.D(("InitFuel", 100))), ("jet_fuel", Mission.D(("InitFuel", o == null ? 100 : Math.Round(Math.Max(0, o.Fuel) + fuel / 1000, 1)))), ("methanol_mixture", Mission.D(("InitFuel", 100))),
                ("periodicity", 30), ("size", 100), ("speed", 16.666666), ("suppliers", Mission.D()));
        }
        return Mission.D(("airports", ap), ("warehouses", Mission.D()));
    }
}
