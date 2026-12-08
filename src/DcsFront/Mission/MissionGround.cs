using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;


namespace DcsFront;

/// Ground objects along the route: units, IADS sites, buildings, convoys, ships, parked aircraft, wrecks.
static class MissionGround
{
    internal static readonly int[] PlaneSpots = [68, 72, 100, 104], HeloSpots = [40, 104];      // Term_Type: shelter, aircraft, open; helicopter, open

    internal static void Ground(Ctx x, Unit u)
    {
        var w = x.W;
        var tpl = Scenario.Templates[u.Template];
        int n = Math.Clamp((int)Math.Round(tpl.Length * u.Str), 1, tpl.Length);
        var c = w.Th.Land(u.X, u.Z);
        var en = w.Nodes.Where(m => m.Owner != u.Side).MinBy(m => Geo.Dist(m.X, m.Z, c.X, c.Z));
        double hdg = en == null ? 0 : Geo.Brg(c, new P(en.X, en.Z));
        var veh = MissionTasks.Spread(c, n, hdg, 60).Select((p, i) => (tpl[i], $"U{u.Id}-{i + 1}", p, hdg)).ToList();
        var path = (u.Next >= 0 ? new[] { u.Next } : []).Concat(u.Path).Take(4).Select(id => new P(w.Nodes[id].X, w.Nodes[id].Z)).ToList();
        string country = Mission.TplCountry.GetValueOrDefault(u.Template.Split('-')[0], "USA");
        var e = x.Dyn(country, "vehicle", Vehicles(x, x.Gids[$"U{u.Id}"], $"U{u.Id} {u.Name}", veh, path, Mission.Skill[Math.Clamp((int)(u.Exp * 4), 0, 3)], u.Side != w.Player), $"U{u.Id}", Mission.GroundR);
        // artillery within range of the enemy front really fires in DCS (FireAtPoint, the script repeats every few minutes)
        if (u.Kind == UK.Art && w.Nodes.Where(m => m.Owner == u.Side.Enemy() && Geo.Dist(m.X, m.Z, c.X, c.Z) < 20000).MinBy(m => Geo.Dist(m.X, m.Z, c.X, c.Z)) is { } tgt)
            e["fire"] = Mission.D(("x", Math.Round(tgt.X)), ("z", Math.Round(tgt.Z)));
    }

    /// Base of the security line: 3 vehicles of the owning unit, front toward the enemy. Group "L…" (no campaign unit),
    /// vehicles "U{id}-1xx": losses hit the unit like its own vehicles.
    internal static void Post(Ctx x, FrontGeo.Post p, int k)
    {
        var u = x.W.Units.First(u => u.Id == p.Unit);
        var tpl = Scenario.Templates[u.Template];
        var c = x.W.Th.Land(p.X, p.Z);
        var t = x.W.Nodes[p.Toward];
        double hdg = Geo.Brg(c, new P(t.X, t.Z));
        var veh = MissionTasks.Spread(c, Math.Min(3, tpl.Length), hdg, 60).Select((q, i) => (tpl[i], $"U{u.Id}-{100 + 3 * k + i}", q, hdg)).ToList();
        x.Gids[$"L{k}"] = ++x.Gid;
        x.Dyn(Mission.TplCountry.GetValueOrDefault(u.Template.Split('-')[0], "USA"), "vehicle",
            Vehicles(x, x.Gids[$"L{k}"], $"L{k} Outpost {u.Name}", veh, [], Mission.Skill[Math.Clamp((int)(u.Exp * 4), 0, 3)], u.Side != x.W.Player), $"L{k}", Mission.GroundR);
    }

    internal static void Site(Ctx x, Obj o)
    {
        var parts = Scenario.Sams[o.Sys].Parts;
        int nl = parts.Where(p => Mission.Role(p.T) == "l").Sum(p => p.N), li = 0, k = 0;
        double ring = o.Sys is "SA-10" or "Patriot" ? 220 : 110;
        var c = x.W.Th.Land(o.X, o.Z);
        var veh = new List<(string T, string N, P P, double H)>();
        foreach (var (t, n) in parts)
            for (int i = 0; i < n; i++)
            {
                string role = Mission.Role(t);
                var p = role == "l" ? Geo.Move(c, 360.0 * li++ / Math.Max(1, nl), ring) : Geo.Move(c, 72.0 * k, k == 0 ? 0 : 50);
                k++;
                veh.Add((t, $"O{o.Id}-{k}-{role}", p, role == "l" ? Geo.Brg(c, p) : 0));
            }
        x.Elems[$"O{o.Id}"] = veh.Select(v => (v.T, v.P)).ToList();   // decoys look real on the target sheet
        string country = o.Side == Side.Red ? x.W.S.RedC : x.W.S.BlueSite;
        if (o.Decoy)                                                        // decoy: vehicles as statics – look real, do not radiate or shoot
            foreach (var (t, n, p, h) in veh) x.Add(o.Side, country, "static", Static(x, n, t, "Air Defence", p, h, false, o.Side != x.W.Player));
        else
        {
            var e = x.Dyn(country, "vehicle", Vehicles(x, x.Gids[$"O{o.Id}"], $"O{o.Id} {o.Name}", veh, [], "Excellent", o.Side != x.W.Player, sam: o.Kind == OK.Sam), $"O{o.Id}", o.Kind == OK.Sam ? Mission.GroundR + Math.Clamp(o.Ring > 0 ? o.Ring : o.Range, 110000, 220000) : Mission.GroundR + o.Range);   // the unit template draws its ring outside the site; the SAM spawn bubble covers it
            if (o.Kind != OK.Sam) return;
            e["iads"] = Math.Round(o.Range);                               // IADS in the script: dark until target in range, network = covering early-warning radars/AWACS
            e["net"] = x.W.Objs.Where(r => r.Side == o.Side && r.Kind == OK.Ewr && r.Health > 0.3 && Geo.Dist(r.X, r.Z, o.X, o.Z) < r.Range * 0.8).Select(r => (object?)$"O{r.Id}")
                .Concat(x.W.Flights.Where(f => f.Side == o.Side && f.Task == "AWACS" && !f.Done && (AirCombat.Up(f) || f.Status == "planned" && f.Takeoff < x.T0.AddHours(2)) && f.Route.Any(p => Geo.Dist(p.X, p.Z, o.X, o.Z) < 320000)).Select(f => (object?)$"F{f.Id}")).ToList();
        }
    }

    /// Layout of the buildings of a target (order as Scenario.Statics); airfield: 900 m beside the runway
    internal static List<P> Spots(Ctx x, Obj o)
    {
        int n = Scenario.Statics[o.Kind].Length;
        var c = new P(o.X, o.Z);
        if (o.Kind == OK.Airbase && x.W.Th.Bases.FirstOrDefault(b => b.Id == o.BaseId) is { } ab) c = Geo.Move(c, ab.RwyHdg + 90, 900);
        c = x.W.Th.Land(c.X, c.Z);
        return Enumerable.Range(0, n).Select(i => Geo.Move(c, 360.0 * i / n + 15, i == 0 ? 0 : 120)).ToList();
    }

    /// Buildings of a target as statics, per part as many destroyed as its state says. Name O{id}-{i}/{n}: DEAD → part (Scenario.PartAt).
    internal static void Buildings(Ctx x, Obj o)
    {
        var types = Scenario.Statics[o.Kind];
        var parts = Scenario.Parts[o.Kind];
        int n = types.Length;
        if (n == 0) return;
        var at = Spots(x, o);
        x.Elems[$"O{o.Id}"] = types.Select((t, i) => ($"{parts[Scenario.PartAt(o.Kind, i)].Name}: {t.TrimStart('.')}", at[i])).ToList();
        for (int k = 0, i = 0; k < parts.Length; k++)
        {
            int m = parts[k].Types.Length, dead = (int)Math.Round(m * (1 - o.P(parts[k].Name)));
            for (int j = 0; j < m; j++, i++)
                x.Add(o.Side, o.Side == Side.Red ? x.W.S.RedC : x.W.S.BlueC, "static",
                    Static(x, $"O{o.Id}-{i + 1}/{n}", types[i], MissionEnv.Warehouse.Contains(types[i]) ? "Warehouses" : "Fortifications", at[i], 0, j < dead, o.Side != x.W.Player));
        }
    }

    internal static void Convoy(Ctx x, Convoy cv)
    {
        var w = x.W;
        string country = cv.Side == Side.Red ? w.S.RedC : w.S.BlueSite;
        if (cv.Ship) { x.Dyn(country, "ship", Ship(x, cv), $"C{cv.Id}", Mission.GroundR + FrontGeo.NavyRange(cv)); return; }
        var tpl = Scenario.Templates[cv.Side == Side.Red ? "Convoy-RU" : "Convoy-BL"];
        int n = Math.Clamp(cv.Trucks, 1, 10);
        var path = cv.Path.Skip(cv.Leg).Take(5).Select(id => new P(w.Nodes[id].X, w.Nodes[id].Z)).ToList();
        var c = w.Th.Land(cv.X, cv.Z);
        double hdg = path.Count > 0 ? Geo.Brg(c, path[0]) : 0;
        var veh = Enumerable.Range(0, n).Select(i => (tpl[i % tpl.Length], $"C{cv.Id}-{i + 1}/{n}", Geo.Move(c, hdg + 180, i * 40.0), hdg)).ToList();
        x.Dyn(country, "vehicle", Vehicles(x, x.Gids[$"C{cv.Id}"], $"C{cv.Id} {(cv.Rail ? "Train" : "Convoy")}", veh, path, "Average", cv.Side != w.Player, 12), $"C{cv.Id}", Mission.GroundR);
        // freight train: the script puts a real train on the nearest track when it appears and then removes the trucks (if that fails, the trucks stay)
        if (cv.Rail && path.Count > 0)
            x.Trains.Add(Mission.D(("g", $"C{cv.Id} Train"), ("id", cv.Id), ("n", Math.Clamp(cv.Trucks, 2, 12)), ("c", Mission.Countries[country]),
                ("tx", Math.Round(path[^1].X)), ("tz", Math.Round(path[^1].Z))));
    }

    /// Ships: from the current position to 4 km before the port (DCS ships do not run ashore). Warships: line ahead, hold position.
    internal static Dictionary<string, object?> Ship(Ctx x, Convoy cv)
    {
        var p = x.W.Objs.First(o => o.Id == cv.To);
        var c = new P(cv.X, cv.Z);
        double brg = Geo.Brg(c, new P(p.X, p.Z));
        var berth = Geo.Move(new P(p.X, p.Z), brg + 180, 4000);
        Dictionary<string, object?> Pt(P q, double v, double eta) => Mission.D(("x", q.X), ("y", q.Z), ("alt", 0), ("alt_type", "BARO"), ("type", "Turning Point"), ("action", "Turning Point"),
            ("speed", v), ("speed_locked", true), ("ETA", Math.Round(eta)), ("ETA_locked", false), ("name", ""), ("formation_template", ""), ("task", Mission.D(("id", "ComboTask"), ("params", Mission.D(("tasks", Mission.D()))))));
        List<string> ships = cv.Navy ? [.. cv.Types.Take(Math.Max(1, cv.Trucks))] : [cv.Side == Side.Red ? "Dry-cargo ship-2" : "Dry-cargo ship-1"];
        return Mission.D(("groupId", x.Gids[$"C{cv.Id}"]), ("name", cv.Navy ? $"C{cv.Id} {cv.Name}" : $"C{cv.Id} Freighter"), ("tasks", Mission.D()), ("start_time", 0), ("visible", false), ("hidden", cv.Side != x.W.Player),
            ("hiddenOnMFD", false), ("hiddenOnPlanner", false), ("lateActivation", false), ("uncontrolled", false),
            ("route", Mission.D(("points", cv.Navy ? Mission.L(Pt(c, 0, 0)) : Mission.L(Pt(c, 0, 0), Pt(berth, 6.9, Geo.Dist(c.X, c.Z, berth.X, berth.Z) / 6.9))))),
            ("units", Mission.L([.. ships.Select((t, i) => (object?)Mission.D(("unitId", ++x.Uid), ("name", $"C{cv.Id}-{i + 1}/{ships.Count}"), ("type", t), ("skill", cv.Navy ? "Excellent" : "Average"),
                ("x", Geo.Move(c, brg + 180, i * 800.0).X), ("y", Geo.Move(c, brg + 180, i * 800.0).Z), ("heading", brg * Math.PI / 180), ("transportable", Mission.D(("randomTransportable", false))), ("frequency", 127500000), ("modulation", 0)))])),
            ("x", c.X), ("y", c.Z));
    }

    /// Target airfield of an attack: aircraft of the squadrons there stand on the parking spots.
    internal static void Parked(Ctx x, Obj ab)
    {
        var w = x.W;
        var spots = (w.Th.Parking.GetValueOrDefault(ab.BaseId) ?? []).Where(p => PlaneSpots.Contains(p.Type)).OrderBy(p => p.Num).ToList();
        int k = 0;
        foreach (var q in w.Sqns.Where(q => q.Base == ab.Id && q.Ac > 0))
            for (int i = 0; i < Math.Min(q.Ac, 4) && k < spots.Count; i++, k++)
                x.Add(q.Side, q.Country, "static", Static(x, $"Q{q.Id}-{i + 1}", q.Type, Airframe.Helo(q.Type) ? "Helicopters" : "Planes", new P(spots[k].X, spots[k].Z), 0, false, q.Side != w.Player));
    }

    internal static Dictionary<string, object?> Vehicles(Ctx x, int gid, string name, List<(string T, string N, P P, double H)> veh, List<P> path, string skill, bool hidden, double spd = 6, bool sam = false, List<object?>? extra = null)
    {
        double eta = 0; var last = veh[0].P;                       // scheduled time per point: the script later puts groups appearing late at the scheduled position
        Dictionary<string, object?> V(P p, string action, double v)
        {
            eta += v > 0 ? Geo.Dist(last.X, last.Z, p.X, p.Z) / v : 0; last = p;
            return Mission.D(("x", p.X), ("y", p.Z), ("alt", 0), ("alt_type", "BARO"), ("type", "Turning Point"), ("action", action),
                ("speed", v), ("speed_locked", true), ("ETA", Math.Round(eta)), ("ETA_locked", false), ("name", ""), ("formation_template", ""), ("task", Mission.D(("id", "ComboTask"), ("params", Mission.D(("tasks", Mission.D()))))));
        }
        var p0 = V(veh[0].P, "Off Road", 0);
        var opts = sam ? new List<object?> { MissionTasks.Opt(8, 0), MissionTasks.Opt(9, 2) } : [MissionTasks.Opt(8, 0)];
        if (extra != null) opts.AddRange(extra);
        for (int i = 0; i < opts.Count; i++) ((Dictionary<string, object?>)opts[i]!)["number"] = i + 1;
        p0["task"] = Mission.D(("id", "ComboTask"), ("params", Mission.D(("tasks", opts))));
        var pts = new List<object?> { p0 };
        pts.AddRange(path.Select(p => (object?)V(p, "On Road", spd)));
        return Mission.D(("groupId", gid), ("name", name), ("task", "Ground Nothing"), ("taskSelected", true), ("tasks", Mission.D()), ("start_time", 0),
            ("visible", false), ("hidden", hidden), ("hiddenOnMFD", false), ("hiddenOnPlanner", false), ("lateActivation", false), ("manualHeading", false), ("uncontrolled", false),
            ("route", Mission.D(("points", pts), ("spans", Mission.D()))),
            ("units", veh.Select(v => (object?)Mission.D(("unitId", ++x.Uid), ("name", v.N), ("type", v.T), ("skill", skill), ("x", v.P.X), ("y", v.P.Z), ("heading", v.H * Math.PI / 180), ("playerCanDrive", false))).ToList()),
            ("x", veh[0].P.X), ("y", veh[0].P.Z));
    }

    /// Category of a vehicle as static (wreck).
    internal static string StaticCat(string t) =>
        t.Contains("Ural") || t.Contains("KAMAZ") || t.Contains("GAZ") || t.Contains("M 818") || t.Contains("HEMTT") ? "Unarmed"
        : t.Contains("SAU") || t.Contains("Grad") || t is "M-109" or "MLRS" ? "Artillery"
        : t.Contains("Tunguska") || t.Contains("Strela") || t.Contains("Osa") || t.Contains("ZSU") || t.Contains("Avenger") || t.Contains("Tor ") || t is "Gepard" or "M6 Linebacker" ? "Air Defence"
        : "Armor";

    internal static Dictionary<string, object?> Static(Ctx x, string name, string type, string cat, P p, double hdg, bool dead, bool hidden) =>
        Mission.D(("groupId", ++x.Gid), ("name", name), ("dead", dead), ("heading", hdg), ("hidden", hidden), ("linkOffset", false), ("x", p.X), ("y", p.Z),
          ("route", Mission.D(("points", Mission.L(Mission.D(("action", ""), ("alt", 0), ("formation_template", ""), ("name", ""), ("speed", 0), ("type", ""), ("x", p.X), ("y", p.Z)))))),
          ("units", Mission.L(Mission.D(("unitId", ++x.Uid), ("name", name), ("type", type), ("category", cat), ("canCargo", false), ("heading", hdg), ("x", p.X), ("y", p.Z)))));

    // ---------- assemble the mission ----------

    /// Splash Damage (Stevey666, forum/user files): lies with the player under <data folder>\scripts, built into every mission. Not in the package – someone else's script.
    public static string? Splash => Program.Opt("Splash") && Directory.Exists(Path.Combine(Program.Dir, "scripts"))
        ? Directory.GetFiles(Path.Combine(Program.Dir, "scripts"), "Splash_Damage*.lua").OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault() : null;
}
