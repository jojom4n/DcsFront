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
    public (Side S, string Type, string Name, string Base, int N, string Roles, bool Carrier)[] Air = [];   // the same air force as the start dialog edits it: airfield by name, deck as a flag
    public (Side S, string At, string Name, string Sys)[] Decoys = [];
    public (int H, Side S, UK K, string At, string Tpl, string Name, int N)[] Reinf = [];   // hour after the start of the war, N battalions
    public (int H, Side S, string Country, string Type, string Name, int Base, int N, string Roles)[] AirReinf = [];   // new squadrons during the war (hour after the start of the war)
    public (double Lat, double Lon) Cv;                                      // carrier position on the open sea (0 = no carrier possible)
    public string[] CarrierSqns = [];                                        // the squadrons on the deck (names); empty = every naval airframe squadron the campaign fields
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
    /// To choose from: the campaign files (shipped and the modder's own) and, for every further installed map
    /// without a file, one generated opening position.
    public static List<Setup> All
    {
        get
        {
            var dec = Decl.All().Select(d => d.Light()).ToList();
            return [.. dec, .. Auto.List().Where(a => dec.All(x => x.Map != a.Map))];
        }
    }
    public static Setup Get(string id) => Decl.Of(id) is { } dd ? Auto.For(Theater.Get(dd.Map), dd) : Auto.Get(id) ?? Auto.For(Theater.Get("Caucasus"));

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

    /// Selectable carriers (DCS type): Supercarrier module or free
    public static readonly Dictionary<string, (string Name, int Tacan, string Cs)> Carriers = new()
    {
        ["CVN_75"] = ("CVN-75 Harry S. Truman", 75, "TRU"), ["Stennis"] = ("CVN-74 John C. Stennis", 74, "STN"),
        ["Tarawa"] = ("LHA-1 Tarawa", 71, "TRW"),            // the amphibious assault ship: the deck of the Harriers
    };

    /// What a deck takes: the catapult carriers fly the fleet fighters and the Hornets, the LHA the short-length Harrier and the helicopters.
    public static bool Deck(string ship, string type) => ship == "Tarawa" ? type == "AV8BNA" || Airframe.Helo(type) : type == "FA-18C_hornet" || type.StartsWith("F-14");
    public static bool DeckAny(string type) => Carriers.Keys.Any(s => Deck(s, type));     // one of the decks we know can take it
    public static Dictionary<string, bool> Decks(string type) => Carriers.ToDictionary(k => k.Key, k => Deck(k.Key, type));   // per ship, for the start dialog
    public static bool Catapult(string ship) => ship != "Tarawa";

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
        return w.Th.Sea(p.X, p.Z) ? (x, z) : (p.X, p.Z);      // an island with nothing near: stay at the place itself rather than in the water
    }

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

    /// Squadron from the start dialog: by its name it keeps country, land and roles; the airfield comes by name (an airfield of
    /// the map, the deck follows from the deck flag), a new type flies its usual roles, a new squadron looks for a place.
    public static (Side, string, string, string, int, int, string) Sqn(Setup set, Theater th, System.Text.Json.Nodes.JsonNode x)
    {
        var s = (string?)x["Side"] == "Red" ? Side.Red : Side.Blue;
        var type = (string?)x["Type"] ?? "";
        if (!Airframe.Perfs.TryGetValue(type, out var pf)) throw new ArgumentException($"Unknown aircraft {type}");
        var name = ((string?)x["Name"])?.Trim() is { Length: > 0 } nm ? nm : $"{type} Squadron";
        (Side S, string Country, string Type, string Name, int Base, int N, string Roles)? o = null;
        foreach (var q in set.Sqns) if (q.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) { o = q; break; }
        var own = set.Sqns.Where(q => q.S == s).GroupBy(q => q.Country).MaxBy(g => g.Count());
        var country = o == null ? own?.Key ?? (s == Side.Red ? "Russia" : "USA") : o.Value.Country;
        int baseId = o?.Base ?? 0;                                                 // 0 = no place given: the opening position looks for one
        if (((string?)x["Base"])?.Trim() is { Length: > 0 } b)
        {
            if (th.Bases.FirstOrDefault(q => q.Name.Equals(b, StringComparison.OrdinalIgnoreCase)) is not { } bo)
                throw new ArgumentException($"airfield {b} is not an airfield of {th.Map.Name}");
            baseId = bo.Id;
        }
        return (s, country, type, name, baseId, Math.Clamp((int?)x["N"] ?? 8, 1, 24),
                ((string?)x["Roles"])?.Trim() is { Length: > 0 } rr ? rr
              : o == null || o.Value.Type == type || pf.Roles == "" ? o?.Roles ?? pf.Roles : pf.Roles);
    }

}
