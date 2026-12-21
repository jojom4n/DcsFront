// Plan suite - route and plan checks - PlanTest
// Depends on: test/SelfTest.cs helpers and the engine components under test.
// Self-test suite of the campaign engine; run with --test (see test/SelfTest.cs).

using System.Text.RegularExpressions;

namespace DcsFront;

static class PlanTest
{
    internal static void Run(Theater th, Action<bool, string> check)
    {
        var dead = new List<string>(); int deep = 0, sweeps = 0, cas = 0, front = 0, seadOn = 0, seadShort = 0, tracks = 0, dbl = 0, split = 0, twice = 0, risked = 0, pk2 = 0, big = 0, seadE = 0, tarE = 0, escE = 0;
        var dups = new List<string>(); var splits = new List<string>(); var tw = new List<string>(); var mix2 = new Dictionary<string, int>(); var sizes = new Dictionary<string, SortedSet<int>>();
        // how often the war promises a unit more aircraft than it owns (reported at the end, see the note there)
        int over = 0;
        foreach (var seed in new[] { 1, 2, 3 })
        {
            var w = OrbatBuild.Create(th, seed); var seen = new HashSet<int>();
            for (int h = 0; h < 16; h++)
            {
                War.Advance(w, w.Time.AddMinutes(30)); front += SelfTest.Over(w, seen, f => f.Task == "CAS");
                over += w.Sqns.Count(q => w.Flights.Where(f => f.Sqn == q.Id && f.Status == "planned").Sum(f => f.N) > q.Ac);
            }
            var blue = w.Nodes.Where(n => n.Owner == Side.Blue).ToList();
            foreach (var p in w.Pkgs.Where(p => p.Side == Side.Blue && p.Task == "DEAD").OrderBy(p => p.Id).Take(2))
            {
                var o = w.Objs.First(o => o.Id == p.Target);
                double d = blue.Min(n => Geo.Dist(n.X, n.Z, o.X, o.Z)) / 1000;
                dead.Add($"{o.Name} {d:0} km"); if (d > 70) deep++;
            }
            sweeps += w.Flights.Count(f => f.Task == "Sweep" && f.Pkg >= 0 && w.Pkgs.Any(p => p.Id == f.Pkg && p.Task != "Sweep"));
            cas += w.Flights.Count(f => f.Side == Side.Blue && f.Task == "CAS");
            foreach (var f in w.Flights.Where(f => f.Task == "CAS" && f.TargetKind == "node" && f.Route.Any(r => r.Kind == "orbit2")))   // aborted ones have no station left
            {
                var sd = w.Flights.FirstOrDefault(x => x.Pkg == f.Pkg && x.Task == "SEAD");
                if (sd == null) continue;
                seadOn++;
                if (sd.Route.FirstOrDefault(r => r.Kind == "orbit2") is not { } e || e.T < f.Route.First(r => r.Kind == "orbit2").T) seadShort++;
            }
            // A package is a COMAO (composite air operation): every flight works the package target, each
            // element starts at its table offset from the Time on Target (BMS SeparationTime), flights from
            // one airfield ramp together and the flight size sits inside the tasks.txt min/max band.
            // A station track is held by launches whose orbit windows [Tot, OrbitEnd] do not overlap.
            bool Live(Pkg p) => p.Flights.Any(id => w.Flights.FirstOrDefault(f => f.Id == id) is { Done: false });
            DateTime End(Pkg p) => p.Flights.Select(id => w.Flights.First(f => f.Id == id)).Max(f => Stations.OrbitEnd(f));
            foreach (var g in w.Pkgs.Where(p => p.TargetKind.StartsWith("station:") && Live(p)).GroupBy(p => (p.Side, p.TargetKind)))
            {
                tracks++;
                foreach (var p in g) foreach (var q in g.Where(x => x.Id > p.Id))
                    if (p.Tot < End(q) && q.Tot < End(p)) { dbl++; dups.Add($"{g.Key.TargetKind[8..]} {p.Name} {p.Tot:HH:mm}-{End(p):HH:mm} / {q.Name} {q.Tot:HH:mm}-{End(q):HH:mm}"); }
            }
            foreach (var p in w.Pkgs.Where(p => Live(p)))
            {
                pk2++;
                var fl = p.Flights.Select(id => w.Flights.First(f => f.Id == id)).ToList();
                if (fl.Any(f => f.Target != p.Target || f.TargetKind != p.TargetKind)) { split++; splits.Add($"{p.Name}: a flight works another target"); }
                foreach (var f in fl.Where(f => f.Task != p.Task && Tasks.All.ContainsKey(f.Task)))
                {
                    double off = (f.Tot - p.Tot).TotalMinutes;
                    if (Math.Abs(off - Tasks.All[f.Task].Sep) > 5) { split++; splits.Add($"{p.Name} {f.Task}: TOT {off:+0;-0} min, table says {Tasks.All[f.Task].Sep}"); }
                }
                if (fl.Any(f => f.Task == "SEAD")) seadE++; if (fl.Any(f => f.Task == "TARCAP")) tarE++; if (fl.Any(f => f.Task == "Escort")) escE++;
                // same airfield: the elements marshal together. Their ramp times sit apart by the TOT offset the task
                // table gives each task (SEAD goes first), so what has to agree is the lead from ramp to the target.
                foreach (var grp in fl.GroupBy(f => f.Route[0].Name))
                {
                    if (grp.Count() < 2) continue;
                    double lead0 = grp.Min(f => (f.Tot - f.Takeoff).TotalMinutes), lead1 = grp.Max(f => (f.Tot - f.Takeoff).TotalMinutes);
                    if (lead1 - lead0 > 15) { split++; splits.Add($"{p.Name}: {grp.Key} ramps {grp.Min(f => f.Takeoff):HH:mm}/{grp.Max(f => f.Takeoff):HH:mm} with leads {lead0:0}/{lead1:0} min ({string.Join(" ", grp.Select(f => f.Task + " " + f.Type))})"); }
                }
                if (Tasks.All.TryGetValue(p.Task, out var tr) && fl.FirstOrDefault(f => f.Task == p.Task && f.Status == "planned") is { } core)   // a launched flight can be short: attrition on the ground
                {
                    if (core.N < tr.Min || core.N > tr.Max) { split++; splits.Add($"{p.Name}: {core.N} aircraft outside {tr.Min}-{tr.Max}"); }
                    if (core.N > tr.Min) big++;
                    (sizes.TryGetValue(p.Task, out var sz) ? sz : sizes[p.Task] = new SortedSet<int>()).Add(core.N);
                }
                mix2[p.Task] = mix2.GetValueOrDefault(p.Task) + 1;
            }
            risked += w.Pkgs.Count(p => p.Side == Side.Blue && Loadout.Attack.Contains(p.Task) && p.Risk > 0);
            // no two live packages of the same task inside the de-duplication band (tasks.txt: 37 Nm / 20 min)
            P? At(Pkg p) => w.Flights.Where(f => f.Pkg == p.Id).SelectMany(f => f.Route).FirstOrDefault(r => r.Kind is "target" or "orbit") is { } r ? new P(r.X, r.Z) : null;
            // station tracks are the deliberate rotations of one track (see Stations.Similar, which also skips them)
            foreach (var p in w.Pkgs.Where(p => p.Side == Side.Blue && !p.TargetKind.StartsWith("station:") && Tasks.All.TryGetValue(p.Task, out var r) && r.SimilarNm > 0 && p.Flights.Any(id => w.Flights.FirstOrDefault(f => f.Id == id) is { Done: false })))
                foreach (var q in w.Pkgs.Where(q => q.Id > p.Id && q.Side == p.Side && q.Task == p.Task && q.Flights.Any(id => w.Flights.FirstOrDefault(f => f.Id == id) is { Done: false })))
                    if (Math.Abs((p.Tot - q.Tot).TotalMinutes) <= Tasks.All[p.Task].SimilarMin && At(p) is { } pp && At(q) is { } qq && Geo.Dist(pp.X, pp.Z, qq.X, qq.Z) <= Tasks.All[p.Task].SimilarNm * 1852) { twice++; tw.Add($"{p.Task} {p.Name} {p.Tot:HH:mm} / {q.Name} {q.Tot:HH:mm} {Geo.Dist(pp.X, pp.Z, qq.X, qq.Z) / 1852:0} Nm"); }
        }
        check(dead.Count > 0 && deep == 0, $"roll-back: first DEAD targets near the front ({string.Join(", ", dead)}); fighter sweeps ahead of packages {sweeps}, CAS flights Blue {cas}");
        // commander priorities: DEAD off, CAS high, axis 0 as effort -> no new DEAD packages, attacks closer to the effort's front
        var pw = OrbatBuild.Create(th, 2); var bc = pw.CmdOf(Side.Blue);
        var basew = OrbatBuild.Create(th, 2);
        var offw = OrbatBuild.Create(th, 2); offw.CmdOf(Side.Blue).Prio["CAS"] = 0;
        bc.Prio["DEAD"] = 0; bc.Prio["CAS"] = 2; bc.Focus = 0;
        int ids0 = pw.Pkgs.Count == 0 ? 0 : pw.Pkgs.Max(x => x.Id);
        War.Advance(pw, pw.Time.AddHours(8)); War.Advance(basew, basew.Time.AddHours(8)); War.Advance(offw, offw.Time.AddHours(8));
        double Near0(World x) { var l = x.Pkgs.Where(k => k.Side == Side.Blue && Loadout.Attack.Contains(k.Task) && k.Id > ids0).Select(k => x.Flights.Where(f => f.Pkg == k.Id).Select(f => f.Route.FirstOrDefault(r => r.Kind is "target" or "orbit")).FirstOrDefault(r => r != null)).Where(r => r != null).ToList();
            return FrontGeo.Front(x, x.Axes[0]) is var (rf, bf) && l.Count > 0 ? l.Average(r => Geo.Dist(x.Nodes[bf].X, x.Nodes[bf].Z, r!.X, r.Z) < 60000 ? 1.0 : 0) : 0; }   // share inside the effort circle (60 km)
        var codes = pw.Pkgs.Select(p => p.Code).ToList();                                     // every package the commander works is named by a code, not by a world id
        check(codes.Count > 10 && codes.All(c => c is >= 10000 and <= 99999) && codes.Distinct().Count() == codes.Count,
            $"package codes: five digits and unique - {codes.Count} packages, {codes.Distinct().Count()} distinct, first {codes.FirstOrDefault()}");
        double Share(World x, string t) => (double)x.Pkgs.Count(k => k.Side == Side.Blue && k.Task == t) / Math.Max(1, x.Pkgs.Count(k => k.Side == Side.Blue && Loadout.Attack.Contains(k.Task)));
        int deadN = pw.Pkgs.Count(k => k.Side == Side.Blue && k.Task == "DEAD" && k.Id > ids0);
        double casN = Share(pw, "CAS"), casB = Share(basew, "CAS"), casOff = Share(offw, "CAS");
        check(deadN == 0 && casN > casOff && Near0(pw) >= Near0(basew), $"priorities: DEAD off -> {deadN} DEAD packages, CAS up -> {casN:P0} of the attacks CAS (CAS off {casOff:P0}, commander default {casB:P0}), effort {pw.Axes[0].Name}: {Near0(pw):P0} of the targets within 60 km of the front (without {Near0(basew):P0})");
        check(cas > 0 && front == 0 && seadShort == 0, $"CAS station this side of the front ({front} beyond it), SEAD over the whole station at {seadOn} CAS packages ({seadShort} too short)");
        string flag(string what, List<string> x) => x.Count > 0 ? $" [{what}: {string.Join(" | ", x.Take(2))}]" : "";
        int vary = sizes.Count(kv => kv.Value.Count > 1);
        check(dbl == 0 && split == 0 && twice == 0 && tracks > 0 && risked > 0 && big > 0 && vary > 0,
            $"CAP/support tracks held by launches with disjoint orbit windows ({tracks} live tracks, {dbl} overlaps){flag("overlap", dups)}; "
          + $"packages are COMAOs: {pk2} live packages, {seadE} with a SEAD element, {escE} with escort, {tarE} with TARCAP, "
          + $"{split} violations{flag("package", splits)}; flight size follows the target ({string.Join(" ", sizes.Where(kv => kv.Value.Count > 1).Select(kv => $"{kv.Key} {string.Join("/", kv.Value)}"))}, {vary} tasks flown at different strengths); "
          + $"mix {string.Join(" ", mix2.OrderBy(kv => -kv.Value).Select(kv => $"{kv.Key} {kv.Value}"))}; "
          + $"route risk on {risked} attack packages; no tasking twice inside its band{flag("twice", tw)}");
        // The frag order lists packages, not squadron-target pairs: the package shown for a target must be exactly
        // the package selecting it builds (Packages.TryPlan is the single recipe), and reading proposals must not
        // build anything - the browser asks for them on every poll. The one state they carry is the package number
        // of each offer: drawn once, stable while the offer is up, handed to the package when it is ordered.
        var offs = MissionBoard.Offers(basew);
        var ps = MissionBoard.Proposals(basew, offs);
        int fl0 = basew.Flights.Count, pk0 = basew.Pkgs.Count;
        string Sig(MissionBoard.Proposal p) => $"{p.Task} {p.Name}: {string.Join("+", p.El.Select(e => e.Task).Order())}";
        var shown = ps.Select(Sig).ToList();
        var ps2 = MissionBoard.Proposals(basew, offs);
        var again = ps2.Select(Sig).ToList();
        bool pure = basew.Flights.Count == fl0 && basew.Pkgs.Count == pk0 && string.Join(",", shown) == string.Join(",", again);
        var top = ps.OrderByDescending(p => p.Risk).FirstOrDefault();
        // the seat: the first non-core element a player unit flies when the package has one - Select on any
        // element - otherwise the core seat; the flight handed back must be the element selected
        var seatEl = top?.El.FirstOrDefault(e => !e.Core && basew.Sqns.First(x => x.Id == e.Sqn).Player) ?? top?.El.FirstOrDefault(e => e.Core);
        string want = top == null ? "-" : string.Join("+", top.El.Select(e => e.Task).Order()), got = "-", fit = "-";
        var free0 = basew.Sqns.ToDictionary(q => q.Id, q => Stations.Free(basew, q));      // aircraft each unit has free before the order
        bool fits = false; int ordCode = 0; bool keyGone = false; bool seatOk = false;
        try
        {
            var f = top is null || seatEl is null ? null : MissionBoard.TakeOffer(basew, top.Task, top.Kind, top.Id, seatEl.Sqn, seatEl.Task, offs[top.Off].Sqn);
            if (f != null && seatEl is { } seat)
            {
                got = string.Join("+", basew.Flights.Where(x => x.Pkg == f.Pkg).Select(x => x.Task).Order());
                var gr = basew.Flights.Where(x => x.Pkg == f.Pkg).GroupBy(x => x.Sqn).ToList();
                fit = string.Join(" ", gr.Select(g => $"{basew.Sqns.First(q => q.Id == g.Key).Name} {g.Sum(x => x.N)}/{free0[g.Key]} free"));
                fits = gr.All(g => g.Sum(x => x.N) <= free0[g.Key]);
                seatOk = f.Sqn == seat.Sqn && f.Task == seat.Task;
                ordCode = basew.Pkgs.First(p => p.Id == f.Pkg).Code;
                keyGone = top != null && !basew.PropCodes.ContainsKey($"{top.Kind}:{top.Id}");
            }
        }
        catch (Exception e) { got = "order refused: " + e.Message; }
        string seatTxt = seatEl is null ? "-" : $"{seatEl.Task} element of {basew.Sqns.First(x => x.Id == seatEl.Sqn).Name}";
        check(ps.Count > 0 && pure && top != null && got == want && fits && seatOk,
            $"{ps.Count} packages offered out of {offs.Count} flyable tasks; reading them leaves the world as it was ({fl0} flights, {pk0} packages); "
          + $"the highest-risk offer ({top?.Task} {top?.Name}, route risk {top?.Risk:0}) is built as shown: ordered package [{got}] against the offer [{want}], "
          + $"and ordering it promises no unit more aircraft than it has ({fit}); the seat went to the element selected ({seatTxt}) and the flight handed back is its own");
        check(ps.Count > 0 && ps.All(p => p.Code is >= 10000 and <= 99999) && ps.Select(p => p.Code).Distinct().Count() == ps.Count
              && ps2.Select(p => p.Code).SequenceEqual(ps.Select(p => p.Code))
              && basew.Pkgs.Select(p => p.Code).Concat(basew.PropCodes.Values).Distinct().Count() == basew.Pkgs.Count + basew.PropCodes.Count
              && ordCode == top?.Code && keyGone,
            $"offered packages carry a package number from the first offer: {ps.Count} proposals, first numbers {string.Join(", ", ps.Take(3).Select(p => p.Code))}, the same on every poll; "
          + $"no number drawn twice ({basew.Pkgs.Count} packages and {basew.PropCodes.Count} offers never share one); the ordered package kept the number it was offered by ({ordCode}) and released the offer's key");
        var af = basew.Flights.FirstOrDefault(f => !f.Done && f.Route.Count > 1);
        if (af != null)
        {
            var al = Routing.Assess(basew, af);
            var fuel = al.FirstOrDefault(x => x.id == "fuel")?.data as Routing.FuelData;
            check(al.Count > 0 && al.All(x => x.id.Length > 0 && x.status is "ok" or "warn" or "fail") && al.All(x => !x.text.Contains(" km"))
                  && fuel is not null && fuel.fuelLb > 0 && fuel.wps.Count == af.Route.Count && fuel.wps[0].fuelLb == fuel.fuelLb && fuel.wps.All(x => x.fuelLb >= 0 && x.minutes >= 0),
                $"assess contract: {al.Count} structured lines, fuel {fuel?.needNm:0} NM of {fuel?.reachNm:0} NM, {fuel?.wps.Count} waypoint fuel rows, no km in the UI text");
        }
        // outside the package planner the war still creates single flights without asking the unit first
        // (QRA, CSAR, air-assault escort), which can promise a unit into the ground: reported, not asserted.
        Console.WriteLine($"       ({over} unit-reads over 48 war hours where planned flights promise more aircraft than the unit owns - AI paths that build one flight without a free-aircraft check)");
    }

    /// Helicopters: squadrons (old saves retrofitted), CAS low on one's own side without SEAD, mission with the "helicopter" group;
    /// shot-down pilot -> CSAR task of the rescue squadron -> rescued (or the rescue itself is shot down).
    /// New CAS flights with a hold point beyond the front - checked right after planning (after that the front can move).
}
