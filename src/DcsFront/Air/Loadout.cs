using System.Text.RegularExpressions;

namespace DcsFront;

/// Loadouts: which payload a task calls for, what the airfield has on the rack,
/// weapon classes and the punch a loadout carries.

static class Loadout
{
    public static readonly string[] Attack = ["Strike", "OCA", "DEAD", "CAS", "BAI", "Interdiction", "Antiship"];
    internal static readonly string[] A2A = ["CAP", "Sweep", "Escort", "TARCAP"];

    static readonly string[] Fighter = ["AIM-120", "R-77", "AIM-54", "R-27ER", "R-27", "AIM-7", "R-33", "R-40", "AIM-9", "R-73"];
    static readonly string[] Bombs = ["MK-8", "GBU", "AGM", "KH-", "KAB", "FAB", "CBU", "BETAB", "RBK", "B-8", "S-8", "UB-", "LAU-6", "ZUNI", "OFAB", "S-25", "S-24"];
    static readonly Dictionary<string, (int[] Tasks, string[] Want, string[] Avoid)> Rules = new()
    {
        ["CAP"] = ([11, 10, 19, 18], Fighter, Bombs),
        ["Sweep"] = ([19, 11, 10, 18], Fighter, Bombs),
        ["Escort"] = ([18, 11, 19, 10], Fighter, Bombs),
        ["Strike"] = ([33, 32, 34], ["GBU-31", "GBU-38", "GBU-32", "KAB-1500", "KAB-500", "GBU-10", "GBU-24", "GBU-12", "KH-29", "MK-84", "FAB-500", "MK-83", "FAB-250"], ["AGM-88", "KH-58", "KH-31P"]),
        ["DEAD"] = ([33, 32, 29], ["GBU-31", "GBU-38", "AGM-154", "KAB-500", "KH-29", "GBU-12", "MK-84", "FAB-500"], []),
        ["OCA"] = ([34, 32, 33], ["BETAB", "GBU-31", "MK-84", "FAB-500", "GBU-38", "MK-82", "FAB-250"], ["AGM-88", "KH-58"]),
        ["CAS"] = ([31, 32], ["AGM-65", "CBU-97", "CBU-87", "CBU-99", "VIKHR", "AGM-114", "9M114", "BGM-71", "KH-25ML", "KH-29", "GBU-12", "RBK", "MK-82", "MK-20", "B-8", "S-8"], ["AGM-88", "KH-58", "KH-31P", "AGM-84"]),
        ["BAI"] = ([31, 32], ["AGM-65", "CBU-97", "CBU-87", "AGM-114", "9M114", "BGM-71", "KH-25ML", "KH-29", "GBU-12", "RBK", "MK-82", "FAB-250"], ["AGM-88", "KH-58", "AGM-84"]),
        ["Interdiction"] = ([32, 31, 33], ["CBU-97", "CBU-87", "MK-82", "GBU-38", "GBU-12", "AGM-65", "RBK", "FAB-250", "FAB-500"], ["AGM-88", "AGM-84"]),
        ["Antiship"] = ([30, 33], ["AGM-84D", "KH-35", "KH-31A", "AGM-84A", "KH-22"], []),
        ["SEAD"] = ([29], ["AGM-88", "KH-58", "KH-31P", "KH-25MPU"], []),
        ["Jammer"] = ([29], ["ALQ-184", "ALQ-131", "ALQ-119", "SORBTSIYA", "MPS-410", "L005", "AGM-88", "KH-58"], Bombs),
        ["Recon"] = ([17, 11], [], Bombs),
        ["TARCAP"] = ([11, 10, 19, 18], Fighter, Bombs),
    };

    static readonly string[] Cheap = ["MK-82", "FAB-250", "FAB-500", "MK-83", "MK-84", "RBK", "B-8", "S-8", "LAU-61", "LAU-68", "ZUNI"];

    /// Loadout per task; spar = base stock tight: unguided bombs/rockets instead of precision weapons.
    public static string ChooseLoad(Theater th, string type, string task, bool spar = false)
    {
        if (!th.Payloads.TryGetValue(type, out var list) || list.Count == 0 || !Rules.TryGetValue(task, out var r)) return "";
        var want = spar && Attack.Contains(task) ? Cheap : r.Want;
        Payload? best = null; double bs = double.MinValue;
        foreach (var p in list)
        {
            var n = p.Name.ToUpperInvariant();
            if (n.Contains("CARRIER") || n.Contains("CLEAN") || n.Contains("FERRY")) continue;
            double s = p.Tasks.Intersect(r.Tasks).Any() ? 50 : 0;
            for (int i = 0; i < want.Length; i++) if (n.Contains(want[i].ToUpperInvariant())) { s += 100 - i * 6; break; }
            if (Tasks.All.TryGetValue(task, out var tr) && tr.Arm && ArmCount(n) > 0) s += 40;   // SEAD/DEAD/jammer: keep the ARM on the rail for self-defence
            if (r.Avoid.Any(a => n.Contains(a.ToUpperInvariant()))) s -= 120;
            if (n.Contains("FUEL")) s += 3;
            if (s > bs) { bs = s; best = p; }
        }
        return best?.Name ?? "";
    }

    static int Count(string load, string pattern)
    {
        int c = 0;
        foreach (Match m in Regex.Matches(load.ToUpperInvariant(), "(" + pattern + @")[\w-]*\s*[*X]?\s*(\d*)")) c += m.Groups[2].Value.Length > 0 ? int.Parse(m.Groups[2].Value) : 1;
        return c;
    }
    public static int A2aCount(string load) => Count(load, "AIM-120|AIM-7|AIM-9|AIM-54|R-77|R-27|R-73|R-60|R-33|R-40|R-37");
    /// State of the target (object: state, unit: strength), null = no target
    public static double? TgtState(World w, Flight f) => f.TargetKind switch { "obj" => w.Objs.FirstOrDefault(o => o.Id == f.Target)?.Health, "unit" => w.Units.FirstOrDefault(u => u.Id == f.Target)?.Str,
        "convoy" => w.Convoys.FirstOrDefault(c => c.Id == f.Target) is { } c ? (double?)((double)c.Trucks / Math.Max(1, c.Trucks0)) : null, _ => null };
    public static int ArmCount(string load) => Count(load, "AGM-88|KH-58|KH-31P|KH-25MPU");

    // ---------- weapon stock per airfield (like BMS): start consumes, landing brings back what is unused, replenishment from the materiel of the place ----------
    public static readonly (string C, string Pat)[] ArmClasses =
    [
        ("AAM-R", "AIM-120|AIM-7|AIM-54|R-77|R-27R|R-27ER|R-33|R-40R|R-37"), ("AAM-IR", "AIM-9|R-73|R-60|R-27T|R-27ET|R-40T|MAGIC"),
        ("ARM", "AGM-88|KH-58|KH-31P|KH-25MPU"), ("PGM", "GBU|AGM-65|AGM-154|AGM-84E|AGM-84H|KH-29|KH-25ML|KH-59|KAB|S-25L"), ("AShM", "AGM-84D|AGM-84A|KH-31A|KH-35|KH-22"),
        ("ATGM", "AGM-114|VIKHR|9M127|9M120|9M114|ATAKA|SHTURM|TOW"), ("Bombs", "MK-8|MK-20|CBU|FAB|OFAB|BETAB|RBK|ZAB|SAB|KMGU"), ("Rockets", "HYDRA|LAU-|ZUNI|S-8|S-13|S-24|S-5|B-8|B-13|UB-"),
    ];
    /// Weapons per aircraft by class
    public static Dictionary<string, int> Need(string load) => ArmClasses.Select(a => (a.C, N: Count(load, a.Pat))).Where(t => t.N > 0).ToDictionary(t => t.C, t => t.N);
    /// What one aircraft of this loadout can put on one target: the biggest usable store class of the
    /// task, at most four weapons per target (an aircraft does not empty its rack on one aim point).
    /// Class effect: precision/ARM/AShM/ATGM 1.0, dumb bombs 0.8, rockets 0.4.
    internal static double Deliver(string load, string store)
    {
        var need = Need(load);
        double Eff(string c) => c == "Bombs" ? 0.8 : c == "Rockets" ? 0.4 : 1.0;
        var cls = store.Length == 0 ? need.Keys.ToArray() : store.Split('|');
        var cand = cls.Select(c => (c, n: need.GetValueOrDefault(c))).Where(t => t.n > 0).ToList();
        if (cand.Count == 0) return 1;
        var best = cand.MaxBy(t => t.n * Eff(t.c));
        return Math.Min(best.n, 4) * Eff(best.c);
    }
    /// Target of a place: three sorties per aircraft of the squadrons lying there, per their roles
    public static Dictionary<string, int> Full(World w, Obj b)
    {
        var r = new Dictionary<string, int>();
        void Add(string c, int n) => r[c] = r.GetValueOrDefault(c) + n;
        foreach (var q in w.Sqns.Where(q => q.Base == b.Id))
        {
            int n = Math.Max(q.Size, q.Ac) * 3;
            bool Has(params string[] k) => k.Any(q.Roles.Contains);
            if (Has("CAP", "Escort", "Sweep")) { Add("AAM-R", 4 * n); Add("AAM-IR", 2 * n); }
            if (Has("SEAD")) Add("ARM", 2 * n);
            if (Has("Strike", "BAI", "Interdiction", "OCA")) { Add("PGM", 2 * n); Add("Bombs", 4 * n); Add("AShM", n / 2); }
            if (Has("CAS")) { Add(Airframe.Helo(q.Type) ? "ATGM" : "PGM", 4 * n); Add("Rockets", 2 * n); Add("Bombs", 2 * n); }
            Add("AAM-IR", n);                                               // self-defence
        }
        return r;
    }
    public static Dictionary<string, int> Stores(World w, Obj b) => b.Arms ??= Full(w, b);
    internal static bool Fits(World w, Obj b, string load, int n) => Need(load).All(kv => Stores(w, b).GetValueOrDefault(kv.Key) >= kv.Value * n);
    /// What is missing: "PGM 4/8, ARM 0/4"
    public static string Short(World w, Obj b, string load, int n) =>
        string.Join(", ", Need(load).Where(kv => Stores(w, b).GetValueOrDefault(kv.Key) < kv.Value * n).Select(kv => $"{kv.Key} {Stores(w, b).GetValueOrDefault(kv.Key)}/{kv.Value * n}"));
    /// Loadout for which the place has the weapons: wanted loadout, otherwise the sparing one (dumb bombs), otherwise the wanted loadout (start then fails)
    internal static string PickLoad(World w, Sqn q, string task, int n, string? type = null)
    {
        var b = Stations.BaseOf(w, q);
        var l = ChooseLoad(w.Th, type ?? q.Type, task, b.Stock < 60);
        if (Fits(w, b, l, n)) return l;
        var c = ChooseLoad(w.Th, type ?? q.Type, task, true);
        return Fits(w, b, c, n) ? c : l;
    }

    public static (double Struct, double Veh) Punch(string load)
    {
        var l = load.ToUpperInvariant();
        bool Any(params string[] k) => k.Any(l.Contains);
        double s = Any("GBU-31", "GBU-38", "GBU-32", "KAB", "GBU-10", "GBU-12", "GBU-24", "KH-29", "AGM-154") ? 0.3 : Any("MK-84", "FAB-500", "MK-83", "BETAB", "FAB-250", "MK-82", "FAB-100") ? 0.16 : 0.05;
        double v = Any("AGM-65", "KH-25ML", "KH-29", "VIKHR", "AGM-114", "9M114", "BGM-71") ? 2.0 : Any("CBU-97", "CBU-87", "RBK", "CBU-99", "MK-20") ? 2.5 : Any("MK-82", "FAB-250", "GBU-12", "GBU-38", "FAB-100") ? 1.2 : Any("B-8", "S-8", "LAU-61", "LAU-68", "ZUNI", "S-25") ? 0.8 : 0.3;
        return (s, v);
    }
    internal static bool Laser(string load) => new[] { "GBU-10", "GBU-12", "GBU-16", "GBU-24", "KAB-500L", "KAB-1500L", "KH-29L", "KH-25ML" }.Any(load.ToUpperInvariant().Contains);

    public static double PolOf(string type) => Airframe.Helo(type) ? 1 : Airframe.Lift(type) >= 40 ? 20 : Airframe.Lift(type) > 0 ? 6 : type is "E-3A" or "A-50" or "KC135MPRS" or "KC-135" or "Tu-22M3" ? 25 : type is "Su-24M" or "Su-34" or "F-15ESE" or "Su-30" or "F-14B" or "MiG-31" or "F-14A-135-GR" or "F-4E" ? 6 : 4;
    public static double MunOf(string task) => Attack.Contains(task) ? 1.5 : task == "SEAD" ? 0.8 : A2A.Contains(task) ? 0.3 : 0;

/// Can this squadron fly the task: the loadout must carry the weapon class the task destroys with
/// (tasks.txt), and the airframe must be of the right kind and fast enough. Unknown task = no gate.
internal static bool CanDo(World w, Sqn q, string task)
{
    if (!Tasks.All.TryGetValue(task, out var r)) return true;
    if (r.NoRotor && Airframe.Helo(q.Type)) return false;
    if (r.MinSpd > 0 && Airframe.PerfOf(q.Type).Spd < r.MinSpd) return false;
    if (r.Store.Length == 0) return true;
    var need = Need(ChooseLoad(w.Th, q.Type, task));
    return r.Store.Split('|').Any(need.ContainsKey);
}
}
