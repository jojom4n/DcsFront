using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;


namespace DcsFront;

/// AI flights, groups, units, pylons, callsigns and the spawn bubble.
static class MissionAir
{
    internal static readonly string[] AwacsCs = ["Overlord", "Magic", "Wizard", "Focus", "Darkstar"], TankerCs = ["Texaco", "Arco", "Shell"];

    /// Aircraft carrier with escort: runs back and forth into the wind (wind over deck), TACAN/ICLS, supercarrier adds Link 4 and ACLS, radio 127.5.
    internal static void Carrier(Ctx x)
    {
        var w = x.W;
        if (w.Objs.FirstOrDefault(o => o.Kind == OK.Airbase && o.BaseId < 0) is not { } cv) return;
        var (name, ch, cs) = Scenario.Carriers[cv.Sys];
        var c = new P(cv.X, cv.Z);
        bool Open(double h) => Enumerable.Range(1, 20).All(i => Geo.Move(c, h, i * 2000) is var p && w.Th.Water(p.X, p.Z));
        double hdg = new double[] { 0, 30, -30, 60, -60, 90, -90, 180 }.Select(d => (w.Wx.WindDir + d + 360) % 360).FirstOrDefault(Open, w.Wx.WindDir);
        var up = Geo.Move(c, hdg, 40000);
        x.Cv = ++x.Uid;
        bool sc = cv.Sys.StartsWith("CVN_");
        var tasks = new List<Dictionary<string, object?>?>
        {
            MissionTasks.Wrapped("ActivateBeacon", Mission.D(("type", 4), ("system", 3), ("AA", false), ("unitId", x.Cv), ("modeChannel", "X"), ("channel", ch), ("callsign", cs), ("bearing", true), ("frequency", (1087.0 + ch) * 1e6))),
            Scenario.Catapult(cv.Sys) ? MissionTasks.Wrapped("ActivateICLS", Mission.D(("type", 131584), ("channel", 11), ("unitId", x.Cv))) : null,   // the Tarawa recovers short and vertical: no approach system
        };
        if (sc) { tasks.Add(MissionTasks.Wrapped("ActivateLink4", Mission.D(("unitId", x.Cv), ("frequency", 336000000)))); tasks.Add(MissionTasks.Wrapped("ActivateACLS", Mission.D(("unitId", x.Cv)))); }
        var shot = tasks.Where(t => t != null).Select(t => t!).ToList();
        for (int i = 0; i < shot.Count; i++) shot[i]["number"] = i + 1;
        var pts = Enumerable.Range(0, 10).Select(i => (object?)Mission.D(("x", (i % 2 == 0 ? c : up).X), ("y", (i % 2 == 0 ? c : up).Z), ("alt", 0), ("alt_type", "BARO"), ("type", "Turning Point"), ("action", "Turning Point"),
            ("speed", 12.9), ("speed_locked", true), ("ETA", 0), ("ETA_locked", i == 0), ("name", ""), ("formation_template", ""),
            ("task", Mission.D(("id", "ComboTask"), ("params", Mission.D(("tasks", i == 0 ? shot.Cast<object?>().ToList() : Mission.L()))))))).ToList();
        double rad = hdg * Math.PI / 180;
        object? Ship(string type, string n, int id, P p) => Mission.D(("type", type), ("unitId", id), ("name", n), ("skill", "Excellent"), ("x", p.X), ("y", p.Z), ("heading", rad),
            ("frequency", 127500000), ("modulation", 0), ("transportable", Mission.D(("randomTransportable", false))));
        var units = Mission.L(Ship(cv.Sys, name, x.Cv, c), Ship("TICONDEROG", $"{cs} Escort CG", ++x.Uid, Geo.Move(c, hdg + 120, 2000)), Ship("USS_Arleigh_Burke_IIa", $"{cs} Escort DDG", ++x.Uid, Geo.Move(c, hdg - 120, 2000)));
        x.Add(Side.Blue, "USA", "ship", Mission.D(("groupId", ++x.Gid), ("name", "CV " + name), ("hidden", false), ("visible", false), ("start_time", 0), ("tasks", Mission.D()),
            ("hiddenOnMFD", false), ("hiddenOnPlanner", false), ("lateActivation", false), ("uncontrolled", false), ("route", Mission.D(("points", pts))), ("units", units), ("x", c.X), ("y", c.Z)));
        if (x.Mine.Any(f => Home(w, f).Id < 0))
            x.Notes.Add($"Carrier {name}: TACAN {ch}X {cs}{(Scenario.Catapult(cv.Sys) ? ", ICLS 11" + (sc ? ", Link 4 336.0, ACLS" : "") : ", no ICLS – short and vertical recovery")}, radio 127.5 AM, heading {hdg:000}° into the wind.");
    }

    internal static P Wing(P lead, double hdg, int n) => n == 1 ? lead : Geo.Move(lead, hdg + 180 + (n % 2 == 0 ? -35 : 35), 250.0 * (n - 1));

    internal static void AiFlight(Ctx x, Flight c)
    {
        var w = x.W;
        var sp = c.Takeoff.AddMinutes(6) > x.T0 ? c.Takeoff.AddMinutes(6) : x.T0;   // flights starting later appear in the air shortly after takeoff
        var rest = c.Route.Where(r => r.T > sp && r.Kind != "start").ToList();
        if (rest.Count == 0) return;
        var pos = Routing.PosAt(c, sp);
        var at = new P(pos.X, pos.Z);
        double alt = Math.Max(pos.Alt, w.Th.Peak(pos.X, pos.Z, 2000) + Mission.Above(c.Type)), spd = Airframe.PerfOf(c.Type).Spd, hdg = Geo.Brg(at, new P(rest[0].X, rest[0].Z));
        var units = new List<object?>();
        for (int n = 1; n <= c.Alive; n++) units.Add(AirUnit(x, c, n, Wing(at, hdg, n), alt, hdg, spd, PilotSkill(x, c, n)));
        var first = EnRoute(x, c, (int)((Dictionary<string, object?>)units[0]!)["unitId"]!);
        first.AddRange(Leash(c));
        var o1 = c.Route.FirstOrDefault(r => r.Kind == "orbit"); var o2 = c.Route.FirstOrDefault(r => r.Kind == "orbit2");
        if (o1 != null && o2 != null && sp >= o1.T && sp < o2.T) first.Add(MissionTasks.Orbit(o1.Alt, spd, (o2.T - sp).TotalSeconds));   // already on station
        var attack = MissionTasks.Attack(x, c);
        if (attack != null && !rest.Any(r => r.Kind == "ip") && rest.Any(r => r.Kind == "target")) first.Add(attack);   // IP already passed
        var pts = new List<object?> { MissionTasks.Pt(x, at.X, at.Z, alt, spd, "Turning Point", "Turning Point", "", sp, first) };
        foreach (var r in rest)
        {
            var tasks = new List<Dictionary<string, object?>>();
            if (r.Kind == "orbit" && o2 != null) tasks.Add(MissionTasks.Orbit(r.Alt, spd, (o2.T - r.T).TotalSeconds));
            if (r.Kind == "ip" && attack != null) tasks.Add(attack);
            pts.Add(MissionTasks.Leg(x, r, "", tasks));
        }
        string? dep = c.TargetKind switch { "obj" => "O", "unit" => "U", "convoy" => "C", _ => null } is { } k && x.Gids.ContainsKey(k + c.Target) ? k + c.Target : null;
        x.Dyn(Sar.SqnOf(w, c).Country, Mission.Cat(c.Type), Group(x, c, pts, units, 0), $"F{c.Id}", Bubble(x, c), dep);
    }

    /// At what distance to the player an AI flight appears in DCS: enemy fighters (BVR, radar picture), own package and
    /// AWACS/tanker early, helicopters late (low, only visible close by), all others in the middle.
    internal static double Bubble(Ctx x, Flight c) =>
        x.Mine.Any(m => m.Pkg == c.Pkg) || c.Side == x.F.Side && c.Task is "AWACS" or "Tanker" || c.Side != x.F.Side && c.Task is "CAP" or "Sweep" or "Escort" ? Mission.AirR
        : Airframe.Helo(c.Type) ? Mission.HeloR : Mission.MidR;

    internal static List<Dictionary<string, object?>> EnRoute(Ctx x, Flight c, int lead)
    {
        switch (c.Task)
        {
            case "CAP": return [MissionTasks.Engage("CAP", 75000, "Air")];                 // not far from the station (SAM umbrella)
            case "Sweep": return [MissionTasks.Engage("CAP", 110000, "Air")];
            case "SEAD": return [MissionTasks.Engage("SEAD", 90000, "Air Defence")];
            case "CAS":                                                        // waits behind the line: attack radius out beyond the line of contact
                var hold = c.Route.FirstOrDefault(r => r.Kind == "orbit");
                double reach = hold != null && c.TargetKind == "node" && c.Target >= 0 && c.Target < x.W.Nodes.Count ? Geo.Dist(hold.X, hold.Z, x.W.Nodes[c.Target].X, x.W.Nodes[c.Target].Z) + 10000 : 0;
                return [MissionTasks.Engage("CAS", Math.Max(25000, reach), "Helicopters", "Ground Units", "Light armed ships")];
            case "AWACS": return [MissionTasks.Tk("AWACS", Mission.D()), MissionTasks.Opt(0, 4)];
            case "Tanker": return [MissionTasks.Tk("Tanker", Mission.D()), MissionComms.Beacon(c, lead), MissionTasks.Opt(0, 4)];
            case "Escort":
                var core = x.W.Flights.FirstOrDefault(o => o.Pkg == c.Pkg && Loadout.Attack.Contains(o.Task) && x.Gids.ContainsKey($"F{o.Id}"));
                return core != null ? [MissionTasks.Escort(x.Gids[$"F{core.Id}"])] : [MissionTasks.Engage("CAP", 60000, "Air")];
            default: return [];
        }
    }

    /// Keep the DCS AI on a leash: evade instead of aborting, bingo = home; attackers only on the assigned target, without air combat and jettison; fighters without ground targets.
    internal static IEnumerable<Dictionary<string, object?>> Leash(Flight c)
    {
        yield return MissionTasks.Opt(1, 2);
        yield return MissionTasks.Opt(6, true);
        if (Loadout.Attack.Contains(c.Task) || c.Task == "SEAD") { yield return MissionTasks.Opt(0, 2); yield return MissionTasks.Opt(14, true); yield return MissionTasks.Opt(15, true); }
        if (c.Task is "CAP" or "Sweep" or "Escort") yield return MissionTasks.Opt(17, true);
        if (c.Task == "Jammer") { yield return MissionTasks.Opt(13, 3); yield return MissionTasks.Opt(0, 3); }   // jammer: ECM always on, self-protection only
    }

    internal static Dictionary<string, object?> Group(Ctx x, Flight f, List<object?> pts, List<object?> units, double startSec)
    {
        var lead = (Dictionary<string, object?>)units[0]!;
        return Mission.D(("groupId", x.Gids[$"F{f.Id}"]), ("name", MissionTasks.Gn(f)), ("task", MissionTasks.DcsTask(f.Task)), ("taskSelected", true), ("tasks", Mission.D()),
            ("uncontrolled", false), ("lateActivation", false), ("hidden", f.Side != x.W.Player), ("hiddenOnMFD", false), ("hiddenOnPlanner", false),
            ("communication", true), ("frequency", f.Freq), ("modulation", 0), ("radioSet", false), ("start_time", startSec),
            ("route", Mission.D(("points", pts))), ("units", units), ("x", lead["x"]), ("y", lead["y"]));
    }

    internal static Dictionary<string, object?> AirUnit(Ctx x, Flight f, int n, P p, double alt, double hdg, double spd, string skill)
    {
        var (fuel, chaff, flare) = MissionEnv.Tanks.GetValueOrDefault(f.Type, (5000, 60, 60));
        var pylons = new Dictionary<int, object?>();
        foreach (var (num, clsid) in Pylons(x.W, f)) pylons[num] = Mission.D(("CLSID", clsid));
        double rad = hdg * Math.PI / 180;
        var k = f.Player ? x.W.KitOf(f.Type) : new Kit();                // the player's equipment applies to his whole flight
        var u = Mission.D(("unitId", ++x.Uid), ("name", $"F{f.Id}-{n}"), ("type", f.Type), ("skill", skill), ("x", p.X), ("y", p.Z), ("alt", Math.Round(alt)), ("alt_type", "BARO"),
            ("speed", spd), ("heading", rad), ("psi", -rad), ("onboard_num", $"{(f.Id * 10 + n) % 1000:000}"), ("hardpoint_racks", true), ("callsign", Callsign(f, n)),
            ("payload", Mission.D(("pylons", pylons), ("fuel", Math.Round(fuel * k.Fuel / 100)), ("chaff", k.Chaff < 0 ? chaff : k.Chaff), ("flare", k.Flare < 0 ? flare : k.Flare), ("gun", k.Gun))));
        if (f.Player && f.Type == "FA-18C_hornet") u["AddPropAircraft"] = Mission.D(("OuterBoard", k.Ripple ? 1 : 0), ("InnerBoard", k.Ripple ? 1 : 0), ("HelmetMountedDevice", k.Hmd));
        return u;
    }

    /// Stores per station: own (planning) or those of the loadout.
    public static IEnumerable<(int Num, string Clsid)> Pylons(World w, Flight f) => f.Pyl != null
        ? f.Pyl.Where(p => p.Value != "").Select(p => (p.Key, p.Value))
        : w.Th.Payloads.GetValueOrDefault(f.Type)?.FirstOrDefault(l => l.Name == f.Load)?.Pylons ?? [];

    /// chaff, flares, cannon for kneeboard and surface
    public static string Ammo(World w, Flight f)
    {
        var (_, chaff, flare) = MissionEnv.Tanks.GetValueOrDefault(f.Type, (5000, 60, 60)); var k = w.KitOf(f.Type);
        return $"{(k.Chaff < 0 ? chaff : k.Chaff)} / {(k.Flare < 0 ? flare : k.Flare)} / {k.Gun} %, internal fuel {k.Fuel} %";
    }

    internal static string PilotSkill(Ctx x, Flight f, int n) => n <= f.Pilots.Count ? Mission.Skill[Math.Clamp(Sar.SqnOf(x.W, f).Pilots[f.Pilots[n - 1]].Skill, 0, 3)] : "Average";

    internal static object Callsign(Flight f, int n)
    {
        var p = f.Callsign.Split(' ');
        if (f.Side == Side.Red) return (Array.IndexOf(FlightOps.RedCs, p[0]) + 1) * 10 + n;
        if (p.Length < 2 || !int.TryParse(p[1], out var fl)) return (int.TryParse(p[0], out var c) ? c : 100) * 10 + n;
        int i = f.Task switch { "AWACS" => Array.IndexOf(AwacsCs, p[0]), "Tanker" => Array.IndexOf(TankerCs, p[0]), _ => Array.IndexOf(FlightOps.BlueCs, p[0]) } + 1;
        return new Dictionary<object, object?> { [1] = Math.Max(1, i), [2] = fl, [3] = n, ["name"] = $"{p[0]}{fl}{n}" };
    }
    public static Base Home(World w, Flight f) => MissionEnv.BaseAt(w, f.Route[0].X, f.Route[0].Z);
}
