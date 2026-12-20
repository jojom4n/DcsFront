namespace DcsFront;

/// Flight planning: the daily air plan of both sides,
/// commander task allocation and the daily offensive.

class MissionPlan
{
    /// Base stock per aircraft and sortie: fuel (t) by size, ammunition (t) by task.
    public static void Plan(World w)
    {
        foreach (var s in new[] { Side.Red, Side.Blue })
        {
            Commander(w, s);
            foreach (var st in Stations.SupportStations(w, s)) Cover(w, s, st, st.Task == "AWACS" ? 300 : 240, st.Task == "AWACS" ? (4, 24) : (6, 22));
            foreach (var st in Stations.CapStations(w, s)) Cover(w, s, st, Tasks.All["CAP"].Hold, w.Daylight || st.Night ? (0, 24) : (-1, -1));
            Offensive(w, s);
            Airlift(w, s);
            Assault(w, s);
        }
    }



    /// Commander: phase from own situation picture (fighters per order of battle, known SAMs, reconnoitred ground forces), with reasoning.
    public static void Commander(World w, Side s)
    {
        var c = w.CmdOf(s);
        var know = w.Intel(s);
        int Fighters(Side x) => w.Sqns.Where(q => q.Side == x && q.Roles.Contains("CAP")).Sum(q => q.Ac + q.Repair.Count + w.Flights.Where(f => f.Sqn == q.Id && AirCombat.Up(f)).Sum(f => f.Alive));   // aircraft present incl. airborne
        int ef = Fighters(s.Enemy()), of = Fighters(s);
        int sams = w.Objs.Count(o => o.Side == s.Enemy() && o.Kind == OK.Sam && o.Health > 0.3 && know.ContainsKey($"O{o.Id}"));
        double og = w.Units.Where(u => u.Side == s).Sum(u => u.Str * GroundWar.Pow[u.Kind]);
        double eg = w.Units.Where(u => u.Side != s && know.ContainsKey($"U{u.Id}")).Sum(u => know[$"U{u.Id}"].Str * GroundWar.Pow[u.Kind]);
        var (p, why) = w.Time < w.Start.AddHours(24) ? (1, "Opening: win control of the air first")
            : ef > of * 1.2 ? (1, $"Enemy has approx. {ef} fighters against our {of}")
            : sams >= 3 ? (2, $"{sams} known SAM sites")
            : og < eg * 1.2 ? (3, $"Ground forces {og:0.0} vs. {eg:0.0} detected: cut enemy supply first")
            : (4, $"Air superiority secured, ground forces {og:0.0} vs. {eg:0.0} detected");
        if (p >= 3 && w.Axes.FirstOrDefault(a => a.OpSide == s && a.Op == "attack") is { } oa) (p, why) = (4, $"own offensive on axis {oa.Name}");
        else if (p >= 3 && w.Axes.FirstOrDefault(a => a.OpSide == s && a.Op == "staging") is { } ob) (p, why) = (3, $"Staging on axis {ob.Name}: cut enemy supply first");
        if (c.Set > 0) (p, why) = (c.Set, "set by the commander");
        else if (p != c.Phase && w.Time < c.Since.AddHours(12) && !c.Why.StartsWith("set by the commander")) (p, why) = (c.Phase, c.Why.Split(" · ")[0]);   // a phase holds for at least 12 h - but a phase the commander locked and then released never holds the AI out of a new choice
        if (p != c.Phase) { w.Log(s, "ato", $"Commander {s.Label()}: phase {p} {Targeting.Phases[p]} – {why}."); c.Since = w.Time; }
        c.Phase = p; c.Why = why;
    }

    static void Cover(World w, Side s, Station st, double minutes, (int From, int To) hours)
    {
        if (hours.From < 0) return;
        var key = "station:" + st.Name;
        var have = w.Flights.Where(f => f.Side == s && f.TargetKind == key && f.Status != "cancelled" && f.Status != "lost").ToList();
        var start = have.Count == 0 ? w.Time.AddMinutes(40) : have.Max(f => Stations.OrbitEnd(f));
        if (start < w.Time.AddMinutes(40)) start = w.Time.AddMinutes(40);
        if (start > w.Time.AddHours(3)) return;
        if (start.Hour < hours.From || start.Hour >= hours.To) return;
        int sz = Tasks.All.TryGetValue(st.Task, out var tr) ? tr.Min : 1;      // CAP a pair, support flights single
        var q = w.Sqns.Where(q => q.Side == s && q.Roles.Contains(st.Task) && Stations.Usable(w, q, sz))
            .OrderBy(q => Geo.Dist(Stations.BaseOf(w, q).X, Stations.BaseOf(w, q).Z, st.Pos.X, st.Pos.Z)).FirstOrDefault(q => Geo.Dist(Stations.BaseOf(w, q).X, Stations.BaseOf(w, q).Z, st.Pos.X, st.Pos.Z) < Airframe.PerfOf(q.Type).Radius * 1000);
        if (q == null) return;
        // A package is one launch onto the station: 1..n flights in one window. Every rotation of the track
        // opens its own package - start is the previous OrbitEnd, so the windows [Tot, OrbitEnd] on one
        // station never overlap and the track is never covered twice at the same time.
        var p = Packages.NewPkg(w, s, st.Task, key, -1, st.Show, st.Task == "CAP" ? $"{st.Show}: protect the airspace over the front" : $"{st.Show}: continuous support");
        p.Tot = start;
        var f = FlightOps.NewFlight(w, p, q, st.Task, sz, st.Pos, start, st.Alt, minutes);
        f.TargetKind = key;
    }


    static void Offensive(World w, Side s)
    {
        int busy = w.Pkgs.Count(p => p.Side == s && Loadout.Attack.Contains(p.Task) && p.Flights.Any(id => w.Flights.FirstOrDefault(f => f.Id == id) is { Done: false } f && f.Status != "cancelled"));
        int sd = Tasks.All["Strike"].MaxSide; int max = w.Daylight ? sd : (int)Math.Ceiling(sd / 3.0);   // tasks.txt: strike packages per side, day / night
        if (busy >= max) return;
        if (w.Wx.Cloud > 0.85 && w.Wx.Base < 900 || w.Wx.Vis < 5000) { w.CmdOf(s).Why += " · Weather: no new strikes"; return; }
        var targeted = Stations.Targeted(w, s);
        // Balanced target mix like in the BMS ATO: every strike already running on the same target class halves, thirds ... the value of the next
        var act = w.Pkgs.Where(p => p.Side == s && Loadout.Attack.Contains(p.Task) && p.Flights.Any(id => w.Flights.FirstOrDefault(f => f.Id == id) is { Done: false })).GroupBy(p => Targeting.Class(w, p.Task, p.TargetKind, p.Target)).ToDictionary(g => g.Key, g => g.Count());
        var ranked = Targeting.Targets(w, s).Where(x => !targeted.Contains((x.Kind, x.Id)) && Stations.Similar(w, s, x.Pos, x.Task, w.Time.AddMinutes(45)) == null).Select(x => x with { Score = x.Score * Targeting.Weight(w, s, x.Task, x.Pos) * (0.85 + 0.3 * w.Rnd()) }).Where(x => x.Score > 0).ToList();
        for (int made = 0; made < 2 && busy + made < max && ranked.Count > 0;)
        {
            var x = ranked.MaxBy(x => x.Score / (1 + act.GetValueOrDefault(Targeting.Class(w, x.Task, x.Kind, x.Id))))!;
            ranked.Remove(x);
            if (targeted.Contains((x.Kind, x.Id))) continue;   // the same place can be proposed twice (CAS for the town and for the fight there)
            if (Stations.Similar(w, s, x.Pos, x.Task, w.Time.AddMinutes(45)) != null) continue;   // a package built earlier in this same round already covers it
            if (Packages.Package(w, s, x.Task, x.Kind, x.Id, x.Pos, x.Why) == null) continue;
            targeted.Add((x.Kind, x.Id));
            made++; act[Targeting.Class(w, x.Task, x.Kind, x.Id)] = act.GetValueOrDefault(Targeting.Class(w, x.Task, x.Kind, x.Id)) + 1;
        }
    }

    /// Air transport: transport squadrons fly ammunition and fuel from their home base to the tightest own base
    /// (at least 50 km away, clearly tighter than the home base, bases with squadrons first) and land there.
    static void Airlift(World w, Side s)
    {
        static double Have(Obj o) => Math.Min(o.Stock, o.Fuel) / Math.Max(1, o.Cap);
        foreach (var q in w.Sqns.Where(q => q.Side == s && Airframe.Lift(q.Type) > 0 && Stations.Usable(w, q, 1)))
        {
            var b = Stations.BaseOf(w, q);
            if (Math.Min(b.Stock, b.Fuel) < 200 || w.Flights.Count(f => f.Sqn == q.Id && !f.Done) >= 2) continue;   // home base itself short / two circuits underway
            double Dist(Obj o) => Geo.Dist(b.X, b.Z, o.X, o.Z);
            var d = w.Objs.Where(o => o.Kind == OK.Airbase && o.Side == s && o.BaseId > 0 && o.Health > 0.5 && Have(o) < 0.4 && Have(o) < Have(b) - 0.1
                        && Dist(o) > 50000 && Dist(o) < Airframe.PerfOf(q.Type).Radius * 1000 && !w.Flights.Any(f => f.TargetKind == "lift" && f.Target == o.Id && !f.Done))
                .MaxBy(o => (1 - Have(o)) * (1 + w.Sqns.Count(x => x.Base == o.Id && x.Ac > 0)));
            if (d == null) continue;
            var p = Packages.NewPkg(w, s, "Transport", "lift", d.Id, d.Name, $"Airlift: ammo and fuel to {d.Name} ({Math.Min(d.Stock, d.Fuel):0} t on hand)");
            p.Tot = Airframe.Round5(w.Time.AddMinutes(45).AddSeconds(Dist(d) * 1.1 / Airframe.PerfOf(q.Type).Spd));
            FlightOps.NewFlight(w, p, q, "Transport", 1, new(d.X, d.Z), p.Tot, 6000).Why = p.Why;
        }
    }

    /// Air assault (BMS Air Assault): in own offensives by day, troops behind the enemy front – unguarded place, preferably at a bridge, with escort.
    internal static void Assault(World w, Side s)
    {
        if (!w.Daylight || w.Flights.Any(f => f.Side == s && f.TargetKind == "drop" && !f.Done) || !w.Chance(0.04)) return;
        foreach (var ax in w.Axes.Where(a => a.Op == "attack" && a.OpSide == s))
        {
            if (FrontGeo.Front(w, ax) is not { } fr) continue;
            var (own, foe) = s == Side.Red ? (w.Nodes[fr.R], w.Nodes[fr.B]) : (w.Nodes[fr.B], w.Nodes[fr.R]);
            double Far(Node m) => Geo.Dist(own.X, own.Z, m.X, m.Z);
            var n = w.Nodes.Where(m => m.Owner == s.Enemy() && m.Key != m.Id && Far(m) > Far(foe) + 5000 && Far(m) < 45000 && !w.Units.Any(u => u.Side != s && u.Node == m.Id))
                .MaxBy(m => (w.Objs.Any(o => o.Kind == OK.Bridge && Geo.Dist(o.X, o.Z, m.X, m.Z) < 5000) ? 2 : 1) * (0.5 + w.Rnd()));
            if (n == null) continue;
            double To(Sqn x) => Geo.Dist(Stations.BaseOf(w, x).X, Stations.BaseOf(w, x).Z, n.X, n.Z);
            var q = w.Sqns.Where(x => x.Side == s && (Airframe.Lift(x.Type) > 0 || Airframe.Helo(x.Type) && x.Roles.Any(r => r is "Transport" or "CSAR")) && Stations.Usable(w, x, 2) && To(x) < Airframe.PerfOf(x.Type).Radius * 1000 && Air.Reach(w, x, new(n.X, n.Z))).MinBy(To);
            if (q == null) continue;
            bool helo = Airframe.Helo(q.Type);
            var p = Packages.NewPkg(w, s, "Transport", "drop", n.Id, n.Name, $"Air assault: seize {n.Name} behind the enemy front ({ax.Name} offensive)");
            p.Tot = Airframe.Round5(w.Time.AddMinutes(45).AddSeconds(To(q) * 1.1 / Airframe.PerfOf(q.Type).Spd));
            var tgt = new P(n.X, n.Z);
            FlightOps.NewFlight(w, p, q, "Transport", 2, tgt, p.Tot, helo ? 100 : 3000).Why = p.Why;
            void Guard(string task, bool rotor, double alt)
            {
                var e = w.Sqns.Where(x => x.Side == s && x.Id != q.Id && x.Roles.Contains(task) && Airframe.Helo(x.Type) == rotor && Stations.Usable(w, x, 2) && To(x) < Airframe.PerfOf(x.Type).Radius * 1000 && Air.Reach(w, x, new(n.X, n.Z))).MinBy(To);
                if (e != null) FlightOps.NewFlight(w, p, e, task, 2, tgt, p.Tot, alt).Why = $"Escort for the air assault on {n.Name}";
            }
            Guard("Escort", false, 4500);
            if (helo) Guard("CAS", true, 100);
            return;
        }
    }
}