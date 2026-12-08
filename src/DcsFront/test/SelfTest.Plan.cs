// Plan suite - route and plan checks - PlanTest
// Depends on: test/SelfTest.cs helpers and the engine components under test.
// Self-test suite of the campaign engine; run with --test (see test/SelfTest.cs).

using System.Text.RegularExpressions;

namespace DcsFront;

static class PlanTest
{
    internal static void Run(Theater th, Action<bool, string> check)
    {
        var dead = new List<string>(); int deep = 0, sweeps = 0, cas = 0, front = 0, seadOn = 0, seadShort = 0;
        foreach (var seed in new[] { 1, 2, 3 })
        {
            var w = OrbatBuild.Create(th, seed); var seen = new HashSet<int>();
            for (int h = 0; h < 16; h++) { War.Advance(w, w.Time.AddMinutes(30)); front += SelfTest.Over(w, seen, f => f.Task == "CAS"); }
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
        }
        check(dead.Count > 0 && deep == 0, $"roll-back: first DEAD targets near the front ({string.Join(", ", dead)}); fighter sweeps ahead of packages {sweeps}, CAS flights Blue {cas}");
        // commander priorities: DEAD off, CAS high, axis 0 as effort -> no new DEAD packages, attacks closer to the effort's front
        var pw = OrbatBuild.Create(th, 2); var bc = pw.CmdOf(Side.Blue);
        var basew = OrbatBuild.Create(th, 2);
        bc.Prio["DEAD"] = 0; bc.Prio["CAS"] = 2; bc.Focus = 0;
        int ids0 = pw.Pkgs.Count == 0 ? 0 : pw.Pkgs.Max(x => x.Id);
        War.Advance(pw, pw.Time.AddHours(8)); War.Advance(basew, basew.Time.AddHours(8));
        double Near0(World x) { var l = x.Pkgs.Where(k => k.Side == Side.Blue && Loadout.Attack.Contains(k.Task) && k.Id > ids0 && k.Name.Contains("Package")).Select(k => x.Flights.Where(f => f.Pkg == k.Id).Select(f => f.Route.FirstOrDefault(r => r.Kind is "target" or "orbit")).FirstOrDefault(r => r != null)).Where(r => r != null).ToList();
            return FrontGeo.Front(x, x.Axes[0]) is var (rf, bf) && l.Count > 0 ? l.Average(r => Geo.Dist(x.Nodes[bf].X, x.Nodes[bf].Z, r!.X, r.Z) < 60000 ? 1.0 : 0) : 0; }   // share inside the effort circle (Weight: 60 km)
        double Share(World x, string t) => (double)x.Pkgs.Count(k => k.Side == Side.Blue && k.Task == t) / Math.Max(1, x.Pkgs.Count(k => k.Side == Side.Blue && Loadout.Attack.Contains(k.Task)));
        int deadN = pw.Pkgs.Count(k => k.Side == Side.Blue && k.Task == "DEAD" && k.Id > ids0);
        double casN = Share(pw, "CAS"), casB = Share(basew, "CAS");
        check(deadN == 0 && casN >= casB && Near0(pw) >= Near0(basew), $"priorities: DEAD off -> {deadN} DEAD packages, CAS up -> {casN:P0} of the attacks CAS (without {casB:P0}), effort {pw.Axes[0].Name}: {Near0(pw):P0} of the targets within 60 km of the front (without {Near0(basew):P0})");
        check(cas > 0 && front == 0 && seadShort == 0, $"CAS station this side of the front ({front} beyond it), SEAD over the whole station at {seadOn} CAS packages ({seadShort} too short)");
    }

    /// Helicopters: squadrons (old saves retrofitted), CAS low on one's own side without SEAD, mission with the "helicopter" group;
    /// shot-down pilot -> CSAR task of the rescue squadron -> rescued (or the rescue itself is shot down).
    /// New CAS flights with a hold point beyond the front - checked right after planning (after that the front can move).
}
