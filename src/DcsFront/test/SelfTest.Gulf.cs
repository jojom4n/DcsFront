// Gulf suite - Persian Gulf theatre - GulfTest
// Depends on: test/SelfTest.cs helpers and the engine components under test.
// Self-test suite of the campaign engine; run with --test (see test/SelfTest.cs).

using System.Diagnostics;
using System.IO.Compression;
using System.Text.RegularExpressions;

namespace DcsFront;

static class GulfTest
{
    internal static void Run(Action<bool, string> check)
    {
        if (!Theater.Installed("PersianGulf")) { Console.WriteLine("       (Persian Gulf map not installed - skipped)"); return; }
        var th = Theater.Get("PersianGulf");
        foreach (var set in Scenario.All.Where(s => s.Map == "PersianGulf"))
        {
            var w = OrbatBuild.Create(th, 1, set.Id);
            string Side0(string n) => w.Objs.First(o => o.Name == n).Side.Label();
            check(Side0("Bandar Abbas Intl") == "Red" && Side0("Al Dhafra AFB") == "Blue" && w.Units.All(u => w.Nodes[u.Node].Owner == u.Side) && w.Axes.All(a => FrontGeo.Front(w, a) != null),
                $"{set.Name}: {w.Nodes.Count} places, {w.Objs.Count} objects ({w.Objs.Count(o => o.Node < 0)} in the rear), {w.Units.Count} units, {w.Sqns.Count} squadrons, {w.Axes.Count} axes with a front");
            var dry = w.Objs.Where(p => p.Kind == OK.Port && !set.Sea.Any(g => g.From == p.Name) && Scenario.SeaGate(w, p) is var (gx, gz, _) && !Scenario.Lane(th, gx, gz, p.X, p.Z)).Select(p => p.Name)
                .Concat(set.Sea.Where(g => !th.Water(g.X, g.Z)).Select(g => $"inflow {g.X:0}/{g.Z:0}")).ToList();
            int nv0 = w.Convoys.Count(c => c.Navy);
            var sw = Stopwatch.StartNew();
            War.Advance(w, w.Time.AddDays(2));
            check(dry.Count == 0 && w.Over == "" && w.Flights.All(f => double.IsFinite(f.X) && double.IsFinite(f.Z)) && w.Events.Count(e => e.Kind == "air") > 10 && w.Events.Any(e => e.Text.Contains("freighter", StringComparison.OrdinalIgnoreCase)),
                $"{set.Name}: two days in {sw.Elapsed.TotalSeconds:0.0} s, {w.Events.Count(e => e.Kind == "air")} air events, {w.Events.Count(e => e.Kind == "front")} front reports{(w.Over == "" ? "" : " - " + w.Over)}{(dry.Count == 0 ? "" : ", sea route over land: " + string.Join(", ", dry))}");
            check(nv0 == 2 && w.Convoys.Where(c => c.Navy).All(c => th.Water(c.X, c.Z)),
                $"{set.Name}: {nv0} fleet units, after 2 days: {string.Join(", ", w.Convoys.Where(c => c.Navy).Select(c => $"{c.Name} {c.Trucks} ships/{c.Missiles} FK"))}, {w.Events.Count(e => e.Kind == "sea")} sea events");
            if (set.Id != "gulf-landing") continue;
            var m = OrbatBuild.Create(th, 5, set.Id); War.Advance(m, m.Time.AddHours(3));
            var pf = m.Flights.Where(f => f.Side == Side.Blue && f.Status == "planned" && Sar.SqnOf(m, f).Player && f.Route.Any(r => r.Kind == "target")).MinBy(f => f.Takeoff)
                ?? (MissionBoard.Offers(m).FirstOrDefault(o => o.Task is not ("CAS" or "CAP" or "Antiship")) is { } of ? MissionBoard.TakeOffer(m, of.Task, of.Kind, of.Id, of.Sqn, of.Task, of.Sqn) : null);   // the AI happened not to plan one: take it from the task list
            if (pf == null) { check(false, "Gulf: a playable strike flight"); continue; }
            pf.Player = true; pf.Start = "cold";
            var dir = Path.Combine(Path.GetTempPath(), "DcsFront-TestGolf");
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(dir);
            Mission.Fly(m, dir);
            using var z = ZipFile.OpenRead(Directory.GetFiles(dir, "*.miz")[0]);
            using var r = new StreamReader(z.GetEntry("mission")!.Open()); var ms = r.ReadToEnd();
            var sp = MissionGround.Splash;
            check(ms.Contains("\"PersianGulf\"") && ms.Contains("\"Iran\"") && ms.Contains("\"United Arab Emirates\"") && !ms.Contains("\"Russia\"")
                  && ms.Contains("ResKey_3") == (sp != null) && (sp == null || z.GetEntry("l10n/DEFAULT/" + Path.GetFileName(sp)) != null),
                $"Gulf: mission built ({pf.Callsign} {pf.Type} {pf.Task}, theater PersianGulf, Iran vs UAE/USA, {z.Entries.Count} files, splash damage {(sp == null ? "missing" : Path.GetFileName(sp))})");
        }
        Theater.Get("Caucasus");
    }

    /// Further maps without their own start layout: projection and places computed from the installation - checked against the curated values for Caucasus and Gulf.
    /// Generated start layout on both maps: build it up, compute two days, build one mission.
}
