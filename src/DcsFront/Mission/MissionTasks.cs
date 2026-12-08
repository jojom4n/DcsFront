using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;


namespace DcsFront;

/// DCS task and waypoint construction: the language of the mission file.
static class MissionTasks
{
    internal static string DcsTask(string t) => t switch
    {
        "CAP" => "CAP", "Sweep" => "Fighter Sweep", "Escort" => "Escort", "CAS" => "CAS", "SEAD" or "Jammer" => "SEAD", "Recon" => "Reconnaissance", "AWACS" => "AWACS", "Tanker" => "Refueling", "OCA" => "Runway Attack", "Antiship" => "Antiship Strike", "CSAR" or "Transport" => "Transport", _ => "Ground Attack",
    };
    // F-14A/B without GPS: the INS knows only the first 3 numbered route points + NTP DP/IP/ST/HA + home base
    internal static readonly string[] F14Ins = ["F-14B", "F-14A-135-GR", "F-14A-135-GR-Early", "F-14A-95-GR"];
    internal static string WpName(Wp r, string type) => r.Kind switch
    {
        "push" => F14Ins.Contains(type) ? "DP" : "PUSH",
        "ip" => "IP",
        "target" => F14Ins.Contains(type) ? "ST" : r.Name switch { "Pilot" => "PILOT", "Approach" => "APPROACH", _ => "TARGET" },
        "egress" => F14Ins.Contains(type) ? "HA" : "EGRESS",
        "orbit" => "STATION",
        "orbit2" => "STATION END",
        "land" => r.Name,
        _ => r.Name,   // nav: standard name (WP1, WP2, …)
    };

    internal static (Base, string) Player(Ctx x, string start)
    {
        var (w, f) = (x.W, x.F);
        var b = MissionEnv.BaseAt(w, f.Route[0].X, f.Route[0].Z);
        var spots = new List<(double X, double Z, int Num, int Type)>();
        if (start is "cold" or "hot" && b.Id > 0)                         // carrier: DCS puts it on the deck
        {
            var all = w.Th.Parking.GetValueOrDefault(b.Id)?.Where(p => (Airframe.Helo(f.Type) ? MissionGround.HeloSpots : MissionGround.PlaneSpots).Contains(p.Type)).ToList() ?? [];
            if (all.Count >= f.Alive) { var s0 = all.MinBy(p => p.Num); spots = all.OrderBy(p => Geo.Dist(p.X, p.Z, s0.X, s0.Z)).Take(f.Alive).ToList(); }
        }
        double spd = Airframe.PerfOf(f.Type).Spd, hdg, alt;
        P lead;
        List<Wp> rest;
        var pts = new List<object?>();
        var ts = start != "air start" && Mission.StartAt(f, start, x.T0) > x.T0.AddMinutes(10) ? Mission.StartAt(f, start, x.T0) : x.T0;   // multiplayer: a flight starting later appears only at its time
        if (start == "air start")
        {
            var pos = Routing.PosAt(f, x.T0);
            rest = f.Route.Where(r => r.T > x.T0 && r.Kind != "start").ToList();
            if (rest.Count == 0) throw new ArgumentException("Flight is almost back already");
            lead = new P(pos.X, pos.Z);
            hdg = Geo.Brg(lead, new P(rest[0].X, rest[0].Z));
            alt = Math.Max(pos.Alt, w.Th.Peak(pos.X, pos.Z, 2000) + Mission.Above(f.Type));
            pts.Add(Pt(x, lead.X, lead.Z, alt, spd, "Turning Point", "Turning Point", "START", x.T0, []));
        }
        else
        {
            rest = f.Route.Skip(1).ToList();
            var (type, action) = start switch { "cold" => ("TakeOffParking", "From Parking Area"), "hot" => ("TakeOffParkingHot", "From Parking Area Hot"), _ => ("TakeOff", "From Runway") };
            lead = spots.Count > 0 ? new P(spots[0].X, spots[0].Z) : new P(b.X, b.Z);
            hdg = b.RwyHdg; alt = b.Elev; spd = 0;
            pts.Add(Pt(x, lead.X, lead.Z, b.Elev, 0, type, action, b.Name, ts, [], b.Id));
        }
        x.Wps.Add((start == "air start" ? "Start (air)" : b.Name, lead.X, lead.Z, alt, start == "air start" ? x.T0 : f.Takeoff));
        foreach (var r in rest) { pts.Add(Leg(x, r, WpName(r, f.Type), [])); x.Wps.Add((WpName(r, f.Type), r.X, r.Z, r.Alt, r.T)); }
        var units = new List<object?>();
        for (int n = 1; n <= f.Alive; n++)
        {
            var p = start == "air start" ? MissionAir.Wing(lead, hdg, n) : spots.Count >= n ? new P(spots[n - 1].X, spots[n - 1].Z) : lead;
            bool human = w.Mp ? (f.Crew == "" ? "P" : f.Crew).ElementAtOrDefault(n - 1) == 'P' : n == 1;   // single player: only aircraft 1
            var u = MissionAir.AirUnit(x, f, n, p, alt, hdg, spd, human ? (w.Mp ? "Client" : "Player") : MissionAir.PilotSkill(x, f, n));
            if (spots.Count >= n) u["parking"] = spots[n - 1].Num;
            else if (b.Id < 0 && start != "air start") u["parking"] = u["parking_id"] = $"{n}";   // carrier: without a deck spot DCS does not place the aircraft (free camera)
            u["Radio"] = MissionComms.Radios(w, f);
            if (human) x.Seats.Add(u);
            units.Add(u);
        }
        x.Add(f.Side, Sar.SqnOf(w, f).Country, Mission.Cat(f.Type), MissionAir.Group(x, f, pts, units, x.Sec(ts)));
        return (b, start);
    }
    internal static string Gn(Flight f) => $"F{f.Id} {f.Callsign}" + (f.Owner != "" ? $" ({f.Owner})" : "");   // group name (multiplayer: with the player)

    /// Attack task from the IP: group directly in the mission, airfield = runway, otherwise bomb drop on the target point.
    internal static Dictionary<string, object?>? Attack(Ctx x, Flight c)
    {
        if (!Loadout.Attack.Contains(c.Task) || c.Task == "CAS" || c.Route.FirstOrDefault(r => r.Kind == "target") is not { } tgt) return null;
        if (c.TargetKind == "obj" && x.W.Objs.FirstOrDefault(o => o.Id == c.Target) is { } po && Scenario.Parts.ContainsKey(po.Kind) && !(po.Kind == OK.Airbase && po.BaseId <= 0))
        {
            int pi = c.Part >= 0 ? c.Part : AirCombat.AutoPart(x.W, po);                 // target point: runway or the buildings of the part
            if (po.Kind == OK.Airbase && pi == 0) return Tk("BombingRunway", Atk(("runwayId", po.BaseId)));
            var at = MissionGround.Spots(x, po).Where((_, i) => Scenario.PartAt(po.Kind, i) == pi).ToList();
            if (at.Count > 0) return Tk("Bombing", Atk(("x", at.Average(p => p.X)), ("y", at.Average(p => p.Z))));
        }
        var key = c.TargetKind switch { "obj" => "O", "unit" => "U", "convoy" => "C", _ => "?" } + c.Target;
        bool decoy = c.TargetKind == "obj" && x.W.Objs.FirstOrDefault(o => o.Id == c.Target) is { Decoy: true };   // decoy = statics: bomb onto the point
        return !decoy && x.Gids.TryGetValue(key, out var g) ? Tk("AttackGroup", Atk(("groupId", g))) : Tk("Bombing", Atk(("x", tgt.X), ("y", tgt.Z)));
    }


    internal static double RouteDist(Ctx x, double px, double pz) =>
        x.Wps.Zip(x.Wps.Skip(1)).Select(s => Geo.SegDist(new P(px, pz), new P(s.First.X, s.First.Z), new P(s.Second.X, s.Second.Z))).DefaultIfEmpty(0).Min();

    /// Front line west→east: middles of the paths between red and blue towns, grouped into 19 strips (median of the north position).
    public static List<P> Flot(World w)
    {
        var m = w.Edges.Select(e => (A: w.Nodes[e.A], B: w.Nodes[e.B])).Where(e => e.A.Owner != Side.None && e.B.Owner != Side.None && e.A.Owner != e.B.Owner)
            .Select(e => new P((e.A.X + e.B.X) / 2, (e.A.Z + e.B.Z) / 2)).ToList();
        if (m.Count < 2) return [];
        double z0 = m.Min(p => p.Z), step = (m.Max(p => p.Z) - z0) / 19 + 1;
        return m.GroupBy(p => (int)((p.Z - z0) / step)).OrderBy(g => g.Key)
            .Select(g => { var xs = g.Select(p => p.X).Order().ToList(); return new P(xs[xs.Count / 2], g.Average(p => p.Z)); }).ToList();
    }

    // ---------- waypoints and tasks ----------

    internal static Dictionary<string, object?> Pt(Ctx x, double px, double pz, double alt, double spd, string type, string action, string name, DateTime t, List<Dictionary<string, object?>> tasks, int airdrome = 0)
    {
        for (int i = 0; i < tasks.Count; i++) tasks[i]["number"] = i + 1;
        var d = Mission.D(("x", px), ("y", pz), ("alt", Math.Round(alt)), ("alt_type", "BARO"), ("type", type), ("action", action), ("speed", spd), ("speed_locked", true),
            ("ETA", Math.Max(0, x.Sec(t))), ("ETA_locked", false), ("name", name), ("formation_template", ""),
            ("task", Mission.D(("id", "ComboTask"), ("params", Mission.D(("tasks", tasks.Cast<object?>().ToList()))))));
        if (airdrome > 0) d["airdromeId"] = airdrome;
        else if (airdrome < 0) { d["linkUnit"] = x.Cv; d["helipadId"] = x.Cv; }   // carrier
        return d;
    }

    internal static Dictionary<string, object?> Leg(Ctx x, Wp r, string name, List<Dictionary<string, object?>> tasks) => r.Kind == "land"
        ? Pt(x, r.X, r.Z, r.Alt, r.Spd, "Land", "Landing", name, r.T, [], MissionEnv.BaseAt(x.W, r.X, r.Z).Id)
        : Pt(x, r.X, r.Z, r.Alt, r.Spd, "Turning Point", "Turning Point", name, r.T, tasks);

    internal static Dictionary<string, object?> Tk(string id, Dictionary<string, object?> prm) => Mission.D(("enabled", true), ("auto", false), ("id", id), ("params", prm));
    internal static Dictionary<string, object?> Engage(string key, double maxDist, params string[] types)
    {
        var t = Tk("EngageTargets", Mission.D(("targetTypes", types.Cast<object?>().ToList()), ("priority", 0), ("maxDistEnabled", true), ("maxDist", maxDist)));
        t["key"] = key;
        return t;
    }
    internal static Dictionary<string, object?> Wrapped(string id, Dictionary<string, object?> prm) => Tk("WrappedAction", Mission.D(("action", Mission.D(("id", id), ("params", prm)))));
    internal static Dictionary<string, object?> Opt(int name, object value) => Wrapped("Option", Mission.D(("name", name), ("value", value)));
    internal static Dictionary<string, object?> Orbit(double alt, double spd, double sec) => Tk("ControlledTask", Mission.D(
        ("task", Mission.D(("id", "Orbit"), ("params", Mission.D(("altitude", Math.Round(alt)), ("pattern", "Race-Track"), ("speed", spd))))),
        ("stopCondition", Mission.D(("duration", Math.Max(60, Math.Round(sec)))))));
    internal static Dictionary<string, object?> Escort(int gid) => Tk("Escort", Mission.D(("groupId", gid), ("engagementDistMax", 60000), ("lastWptIndexFlag", false), ("lastWptIndexFlagChangeManually", true),
        ("targetTypes", Mission.L("Planes")), ("noTargetTypes", Mission.L("Helicopters")), ("pos", Mission.D(("x", -500), ("y", 0), ("z", 200)))));
    internal static Dictionary<string, object?> Atk(params (string K, object? V)[] kv)
    {
        var d = Mission.D(("attackQtyLimit", false), ("attackQty", 1), ("expend", "Auto"), ("groupAttack", true), ("altitudeEnabled", false), ("altitude", 2000), ("directionEnabled", false), ("direction", 0));
        foreach (var (k, v) in kv) d[k] = v;
        return d;
    }

    // ---------- ground troops, sites, buildings ----------


    internal static List<P> Spread(P c, int n, double hdg, double gap) =>
        Enumerable.Range(0, n).Select(i => Geo.Move(Geo.Move(c, hdg + 90, (i % 4 - 1.5) * gap), hdg + 180, i / 4 * gap)).ToList();
}
