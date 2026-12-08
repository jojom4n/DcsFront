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
        var cands = w.Sqns.Where(q => q.Side == s && (sqnId == null ? q.Roles.Contains(role) : q.Id == sqnId) && Stations.Usable(w, q, 2, sqnId == null)
                                      && Geo.Dist(Stations.BaseOf(w, q).X, Stations.BaseOf(w, q).Z, tgt.X, tgt.Z) < Airframe.PerfOf(q.Type).Radius * 1000 && Air.Reach(w, q, tgt)
                                      && (w.Daylight || Airframe.PerfOf(q.Type).Night) && Loadout.CanDo(w, q, task)).ToList();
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
        p.Tot = t0;
        int n = task is "Strike" or "OCA" or "DEAD" or "Antiship" && Stations.Free(w, q) >= (q.Player ? 6 : 4) && sqnId == null ? 4 : 2;
        var core = FlightOps.NewFlight(w, p, q, task, n, tgt, t0, alt, task == "CAS" ? 30 : 0, grid);
        if ((risk > 15 || task == "DEAD") && jet)
        {
            var sq = w.Sqns.Where(x => x.Side == s && x.Roles.Contains("SEAD") && Stations.Usable(w, x, 2) && Geo.Dist(Stations.BaseOf(w, x).X, Stations.BaseOf(w, x).Z, tgt.X, tgt.Z) < Airframe.PerfOf(x.Type).Radius * 1000)
                .OrderBy(x => Geo.Dist(Stations.BaseOf(w, x).X, Stations.BaseOf(w, x).Z, tgt.X, tgt.Z)).FirstOrDefault();
            if (sq != null) { var f = FlightOps.NewFlight(w, p, sq, "SEAD", 2, tgt, t0.AddMinutes(-2), 7500, task == "CAS" ? 32 : 0, grid); f.Why = task == "CAS" ? $"SEAD for {p.Name}: suppresses air defenses for the whole station" : $"SEAD for {p.Name}: threat along the route {risk:0}"; }
            else if ((task == "DEAD" || risk > 40) && sqnId == null) { Cancel(w, p, "no SEAD available, risk too high"); return null; }   // ordered: flies without SEAD too
            else why += $" · ⚠ air defenses on the route (risk {risk:0}), no SEAD available";
            var jq = risk > 25 ? w.Sqns.Where(x => x.Side == s && x.Roles.Contains("SEAD") && Stations.Free(w, x) >= 2 && Stations.Usable(w, x, 2) && Geo.Dist(Stations.BaseOf(w, x).X, Stations.BaseOf(w, x).Z, tgt.X, tgt.Z) < Airframe.PerfOf(x.Type).Radius * 1000)
                .OrderBy(x => Geo.Dist(Stations.BaseOf(w, x).X, Stations.BaseOf(w, x).Z, tgt.X, tgt.Z)).FirstOrDefault() : null;
            if (jq != null)                                                     // jammer: stand-off outside the screens, covers the package from TOT -8 to +12 min
            {
                var jb = Stations.BaseOf(w, jq); double hb = Geo.Brg(tgt, new P(jb.X, jb.Z));
                var sp = new[] { 40000, 55000, 70000, 85000 }.SelectMany(d => new[] { 0, -35, 35 }.Select(o => (d, p: Geo.Move(tgt, (hb + o + 360) % 360, d)))).MinBy(c => grid.CostAt(c.p, 7500) * 1e6 + c.d).p;
                var f = FlightOps.NewFlight(w, p, jq, "Jammer", 2, sp, t0.AddMinutes(-8), 7500, 20, grid);
                f.Why = $"Stand-off jamming for {p.Name}: enemy radars see the package only inside burn-through range";
            }
        }
        bool fighters = w.Flights.Any(f => f.Side != s && Loadout.A2A.Contains(f.Task) && !f.Done && Geo.Dist(f.X, f.Z, tgt.X, tgt.Z) < 150000)
                        || w.Sqns.Any(x => x.Side != s && x.Roles.Contains("CAP") && x.Ac > 0 && Geo.Dist(Stations.BaseOf(w, x).X, Stations.BaseOf(w, x).Z, tgt.X, tgt.Z) < 160000);
        if (fighters && task is not "CAS" && jet)
        {
            var eq = w.Sqns.Where(x => x.Side == s && x.Roles.Contains("Escort") && x.Id != q.Id && Stations.Usable(w, x, 2) && Geo.Dist(Stations.BaseOf(w, x).X, Stations.BaseOf(w, x).Z, tgt.X, tgt.Z) < Airframe.PerfOf(x.Type).Radius * 1000)
                .OrderBy(x => Geo.Dist(Stations.BaseOf(w, x).X, Stations.BaseOf(w, x).Z, tgt.X, tgt.Z)).FirstOrDefault();
            if (eq != null) { var f = FlightOps.NewFlight(w, p, eq, "Escort", 2, tgt, t0, alt + 1500, 0, grid); f.Why = $"Escort for {p.Name}: enemy fighters expected"; }
        }
        if (arisk > 10 && task is not "CAS" && jet)                                // fighters on the route: a fighter sweep clears 8 min before the package
        {
            var used = w.Flights.Where(f => f.Pkg == p.Id).Select(f => f.Sqn).ToHashSet();
            var sq = w.Sqns.Where(x => x.Side == s && x.Roles.Contains("Sweep") && !used.Contains(x.Id) && Stations.Usable(w, x, 2) && Geo.Dist(Stations.BaseOf(w, x).X, Stations.BaseOf(w, x).Z, tgt.X, tgt.Z) < Airframe.PerfOf(x.Type).Radius * 1000)
                .OrderBy(x => Geo.Dist(Stations.BaseOf(w, x).X, Stations.BaseOf(w, x).Z, tgt.X, tgt.Z)).FirstOrDefault();
            if (sq != null) { var sb = Stations.BaseOf(w, sq); var f = FlightOps.NewFlight(w, p, sq, "Sweep", 2, tgt, t0.AddMinutes(-8), alt + 2500, 0, new ThreatGrid(new(sb.X, sb.Z), tgt, ThreatModel.Threats(w, s), Routing.Plans(w, sb, tgt, alt + 2500, sq.Type), w.Th)); f.Why = $"Loadout.Fighter sweep ahead of {p.Name}: enemy fighters on the route"; }
            else why += " · ⚠ fighters on the route, no fighter sweep available";
        }
        core.Why = why;
        return p;
    }

    internal static double AltOf(string type, string task) => Airframe.Helo(type) ? 100 : task is "CAS" or "BAI" or "Interdiction" ? 5000 : task == "OCA" ? 6000 : 7000;

    static void Cancel(World w, Pkg p, string why)
    {
        foreach (var f in w.Flights.Where(f => f.Pkg == p.Id)) { f.Status = "cancelled"; f.Done = true; f.Result = why; }
        w.Flights.RemoveAll(f => f.Pkg == p.Id);
        w.Pkgs.Remove(p);
    }

}