using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;


namespace DcsFront;

/// Radios, channels, TACAN, beacons and the FAC/JTAC chain.
static class MissionComms
{

    public record Chan(double F, string N, bool Own);

    /// radio plan of a device (1, 2), channel 1-20: flight, package, AWACS, Texaco, Shell, own places (home first), rest free, 20 = Guard.
    /// The player's own channels (Kit.Comm) replace the default.
    public static List<Chan> Comm(World w, Flight f, int radio)
    {
        var home = MissionAir.Home(w, f);
        var core = w.Flights.FirstOrDefault(o => o.Pkg == f.Pkg && Loadout.Attack.Contains(o.Task)) ?? f;
        var ch = new List<Chan> { new(f.Freq, "Flight", false), new(core.Freq, "Package", false), new(251.0, "AWACS", false), new(270.0, "Texaco", false), new(271.0, "Shell", false) };
        if (JtacOf(w, f) is { } jt) ch.Add(new(JtacF, "JTAC " + jt.Cs, false));
        ch.AddRange(w.Objs.Where(o => o.Kind == OK.Airbase && o.Side == f.Side).OrderBy(o => o.BaseId == home.Id ? -1 : Geo.Dist(o.X, o.Z, home.X, home.Z))
            .Select(o => o.BaseId < 0 ? new Chan(127.5, o.Name, false) : new Chan(w.Th.Uhf.GetValueOrDefault(o.BaseId), w.Th.Bases.First(b => b.Id == o.BaseId).Name, false)).Where(c => c.F > 0));   // carrier: 127.5 AM
        for (int i = ch.Count; i < 19; i++) ch.Add(new(305.0 + i, "spare", false));
        ch = [.. ch.Take(19), new(243.0, "Guard", false)];
        var own = w.KitOf(f.Type).Comm;
        for (int i = 0; i < 20; i++) if (own.TryGetValue($"{radio}-{i + 1}", out var c)) ch[i] = new(c.F, c.N == "" ? "custom" : c.N, true);
        return ch;
    }

    internal static object? Radios(World w, Flight f)
    {
        if (f.Type is not ("FA-18C_hornet" or "F-14B" or "F-14BU" or "F-14A-135-GR" or "F-14A-135-GR-Early" or "F-14A-95-GR" or "F-15ESE")) return null;
        var r = new Dictionary<int, object?>();
        for (int k = 1; k <= 2; k++)
        {
            var ch = Comm(w, f, k);
            var d = new Dictionary<int, object?>();
            for (int i = 0; i < 20; i++) d[i + 1] = ch[i].F;
            r[k] = Mission.D(("channels", d));
        }
        return r;
    }

    /// TACAN of the own places (cartridge: home base, if nothing own is set)
    public static string TacanOf(World w, Flight f) => w.KitOf(f.Type).Tacan is { Length: > 0 } t ? t
        : Scenario.Carriers.Values.FirstOrDefault(c => c.Name == MissionAir.Home(w, f).Name) is { Name: not null } cv ? $"{cv.Tacan}X {cv.Cs}" : w.Th.Map.Tacans.GetValueOrDefault(MissionAir.Home(w, f).Name, "");
    // TACAN X, channel 1-63, ground station mode (like the mission editor for tankers): 961 + channel MHz
    internal static Dictionary<string, object?> Beacon(Flight c, int unitId) => MissionTasks.Wrapped("ActivateBeacon", Mission.D(("type", 4), ("system", 4), ("AA", false), ("unitId", unitId),
        ("modeChannel", "X"), ("channel", c.Tacan), ("callsign", c.Callsign[..3].ToUpperInvariant()), ("bearing", true), ("frequency", (961.0 + c.Tacan) * 1e6)));

    // ---------- JTAC and FAC(A) for CAS: named "JTAC …" / "FACA …" with a FAC task (callsign, frequency, laser code) ----------
    public const double JtacF = 133.0;
    public const int Laser = 1688;
    public record Fac(string Cs, int Idx, string Faca, int FacaIdx, P Pos, P Tgt);

    /// JTAC of a CAS flight: 3-6 km in front of the enemy at its line of contact, pointing to own lines, with sight of the target (height model). Callsign per axis as in the F10 menu.
    public static Fac? JtacOf(World w, Flight f)
    {
        if (f.Task != "CAS" || f.TargetKind != "node" || f.Target < 0 || f.Target >= w.Nodes.Count) return null;
        var tp = new P(w.Nodes[f.Target].X, w.Nodes[f.Target].Z);
        int ax = w.Axes.FindIndex(a => FrontGeo.Front(w, a) is var (r, b) && (r == f.Target || b == f.Target));
        var own = w.Nodes.Where(n => n.Owner == f.Side).MinBy(n => Geo.Dist(n.X, n.Z, tp.X, tp.Z));
        double brg = own == null ? 0 : Geo.Brg(tp, new P(own.X, own.Z));
        var spots = (from d in new[] { 4000.0, 3000, 5000, 6000 } from o in new[] { 0.0, -25, 25, -50, 50 } select w.Th.Land(Geo.Move(tp, brg + o, d).X, Geo.Move(tp, brg + o, d).Z)).ToList();
        int i = Math.Max(0, ax) % Tasking.Jtacs.Length, k = (i + 9) % Tasking.Jtacs.Length;
        return new(Tasking.Jtacs[i], i + 1, Tasking.Jtacs[k], k + 1, spots.FirstOrDefault(p => Los(w.Th, p, tp), spots[0]), tp);
    }

    /// Ground-to-ground line of sight (2 m above each), height model every 100 m.
    public static bool Los(Theater th, P a, P b)
    {
        double ha = th.Height(a.X, a.Z) + 2, hb = th.Height(b.X, b.Z) + 2;
        int n = (int)(Geo.Dist(a.X, a.Z, b.X, b.Z) / 100);
        for (int i = 1; i < n; i++) { double t = (double)i / n; if (th.Height(a.X + (b.X - a.X) * t, a.Z + (b.Z - a.Z) * t) > ha + (hb - ha) * t) return false; }
        return true;
    }

    internal static Dictionary<string, object?> FacTask(int idx) => MissionTasks.Tk("FAC", Mission.D(("callname", idx), ("number", 1), ("designation", "Auto"), ("datalink", true), ("frequency", JtacF * 1e6), ("modulation", 0), ("laserCode", Laser)));

    /// Player CAS: JTAC (Hummer/UAZ) at the line of contact, blue also flies an MQ-9 as FAC(A) over the target. Invisible, immortal, never fires;
    /// DCS's own JTAC voice (F menu) talks to them. The campaign does not score them (names carry no campaign key).
    internal static void Facs(Ctx x)
    {
        var done = new HashSet<string>();
        foreach (var m in x.Mine)
        {
            if (JtacOf(x.W, m) is not { } j || !done.Add(j.Cs)) continue;
            bool blue = m.Side == Side.Blue, hidden = m.Side != x.W.Player;
            List<object?> quiet() => [MissionTasks.Wrapped("SetInvisible", Mission.D(("value", true))), MissionTasks.Wrapped("SetImmortal", Mission.D(("value", true))), MissionTasks.Opt(0, 4)];
            x.Add(m.Side, blue ? x.W.S.BlueSite : x.W.S.RedC, "vehicle", MissionGround.Vehicles(x, ++x.Gid, $"JTAC {j.Cs}", [(blue ? "Hummer" : "UAZ-469", $"JTAC {j.Cs}-1", j.Pos, Geo.Brg(j.Pos, j.Tgt))], [],
                "Excellent", hidden, extra: [FacTask(j.Idx), .. quiet()]));
            if (!blue) continue;                                            // ponytail: FAC(A) only Blue (MQ-9), Red without drone – if needed WingLoong-I
            var p = Geo.Move(j.Tgt, Geo.Brg(j.Tgt, j.Pos), 3000);
            double alt = Math.Max(4600, x.W.Th.Height(j.Tgt.X, j.Tgt.Z) + 3000), v = 70;
            var pt = MissionTasks.Pt(x, p.X, p.Z, alt, v, "Turning Point", "Turning Point", "FAC(A)", x.T0,
                [FacTask(j.FacaIdx), .. quiet().Cast<Dictionary<string, object?>>(), MissionTasks.Tk("Orbit", Mission.D(("altitude", Math.Round(alt)), ("pattern", "Circle"), ("speed", v)))]);
            var u = Mission.D(("unitId", ++x.Uid), ("name", $"FACA {j.Faca}-1"), ("type", "MQ-9 Reaper"), ("skill", "Excellent"), ("x", p.X), ("y", p.Z), ("alt", Math.Round(alt)), ("alt_type", "BARO"),
                ("speed", v), ("heading", 0.0), ("psi", 0.0), ("onboard_num", "901"), ("callsign", new Dictionary<object, object?> { [1] = 8, [2] = 9, [3] = 1, ["name"] = "Pontiac91" }),
                ("payload", Mission.D(("pylons", Mission.D()), ("fuel", 1300), ("chaff", 0), ("flare", 0), ("gun", 100))));
            x.Add(Side.Blue, x.W.S.BlueSite, "plane", Mission.D(("groupId", ++x.Gid), ("name", $"FACA {j.Faca}"), ("task", "AFAC"), ("taskSelected", true), ("tasks", Mission.D()),
                ("uncontrolled", false), ("lateActivation", false), ("hidden", hidden), ("hiddenOnMFD", false), ("hiddenOnPlanner", false),
                ("communication", true), ("frequency", JtacF), ("modulation", 0), ("radioSet", true), ("start_time", 0),
                ("route", Mission.D(("points", Mission.L(pt)))), ("units", Mission.L(u)), ("x", p.X), ("y", p.Z)));
        }
    }
}
