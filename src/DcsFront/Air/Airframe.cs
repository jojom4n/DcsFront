namespace DcsFront;

/// Airframe data: performance, payload, cockpit availability and the variant
/// families of the patterns in the order of battle.

static class Airframe
{
    public record Perf(double Spd, double Radius, double Ceil, bool Night = true, string Roles = "");   // Roles: what a squadron of this pattern flies when the player picks it at the start

    public static readonly Dictionary<string, Perf> Perfs = new()
    {
        ["FA-18C_hornet"] = new(220, 560, 12000, true, Air.MR), ["F-14B"] = new(230, 700, 13000, true, Air.FS), ["F-15ESE"] = new(230, 900, 13000, true, "Strike,Interdiction,OCA,BAI,CAS,Escort"),
        ["F-16C_50"] = new(225, 560, 13000, true, "SEAD,Strike,CAP,BAI,CAS"), ["F-15C"] = new(235, 750, 14000, true, Air.FTR), ["A-10C_2"] = new(150, 450, 9000, true, Air.ATK),
        ["Su-25T"] = new(170, 400, 8000, false, Air.CB), ["E-3A"] = new(190, 1500, 10000, true, "AWACS"), ["KC135MPRS"] = new(200, 1500, 10000, true, "Tanker"), ["KC-135"] = new(200, 1500, 10000, true, "Tanker"),
        ["Su-27"] = new(235, 800, 14000, true, Air.FTR), ["MiG-29S"] = new(230, 550, 13000, true, Air.FTR), ["Su-30"] = new(235, 900, 14000, true, "Sweep,CAP,Strike,SEAD"), ["MiG-31"] = new(260, 700, 16000, true, "CAP"),
        ["Su-24M"] = new(230, 700, 11000, true, "Strike,Interdiction,OCA,SEAD"), ["Su-25"] = new(170, 400, 8000, false, Air.CB), ["Su-34"] = new(230, 900, 13000, true, Air.STK), ["Tu-22M3"] = new(240, 1600, 12000, true, "Strike"), ["A-50"] = new(190, 1500, 10000, true, "AWACS"),
        ["F-14A-135-GR"] = new(230, 650, 13000, true, Air.FS), ["F-14A-135-GR-Early"] = new(230, 650, 13000, true, Air.FS), ["F-14A-95-GR"] = new(230, 650, 13000, true, Air.FS), ["F-14BU"] = new(230, 700, 13000, true, Air.FS),
        ["F-4E"] = new(230, 600, 12000, true, Air.FA), ["MiG-29A"] = new(230, 500, 13000, true, Air.FTR), ["F-5E-3"] = new(200, 400, 11000, true, "CAP,Escort,CAS,BAI"), ["Mirage 2000-5"] = new(225, 550, 14000, true, Air.FTR),
        ["AH-64D_BLK_II"] = new(70, 180, 3000, true, Air.CB), ["Mi-24P"] = new(75, 200, 3000, false, Air.CB), ["A-10A"] = new(150, 450, 9000, false, Air.ATK), ["J-11A"] = new(235, 800, 14000, true, Air.FTR), ["MiG-29G"] = new(230, 500, 13000, true, Air.FTR),
        ["AH-1W"] = new(70, 160, 3000, false, Air.CB), ["UH-1H"] = new(55, 200, 3000, true, "CSAR"), ["Mi-8MT"] = new(60, 250, 3000, false, "CSAR"),
        ["C-130J-30"] = new(150, 1800, 9000, true, Air.TR), ["C-130"] = new(150, 1800, 9000, true, Air.TR), ["C-17A"] = new(220, 3000, 12000, true, Air.TR), ["IL-76MD"] = new(210, 2500, 12000, true, Air.TR), ["An-26B"] = new(120, 1000, 7500, true, Air.TR),
        // further DCS modules (player) and AI types for own squadrons at campaign start
        ["F-4E-45MC"] = new(230, 600, 12000, true, Air.FA), ["AV8BNA"] = new(200, 450, 12000, true, "CAS,BAI,Strike,Interdiction"), ["M-2000C"] = new(225, 500, 15000, true, Air.FS),
        ["JF-17"] = new(220, 550, 13000, true, Air.FA), ["Mirage-F1EE"] = new(220, 450, 13000, true, "CAP,Escort,Sweep,Strike,CAS,BAI"), ["Mirage-F1CE"] = new(220, 450, 13000, true, "CAP,Escort,Sweep,Strike,CAS,BAI"),
        ["Mirage-F1M-EE"] = new(220, 450, 13000, true, "CAP,Escort,Sweep,Strike,CAS,BAI"), ["MiG-21Bis"] = new(230, 350, 13000, false, "CAP,Escort,Sweep,CAS,BAI"), ["AJS37"] = new(230, 500, 11000, true, "Strike,Interdiction,BAI,CAS"),
        ["MiG-29 Fulcrum"] = new(230, 500, 13000, true, Air.FTR), ["A-10C"] = new(150, 450, 9000, true, Air.ATK), ["Su-33"] = new(235, 700, 14000, true, Air.FTR),
        ["Ka-50"] = new(75, 200, 3000, false, Air.CB), ["Ka-50_3"] = new(75, 200, 3000, true, Air.CB), ["SA342M"] = new(65, 150, 3000, false, Air.CB), ["SA342L"] = new(65, 150, 3000, false, Air.CB),
        ["SA342Mistral"] = new(65, 150, 3000, false, Air.CB), ["SA342Minigun"] = new(65, 150, 3000, false, Air.CB), ["OH58D"] = new(55, 120, 3000, true, Air.CB), ["CH-47Fbl1"] = new(70, 300, 3000, true, "Transport,CSAR"),
        ["L-39ZA"] = new(170, 300, 10000, false, Air.CB), ["L-39C"] = new(170, 300, 10000, false, Air.CB), ["C-101CC"] = new(170, 300, 10000, false, Air.CB), ["C-101EB"] = new(170, 300, 10000, false, Air.CB),
        ["MB-339A"] = new(170, 300, 10000, false, Air.CB), ["MB-339APAN"] = new(170, 300, 10000, false, Air.CB), ["F-86F Sabre"] = new(230, 350, 13000, false, "CAP,Escort,Sweep,CAS"),
        ["MiG-15bis"] = new(230, 300, 13000, false, Air.FTR), ["MiG-19P"] = new(240, 300, 15000, false, Air.FTR),
        ["Tornado IDS"] = new(240, 700, 11000, true, Air.STK), ["Tornado GR4"] = new(240, 700, 11000, true, Air.STK), ["MiG-23MLD"] = new(240, 450, 13000, true, Air.FTR), ["MiG-25PD"] = new(280, 600, 18000, true, "CAP"),
        ["MiG-27K"] = new(230, 450, 11000, true, "Strike,BAI,CAS,Interdiction"), ["Su-17M4"] = new(230, 450, 11000, false, "Strike,BAI,CAS,Interdiction"), ["F-117A"] = new(240, 900, 12000, true, "Strike,Interdiction,OCA"),
        ["F-16A"] = new(225, 500, 13000, true, "CAP,Escort,Strike,CAS,BAI"), ["Ka-52"] = new(80, 200, 3000, true, Air.CB), ["Mi-24V"] = new(75, 200, 3000, false, Air.CB), ["IL-78M"] = new(210, 2000, 11000, true, "Tanker"),
    };
    /// Payload per transporter (t), 0 = no transporter.
    public static double Lift(string t) => t switch { "C-17A" => 70, "IL-76MD" => 40, "C-130J-30" => 20, "C-130" => 18, "An-26B" => 5, _ => 0 };
    /// Helicopters: fly low level, without SEAD/fighter escort; rescue (CSAR) only with a cabin.
    public static bool Helo(string t) => t is "AH-64D_BLK_II" or "Mi-24P" or "AH-1W" or "UH-1H" or "Mi-8MT" or "Ka-50" or "Ka-50_3" or "SA342M" or "SA342L" or "SA342Mistral" or "SA342Minigun" or "OH58D" or "CH-47Fbl1" or "Ka-52" or "Mi-24V";
    /// Patterns with a cockpit in DCS – all others are flown by the AI only
    public static bool Flyable(string t) => Fly.Contains(t);
    static readonly HashSet<string> Fly = ["FA-18C_hornet", "F-14B", "F-14BU", "F-14A-135-GR", "F-14A-135-GR-Early", "F-14A-95-GR", "F-15ESE", "F-16C_50", "F-15C", "A-10C_2", "A-10C", "A-10A", "Su-25T", "Su-25",
        "Su-27", "J-11A", "Su-33", "MiG-29A", "MiG-29S", "MiG-29G", "MiG-29 Fulcrum", "F-5E-3", "F-4E-45MC", "AV8BNA", "M-2000C", "JF-17", "Mirage-F1EE", "Mirage-F1CE", "Mirage-F1M-EE", "MiG-21Bis", "AJS37",
        "L-39ZA", "L-39C", "C-101CC", "C-101EB", "MB-339A", "MB-339APAN", "F-86F Sabre", "MiG-15bis", "MiG-19P",
        "AH-64D_BLK_II", "UH-1H", "Mi-24P", "Mi-8MT", "Ka-50", "Ka-50_3", "SA342M", "SA342L", "SA342Mistral", "SA342Minigun", "OH58D", "CH-47Fbl1", "C-130J-30"];
    public static bool Cabin(string t) => t is "UH-1H" or "Mi-8MT" or "Mi-24P" or "Mi-24V" or "CH-47Fbl1";

    public static Perf PerfOf(string t) => Perfs.GetValueOrDefault(t) ?? new(220, 600, 12000);

    /// Variants of a pattern (same squadron, different cockpit) – only with loadouts from the DCS installation
    static readonly string[][] Kin = [["F-14B", "F-14BU", "F-14A-135-GR", "F-14A-135-GR-Early", "F-14A-95-GR"], ["A-10C_2", "A-10C", "A-10A"], ["Su-25T", "Su-25"], ["MiG-29S", "MiG-29A", "MiG-29G", "MiG-29 Fulcrum"], ["Su-27", "J-11A", "Su-33"],
        ["Ka-50_3", "Ka-50"], ["SA342M", "SA342L", "SA342Mistral", "SA342Minigun"], ["Mirage-F1EE", "Mirage-F1CE", "Mirage-F1M-EE"], ["L-39ZA", "L-39C"], ["C-101CC", "C-101EB"], ["MB-339A", "MB-339APAN"]];
    public static string[] Variants(Theater th, string t) => [.. (Kin.FirstOrDefault(k => k.Contains(t)) ?? [t]).Where(v => v == t || th.Payloads.GetValueOrDefault(v)?.Count > 0)];

    /// Change variant (F-14A <-> F-14B ...): same squadron and route, weapons new.
    public static void Retype(World w, Flight f, string type)
    {
        if (type == f.Type) return;
        if (!Variants(w.Th, f.Type).Contains(type)) throw new ArgumentException($"{type} is not a variant of {f.Type}");
        (f.Type, f.Pyl) = (type, null);
        f.Load = Loadout.PickLoad(w, Sar.SqnOf(w, f), f.Task, f.N, type);
        f.Missiles = Loadout.A2aCount(f.Load) * f.N; f.Arm = Loadout.ArmCount(f.Load) * f.N;
    }

    internal static DateTime Round5(DateTime t) => new DateTime(t.Year, t.Month, t.Day, t.Hour, t.Minute / 5 * 5, 0).AddMinutes(5);
}
