namespace DcsFront;

/// Flight planning: the flyable offers the player can buy with a squadron.

public record Offer(string Task, string Kind, int Id, int Sqn, string Type, string Name, string Why, int Nm, DateTime Tot, double Score, double X, double Z, double Risk);

class MissionBoard
{

    /// Tasks the player can create anew with a flyable squadron: targets of the situation picture (already planned ones further down) and the CAP stations.
    public static List<Offer> Offers(World w)
    {
        var s = w.Player;
        var targeted = Stations.Targeted(w, s);
        var cap = Stations.CapStations(w, s).ToList();
        var c = Targeting.Targets(w, s).Select(x => targeted.Contains((x.Kind, x.Id)) ? x with { Score = x.Score * Targeting.Weight(w, s, x.Task, x.Pos) * 0.5, Why = x.Why + " – package already planned, second strike" } : x with { Score = x.Score * Targeting.Weight(w, s, x.Task, x.Pos) })
            .Concat(cap.Select((st, i) => new Cand("CAP", "station", i, st.Pos, 6, $"{st.Show}: protect the airspace over the front"))).ToList();
        var res = new List<Offer>();
        List<Threat> low = ThreatModel.Threats(w, s, 5000), high = ThreatModel.Threats(w, s, 7000), jets = ThreatModel.AirThreats(w, s).Where(t => t.Leth >= 3).ToList();
        foreach (var q in w.Sqns.Where(q => q.Side == s && q.Player && Stations.Usable(w, q, 2, false) && (w.Daylight || Airframe.PerfOf(q.Type).Night)))
        {
            var b = Stations.BaseOf(w, q); var perf = Airframe.PerfOf(q.Type);
            foreach (var x in c.Where(x => q.Roles.Contains(Targeting.RoleOf(x.Task)) && Loadout.CanDo(w, q, x.Task)))
            {
                double d = Geo.Dist(b.X, b.Z, x.Pos.X, x.Pos.Z);
                if (d > perf.Radius * 1000 || !Air.Reach(w, q, x.Pos)) continue;
                var th = x.Task is "CAS" or "BAI" or "Interdiction" ? low : high;
                var cov = th.Where(t => t.Name != Stations.TargetName(w, x.Kind, x.Id) && Geo.Dist(t.X, t.Z, x.Pos.X, x.Pos.Z) < t.R).ToList();   // target sits in the screen
                var near = cov.Select(t => t.Name).Take(2).ToList();
                var why = near.Count > 0 ? $"{x.Why} · ⚠ inside coverage of {string.Join(", ", near)} – SEAD required" : x.Why;
                int js = x.Kind == "station" || x.Task == "CAS" ? 0 : jets.Count(t => Geo.SegDist(new P(t.X, t.Z), new(b.X, b.Z), x.Pos) < t.R);
                double rsk = th.Where(t => t.Name != Stations.TargetName(w, x.Kind, x.Id) && Geo.SegDist(new P(t.X, t.Z), new(b.X, b.Z), x.Pos) < t.R + 10000).Sum(t => t.Leth);   // what lies along the way, as on the package
                if (js > 0) why += $" · ⚠ fighters on the route ({js} flight{(js > 1 ? "s" : "")}) – fighter sweep goes first";
                res.Add(new(x.Task, x.Kind, x.Id, q.Id, q.Type, x.Kind == "station" ? cap[x.Id].Show : Stations.TargetName(w, x.Kind, x.Id), why, (int)(d / 1852), Airframe.Round5(w.Time.AddMinutes(45).AddSeconds(d * 1.15 / perf.Spd)), Math.Round(x.Score, 2), Math.Round(x.Pos.X), Math.Round(x.Pos.Z), rsk + js));
            }
        }
        return res.GroupBy(o => o.Type).SelectMany(g => g.OrderByDescending(o => o.Score).ThenBy(o => o.Nm).Take(25)).OrderByDescending(o => o.Score).ThenBy(o => o.Nm).ToList();
    }

    /// Create a task from the list (package like the AI, with SEAD/escort) and return the flight of the chosen squadron.
    public static Flight TakeOffer(World w, string task, string kind, int id, int sqn)
    {
        var s = w.Player;
        var q = w.Sqns.FirstOrDefault(q => q.Id == sqn && q.Side == s && q.Player) ?? throw new ArgumentException("Squadron not flyable");
        if (kind == "station")
        {
            var st = Stations.CapStations(w, s).ElementAtOrDefault(id) ?? throw new ArgumentException("CAP station no longer exists");
            var b = Stations.BaseOf(w, q); double d = Geo.Dist(b.X, b.Z, st.Pos.X, st.Pos.Z);
            if (!Stations.Usable(w, q, 2, false) || d > Airframe.PerfOf(q.Type).Radius * 1000) throw new ArgumentException($"{q.Name}: 2 aircraft not available or station out of range");
            var p = Packages.NewPkg(w, s, "CAP", "station:" + st.Name, -1, st.Show, $"{st.Show}: protect the airspace over the front");
            var f = FlightOps.NewFlight(w, p, q, "CAP", 2, st.Pos, Airframe.Round5(w.Time.AddMinutes(45).AddSeconds(d * 1.15 / Airframe.PerfOf(q.Type).Spd)), st.Alt, 90);
            f.TargetKind = "station:" + st.Name; f.Why = p.Why; p.Tot = f.Tot;
            return Lead(w, f);
        }
        var x = Targeting.Targets(w, s).FirstOrDefault(x => x.Task == task && x.Kind == kind && x.Id == id) ?? throw new ArgumentException("Target no longer in the intel picture");
        var bb = Stations.BaseOf(w, q);
        var t0 = Airframe.Round5(w.Time.AddMinutes(45).AddSeconds(Geo.Dist(bb.X, bb.Z, x.Pos.X, x.Pos.Z) * 1.15 / Airframe.PerfOf(q.Type).Spd));
        var dup = Stations.Similar(w, s, x.Pos, task, t0);
        // the list keeps a planned target at half score for a second strike: only a neighbouring target inside the band is a duplicate
        if (dup != null && !(dup.TargetKind == kind && dup.Target == id)) throw new ArgumentException($"{task} at {Stations.TargetName(w, kind, id)} is already planned for {dup.Tot:HH:mm} – pick another target or fly with that package");
        var pk = Packages.Package(w, s, task, kind, id, x.Pos, x.Why, sqn) ?? throw new ArgumentException("Not feasible: no aircraft available, out of range, night, or no SEAD available");
        return Lead(w, w.Flights.First(f => f.Pkg == pk.Id && f.Sqn == sqn));
    }

    /// New task for the player: at least 30 min until takeoff (cold start 25 min + loading the mission), otherwise the whole package later.
    static Flight Lead(World w, Flight f)
    {
        double late = (w.Time.AddMinutes(30) - f.Takeoff).TotalMinutes;
        if (late <= 0) return f;
        var d = TimeSpan.FromMinutes(Math.Ceiling(late / 5) * 5);
        foreach (var o in w.Flights.Where(o => o.Pkg == f.Pkg && o.Status == "planned")) { o.Tot += d; Routing.Retime(o); }
        w.Pkgs.First(p => p.Id == f.Pkg).Tot += d;
        return f;
    }
}