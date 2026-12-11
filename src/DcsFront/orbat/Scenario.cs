namespace DcsFront;

/// Order of battle: map, areas, axes, forces, logistics – everything that tells one campaign apart from another. Positions in DCS x/z of the map.
public sealed record Setup
{
    public string Id = "", Map = "Caucasus", Name = "", Text = "", BlueText = "", RedText = "", Start = "";
    public DateTime Date = new(2000, 1, 1);                         // year the war starts in (from a declaration); the era table dates the assets with it
    public (string Kind, string Target, Side For, int Hours)[] Objectives = [];   // what the campaign is about; empty = only the old end-of-war rules
    public int DeadlineDays = 21;                                   // a "hold" objective is only met after this many days
    public string RedC = "Russia", BlueC = "Georgia", BlueSite = "USA";      // DCS countries: Red; Blue for buildings/wrecks; Blue for air defense/transports
    public int[] RedIds = [], BlueIds = [];                                  // coalitions (DCS country ids)
    public P BullRed, BullBlue;
    public Func<double, double, Side> Owner = (_, _) => Side.None;           // (Lat, Lon) -> side at the start of the war, None = neutral
    public Func<double, double, bool> InWar = (_, _) => true;                // (x, z) inside the combat area (road network)
    public int[] BlueBases = [];                                            // all other airfields: Red
    public int[] Neutral = [];                                              // airfields without a side (no object, neutral in DCS)
    public Dictionary<string, string[]> Names = [];                         // pilot names per country (otherwise Red/host country/Blue)
    public (string Name, Side Push, string[] Keys)[] Axes = [];
    public (string A, string B, string Name)[] Passes = [];                 // passes the 512 m grid does not yield
    public (string A, string B)[] Snow = [];                                // passes that snowfall closes
    public string SnowText = "";
    public string[][] Rail = [];                                            // stations in running order, branches as their own line
    public (Side S, double X, double Z, string From)[] Sea = [];            // freighters come here from sea; From: origin port on the map (destroyed = no freighters)
    public (Side S, string At, double Mun, double Pol)[] Gates = [];        // feed-in from outside the map, every 12 h
    public Func<Obj, (double Mun, double Pol)> Cargo = _ => (400, 400);
    public (Side S, UK K, int Ax, string Role, string At, string Tpl, string Name)[] Oob = [];
    public (OK K, Side S, string At, string Name, double Value, string Sys)[] Objs = [];   // At: place in the road network or (hinterland) any place on the map
    public (string Name, double Lat, double Lon)[] Bridges = [];
    public (Side S, string Country, string Type, string Name, int Base, int N, string Roles)[] Sqns = [];
    public (Side S, string At, string Name, string Sys)[] Decoys = [];
    public (int H, Side S, UK K, string At, string Tpl, string Name)[] Reinf = [];   // hour after the start of the war
    public (int H, Side S, string Country, string Type, string Name, int Base, int N, string Roles)[] AirReinf = [];   // new squadrons during the war (hour after the start of the war)
    public (double Lat, double Lon) Cv;                                      // carrier position on the open sea (0 = no carrier possible)
    public (Side S, string From, int PerDay)[] Rockets = [];                // missiles/drones from a launch position (object; destroyed = none), PerDay divides 24
    public (string At, Side S)[] Held = [];                                 // places that had already changed side at the start of the war (key place together with its surroundings)
    public (Side S, string At, int N, string Sys)[] Tels = [];              // mobile missile launchers (Scud/MLRS) in the area of At
    public (Side S, string Text)[] Join = [];                               // ally joins during the war: Reinf/AirReinf with H < 0 come -H hours later
    public (Side S, string Name, double X, double Z, double Alt, string Task)[] Support = [];   // AWACS-/tanker stations
    public (string Name, int Ax, bool Night, Side S, double X, double Z)[] Caps = [];        // CAP at the front of an axis (Ax ≥ 0) or fixed for side S
    public string[] RedNames = [], BlueNames = [], BlueFirst = [], HostNames = [];      // pilot name pools of this war (pools in Callsigns)
    public double Temp = 12;                                                // daily mean °C
}

static class Scenario
{
    static List<Setup> Hand => [Caucasus, CaucasusCounter, CaucasusOffensive, Gulf.Landing, Gulf.Dubai, Gulf.Tanker, .. Syria.Sets];
    /// To choose from: declarations (shipped and the modder's own), hand-made orders of battle, and one generated
    /// per further installed map that has neither.
    public static List<Setup> All
    {
        get
        {
            var dec = Decl.All().Select(d => d.Light()).ToList();
            List<Setup> h = [.. dec, .. Hand];
            return [.. h, .. Auto.List().Where(a => h.All(x => x.Map != a.Map))];
        }
    }
    public static Setup Get(string id) => Decl.Of(id) is { } dd ? Auto.For(Theater.Get(dd.Map), dd) : Auto.Get(id) ?? Hand.FirstOrDefault(x => x.Id == id) ?? Caucasus;

    // ---------- Gebiete (Lon, Lat) ----------
    static readonly (double Lon, double Lat)[] RuBorder = [(40.00, 43.38), (40.25, 43.58), (40.70, 43.57), (41.05, 43.52), (41.40, 43.39), (41.85, 43.23), (42.30, 43.17), (42.60, 43.20), (43.10, 42.98), (43.55, 42.83), (43.90, 42.67), (44.30, 42.72), (44.63, 42.73), (45.10, 42.62), (45.65, 42.28), (46.20, 41.90)];
    static readonly (double Lon, double Lat)[] South = [(41.30, 41.52), (42.00, 41.58), (42.60, 41.50), (43.30, 41.35), (43.60, 41.15), (44.20, 41.13), (44.80, 41.20), (45.20, 41.25), (45.60, 41.45), (46.20, 41.60)];
    static readonly (double Lon, double Lat)[] Abkhazia = [(40.00, 43.38), (40.25, 43.58), (40.70, 43.57), (41.05, 43.52), (41.40, 43.39), (41.85, 43.23), (42.15, 43.00), (42.12, 42.75), (41.95, 42.62), (41.80, 42.50), (41.62, 42.43), (41.55, 42.39), (41.00, 42.50), (39.90, 43.30)];
    static readonly (double Lon, double Lat)[] Ossetia = [(43.40, 42.55), (43.55, 42.80), (43.90, 42.67), (44.30, 42.72), (44.45, 42.55), (44.40, 42.35), (44.15, 42.20), (44.02, 42.17), (43.93, 42.15), (43.80, 42.22), (43.62, 42.30), (43.45, 42.40)];

    public static double LineLat((double Lon, double Lat)[] l, double lon)
    {
        if (lon <= l[0].Lon) return l[0].Lat;
        for (int i = 1; i < l.Length; i++)
            if (lon <= l[i].Lon) return l[i - 1].Lat + (l[i].Lat - l[i - 1].Lat) * (lon - l[i - 1].Lon) / (l[i].Lon - l[i - 1].Lon);
        return l[^1].Lat;
    }
    public static bool In((double Lon, double Lat)[] poly, double lon, double lat)
    {
        bool c = false;
        for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
            if ((poly[i].Lat > lat) != (poly[j].Lat > lat) && lon < (poly[j].Lon - poly[i].Lon) * (lat - poly[i].Lat) / (poly[j].Lat - poly[i].Lat) + poly[i].Lon) c = !c;
        return c;
    }
    /// Side of a point at the start of the war; None = neutral.
    public static Side Owner(World w, double x, double z) { var (lat, lon) = Geo.ToLL(x, z); return w.S.Owner(lat, lon); }
    static Side CaucasusOwner(double lat, double lon) =>
        lat < LineLat(South, lon) ? Side.None                                // Turkey/Armenia
        : lon < 40.0 || lat > LineLat(RuBorder, lon) || In(Abkhazia, lon, lat) || In(Ossetia, lon, lat) ? Side.Red : Side.Blue;

    // ---------- Caucasus: axes (Red -> Blue) ----------
    static readonly (string Name, Side Push, string[] Keys)[] AxesDef =
    [
        ("West (Inguri)", Side.Red, ["Sochi", "Adler", "Gagra", "Gudauta", "Sukhumi", "Ochamchira", "Gali", "Zugdidi", "Senaki", "Samtredia", "Kutaisi", "Zestafoni"]),
        ("Coast (Poti)", Side.Red, ["Gali", "Anaklia", "Zeni", "Poti", "Lanchhuti", "Ozurgeti", "Kobuleti", "Batumi"]),
        ("East (Gori)", Side.Red, ["Alagir", "Java", "Tskhinvali", "Gori", "Kaspi", "Mtskheta", "Tbilisi"]),
        ("Center (Khashuri)", Side.Red, ["Tskhinvali", "Kareli", "Khashuri", "Zestafoni", "Kutaisi"]),
        ("North (Darial)", Side.Red, ["Vladikavkaz", "Kazbegi", "Pasanauri", "Dusheti", "Mtskheta"]),
    ];
    // passes the 512 m grid does not yield
    static readonly (string A, string B, string Name)[] Passes = [("Alagir", "Java", "Roki Tunnel"), ("Vladikavkaz", "Kazbegi", "Darial"), ("Kazbegi", "Pasanauri", "Jvari Pass")];

    // rail lines (stations in running order, branches as their own line): coastal railway Tuapse–Sochi–Sukhumi–Zugdidi,
    // Transcaucasian railway Senaki–Kutaisi–Tbilisi, Batumi-/Poti lines, North Caucasus Mineralnye Vody–Prokhladny–Vladikavkaz.
    static readonly string[][] RailLines =
    [
        ["Golovinka", "Loo", "Dagomys", "Sochi", "Hosta", "Adler", "Veseloe", "Gagra", "Gudauta", "Psyrtsha", "Sukhumi", "Ochamchira", "Gali", "Zugdidi",
         "Senaki", "Abasha", "Samtredia", "Kutaisi", "Zestafoni", "Shrosha", "Khashuri", "Gori", "Kaspi", "Mtskheta", "Tbilisi", "Lilo", "Sagarejo"],
        ["Ochamchira", "Tkvarcheli"], ["Senaki", "Poti"], ["Samtredia", "Lanchhuti", "Zemo-natanebi", "Kobuleti", "Batumi"], ["Zemo-natanebi", "Ozurgeti"],
        ["Kutaisi", "Tkibuli"], ["Zestafoni", "Chiatura", "Sachhere"], ["Gori", "Tskhinvali"], ["Tbilisi", "Rustavi"], ["Tbilisi", "Marneuli"],
        ["Vladikavkaz", "Beslan", "Elhotovo", "Prohladniy", "Novopavlovsk", "Georgievsk", "Mineral'nye Vody", "Pyatigorsk", "Essentuki", "Kislovodsk"],
        ["Prohladniy", "Nartkala", "Nal'chik"], ["Prohladniy", "Ekaterinogradskaya", "Mozdok"], ["Beslan", "Nazran", "Karabulak"], ["Beslan", "Alagir"],
    ];

    /// Where the freighter for this port comes from (nearest sea lane of its side) and with what share of the cargo – null: port of origin destroyed.
    public static (double X, double Z, double K)? SeaGate(World w, Obj port)
    {
        var g = w.S.Sea.Where(g => g.S == port.Side).OrderBy(g => Lane(w.Th, g.X, g.Z, port.X, port.Z) ? 0 : 1).ThenBy(g => Geo.Dist(g.X, g.Z, port.X, port.Z)).FirstOrDefault();
        if (g.From == null) return null;
        if (g.From == "") return (g.X, g.Z, 1);
        var src = w.Objs.FirstOrDefault(o => o.Name == g.From);
        return src == null || src.Side != port.Side || src.Health < 0.3 ? null : (g.X, g.Z, src.Health);
    }

    /// Straight sea route from the entry point to the harbour lies on water – apart from the last km (roads, islands off the port).
    public static bool Lane(Theater th, double gx, double gz, double px, double pz, double near = 40000)
    {
        double d = Geo.Dist(gx, gz, px, pz);
        return Enumerable.Range(0, (int)(d / 2000)).Select(i => i * 2000 / d).Where(f => d * (1 - f) > near).All(f => th.Water(gx + (px - gx) * f, gz + (pz - gz) * f));
    }

    /// Sea station off a port: on the approach route of its side (towards the nearest sea lane) in open water; null = none found.
    public static P? Offshore(World w, Obj port, double min = 25000)
    {
        var gs = w.S.Sea.Where(g => g.S == port.Side).ToList();
        if (gs.Count == 0) return null;
        var g = gs.MinBy(g => Geo.Dist(g.X, g.Z, port.X, port.Z));
        var a = new P(port.X, port.Z); double b = Geo.Brg(a, new P(g.X, g.Z));
        foreach (var d in new[] { min, min + 10000, min + 20000, min + 35000 })
            foreach (var o in new[] { 0, -30, 30, -60, 60 })
                if (Geo.Move(a, b + o, d) is var p && w.Th.Water(p.X, p.Z)) return p;
        return null;
    }

    public const double FactoryOutput = 12;                             // t of ammunition per hour at full condition

    public static readonly Dictionary<string, string[]> Templates = new()
    {
        ["RU-Armor"] = ["T-72B3", "T-72B3", "T-72B3", "T-72B3", "T-72B3", "BMP-3", "BMP-3", "Ural-375 PBU"],
        ["RU-Mech"] = ["BMP-2", "BMP-2", "BMP-2", "BMP-2", "BMP-2", "T-72B", "T-72B", "Ural-375"],
        ["RU-Motor"] = ["BTR-80", "BTR-80", "BTR-80", "BTR-80", "BRDM-2", "Ural-375", "SA-18 Igla manpad"],
        ["RU-Art"] = ["SAU Msta", "SAU Msta", "SAU Msta", "Grad-URAL", "Grad-URAL", "KAMAZ Truck"],
        ["RU-Shorad"] = ["2S6 Tunguska", "2S6 Tunguska", "Strela-10M3", "Osa 9A33 ln", "ZSU-23-4 Shilka"],
        ["GE-Armor"] = ["T-72B", "T-72B", "T-72B", "T-72B", "T-72B", "BMP-2", "BMP-2", "Ural-375 PBU"],
        ["GE-Mech"] = ["BMP-2", "BMP-2", "BMP-2", "BMP-2", "BMP-2", "T-72B", "T-72B", "Ural-375"],
        ["GE-Motor"] = ["BTR-80", "BTR-80", "BTR-80", "BTR-80", "Hummer", "Ural-375", "SA-18 Igla manpad"],
        ["GE-Art"] = ["SAU Gvozdika", "SAU Gvozdika", "SAU Gvozdika", "Grad-URAL", "Grad-URAL", "Ural-375"],
        ["GE-Shorad"] = ["Strela-10M3", "Strela-10M3", "ZSU-23-4 Shilka", "Osa 9A33 ln"],
        ["US-Armor"] = ["M-1 Abrams", "M-1 Abrams", "M-1 Abrams", "M-1 Abrams", "M-1 Abrams", "M-2 Bradley", "M-2 Bradley", "M 818"],
        ["US-Mech"] = ["M-2 Bradley", "M-2 Bradley", "M-2 Bradley", "M-2 Bradley", "M-2 Bradley", "M-1 Abrams", "M-1 Abrams", "M 818"],
        ["US-Motor"] = ["M1126 Stryker ICV", "M1126 Stryker ICV", "M1126 Stryker ICV", "M1126 Stryker ICV", "M1128 Stryker MGS", "Hummer"],
        ["US-Art"] = ["M-109", "M-109", "M-109", "MLRS", "MLRS", "M 818"],
        ["US-Shorad"] = ["M1097 Avenger", "M1097 Avenger", "Gepard", "M6 Linebacker"],
        ["IR-Armor"] = ["T-72B", "T-72B", "T-72B", "Chieftain_mk3", "Chieftain_mk3", "BMP-2", "BMP-2", "Ural-375"],
        ["IR-Mech"] = ["BMP-2", "BMP-2", "BMP-1", "BMP-1", "BMP-1", "T-55", "T-55", "Ural-375"],
        ["IR-Motor"] = ["BTR-80", "BTR-80", "M-113", "M-113", "BMP-1", "Ural-375", "SA-18 Igla manpad"],
        ["IR-Art"] = ["M-109", "M-109", "SAU Gvozdika", "Grad-URAL", "Grad-URAL", "Ural-375"],
        ["IR-Shorad"] = ["Tor 9A331", "ZSU-23-4 Shilka", "ZSU-23-4 Shilka", "Strela-10M3"],
        ["AE-Armor"] = ["Leclerc", "Leclerc", "Leclerc", "Leclerc", "Leclerc", "BMP-3", "BMP-3", "M 818"],
        ["AE-Mech"] = ["BMP-3", "BMP-3", "BMP-3", "BMP-3", "BMP-3", "Leclerc", "Leclerc", "M 818"],
        ["AE-Motor"] = ["TPZ", "TPZ", "TPZ", "TPZ", "Hummer", "M 818"],
        ["AE-Art"] = ["M-109", "M-109", "M-109", "MLRS", "MLRS", "M 818"],
        ["AE-Shorad"] = ["M1097 Avenger", "M1097 Avenger", "Gepard", "Strela-10M3"],
        ["SY-Armor"] = ["T-72B", "T-72B", "T-72B", "T-55", "T-55", "BMP-1", "BMP-1", "Ural-375"],
        ["SY-Mech"] = ["BMP-1", "BMP-1", "BMP-2", "BMP-2", "BMP-1", "T-72B", "T-55", "Ural-375"],
        ["SY-Motor"] = ["BTR-80", "BRDM-2", "BTR-80", "BRDM-2", "Ural-375", "SA-18 Igla manpad"],
        ["SY-Art"] = ["SAU Gvozdika", "SAU Gvozdika", "SAU Gvozdika", "Grad-URAL", "Grad-URAL", "Ural-375"],
        ["SY-Shorad"] = ["ZSU-23-4 Shilka", "ZSU-23-4 Shilka", "Strela-10M3", "Osa 9A33 ln"],
        ["IL-Armor"] = ["Merkava_Mk4", "Merkava_Mk4", "Merkava_Mk4", "Merkava_Mk4", "Merkava_Mk4", "M-113", "M-113", "M 818"],
        ["IL-Mech"] = ["M-113", "M-113", "M-113", "M-113", "M-113", "Merkava_Mk4", "Merkava_Mk4", "M 818"],
        ["IL-Art"] = ["M-109", "M-109", "M-109", "MLRS", "MLRS", "M 818"],
        ["IL-Shorad"] = ["Vulcan", "Vulcan", "M48 Chaparral", "M1097 Avenger"],
        ["TR-Armor"] = ["leopard-2A4", "leopard-2A4", "leopard-2A4", "leopard-2A4", "leopard-2A4", "M-113", "M-113", "M 818"],
        ["TR-Mech"] = ["M-113", "M-113", "M-113", "M-113", "M-113", "M-60", "M-60", "M 818"],
        ["TR-Art"] = ["T155_Firtina", "T155_Firtina", "T155_Firtina", "MLRS", "MLRS", "M 818"],
        ["TR-Shorad"] = ["Vulcan", "Vulcan", "M48 Chaparral", "M1097 Avenger"],
        ["JO-Armor"] = ["Challenger2", "Challenger2", "Challenger2", "Challenger2", "Challenger2", "M-113", "M-113", "M 818"],
        ["JO-Mech"] = ["M-113", "M-113", "M-113", "M-113", "M-113", "M-60", "M-60", "M 818"],
        ["JO-Art"] = ["M-109", "M-109", "M-109", "MLRS", "MLRS", "M 818"],
        ["JO-Shorad"] = ["Gepard", "Gepard", "M1097 Avenger", "Vulcan"],
        ["Convoy-RU"] = ["Ural-375", "Ural-375", "KAMAZ Truck", "KAMAZ Truck", "Ural-375", "GAZ-66"],
        ["Convoy-BL"] = ["M 818", "M 818", "M978 HEMTT Tanker", "M 818", "Hummer"],
    };

    /// SAM catalogue: engagement range, warning ring, altitude band (m), IR seeker, lethality — the single source.
    /// MaxKm/MinKm = the missile's own envelope, D_max/D_min from the DCS weapon database (dcs_db.json, read out of the DCS installation).
    ///   Flights are kept out of what the threat map shows and the risk is measured by it: DCS computes the shots with
    ///   these values, so planning and weapon employment have to match them.
    /// RingKm = detectionRange of the DTC threat tables (F-16C DTC MPD THREAT_PTS_defs.lua, F-18C DTC SA MEZ_THRTS_defs.lua, DCS 2.9.32),
    ///   i.e. the ring the data cartridge draws and the pilot sees on the HSI. DCS draws it deliberately larger than the missile
    ///   envelope (SA-10: ring 120 km, 5V55 40 km) — a hint only, never for firing or planning. If the system is missing there: distanceMax
    ///   of the launcher from its vehicle template. If DCS has no missile entry at all, MaxKm falls back to this template range.
    /// MinAlt/MaxAlt = H_min / H_max of the missile (read out of the DCS installation). Range inside the band is unchanged, outside 0
    /// (ceiling of the missile), as in the DCS AI (max_trg_alt of the launcher).
    public static readonly Dictionary<string, (double MinKm, double MaxKm, double RingKm, double MinAlt, double MaxAlt, bool IR, int Leth)> Specs = new()
    {
        ["SA-2"] = (7.0, 40.0, 43.0, 10, 25000, false, 8),    // SA2V755 7–40 km, H 10–25000; DTC-Ring 43
        ["SA-3"] = (3.5, 11.0, 18.0, 20, 18000, false, 4),    // 5V27 (SA5B27) 3.5–11 km, H 20–18000; DTC-Ring 18
        ["SA-5"] = (17.0, 240.0, 255.0, 300, 40000, false, 9), // S-200: no 5V28 entry in the DCS missile list → template range 240 km; DTC ring 255
        ["SA-6"] = (4.0, 25.0, 25.0, 30, 8000, false, 4),     // 3M9M 4–25 km, H 30–8000; DTC-Ring 25
        ["SA-10"] = (5.0, 40.0, 120.0, 25, 25000, false, 8),  // 5V55 (SA5B55) 5–40 km, H 25–25000; DTC-Ring 120
        ["SA-11"] = (3.0, 25.0, 50.0, 22, 22000, false, 6),   // Buk 9M38M1 3–25 km, H 22–22000; DTC-Ring 50
        ["IRIS-T SLM"] = (1.2, 40.0, 40.0, 15, 20000, false, 4), // IRIS_T_SL 1.2–40 km, H 15–20000
        ["Patriot"] = (3.0, 30.0, 100.0, 45, 24240, false, 9), // MIM-104 3–30 km, H 45–24240; DTC-Ring 100
        ["Hawk"] = (2.5, 35.0, 45.0, 15, 40000, false, 5),    // HAWK_RAKETA 2.5–35 km, H 15–40000; DTC-Ring 45
        ["NASAMS"] = (0.7, 15.0, 15.0, 1, 26000, false, 4),   // AIM-120C: no DCS missile entry → DTC ring 15
        ["SA-8"] = (1.5, 10.3, 10.3, 25, 5000, true, 3),      // 9M33 1.5–10.3 km, H 25–5000
        ["SA-9"] = (0.8, 4.2, 4.2, 30, 3500, true, 2),        // 9M31 0.8–4.2 km, H 30–3500
        ["SA-13"] = (0.8, 5.0, 5.0, 25, 3500, true, 2),       // 9M333 0.8–5 km, H 25–3500
        ["SA-15"] = (1.5, 12.0, 12.0, 10, 6000, true, 2),     // Tor 9M330 1.5–12 km, H 10–6000
        ["SA-19"] = (2.5, 8.0, 8.0, 15, 3500, true, 2),       // 9M311 2.5–8 km, H 15–3500
        ["SA-22"] = (1.2, 20.0, 20.0, 5, 10000, false, 3),    // Pantsir 57E6 1.2–20 km, H 5–10000
        ["Rapier"] = (0.4, 6.8, 6.8, 50, 3000, false, 2),     // Rapier 0.4–6.8 km, H 50–3000
        ["Roland"] = (0.5, 8.0, 8.0, 10, 6000, false, 2),     // ROLAND_R 0.5–8 km, H 10–6000
        ["Chaparral"] = (0.2, 4.3, 8.5, 0, 18000, true, 1),   // MIM-72 (HOT2) D_max 4.3 km; DCS draws an 8.5 km ring — does not add up
        ["Avenger"] = (0.2, 5.0, 4.5, 1, 3500, true, 2),      // FIM-92C 0.2–5 km, H 1–3500; DTC-Ring 4.5
        ["Linebacker"] = (0.2, 5.0, 4.5, 1, 3500, true, 2),   // FIM-92C 0.2–5 km, H 1–3500
        ["SA-N-6"] = (2.5, 40.0, 75.0, 25, 25000, false, 8),  // 5V55R (SA5B55) 2.5–40 km, H 25–25000; DTC-Ring Slava 75
        ["SA-N-4"] = (10.0, 12.0, 16.0, 0, 3500, false, 2),   // MOSKIT 9M330: dmax 120 km in the template is a DCS bug → 12 km; DTC ship ring 16; sea-skimmer band approximated
        ["SA-N-5"] = (0.5, 4.5, 12.0, 0, 3500, true, 2),      // Klinok Igla-1E 0.5–4.5 km; DTC-Ring Kuznetsov 12
        ["SM-2"] = (2.7, 60.0, 100.0, 10, 24400, false, 8),   // RIM-66M (SM_2) 2.7–60 km, H 10–24400; DTC-Ring Burke/Tico/Perry 100
        ["SeaSparrow"] = (2.0, 15.0, 25.0, 0, 15000, false, 4), // seasparrow-Template 2–15 km (DTC-Schiffsring Nimitz 25 km)
        ["RAM"] = (0.5, 10.0, 10.0, 0, 4000, true, 2),        // RIM-116A 0.5–10 km, H –1–4000, IR
        ["Sea Wolf"] = (2.0, 10.0, 10.0, 2, 5000, false, 4),  // GWS-25 2–10 km, H 2–5000
    };
    public static int Leth(string sys) => Specs.TryGetValue(sys, out var s) ? s.Leth : 2;

    /// SAM systems: missiles, parts (type, count). Range/altitude from Specs.
    public static readonly Dictionary<string, (int Missiles, (string T, int N)[] Parts)> Sams = new()
    {
        ["SA-10"] = (16, [("S-300PS 64H6E sr", 1), ("S-300PS 40B6MD sr", 1), ("S-300PS 40B6M tr", 1), ("S-300PS 54K6 cp", 1), ("S-300PS 5P85C ln", 2), ("S-300PS 5P85D ln", 2)]),
        ["SA-11"] = (12, [("SA-11 Buk SR 9S18M1", 1), ("SA-11 Buk CC 9S470M1", 1), ("SA-11 Buk LN 9A310M1", 3)]),
        ["SA-6"] = (9, [("Kub 1S91 str", 1), ("Kub 2P25 ln", 3)]),
        ["SA-2"] = (6, [("p-19 s-125 sr", 1), ("SNR_75V", 1), ("S_75M_Volhov", 6)]),
        ["SA-15"] = (16, [("Tor 9A331", 2)]),
        ["Patriot"] = (16, [("Patriot str", 1), ("Patriot ECS", 1), ("Patriot cp", 1), ("Patriot EPP", 1), ("Patriot AMG", 1), ("Patriot ln", 4)]),
        ["Hawk"] = (9, [("Hawk sr", 1), ("Hawk tr", 1), ("Hawk pcp", 1), ("Hawk cwar", 1), ("Hawk ln", 3)]),
        ["NASAMS"] = (12, [("NASAMS_Radar_MPQ64F1", 1), ("NASAMS_Command_Post", 1), ("NASAMS_LN_C", 2)]),
        ["EWR-RU"] = (0, [("1L13 EWR", 1)]),
        ["EWR-RU2"] = (0, [("55G6 EWR", 1)]),
        ["EWR-BL"] = (0, [("FPS-117", 1), ("FPS-117 ECS", 1)]),
        ["Scud"] = (0, [("Scud_B", 2)]), ["MLRS"] = (0, [("MLRS", 2)]),   // Raketenwerfer (OK.Tel)
    };

    /// Parts of the targets (like the features in BMS): name, weight in the overall state, buildings in DCS. Order = order of repair.
    /// Runway: bomb hits on the strip (IMPACT), shelters: aircraft on the ground; warehouses burn, halls/power plant slow down production.
    public static readonly Dictionary<OK, (string Name, double W, string[] Types)[]> Parts = new()
    {
        [OK.Airbase] = [("Runway", 0.4, []), ("Shelters", 0.25, []), ("Ammo dump", 0.2, [".Ammunition depot", "Small werehouse 1"]), ("Fuel farm", 0.15, ["Fuel tank", "Tank", "Tank"])],
        [OK.Depot] = [("Warehouses", 0.6, [".Ammunition depot", "Warehouse", "Small werehouse 1"]), ("Fuel tanks", 0.4, ["Tank", "Tank", "Fuel tank"])],
        [OK.Factory] = [("Production halls", 0.7, ["Workshop A", "Tech combine", "Workshop A", "Repair workshop"]), ("Power plant", 0.3, ["Chemical tank A"])],
        [OK.Port] = [("Cargo handling", 0.6, ["Warehouse", "Warehouse", "Small werehouse 1"]), ("Fuel terminal", 0.4, ["Tank 2", "Tank"])],
        [OK.Cp] = [("Command bunker", 0.6, [".Command Center", "Military staff"]), ("Comms", 0.4, ["Comms tower M", "Garage A"])],
    };
    public static readonly Dictionary<OK, string[]> Statics = Parts.ToDictionary(kv => kv.Key, kv => kv.Value.SelectMany(p => p.Types).ToArray());
    /// Building number i (from 0, as in Statics) → part
    public static int PartAt(OK kind, int i)
    {
        var l = Parts[kind];
        for (int k = 0; k < l.Length; k++) { if (i < l[k].Types.Length) return k; i -= l[k].Types.Length; }
        return l.Length - 1;
    }

    // side, type, axis, role, place, template, name
    static readonly (Side S, UK K, int Ax, string Role, string At, string Tpl, string Name)[] Oob =
    [
        (Side.Red, UK.Mech, 0, "front", "Gali", "RU-Mech", "7th Guards Brigade (Abkhazia) 1st Bn"),
        (Side.Red, UK.Armor, 0, "front", "Gali", "RU-Armor", "131st Motor Rifle Bde Tank Bn"),
        (Side.Red, UK.Art, 0, "front", "Ochamchira", "RU-Art", "131st Bde Artillery Bn"),
        (Side.Red, UK.Shorad, 0, "front", "Gali", "RU-Shorad", "131st Bde Air Defense"),
        (Side.Red, UK.Mech, 0, "reserve", "Ochamchira", "RU-Mech", "131st Bde 2nd Motor Rifle Bn"),
        (Side.Red, UK.Motor, 1, "front", "Gali", "RU-Motor", "Abkhazian Motorized Bn Gali"),
        (Side.Red, UK.Motor, 0, "reserve", "Sukhumi", "RU-Motor", "Abkhazian Reserve Sukhumi"),
        (Side.Red, UK.Armor, 2, "front", "Tskhinvali", "RU-Armor", "19th Motor Rifle Div Tank Bn"),
        (Side.Red, UK.Mech, 2, "front", "Tskhinvali", "RU-Mech", "19th Div 503rd Motor Rifle Rgt"),
        (Side.Red, UK.Mech, 3, "front", "Tskhinvali", "RU-Mech", "19th Div 693rd Motor Rifle Rgt"),
        (Side.Red, UK.Art, 2, "front", "Java", "RU-Art", "19th Div Artillery Rgt"),
        (Side.Red, UK.Shorad, 2, "front", "Tskhinvali", "RU-Shorad", "19th Div Air Defense Rgt"),
        (Side.Red, UK.Motor, 3, "front", "Tskhinvali", "RU-Motor", "South Ossetian Bn"),
        (Side.Red, UK.Armor, 2, "reserve", "Java", "RU-Armor", "58th Army Tank Reserve"),
        (Side.Red, UK.Mech, 2, "reserve", "Alagir", "RU-Mech", "42nd Motor Rifle Div 70th Rgt"),
        (Side.Red, UK.Mech, 4, "front", "Vladikavkaz", "RU-Mech", "42nd Div 71st Rgt"),
        (Side.Red, UK.Motor, 4, "front", "Vladikavkaz", "RU-Motor", "58th Army Recon"),
        (Side.Red, UK.Shorad, 4, "reserve", "Vladikavkaz", "RU-Shorad", "58th Army Air Defense"),

        (Side.Blue, UK.Mech, 0, "front", "Zugdidi", "GE-Mech", "2nd Inf Brigade 21st Bn"),
        (Side.Blue, UK.Mech, 0, "front", "Zugdidi", "GE-Mech", "2nd Inf Brigade 22nd Bn"),
        (Side.Blue, UK.Art, 0, "front", "Senaki", "GE-Art", "Artillery Brigade West"),
        (Side.Blue, UK.Shorad, 0, "front", "Zugdidi", "US-Shorad", "NATO Air Defense West"),
        (Side.Blue, UK.Armor, 0, "reserve", "Senaki", "US-Armor", "2/7 Cav (US) Tank Bn"),
        (Side.Blue, UK.Motor, 1, "front", "Anaklia", "GE-Motor", "Coastal Defense Bn Anaklia"),
        (Side.Blue, UK.Mech, 2, "front", "Gori", "GE-Mech", "4th Inf Brigade 41st Bn"),
        (Side.Blue, UK.Armor, 2, "front", "Gori", "GE-Armor", "1st Tank Bn Gori"),
        (Side.Blue, UK.Art, 2, "front", "Kaspi", "GE-Art", "Artillery Brigade East"),
        (Side.Blue, UK.Shorad, 2, "front", "Gori", "GE-Shorad", "Air Defense Bn East"),
        (Side.Blue, UK.Motor, 3, "front", "Kareli", "GE-Motor", "3rd Inf Brigade 31st Bn"),
        (Side.Blue, UK.Mech, 2, "reserve", "Mtskheta", "US-Mech", "1/8 Inf (US) Bradley Bn"),
        (Side.Blue, UK.Armor, 2, "reserve", "Tbilisi", "US-Armor", "1/64 Armor (US) Tank Bn"),
        (Side.Blue, UK.Motor, 4, "front", "Kazbegi", "GE-Motor", "Mountain Infantry Bn Kazbegi"),
        (Side.Blue, UK.Mech, 4, "front", "Pasanauri", "GE-Mech", "1st Inf Brigade 11th Bn"),           // depth: north and centre would otherwise fall to Mzcheta/Kutaissi on day 2
        (Side.Blue, UK.Mech, 3, "front", "Khashuri", "GE-Mech", "3rd Inf Brigade 32nd Bn"),
        (Side.Blue, UK.Motor, 3, "reserve", "Khashuri", "US-Motor", "2/2 SCR (US) Stryker Bn"),
    ];

    // objects: kind, side, place (town), name, value, system
    static readonly (OK K, Side S, string At, string Name, double Value, string Sys)[] ObjDef =
    [
        (OK.Depot, Side.Red, "Ochamchira", "Forward Depot Ochamchira", 3, ""),
        (OK.Depot, Side.Red, "Java", "Forward Depot Java", 3, ""),
        (OK.Depot, Side.Red, "Vladikavkaz", "Army Depot Vladikavkaz", 4, ""),
        (OK.Depot, Side.Red, "Sukhumi", "Depot Sukhumi", 3, ""),
        (OK.Depot, Side.Red, "Sochi", "Army Depot Sochi", 4, ""),
        (OK.Factory, Side.Red, "Vladikavkaz", "Arms Plant Vladikavkaz", 4, ""),
        (OK.Factory, Side.Red, "Nal'chik", "Plant Nalchik", 3, ""),
        (OK.Port, Side.Red, "Sochi", "Port Sochi", 3, ""),
        (OK.Cp, Side.Red, "Vladikavkaz", "HQ 58th Army", 5, ""),
        (OK.Cp, Side.Red, "Sukhumi", "HQ Group West", 4, ""),
        (OK.Cp, Side.Red, "Tskhinvali", "Command Post Tskhinvali", 3, ""),
        (OK.Ewr, Side.Red, "Gudauta", "Radar Gudauta", 3, "EWR-RU2"),
        (OK.Ewr, Side.Red, "Java", "Radar Java", 3, "EWR-RU"),
        (OK.Ewr, Side.Red, "Sochi", "Radar Sochi", 2, "EWR-RU2"),
        (OK.Ewr, Side.Red, "Mozdok", "Radar Mozdok", 2, "EWR-RU"),
        (OK.Sam, Side.Red, "Gudauta", "SA-10 Gudauta", 5, "SA-10"),
        (OK.Sam, Side.Red, "Alagir", "SA-10 Alagir", 5, "SA-10"),
        (OK.Sam, Side.Red, "Ochamchira", "SA-11 Ochamchira", 4, "SA-11"),
        (OK.Sam, Side.Red, "Java", "SA-11 Java", 4, "SA-11"),
        (OK.Sam, Side.Red, "Sochi", "SA-11 Sochi", 3, "SA-11"),
        (OK.Sam, Side.Red, "Sukhumi", "SA-6 Sukhumi", 3, "SA-6"),
        (OK.Sam, Side.Red, "Java", "SA-6 Java", 3, "SA-6"),
        (OK.Sam, Side.Red, "Gudauta", "SA-15 Gudauta Airfield", 2, "SA-15"),
        (OK.Sam, Side.Red, "Vladikavkaz", "SA-15 Vladikavkaz", 2, "SA-15"),

        (OK.Depot, Side.Blue, "Senaki", "Forward Depot Senaki", 3, ""),
        (OK.Depot, Side.Blue, "Kaspi", "Forward Depot Kaspi", 3, ""),
        (OK.Depot, Side.Blue, "Dusheti", "Depot Dusheti", 2, ""),
        (OK.Depot, Side.Blue, "Kutaisi", "Army Depot Kutaisi", 4, ""),
        (OK.Depot, Side.Blue, "Tbilisi", "Army Depot Tbilisi", 4, ""),
        (OK.Factory, Side.Blue, "Rustavi", "Steel Works Rustavi", 4, ""),
        (OK.Factory, Side.Blue, "Zestafoni", "Plant Zestafoni", 3, ""),
        (OK.Factory, Side.Blue, "Tbilisi", "Aircraft Plant Tbilisi", 3, ""),
        (OK.Port, Side.Blue, "Poti", "Port Poti", 4, ""),
        (OK.Port, Side.Blue, "Batumi", "Port Batumi", 4, ""),
        (OK.Cp, Side.Blue, "Tbilisi", "General Staff Tbilisi", 5, ""),
        (OK.Cp, Side.Blue, "Kutaisi", "HQ Command West", 4, ""),
        (OK.Ewr, Side.Blue, "Kutaisi", "Radar Kutaisi", 3, "EWR-BL"),
        (OK.Ewr, Side.Blue, "Tbilisi", "Radar Tbilisi", 3, "EWR-BL"),
        (OK.Ewr, Side.Blue, "Senaki", "Radar Senaki", 2, "EWR-BL"),
        (OK.Sam, Side.Blue, "Tbilisi", "Patriot Tbilisi", 5, "Patriot"),
        (OK.Sam, Side.Blue, "Kutaisi", "Patriot Kutaisi", 5, "Patriot"),
        (OK.Sam, Side.Blue, "Samtredia", "Hawk Samtredia", 3, "Hawk"),
        (OK.Sam, Side.Blue, "Batumi", "Hawk Batumi", 3, "Hawk"),
        (OK.Sam, Side.Blue, "Kaspi", "NASAMS Kaspi", 3, "NASAMS"),
    ];

    // bridges (Lat, Lon): hang off the nearest edge of the road network
    static readonly (string Name, double Lat, double Lon)[] Bridges =
    [
        ("Inguri Bridge Rukhi", 42.552, 41.806), ("Kodori Bridge", 42.832, 41.180), ("Gumista Bridge Sukhumi", 43.030, 40.960),
        ("Psou Bridge", 43.385, 40.005), ("Rioni Bridge Poti", 42.150, 41.690), ("Rioni Bridge Samtredia", 42.165, 42.350),
        ("Kura Bridge Gori", 41.980, 44.100), ("Aragvi Bridge Mtskheta", 41.845, 44.715), ("Liakhvi Bridge", 42.150, 43.990),
        ("Roki Tunnel", 42.640, 44.000), ("Darial Bridge", 42.760, 44.630), ("Tskhenis Bridge", 42.230, 42.540),
    ];

    // squadrons: side, country, type, name, place id, number, roles, playable
    static readonly (Side S, string Country, string Type, string Name, int Base, int N, string Roles)[] Squadrons =
    [
        (Side.Blue, "USA", "FA-18C_hornet", "VFA-87 Golden Warriors", 25, 12, "CAP,Escort,Sweep,Strike,SEAD,CAS,BAI,Interdiction,OCA"),
        (Side.Blue, "USA", "F-14B", "VF-103 Jolly Rogers", 22, 10, "CAP,Escort,Sweep,Strike"),
        (Side.Blue, "USA", "F-15ESE", "336th FS Rocketeers", 31, 12, "Strike,Interdiction,OCA,BAI,CAS,Escort"),
        (Side.Blue, "USA", "F-16C_50", "480th FS Warhawks", 23, 12, "SEAD,Strike,CAP,BAI,CAS"),
        (Side.Blue, "USA", "F-15C", "493rd FS Grim Reapers", 29, 12, "CAP,Sweep,Escort"),
        (Side.Blue, "USA", "A-10C_2", "74th FS Flying Tigers", 24, 10, "CAS,BAI,Interdiction"),
        (Side.Blue, "Georgia", "Su-25T", "Georgian Air Force 1st Squadron", 23, 8, "CAS,BAI"),
        (Side.Blue, "USA", "E-3A", "961st AACS", 29, 2, "AWACS"),
        (Side.Blue, "USA", "KC135MPRS", "909th ARS (Basket)", 30, 3, "Tanker"),
        (Side.Blue, "USA", "KC-135", "909th ARS (Boom)", 30, 3, "Tanker"),

        (Side.Red, "Russia", "Su-27", "3rd Fighter Aviation Regiment", 21, 12, "CAP,Sweep,Escort"),
        (Side.Red, "Russia", "MiG-29S", "31st Fighter Aviation Regiment", 18, 12, "CAP,Escort,Sweep"),
        (Side.Red, "Russia", "Su-30", "3624th Air Base", 15, 12, "Sweep,CAP,Strike,SEAD"),
        (Side.Red, "Russia", "MiG-31", "Interceptor Squadron Mozdok", 28, 8, "CAP"),
        (Side.Red, "Russia", "Su-24M", "559th Bomber Regiment", 16, 10, "Strike,Interdiction,OCA,SEAD"),
        (Side.Red, "Russia", "Su-25", "368th Assault Aviation Regiment", 27, 12, "CAS,BAI"),
        (Side.Red, "Russia", "Su-25", "Assault Squadron Sukhumi", 20, 8, "CAS,BAI"),
        (Side.Red, "Russia", "Su-34", "47th Bomber Regiment", 26, 12, "Strike,Interdiction,OCA,BAI"),
        (Side.Red, "Russia", "Tu-22M3", "52nd Bomber Regiment", 28, 6, "Strike"),
        (Side.Red, "Russia", "A-50", "A-50 Squadron", 26, 2, "AWACS"),

        (Side.Blue, "USA", "AH-64D_BLK_II", "1-227th ARB Apache", 23, 8, "CAS,BAI"),
        (Side.Blue, "USA", "AH-64D_BLK_II", "1-227th ARB Apache (B Company)", 30, 6, "CAS,BAI"),
        (Side.Blue, "USA", "UH-1H", "Dustoff Kutaisi (CSAR)", 25, 6, "CSAR"),
        (Side.Red, "Russia", "Mi-24P", "55th Helicopter Regiment", 27, 8, "CAS,BAI"),
        (Side.Red, "Russia", "Mi-24P", "Helicopter Squadron Gudauta", 21, 6, "CAS,BAI"),
        (Side.Red, "Russia", "Mi-8MT", "Rescue Squadron Gudauta (CSAR)", 21, 4, "CSAR"),

        (Side.Blue, "USA", "C-130J-30", "37th Airlift Squadron", 22, 6, "Transport"),
        (Side.Blue, "USA", "C-17A", "62nd Airlift Wing", 29, 3, "Transport"),
        (Side.Red, "Russia", "IL-76MD", "235th Transport Aviation Regiment", 26, 4, "Transport"),
        (Side.Red, "Russia", "An-26B", "Transport Squadron Maykop", 16, 4, "Transport"),
    ];

    /// Selectable carriers (DCS type): Supercarrier module or free
    public static readonly Dictionary<string, (string Name, int Tacan, string Cs)> Carriers = new()
    {
        ["CVN_75"] = ("CVN-75 Harry S. Truman", 75, "TRU"), ["Stennis"] = ("CVN-74 John C. Stennis", 74, "STN"),
    };

    public static Node Town(World w, string name) => Find(w, name) ?? throw new Exception("Town missing from the road network: " + name);
    public static Node? Find(World w, string name) => w.Nodes.FirstOrDefault(n => n.Name == name);   // save of an older generated position: places of the newly generated one may be missing

    public static (double X, double Z) Near(World w, double x, double z, double dist)
    {
        for (int i = 0; i < 20; i++)
        {
            double a = w.Rnd() * Math.PI * 2, d = dist * (0.6 + 0.4 * w.Rnd());
            double nx = x + Math.Cos(a) * d, nz = z + Math.Sin(a) * d;
            if (w.Th.Height(nx, nz) > 3 && !w.Th.Clipped(nx, nz) && w.Objs.All(o => Geo.Dist(o.X, o.Z, nx, nz) > 1500)) return (nx, nz);   // criterion as in the .miz snap (Theater.Land): nothing in the sea, save == .miz
        }
        var p = w.Th.Land(x + dist, z, 24000);                // shallow coast: land can lie beyond 8 km
        return (p.X, p.Z);
    }

    // decoys: air defence like any other for the enemy (radar warning, cartridge, target), but they never fire. Recon flights expose them.
    static readonly (Side S, string At, string Name, string Sys)[] Decoys =
        [(Side.Red, "Sukhumi", "SA-11 Sukhumi", "SA-11"), (Side.Red, "Gagra", "SA-6 Gagra", "SA-6"), (Side.Blue, "Kutaisi", "Hawk Kutaisi", "Hawk"), (Side.Blue, "Khashuri", "NASAMS Khashuri", "NASAMS")];
    // reinforcements: hour after the start of the war, side, type, place, template, name
    static readonly (int H, Side S, UK K, string At, string Tpl, string Name)[] Reinforcements =
    [
        (18, Side.Red, UK.Armor, "Sochi", "RU-Armor", "20th Guards Motor Rifle Div Tank Bn"),
        (24, Side.Red, UK.Mech, "Vladikavkaz", "RU-Mech", "19th Div 429th Motor Rifle Rgt"),
        (36, Side.Red, UK.Mech, "Sochi", "RU-Mech", "7th Air Assault Div 108th Rgt"),
        (48, Side.Red, UK.Armor, "Vladikavkaz", "RU-Armor", "58th Army 2nd Tank Bn"),
        (60, Side.Red, UK.Art, "Sochi", "RU-Art", "20th Div Artillery Bn"),
        (72, Side.Red, UK.Mech, "Vladikavkaz", "RU-Mech", "76th Airborne Div 104th Rgt"),
        (30, Side.Blue, UK.Mech, "Tbilisi", "GE-Mech", "5th Inf Brigade 51st Bn"),
        (54, Side.Blue, UK.Armor, "Batumi", "US-Armor", "3/69 Armor (US) Tank Bn"),
        (78, Side.Blue, UK.Mech, "Batumi", "US-Mech", "2/7 Inf (US) Bradley Bn"),
        (96, Side.Blue, UK.Art, "Kutaisi", "US-Art", "1/41 FA (US) Artillery Bn"),
        (120, Side.Blue, UK.Motor, "Tbilisi", "US-Motor", "1/2 SCR (US) Stryker Bn"),
        (-6, Side.Blue, UK.Armor, "Batumi", "TR-Armor", "Turkish 1st Armored Bde Tank Bn"),         // H < 0: after joining the war (Setup.Join)
        (-18, Side.Blue, UK.Mech, "Batumi", "TR-Mech", "Turkish 14th Mech Bde 1st Bn"),
        (-30, Side.Blue, UK.Art, "Batumi", "TR-Art", "Turkish 14th Mech Bde Artillery Bn"),
        (-8, Side.Red, UK.Armor, "Vladikavkaz", "RU-Armor", "4th Guards Tank Div Tank Bn"),
        (-20, Side.Red, UK.Mech, "Sochi", "RU-Mech", "2nd Guards Motor Rifle Div 1st Bn"),
    ];

    public static Unit NewUnit(World w, Side s, UK k, int ax, string role, Node n, string tpl, string name)
    {
        var u = new Unit { Id = w.NewId(), Side = s, Kind = k, Axis = ax, Role = role, Node = n.Id, Template = tpl, Name = name, Veh = Templates[tpl].Length, Exp = s == Side.Red ? 0.55 : 0.5, Dig = role == "front" ? 0.3 : 0, X = n.X, Z = n.Z };
        u.Order = role == "reserve" ? "reserve" : "hold";
        w.Units.Add(u);
        return u;
    }

    public static string PilotName(World w, Side s, string country)
    {
        var last = w.S.Names.TryGetValue(country, out var l) ? w.Pick(l) : s == Side.Red ? w.Pick(w.S.RedNames) : country == w.S.BlueC ? w.Pick(w.S.HostNames) : w.Pick(w.S.BlueNames);
        return (s == Side.Red ? "" : w.Pick(w.S.BlueFirst) + " ") + last;
    }

    /// Squadron from the start dialog: known ones (I) keep place and land, a new pattern flies its usual roles, new squadrons look for a place.
    public static (Side, string, string, string, int, int, string) Sqn(Setup set, System.Text.Json.Nodes.JsonNode x)
    {
        var s = (string?)x["Side"] == "Red" ? Side.Red : Side.Blue;
        var type = (string?)x["Type"] ?? "";
        if (!Airframe.Perfs.TryGetValue(type, out var pf)) throw new ArgumentException($"Unknown aircraft {type}");
        int i = (int?)x["I"] ?? -1;
        (Side S, string Country, string Type, string Name, int Base, int N, string Roles) o = i >= 0 && i < set.Sqns.Length && set.Sqns[i].S == s ? set.Sqns[i]
            : (s, set.Sqns.Where(q => q.S == s).GroupBy(q => q.Country).MaxBy(g => g.Count())?.Key ?? (s == Side.Red ? "Russia" : "USA"), type, "", 0, 0, pf.Roles);
        var name = ((string?)x["Name"])?.Trim() is { Length: > 0 } nm ? nm : $"{type} Squadron";
        return (s, o.Country, type, name, o.Base, Math.Clamp((int?)x["N"] ?? 8, 1, 24), o.Type == type || pf.Roles == "" ? o.Roles : pf.Roles);
    }

    // opening position Caucasus (at the end: needs the fields above)
    public static readonly Setup Caucasus = new()
    {
        Id = "caucasus", Map = "Caucasus", Name = "Caucasus", Cv = (41.85, 40.95),           // carrier: Black Sea west of Batumi
        Text = "Red (Russia, Abkhazia, South Ossetia) attacks Georgia, NATO supports Blue. Five axes, supply by rail, road and sea.",
        BlueText = "Blue – Georgia + NATO", RedText = "Red – Russia",
        Start = "War in the Caucasus: Russian forces attack from Abkhazia and South Ossetia. NATO supports Georgia from the air.",
        RedC = "Russia", BlueC = "Georgia", BlueSite = "USA", RedIds = [0, 18, 19], BlueIds = [2, 16, 3],
        BullBlue = new(-284583, 685030), BullRed = new(-165163, 460902),      // Kutaisi and Sochi respectively
        Owner = CaucasusOwner, InWar = (x, z) => x > -400000 && x < 20000 && z > 420000 && z < 965000,
        BlueBases = [22, 23, 24, 25, 29, 30, 31],
        Axes = AxesDef, Passes = Passes, Snow = [("Kazbegi", "Pasanauri"), ("Alagir", "Java")], SnowText = "Jvari Pass and Roki Tunnel", Rail = RailLines,
        Sea = [(Side.Blue, -300000, 470000, ""), (Side.Red, -170000, 360000, "")],    // Blue over the open Black Sea, Red from Novorossiysk/Crimea
        Gates = [(Side.Red, "Mineral'nye Vody", 250, 350), (Side.Red, "Golovinka", 150, 250), (Side.Blue, "Rustavi", 300, 450)],   // rail: Red from Rostov and Tuapse, Blue from Azerbaijan
        Cargo = port => port.Name.Contains("Batumi") ? (250, 550) : (400, 400),   // Batumi has the oil terminal
        Oob = Oob, Objs = ObjDef, Bridges = Bridges, Sqns = Squadrons, Decoys = Decoys, Reinf = Reinforcements,
        AirReinf = [(36, Side.Blue, "USA", "F-15C", "44th FS Vampire Bats", 29, 10, "CAP,Sweep,Escort"), (48, Side.Red, "Russia", "Su-34", "277th Bomber Regiment", 26, 12, "Strike,Interdiction,OCA,BAI"),
                    (60, Side.Blue, "USA", "F-16C_50", "555th FS Triple Nickel", 31, 12, "SEAD,Strike,CAP,BAI,CAS"), (72, Side.Red, "Russia", "Su-27", "790th Fighter Aviation Regiment", 15, 12, "CAP,Sweep,Escort"),
                    (-12, Side.Blue, "Turkey", "F-16C_50", "191st Filo Kobra", 22, 12, "CAP,Escort,Strike,SEAD,BAI,CAS"), (-12, Side.Red, "Russia", "Su-30", "120th Fighter Aviation Regiment", 15, 12, "Sweep,CAP,Strike,SEAD")],
        Tels = [(Side.Red, "Gudauta", 2, "Scud"), (Side.Red, "Alagir", 2, "Scud"), (Side.Blue, "Khashuri", 2, "MLRS")],
        Join = [(Side.Blue, "Turkey enters the war on the side of Georgia: armour lands at Batumi, F-16s join the air war."), (Side.Red, "Moscow commits its strategic reserves: fresh tank and motor rifle divisions roll south.")],
        Names = new() { ["Turkey"] = Syria.TurkishNames },
        Support = [(Side.Blue, "Magic", -352000, 760000, 9000, "AWACS"), (Side.Blue, "Texaco", -330000, 690000, 7000, "Tanker"), (Side.Blue, "Shell", -345000, 845000, 7600, "Tanker"), (Side.Red, "A-50", -105000, 640000, 9000, "AWACS")],
        Caps = [("West", 0, true, Side.None, 0, 0), ("East", 2, false, Side.None, 0, 0)],
        RedNames = Callsigns.RedNames, BlueNames = Callsigns.UsNames, BlueFirst = Callsigns.UsFirst, HostNames = Callsigns.GeoNames, Temp = 12,
    };

    // further opening positions as in BMS: counterattack after the first losses, own offensive
    static readonly Setup CaucasusCounter = Caucasus with
    {
        Id = "caucasus-counter", Name = "Caucasus: Counterstrike",
        Text = "Day three: Russia holds Zugdidi, Anaklia, Senaki and Gori. Georgia and NATO strike back before the line hardens.",
        Start = "Counterstrike in the Caucasus: Russian forces stand at Senaki and Gori. NATO air power must stop them and open the way back.",
        Held = [("Zugdidi", Side.Red), ("Anaklia", Side.Red), ("Senaki", Side.Red), ("Gori", Side.Red)],
        Axes = [.. AxesDef.Select(a => a.Name.StartsWith("West") || a.Name.StartsWith("East") ? a with { Push = Side.Blue } : a)],
        Reinf = [.. Reinforcements.Select(r => r.S == Side.Blue && r.H > 0 ? r with { H = r.H / 2 } : r)],
    };
    static readonly Setup CaucasusOffensive = Caucasus with
    {
        Id = "caucasus-offensive", Name = "Caucasus: Liberation",
        Text = "Blue attacks: Georgia and NATO move to retake Abkhazia and South Ossetia. Russian reserves are days away.",
        Start = "Operation Liberation: Georgian and NATO forces cross into Abkhazia and South Ossetia.",
        Axes = [.. AxesDef.Select(a => a with { Push = Side.Blue })],
        Reinf = [.. Reinforcements.Select(r => r.H < 0 ? r : r.S == Side.Blue ? r with { H = r.H / 2 } : r with { H = r.H + 24 })],
    };
}
