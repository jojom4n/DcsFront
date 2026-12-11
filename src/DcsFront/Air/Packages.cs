namespace DcsFront;

/// Flight planning: the packages (one tasking of one target) that flights
/// are built around, and the planning, re-typing and cancelling of them.

class Packages
{

    internal static Pkg NewPkg(World w, Side s, string task, string kind, int target, string name, string why)
    {
        var p = new Pkg { Id = w.NewId(), Side = s, Task = task, TargetKind = kind, Target = target, Why = why };
        p.Name = $"Package {p.Id} – {task} {name}";
        w.Pkgs.Add(p);
        return p;
    }

    /// Build a package: core plus where needed SEAD and escort, common TOT. Also used by the user interface.
    public static Pkg? Package(World w, Side s, string task, string kind, int id, P tgt, string why, int? sqnId = null, DateTime? tot = null)
    {
        string role = Targeting.RoleOf(task);
        var cands = w.Sqns.Where(q => q.Side == s && q.Roles.Contains(role) && (sqnId == null || q.Id == sqnId) && Loadout.CanDo(w, q, task) && Stations.Usable(w, q, 2, sqnId == null)
                                      && Geo.Dist(Stations.BaseOf(w, q).X, Stations.BaseOf(w, q).Z, tgt.X, tgt.Z) < Airframe.PerfOf(q.Type).Radius * 1000 && Air.Reach(w, q, tgt)
                                      && (w.Daylight || Airframe.PerfOf(q.Type).Night)).ToList();
        if (cands.Count == 0) return null;
        var q = cands.OrderBy(q => Geo.Dist(Stations.BaseOf(w, q).X, Stations.BaseOf(w, q).Z, tgt.X, tgt.Z) * (Airframe.Helo(q.Type) ? 0.6 : 1) * (0.8 + 0.4 * w.Rnd())).First();   // helicopters hop forward over field strips (FARP): first
        bool jet = !Airframe.Helo(q.Type);
        double alt = AltOf(q.Type, task);
        var ground = ThreatModel.Threats(w, s);
        var air = ThreatModel.AirThreats(w, s);
        var b = Stations.BaseOf(w, q);
        if (task == "Antiship" && w.Convoys.FirstOrDefault(c => c.Id == id) is { Navy: true } nv)   // shoot outside the ship-borne air defence
            tgt = Geo.Move(tgt, Geo.Brg(tgt, new P(b.X, b.Z)), Math.Clamp(FrontGeo.NavyRange(nv) + 10000, 40000, 90000));
        var galts = Routing.Plans(w, b, tgt, alt, q.Type);
        if (jet) galts = [.. galts, 7500.0];   // SEAD/jammers fly at 7,500 m
        var grid = new ThreatGrid(new(b.X, b.Z), tgt, [.. ground, .. air], galts, w.Th);   // detour around SAM belts and known fighters
        var path = grid.Route(new(b.X, b.Z), tgt, alt);
        double transit = (Geo.Dist(b.X, b.Z, tgt.X, tgt.Z) * 1.15) / Airframe.PerfOf(q.Type).Spd;
        var t0 = tot ?? Airframe.Round5(w.Time.AddMinutes(45).AddSeconds(transit));
        double risk = 0, arisk = 0; var prevP = new P(b.X, b.Z);
        foreach (var pt in path.Append(tgt)) { risk += grid.Risk(prevP, pt, alt, 0, ground.Count, true); arisk += grid.Risk(prevP, pt, alt, ground.Count, grid.Count, false); prevP = pt; }
        string name = Stations.TargetName(w, kind, id);
        var p = NewPkg(w, s, task, kind, id, name, why);
        p.Tot = t0; p.Risk = risk; p.Arisk = arisk;
        var tr = Tasks.All.TryGetValue(task, out var row) ? row : null;
        var ld = Loadout.ChooseLoad(w.Th, q.Type, task, Stations.BaseOf(w, q).Stock < 60);
        int n = Size(w, q, tr, ld, kind, id);
        var core = FlightOps.NewFlight(w, p, q, task, n, tgt, t0, alt, tr?.Hold ?? 0, grid);
        if ((risk > (tr?.SeadRisk ?? 15) || task == "DEAD") && jet)
        {
            var sq = w.Sqns.Where(x => x.Side == s && x.Roles.Contains("SEAD") && Stations.Usable(w, x, 2) && Geo.Dist(Stations.BaseOf(w, x).X, Stations.BaseOf(w, x).Z, tgt.X, tgt.Z) < Airframe.PerfOf(x.Type).Radius * 1000)
                .OrderBy(x => Geo.Dist(Stations.BaseOf(w, x).X, Stations.BaseOf(w, x).Z, tgt.X, tgt.Z)).FirstOrDefault();
            if (sq != null) { int sn = risk > 30 ? 4 : 2; var f = FlightOps.NewFlight(w, p, sq, "SEAD", Math.Min(sn, Math.Max(2, Tasks.All["SEAD"].Min)), tgt, t0.AddMinutes(Tasks.All["SEAD"].Sep), 7500, task == "CAS" ? Tasks.All["SEAD"].Hold : 0, grid); f.Why = task == "CAS" ? $"SEAD for {p.Name}: suppresses air defenses for the whole station" : $"SEAD for {p.Name}: threat along the route {risk:0}"; }
            else if ((task == "DEAD" || risk > 40) && sqnId == null) { Cancel(w, p, "no SEAD available, risk too high"); return null; }   // ordered: flies without SEAD too
            else why += $" · ⚠ air defenses on the route (risk {risk:0}), no SEAD available";
            var jq = risk > (tr?.JamRisk ?? 25) ? w.Sqns.Where(x => x.Side == s && x.Roles.Contains("SEAD") && Stations.Free(w, x) >= 2 && Stations.Usable(w, x, 2) && Geo.Dist(Stations.BaseOf(w, x).X, Stations.BaseOf(w, x).Z, tgt.X, tgt.Z) < Airframe.PerfOf(x.Type).Radius * 1000)
                .OrderBy(x => Geo.Dist(Stations.BaseOf(w, x).X, Stations.BaseOf(w, x).Z, tgt.X, tgt.Z)).FirstOrDefault() : null;
            if (jq != null)                                                     // jammer: stand-off outside the screens, covers the package from TOT -8 to +12 min
            {
                var jb = Stations.BaseOf(w, jq); double hb = Geo.Brg(tgt, new P(jb.X, jb.Z));
                var sp = new[] { 40000, 55000, 70000, 85000 }.SelectMany(d => new[] { 0, -35, 35 }.Select(o => (d, p: Geo.Move(tgt, (hb + o + 360) % 360, d)))).MinBy(c => grid.CostAt(c.p, 7500) * 1e6 + c.d).p;
                var f = FlightOps.NewFlight(w, p, jq, "Jammer", 2, sp, t0.AddMinutes(Tasks.All["Jammer"].Sep), 7500, Tasks.All["Jammer"].Hold, grid);
                f.Why = $"Stand-off jamming for {p.Name}: enemy radars see the package only inside burn-through range";
            }
        }
        bool fighters = w.Flights.Any(f => f.Side != s && Loadout.A2A.Contains(f.Task) && !f.Done && Geo.Dist(f.X, f.Z, tgt.X, tgt.Z) < 150000)
                        || w.Sqns.Any(x => x.Side != s && x.Roles.Contains("CAP") && x.Ac > 0 && Geo.Dist(Stations.BaseOf(w, x).X, Stations.BaseOf(w, x).Z, tgt.X, tgt.Z) < 160000);
        if (fighters && (tr?.EscRisk ?? false) && jet)
        {
            var eq = Pick(w, s, tgt, b, p, q, "Escort", "CAP", "Sweep");
            if (eq != null) { int en = Math.Clamp(2 * Math.Max(1, n / 2), Tasks.All["Escort"].Min, Tasks.All["Escort"].Max); var f = FlightOps.NewFlight(w, p, eq, "Escort", en, tgt, t0.AddMinutes(Tasks.All["Escort"].Sep), alt + 1500, 0, grid); f.Why = $"Escort for {p.Name}: enemy fighters expected"; }
        }
        if (arisk > 10 && (tr?.SweepRisk ?? false) && jet)                               // fighters on the route: a fighter sweep clears the area before the package
        {
            var sq = Pick(w, s, tgt, b, p, q, "Sweep", "CAP", "Escort");
            if (sq != null) { var sb = Stations.BaseOf(w, sq); var f = FlightOps.NewFlight(w, p, sq, "Sweep", Tasks.All["Sweep"].Min, tgt, t0.AddMinutes(Tasks.All["Sweep"].Sep), alt + 2500, 0, new ThreatGrid(new(sb.X, sb.Z), tgt, ThreatModel.Threats(w, s), Routing.Plans(w, sb, tgt, alt + 2500, sq.Type), w.Th)); f.Why = $"Fighter sweep ahead of {p.Name}: enemy fighters on the route"; }
            else why += " · ⚠ fighters on the route, no fighter sweep available";
        }
        if (tr?.TarCap ?? false)                                                          // TARCAP: cover the target area while the strikers work (BMS TARCAP)
        {
            var cq = Pick(w, s, tgt, b, p, q, "CAP", "Escort", "Sweep");                   // fighter units fly CAP, escort and sweep interchangeably
            if (cq != null) { var f = FlightOps.NewFlight(w, p, cq, "TARCAP", Tasks.All["TARCAP"].Min, tgt, t0.AddMinutes(Tasks.All["TARCAP"].Sep), alt + 2000, Tasks.All["TARCAP"].Hold, grid); f.Why = $"TARCAP for {p.Name}: keeps enemy fighters out of the target area during the attack"; }
            else why += " · ⚠ no fighter cover free for the target area";
        }
        core.Why = why;
        return p;
    }

    /// Element squadron for a package: right role, open airfield, free aircraft, within range of the
    /// target. A unit that already flies another element of the same package flies again when it has
    /// the aircraft left for it (BMS counts a unit's aircraft, not one flight per unit), but the
    /// strikers never escort or cover themselves. The airfield the core starts from is preferred so
    /// the package ramps and marshals together (BMS: keep the flights of a package co-located).
    static Sqn? Pick(World w, Side s, P tgt, Obj b, Pkg p, Sqn? core, params string[] roles)
    {
        var busy = w.Flights.Where(f => f.Pkg == p.Id && f.Sqn != core?.Id).Select(f => f.Sqn).ToHashSet();
        return w.Sqns.Where(x => x.Side == s && x.Id != core?.Id && x.Roles.Intersect(roles).Any() && Stations.Usable(w, x, 2)
                              && Geo.Dist(Stations.BaseOf(w, x).X, Stations.BaseOf(w, x).Z, tgt.X, tgt.Z) < Airframe.PerfOf(x.Type).Radius * 1000)
                    .OrderBy(x => busy.Contains(x.Id) ? 1 : 0)
                    .ThenBy(x => Geo.Dist(Stations.BaseOf(w, x).X, Stations.BaseOf(w, x).Z, tgt.X, tgt.Z) * (Stations.BaseOf(w, x).Id == b.Id ? 0.5 : 1))
                    .FirstOrDefault();
    }

    /// Flight size (tasks.txt min/max): the hits the target takes divided by what a pair delivers,
    /// rounded up to pairs - a big airbase or a full battalion gets more aircraft than a bridge.
    static int Size(World w, Sqn q, Tasks.Row? tr, string load, string kind, int id)
    {
        if (tr is null) return 2;
        double per = Math.Max(1, 2 * Loadout.Deliver(load, tr.Store));
        int want = 2 * Math.Max(1, (int)Math.Ceiling(Targeting.Demand(w, kind, id) / per));
        return Math.Clamp(want, tr.Min, Math.Min(tr.Max, Math.Max(tr.Min, Stations.Free(w, q))));
    }

    internal static double AltOf(string type, string task) => Airframe.Helo(type) ? 100 : task is "CAS" or "BAI" or "Interdiction" ? 5000 : task == "OCA" ? 6000 : 7000;

    static void Cancel(World w, Pkg p, string why)
    {
        foreach (var f in w.Flights.Where(f => f.Pkg == p.Id)) { f.Status = "cancelled"; f.Done = true; f.Result = why; }
        w.Flights.RemoveAll(f => f.Pkg == p.Id);
        w.Pkgs.Remove(p);
    }

}