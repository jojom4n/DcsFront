namespace DcsFront;

/// Flight planning: the packages (one tasking of one target) that flights
/// are built around, and the planning, re-typing and cancelling of them.

class Packages
{

    internal static Pkg NewPkg(World w, Side s, string task, string kind, int target, string name, string why, int code = 0)
    {
        // `code` is the number the proposal already shows the package by (World.PropCodes); anything else is drawn fresh
        var p = new Pkg { Id = w.NewId(), Code = code > 0 && !w.Pkgs.Any(p => p.Code == code) ? code : w.NewCode(), Side = s, Task = task, TargetKind = kind, Target = target, Why = why, Name = name };
        w.Pkgs.Add(p);
        return p;
    }

    /// One element of a package as the staff would fly it: its task, the unit that flies it, its size, its own
    /// TOT offset, the point it works (the target, or a jammer's stand-off) and what it is for. `{pkg}` in Why
    /// stands for the package, filled when it is built, so the sentence reads the same in a proposal and in flight.
    public record Elem(string Task, int Sqn, int N, int Sep, double Alt, int Hold, P Pos, string Why, bool Core);

    /// What a package against one target would look like, decided without touching the world - the same analysis
    /// the AI commits to. The frag order shows it as a package before the player orders it (BMS: you read the
    /// package, not a lone flight), and `Package` below builds the flights out of it: one recipe, no second one.
    public record Plan(Sqn Core, P Tgt, DateTime Tot, double Risk, double Arisk, string Why, List<Elem> El, ThreatGrid Grid);

    public static Plan? TryPlan(World w, Side s, string task, string kind, int id, P tgt, string why, int? sqnId = null, DateTime? tot = null)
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
        var tr = Tasks.All.TryGetValue(task, out var row) ? row : null;
        var ld = Loadout.ChooseLoad(w.Th, q.Type, task, Stations.BaseOf(w, q).Stock < 60);
        int n = Size(w, q, tr, ld, kind, id);
        var el = new List<Elem> { new(task, q.Id, n, 0, alt, tr?.Hold ?? 0, tgt, why, true) };
        // The aircraft this plan commits, per unit: `Stations.Free` only knows about flights that already exist, and
        // the plan is decided before any flight does, so the elements of one package must be paid for here -
        // otherwise a unit is given the same aircraft twice and the flight cannot launch (Mission.Fly: "no aircraft ready").
        var taken = new Dictionary<int, int> { [q.Id] = n };
        void Add(Sqn x, int k) => taken[x.Id] = taken.GetValueOrDefault(x.Id) + k;    // the plan commits k aircraft of this unit
        int Left(Sqn x) => Stations.Free(w, x) - taken.GetValueOrDefault(x.Id);       // what the unit still has for the rest of this plan
        bool Fit(Sqn x, int need) => Stations.Usable(w, x, 2) && Left(x) >= need;      // airfield open and fuelled, and the unit still has `need` aircraft of its own free
        if ((risk > (tr?.SeadRisk ?? 15) || task == "DEAD") && jet)
        {
            int sn0 = Math.Min(risk > 30 ? 4 : 2, Math.Max(2, Tasks.All["SEAD"].Min));
            var sq = w.Sqns.Where(x => x.Side == s && x.Roles.Contains("SEAD") && Fit(x, 2) && Geo.Dist(Stations.BaseOf(w, x).X, Stations.BaseOf(w, x).Z, tgt.X, tgt.Z) < Airframe.PerfOf(x.Type).Radius * 1000)
                .OrderBy(x => Left(x) >= sn0 ? 0 : 1)                          // a unit that can field the whole SEAD flight goes first, a thin one only if nothing else is free
                .ThenBy(x => Geo.Dist(Stations.BaseOf(w, x).X, Stations.BaseOf(w, x).Z, tgt.X, tgt.Z)).FirstOrDefault();
            int sn = sq is null ? 0 : Math.Min(sn0, Left(sq));                 // never an impossible flight: a thin unit flies what it has
            if (sq != null && sn >= 2) { Add(sq, sn);
                el.Add(new("SEAD", sq.Id, sn, Tasks.All["SEAD"].Sep, 7500, task == "CAS" ? Tasks.All["SEAD"].Hold : 0, tgt,
                    task == "CAS" ? "SEAD for {pkg}: suppresses air defenses for the whole station" : "SEAD for {pkg}: threat along the route " + $"{risk:0}", false)); }
            else if ((task == "DEAD" || risk > 40) && sqnId == null) return null;                                              // the staff would not send this: no SEAD available
            else why += $" · ⚠ air defenses on the route (risk {risk:0}), no SEAD available";
            var jq = risk > (tr?.JamRisk ?? 25) ? w.Sqns.Where(x => x.Side == s && x.Roles.Contains("SEAD") && Fit(x, 2) && Geo.Dist(Stations.BaseOf(w, x).X, Stations.BaseOf(w, x).Z, tgt.X, tgt.Z) < Airframe.PerfOf(x.Type).Radius * 1000)
                .OrderBy(x => Geo.Dist(Stations.BaseOf(w, x).X, Stations.BaseOf(w, x).Z, tgt.X, tgt.Z)).FirstOrDefault() : null;
            if (jq != null)                                                     // jammer: stand-off outside the screens, covers the package from TOT -8 to +12 min
            {
                Add(jq, 2);
                var jb = Stations.BaseOf(w, jq); double hb = Geo.Brg(tgt, new P(jb.X, jb.Z));
                var sp = new[] { 40000, 55000, 70000, 85000 }.SelectMany(d => new[] { 0, -35, 35 }.Select(o => (d, p: Geo.Move(tgt, (hb + o + 360) % 360, d)))).MinBy(c => grid.CostAt(c.p, 7500) * 1e6 + c.d).p;
                el.Add(new("Jammer", jq.Id, 2, Tasks.All["Jammer"].Sep, 7500, Tasks.All["Jammer"].Hold, sp, "Stand-off jamming for {pkg}: enemy radars see the package only inside burn-through range", false));
            }
        }
        bool fighters = w.Flights.Any(f => f.Side != s && Loadout.A2A.Contains(f.Task) && !f.Done && Geo.Dist(f.X, f.Z, tgt.X, tgt.Z) < 150000)
                        || w.Sqns.Any(x => x.Side != s && x.Roles.Contains("CAP") && x.Ac > 0 && Geo.Dist(Stations.BaseOf(w, x).X, Stations.BaseOf(w, x).Z, tgt.X, tgt.Z) < 160000);
        if (fighters && (tr?.EscRisk ?? false) && jet)
        {
            int en0 = Math.Clamp(2 * Math.Max(1, n / 2), Tasks.All["Escort"].Min, Tasks.All["Escort"].Max);
            var eq = Pick(w, s, tgt, b, taken, q, en0, "Escort", "CAP", "Sweep");
            int en = eq is null ? 0 : Math.Min(en0, Left(eq));
            if (eq != null && en >= 2) { Add(eq, en); el.Add(new("Escort", eq.Id, en, Tasks.All["Escort"].Sep, alt + 1500, 0, tgt, "Escort for {pkg}: enemy fighters expected", false)); }
        }
        if (arisk > 10 && (tr?.SweepRisk ?? false) && jet)                               // fighters on the route: a fighter sweep clears the area before the package
        {
            var sq = Pick(w, s, tgt, b, taken, q, Tasks.All["Sweep"].Min, "Sweep", "CAP", "Escort");
            int sw = sq is null ? 0 : Math.Min(Tasks.All["Sweep"].Min, Left(sq));
            if (sq != null && sw >= 2) { Add(sq, sw); el.Add(new("Sweep", sq.Id, sw, Tasks.All["Sweep"].Sep, alt + 2500, 0, tgt, "Fighter sweep ahead of {pkg}: enemy fighters on the route", false)); }
            else why += " · ⚠ fighters on the route, no fighter sweep available";
        }
        if (tr?.TarCap ?? false)                                                          // TARCAP: cover the target area while the strikers work (BMS TARCAP)
        {
            var cq = Pick(w, s, tgt, b, taken, q, Tasks.All["TARCAP"].Min, "CAP", "Escort", "Sweep");   // fighter units fly CAP, escort and sweep interchangeably
            int tc = cq is null ? 0 : Math.Min(Tasks.All["TARCAP"].Min, Left(cq));
            if (cq != null && tc >= 2) { Add(cq, tc); el.Add(new("TARCAP", cq.Id, tc, Tasks.All["TARCAP"].Sep, alt + 2000, Tasks.All["TARCAP"].Hold, tgt, "TARCAP for {pkg}: keeps enemy fighters out of the target area during the attack", false)); }
            else why += " · ⚠ no fighter cover free for the target area";
        }
        el[0] = el[0] with { Why = why };                                                 // the warnings collected below belong to the strikers
        return new(q, tgt, t0, risk, arisk, why, el, grid);
    }

    /// Build a package out of the plan: core plus where needed SEAD, jammer, escort, sweep and TARCAP, one
    /// common TOT, the routes of the plan's grid. Also used by the user interface (an offer orders the package).
    public static Pkg? Package(World w, Side s, string task, string kind, int id, P tgt, string why, int? sqnId = null, DateTime? tot = null, int code = 0)
    {
        var pl = TryPlan(w, s, task, kind, id, tgt, why, sqnId, tot);
        if (pl is null) return null;
        var p = NewPkg(w, s, task, kind, id, Stations.TargetName(w, kind, id), pl.Why, code);
        p.Tot = pl.Tot; p.Risk = pl.Risk; p.Arisk = pl.Arisk;
        foreach (var e in pl.El)
        {
            var q = w.Sqns.First(x => x.Id == e.Sqn); var b = Stations.BaseOf(w, q);
            // a fighter sweep climbs the route from its own airfield, so it detours around its own threat picture
            var grid = e.Task == "Sweep" ? new ThreatGrid(new(b.X, b.Z), e.Pos, ThreatModel.Threats(w, s), Routing.Plans(w, b, e.Pos, e.Alt, q.Type), w.Th) : pl.Grid;
            var f = FlightOps.NewFlight(w, p, q, e.Task, e.N, e.Pos, pl.Tot.AddMinutes(e.Sep), e.Alt, e.Hold, grid);
            f.Why = e.Why.Replace("{pkg}", p.Label);
        }
        return p;
    }

    /// Element squadron for a package: right role, open airfield, free aircraft, within range of the
    /// target. A unit that already flies another element of the same package flies again when it has
    /// the aircraft left for it (BMS counts a unit's aircraft, not one flight per unit), but the
    /// strikers never escort or cover themselves. The airfield the core starts from is preferred so
    /// the package ramps and marshals together (BMS: keep the flights of a package co-located).
    /// `taken` is what the plan has already committed per unit: the plan decides the package before any flight
    /// exists, so it carries that count itself instead of reading it back from the world, and a unit only
    /// flies a second element if the aircraft are still there for it. `want` is the size the element would
    /// like: a unit that can field all of it is preferred, a thin one only when nothing better is free.
    static Sqn? Pick(World w, Side s, P tgt, Obj b, Dictionary<int, int> taken, Sqn? core, int want, params string[] roles)
    {
        return w.Sqns.Where(x => x.Side == s && x.Id != core?.Id && x.Roles.Intersect(roles).Any() && Stations.Usable(w, x, 2)
                              && Stations.Free(w, x) - taken.GetValueOrDefault(x.Id) >= 2
                              && Geo.Dist(Stations.BaseOf(w, x).X, Stations.BaseOf(w, x).Z, tgt.X, tgt.Z) < Airframe.PerfOf(x.Type).Radius * 1000)
                    .OrderBy(x => taken.ContainsKey(x.Id) ? 1 : 0)                          // a unit already flying an element of this package comes last
                    .ThenBy(x => Stations.Free(w, x) - taken.GetValueOrDefault(x.Id) >= want ? 0 : 1)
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

}