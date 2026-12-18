// Auto suite - automatically fitted maps - AutoTest
// Depends on: test/SelfTest.cs helpers and the engine components under test.
// Self-test suite of the campaign engine; run with --test (see test/SelfTest.cs).

using System.Diagnostics;
using System.IO.Compression;
using System.Text.RegularExpressions;

namespace DcsFront;

static class AutoTest
{
    internal static void Run(Action<bool, string> check)
    {
        static Dictionary<int, (double X, double Z, string Name)> Bs(MapDef m) => m.Bases.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split(';'))
            .ToDictionary(f => int.Parse(f[0]), f => (double.Parse(f[2]), double.Parse(f[3]), f[1]));
        foreach (var map in new[] { "Caucasus", "PersianGulf" }.Where(Theater.Installed))
        {
            var hand = Theater.Maps[map];
            var auto = Auto.MakeDef(map, Path.Combine(Theater.FindDcs(), @"Mods\terrains", map));
            if (auto == null) { check(false, $"{map}: map data from the installation not readable"); continue; }
            var (hb, ab) = (Bs(hand), Bs(auto));
            Geo.Use(hand);
            var off = ab.Where(kv => hb.ContainsKey(kv.Key)).Select(kv => Geo.Dist(kv.Value.X, kv.Value.Z, hb[kv.Key].X, hb[kv.Key].Z)).ToList();
            check(auto.Lon0 == hand.Lon0 && Math.Abs(auto.FE - hand.FE) < 30 && Math.Abs(auto.FN - hand.FN) < 30 && off.Count >= hb.Count * 0.7 && off.Count(d => d < 4000) >= off.Count * 0.9,
                $"{map} from the installation: meridian {auto.Lon0}, offset {auto.FE - hand.FE:0}/{auto.FN - hand.FN:0} m, {ab.Count} places ({off.Count} known, {off.Count(d => d < 4000)} under 4 km, max {off.DefaultIfEmpty().Max() / 1000:0.0} km), e.g. {string.Join(", ", ab.Values.Take(3).Select(b => b.Name))}");
        }
        foreach (var map in new[] { "Caucasus", "PersianGulf" }.Where(Theater.Installed).Concat(Auto.Maps()))
        {
            var th = Theater.Get(map);
            var set = Auto.For(th);
            var w = OrbatBuild.Create(th, 3, set.Id);
            int sides = w.Objs.Where(o => o.Kind == OK.Airbase).Select(o => o.Side).Distinct().Count();
            check(sides == 2 && w.Sqns.Select(q => q.Side).Distinct().Count() == 2 && w.Units.All(u => w.Nodes[u.Node].Owner == u.Side) && w.Axes.All(a => FrontGeo.Front(w, a) != null) && w.Objs.Count(o => o.Kind == OK.Sam) >= 6,
                $"{set.Name}: {w.Nodes.Count} places, {w.Axes.Count} axes ({string.Join(", ", w.Axes.Select(a => a.Name))}), {w.Units.Count} units, {w.Objs.Count} targets, {w.Sqns.Count} squadrons at {w.Sqns.Select(q => q.Base).Distinct().Count()} places, ports {w.Objs.Count(o => o.Kind == OK.Port)}, sea routes {set.Sea.Length}");
            var sw = Stopwatch.StartNew();
            War.Advance(w, w.Time.AddDays(2));
            check(w.Over == "" && w.Flights.All(f => double.IsFinite(f.X) && double.IsFinite(f.Z)) && w.Events.Count(e => e.Kind == "air") > 10,
                $"{set.Name}: two days in {sw.Elapsed.TotalSeconds:0.0} s, {w.Events.Count(e => e.Kind == "air")} air events, {w.Events.Count(e => e.Kind == "front")} front reports{(w.Over == "" ? "" : " - " + w.Over)}");
            var pf = w.Flights.Where(f => f.Side == Side.Blue && f.Status == "planned" && Sar.SqnOf(w, f).Player && f.Task is not ("Antiship" or "CAS") && Loadout.Attack.Contains(f.Task) && f.Route.Any(r => r.Kind == "target")).MinBy(f => f.Takeoff)
                ?? (MissionBoard.Offers(w).FirstOrDefault(o => o.Task is not ("CAS" or "CAP" or "Antiship")) is { } of ? MissionBoard.TakeOffer(w, of.Task, of.Kind, of.Id, of.Sqn, of.Task, of.Sqn) : null);
            if (pf == null) { check(false, $"{set.Name}: no playable strike flight"); continue; }
            pf.Player = true; pf.Start = "cold";
            var dir = Path.Combine(Path.GetTempPath(), "DcsFront-TestAuto");
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(dir);
            Mission.Fly(w, dir);
            using var z = ZipFile.OpenRead(Directory.GetFiles(dir, "*.miz")[0]);
            using var r = new StreamReader(z.GetEntry("mission")!.Open()); var ms = r.ReadToEnd();
            check(ms.Contains($"\"{map}\"") && ms.Contains("\"Russia\"") && ms.Contains("\"USA\""), $"{set.Name}: mission built ({pf.Callsign} {pf.Type} {pf.Task} from {w.Objs.First(o => o.Id == Sar.SqnOf(w, pf).Base).Name})");
        }
        Theater.Get("Caucasus");
    }

    /// Supply at work: blockade, pocket without fuel, feed from the map edge, snow on the passes.
}
