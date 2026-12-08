namespace DcsFront;

/// Flight planning: the packages (one tasking of one target) that flights
/// are built around, and the swapping, replanning and cancelling of them.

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
            tgt = Geo.Move(tgt, Geo.Brg(tgt, new P(b.X, b.Z)), Math.Clamp(Sim.NavyRange(nv) + 10000, 40000, 90000));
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
        var core = NewFlight(w, p, q, task, n, tgt, t0, alt, task == "CAS" ? 30 : 0, grid);
        if ((risk > 15 || task == "DEAD") && jet)
        {
            var sq = w.Sqns.Where(x => x.Side == s && x.Roles.Contains("SEAD") && Stations.Usable(w, x, 2) && Geo.Dist(Stations.BaseOf(w, x).X, Stations.BaseOf(w, x).Z, tgt.X, tgt.Z) < Airframe.PerfOf(x.Type).Radius * 1000)
                .OrderBy(x => Geo.Dist(Stations.BaseOf(w, x).X, Stations.BaseOf(w, x).Z, tgt.X, tgt.Z)).FirstOrDefault();
            if (sq != null) { var f = NewFlight(w, p, sq, "SEAD", 2, tgt, t0.AddMinutes(-2), 7500, task == "CAS" ? 32 : 0, grid); f.Why = task == "CAS" ? $"SEAD for {p.Name}: suppresses air defenses for the whole station" : $"SEAD for {p.Name}: threat along the route {risk:0}"; }
            else if ((task == "DEAD" || risk > 40) && sqnId == null) { Cancel(w, p, "no SEAD available, risk too high"); return null; }   // ordered: flies without SEAD too
            else why += $" · ⚠ air defenses on the route (risk {risk:0}), no SEAD available";
            var jq = risk > 25 ? w.Sqns.Where(x => x.Side == s && x.Roles.Contains("SEAD") && Stations.Free(w, x) >= 2 && Stations.Usable(w, x, 2) && Geo.Dist(Stations.BaseOf(w, x).X, Stations.BaseOf(w, x).Z, tgt.X, tgt.Z) < Airframe.PerfOf(x.Type).Radius * 1000)
                .OrderBy(x => Geo.Dist(Stations.BaseOf(w, x).X, Stations.BaseOf(w, x).Z, tgt.X, tgt.Z)).FirstOrDefault() : null;
            if (jq != null)                                                     // jammer: stand-off outside the screens, covers the package from TOT -8 to +12 min
            {
                var jb = Stations.BaseOf(w, jq); double hb = Geo.Brg(tgt, new P(jb.X, jb.Z));
                var sp = new[] { 40000, 55000, 70000, 85000 }.SelectMany(d => new[] { 0, -35, 35 }.Select(o => (d, p: Geo.Move(tgt, (hb + o + 360) % 360, d)))).MinBy(c => grid.CostAt(c.p, 7500) * 1e6 + c.d).p;
                var f = NewFlight(w, p, jq, "Jammer", 2, sp, t0.AddMinutes(-8), 7500, 20, grid);
                f.Why = $"Stand-off jamming for {p.Name}: enemy radars see the package only inside burn-through range";
            }
        }
        bool fighters = w.Flights.Any(f => f.Side != s && Loadout.A2A.Contains(f.Task) && !f.Done && Geo.Dist(f.X, f.Z, tgt.X, tgt.Z) < 150000)
                        || w.Sqns.Any(x => x.Side != s && x.Roles.Contains("CAP") && x.Ac > 0 && Geo.Dist(Stations.BaseOf(w, x).X, Stations.BaseOf(w, x).Z, tgt.X, tgt.Z) < 160000);
        if (fighters && task is not "CAS" && jet)
        {
            var eq = w.Sqns.Where(x => x.Side == s && x.Roles.Contains("Escort") && x.Id != q.Id && Stations.Usable(w, x, 2) && Geo.Dist(Stations.BaseOf(w, x).X, Stations.BaseOf(w, x).Z, tgt.X, tgt.Z) < Airframe.PerfOf(x.Type).Radius * 1000)
                .OrderBy(x => Geo.Dist(Stations.BaseOf(w, x).X, Stations.BaseOf(w, x).Z, tgt.X, tgt.Z)).FirstOrDefault();
            if (eq != null) { var f = NewFlight(w, p, eq, "Escort", 2, tgt, t0, alt + 1500, 0, grid); f.Why = $"Escort for {p.Name}: enemy fighters expected"; }
        }
        if (arisk > 10 && task is not "CAS" && jet)                                // fighters on the route: a fighter sweep clears 8 min before the package
        {
            var used = w.Flights.Where(f => f.Pkg == p.Id).Select(f => f.Sqn).ToHashSet();
            var sq = w.Sqns.Where(x => x.Side == s && x.Roles.Contains("Sweep") && !used.Contains(x.Id) && Stations.Usable(w, x, 2) && Geo.Dist(Stations.BaseOf(w, x).X, Stations.BaseOf(w, x).Z, tgt.X, tgt.Z) < Airframe.PerfOf(x.Type).Radius * 1000)
                .OrderBy(x => Geo.Dist(Stations.BaseOf(w, x).X, Stations.BaseOf(w, x).Z, tgt.X, tgt.Z)).FirstOrDefault();
            if (sq != null) { var sb = Stations.BaseOf(w, sq); var f = NewFlight(w, p, sq, "Sweep", 2, tgt, t0.AddMinutes(-8), alt + 2500, 0, new ThreatGrid(new(sb.X, sb.Z), tgt, ThreatModel.Threats(w, s), Routing.Plans(w, sb, tgt, alt + 2500, sq.Type), w.Th)); f.Why = $"Loadout.Fighter sweep ahead of {p.Name}: enemy fighters on the route"; }
            else why += " · ⚠ fighters on the route, no fighter sweep available";
        }
        core.Why = why;
        return p;
    }

    internal static double AltOf(string type, string task) => Airframe.Helo(type) ? 100 : task is "CAS" or "BAI" or "Interdiction" ? 5000 : task == "OCA" ? 6000 : 7000;

    /// Change pattern: another flyable squadron flies the flight – the player decides freely (range/fuel shown by the check).
    /// If aircraft are missing, later AI flights of the squadron hand theirs over and are re-planned.
    public static void Swap(World w, Flight f, int sqn)
    {
        var q = w.Sqns.FirstOrDefault(q => q.Id == sqn && q.Side == f.Side && q.Player) ?? throw new ArgumentException("Squadron not flyable");
        if (q.Id == f.Sqn) return;
        var b = Stations.BaseOf(w, q);
        if (!FlightOps.Open(b) || b.Side != q.Side) throw new ArgumentException($"{q.Name}: airfield closed");
        int mine = w.Flights.Where(x => x.Sqn == q.Id && x.Status == "planned" && x.Player).Sum(x => x.N);
        if (q.Ac - mine < f.N) throw new ArgumentException($"{q.Name}: only {Math.Max(0, q.Ac - mine)} aircraft on the ground");
        foreach (var x in w.Flights.Where(x => x.Sqn == q.Id && x.Status == "planned" && !x.Player).OrderByDescending(x => x.Takeoff).ToList())
        {
            if (Stations.Free(w, q) >= f.N) break;
            Replan(w, x, q, $"aircraft taken for {f.Callsign}");
        }
        Routing.Move(w, f, q);
    }

    /// AI flight loses its aircraft: the next other squadron with the role takes over, otherwise it drops out (main flight: whole package – the AI re-plans the target).
    static void Replan(World w, Flight x, Sqn from, string why)
    {
        var tw = x.TargetKind == "lift" ? x.Route[^1] : x.Route.First(r => r.Kind is "target" or "orbit");
        double To(Sqn y) => Geo.Dist(Stations.BaseOf(w, y).X, Stations.BaseOf(w, y).Z, tw.X, tw.Z);
        var y = w.Sqns.Where(y => y.Side == x.Side && y.Id != from.Id && y.Roles.Contains(Targeting.RoleOf(x.Task)) && Stations.Usable(w, y, x.N) && To(y) < Airframe.PerfOf(y.Type).Radius * 1000
            && Air.Reach(w, y, new(tw.X, tw.Z)) && (w.Daylight || Airframe.PerfOf(y.Type).Night)).MinBy(To);
        if (y != null) { Routing.Move(w, x, y); w.Log(x.Side, "ato", $"{x.Callsign} ({x.Task}) re-planned with {y.Name} – {why}."); return; }
        var p = w.Pkgs.FirstOrDefault(p => p.Id == x.Pkg);
        if (p != null && p.Task == x.Task && !w.Flights.Any(z => z.Pkg == p.Id && z.Player)) Cancel(w, p, why);
        else { w.Flights.Remove(x); if (p != null && !w.Flights.Any(z => z.Pkg == p.Id)) w.Pkgs.Remove(p); }
        w.Log(x.Side, "ato", $"{x.Callsign} ({x.Task}) stood down – {why}; the AI will re-plan.");
    }



    static void Cancel(World w, Pkg p, string why)
    {
        foreach (var f in w.Flights.Where(f => f.Pkg == p.Id)) { f.Status = "cancelled"; f.Done = true; f.Result = why; }
        w.Flights.RemoveAll(f => f.Pkg == p.Id);
        w.Pkgs.Remove(p);
    }


    public static Flight NewFlight(World w, Pkg p, Sqn q, string task, int n, P tgt, DateTime tot, double alt, double station = 0, ThreatGrid? grid = null)
    {
        var f = new Flight { Id = w.NewId(), Pkg = p.Id, Side = q.Side, Sqn = q.Id, Type = q.Type, N = n, Alive = n, Task = task, Tot = tot, Target = p.Target, TargetKind = p.TargetKind };
        int k = f.Id;
        bool shell = p.Name == "Shell";                                     // tanker to station (radio plan: Texaco 270/51X, Shell 271/52X), relief counts up
        string sc = task == "AWACS" ? "Magic" : shell ? "Shell" : "Texaco";
        if (task is "AWACS" or "Tanker" && q.Side == Side.Blue)
            f.Callsign = $"{sc} {1 + w.Flights.Count(o => !o.Done && o.Side == Side.Blue && o.Task == task && o.Callsign.StartsWith(sc)) % 9}";
        else f.Callsign = q.Side == Side.Blue ? $"{BlueCs[k % 8]} {k / 8 % 9 + 1}" : $"{200 + k % 700}";
        f.Freq = task switch { "AWACS" => 251.0, "Tanker" => shell ? 271.0 : 270.0, _ => 300 + (f.Id % 79) * 1.25 };
        f.Tacan = task == "Tanker" ? (shell ? 52 : 51) : 0;
        f.Load = task is "AWACS" or "Tanker" ? "" : Loadout.PickLoad(w, q, task, n);
        f.Missiles = Loadout.A2aCount(f.Load) * n;
        f.Arm = Loadout.ArmCount(f.Load) * n;
        var b0 = Stations.BaseOf(w, q);
        f.Route = Routing.BuildRoute(w, f, b0, tgt, tot, alt, station, grid ?? new ThreatGrid(new(b0.X, b0.Z), tgt, ThreatModel.Threats(w, q.Side), Routing.Plans(w, b0, tgt, alt, q.Type), w.Th));
        f.Takeoff = f.Route[0].T; f.Land = f.Route[^1].T;
        f.X = f.Route[0].X; f.Z = f.Route[0].Z;
        p.Flights.Add(f.Id);
        w.Flights.Add(f);
        return f;
    }

    public static readonly string[] BlueCs = ["Enfield", "Springfield", "Uzi", "Colt", "Dodge", "Ford", "Chevy", "Pontiac"];
}