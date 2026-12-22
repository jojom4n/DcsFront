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

    /// One element of a proposed package: the unit that would fly it, its airfield, how many aircraft, when it
    /// is over the target. `Core` marks the element the player takes the seat in - the others come with it.
    public record PElem(string Task, int Sqn, string Type, string Name, string Base, int N, DateTime Tot, string Why, bool Core);

    /// The package the staff would send against a target the player can work, decided before anything is
    /// committed: the same analysis `Packages.Package` builds from (BMS frag order - the line you read is a
    /// package with its SEAD, jammer, escort and cover, not one flight of one squadron). One proposal per
    /// target, led by the best of the player's squadrons for it; `Off` is that offer's place in `Offers`, so
    /// selecting the proposal is exactly the old Select on that offer. `Code` is the package number the offer
    /// is shown by (World.PropCodes), and the ordered package keeps it.
    public record Proposal(string Task, string Kind, int Id, int Code, string Name, string Why, DateTime Tot, int Nm, double Risk, double Arisk,
                           double X, double Z, int Off, int Ac, List<PElem> El);

    internal record PreviewRequest(Sqn Q, Packages.Elem Elem, ThreatGrid? Grid, DateTime Tot, string TargetKind, int TargetId);
    static World? previewWorld;
    static readonly Dictionary<(int Off, int Code), List<PreviewRequest>> previewRequests = [];

    public static List<Proposal> Proposals(World w, IReadOnlyList<Offer> offers)
    {
        previewWorld = w; previewRequests.Clear();                         // the endpoint uses the exact plan grid from the last state poll
        var s = w.Player;
        var res = new List<Proposal>();
        foreach (var (o, off) in offers.Select((o, i) => (o, i)).GroupBy(x => (x.o.Kind, x.o.Id))
                .Select(gr => gr.OrderByDescending(x => x.o.Score).ThenBy(x => x.o.Nm).First())
                .OrderByDescending(x => x.o.Score).Take(12))                                            // the staff works down the priority list, not the whole map
        {
            var q = w.Sqns.FirstOrDefault(x => x.Id == o.Sqn);
            if (q is null) continue;
            List<Packages.Elem> el; P tgt; DateTime tot = o.Tot; double risk = o.Risk, arisk = 0;
            ThreatGrid? planGrid = null;
            string targetKind = o.Kind;
            int targetId = o.Id;
            if (o.Kind == "station")
            {
                var st = Stations.CapStations(w, s).ElementAtOrDefault(o.Id); if (st is null) continue;
                tgt = st.Pos; el = [new("CAP", q.Id, 2, 0, st.Alt, Tasks.All["CAP"].Hold, st.Pos, o.Why, true)];
                targetKind = "station:" + st.Name; targetId = -1;
            }
            else
            {
                var x = Targeting.Targets(w, s).FirstOrDefault(x => x.Task == o.Task && x.Kind == o.Kind && x.Id == o.Id);
                if (x is null) continue;                                                              // left the intel picture between polls
                var pl = Packages.TryPlan(w, s, o.Task, o.Kind, o.Id, x.Pos, o.Why, q.Id);
                if (pl is null) continue;                                                             // not feasible with this unit
                tgt = pl.Tgt; tot = pl.Tot; risk = pl.Risk; arisk = pl.Arisk; el = pl.El;
                planGrid = pl.Grid;
            }
            string forName = $"{o.Task} {o.Name}";
            var els = new List<PElem>();
            var previews = new List<PreviewRequest>();
            foreach (var e in el)
            {
                var u = w.Sqns.First(x => x.Id == e.Sqn);
                ThreatGrid? grid = o.Kind != "station" && e.Task != "Sweep" ? planGrid : null;         // station and sweep grids are built only on hover
                previews.Add(new(u, e, grid, tot.AddMinutes(e.Sep), targetKind, targetId));
                els.Add(new(e.Task, u.Id, u.Type, u.Name, Stations.BaseOf(w, u).Name, e.N, tot.AddMinutes(e.Sep), e.Why.Replace("{pkg}", forName), e.Core));
            }
            int code = w.PropCode($"{o.Kind}:{o.Id}");                                            // the number the offer is shown by: drawn once, stable while the offer is up
            previewRequests[(off, code)] = previews;
            res.Add(new(o.Task, o.Kind, o.Id, code, o.Name, els[0].Why.Replace("{pkg}", forName), tot, o.Nm, risk, arisk, tgt.X, tgt.Z, off, els.Sum(e => e.N), els));
        }
        return res;
    }

    internal static List<Wp> RoutePreview(World w, int off, int code, int element)
    {
        if (!ReferenceEquals(previewWorld, w) || !previewRequests.TryGetValue((off, code), out var requests)
            || element < 0 || element >= requests.Count)
            throw new ArgumentException("Proposal is no longer available");
        var r = requests[element]; var q = r.Q; var b = Stations.BaseOf(w, q);
        var grid = r.Grid ?? new ThreatGrid(new(b.X, b.Z), r.Elem.Pos, ThreatModel.Threats(w, q.Side), Routing.Plans(w, b, r.Elem.Pos, r.Elem.Alt, q.Type), w.Th);
        var f = new Flight { Id = -1, Pkg = -1, Side = q.Side, Sqn = q.Id, Type = q.Type, Task = r.Elem.Task, Target = r.TargetId, TargetKind = r.TargetKind, Tot = r.Tot };
        return Routing.BuildRoute(w, f, b, r.Elem.Pos, r.Tot, r.Elem.Alt, r.Elem.Hold, grid);
    }

    /// Create a task from the list (package like the AI, with SEAD/escort) and return the flight of the seat
    /// taken: `sqn` and `elem` are the element the player clicked - any element a player unit flies, not only
    /// the core - and `core` is the squadron the staff plans the target package around, so what is built is
    /// what was shown. The package keeps the number the offer was shown by (World.PropCodes), which is released
    /// for the next proposal against the same target.
    public static Flight TakeOffer(World w, string task, string kind, int id, int sqn, string elem, int core)
    {
        var s = w.Player;
        var q = w.Sqns.FirstOrDefault(q => q.Id == sqn && q.Side == s && q.Player) ?? throw new ArgumentException("Squadron not flyable");
        var key = $"{kind}:{id}";                                                                  // the number the frag list shows this offer by (World.PropCodes), if the player got there from an offer
        if (kind == "station")
        {
            var st = Stations.CapStations(w, s).ElementAtOrDefault(id) ?? throw new ArgumentException("CAP station no longer exists");
            var b = Stations.BaseOf(w, q); double d = Geo.Dist(b.X, b.Z, st.Pos.X, st.Pos.Z);
            if (!Stations.Usable(w, q, 2, false) || d > Airframe.PerfOf(q.Type).Radius * 1000) throw new ArgumentException($"{q.Name}: 2 aircraft not available or station out of range");
            var p = Packages.NewPkg(w, s, "CAP", "station:" + st.Name, -1, st.Show, $"{st.Show}: protect the airspace over the front", w.PropCodes.GetValueOrDefault(key));
            w.PropCodes.Remove(key);                                                               // the package owns the number now; a later proposal for the station is numbered afresh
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
        var pk = Packages.Package(w, s, task, kind, id, x.Pos, x.Why, core, code: w.PropCodes.GetValueOrDefault(key)) ?? throw new ArgumentException("Not feasible: no aircraft available, out of range, night, or no SEAD available");
        // the seat is the element clicked: a unit can fly two elements of one package, so the task tells them apart
        var seat = w.Flights.FirstOrDefault(f => f.Pkg == pk.Id && f.Sqn == sqn && f.Task == elem) ?? throw new ArgumentException("Element no longer in the package - read the offer again");
        w.PropCodes.Remove(key);                                                                   // the package owns the number now; a second strike against the target is numbered afresh
        return Lead(w, seat);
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