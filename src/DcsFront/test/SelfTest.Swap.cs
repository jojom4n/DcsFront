// Swap suite - aircraft swap and retype - SwapTest
// Depends on: test/SelfTest.cs helpers and the engine components under test.
// Self-test suite of the campaign engine; run with --test (see test/SelfTest.cs).

using System.IO.Compression;
using System.Text.RegularExpressions;

namespace DcsFront;

static class SwapTest
{
    internal static void Run(Theater th, Action<bool, string> check)
    {
        var w = OrbatBuild.Create(th, 3);
        Sim.Advance(w, w.Time.AddMinutes(30));
        var q = w.Sqns.First(q => q.Type == "F-16C_50" && q.Side == Side.Blue);
        var fly = w.Sqns.Where(x => x.Side == Side.Blue && x.Player).Select(x => x.Type).Distinct().ToList();
        foreach (var f in w.Flights.Where(f => f.Side == Side.Blue && f.Status == "planned" && f.Sqn != q.Id && q.Roles.Contains(f.Task == "DEAD" ? "Strike" : f.Task)).ToList())
        {
            var (old, tot, load) = (f.Type, f.Tot, f.Load);
            try { Packages.Swap(w, f, q.Id); } catch (ArgumentException) { continue; }
            var b = w.Objs.First(o => o.Id == q.Base);
            f.Player = true;
            var dir = Path.Combine(Path.GetTempPath(), "DcsFront-Swap");
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(dir);
            Mission.Fly(w, dir);
            using var z = ZipFile.OpenRead(Directory.GetFiles(dir, "*.miz")[0]);
            using var rd = new StreamReader(z.GetEntry("mission")!.Open()); var ms = rd.ReadToEnd();
            check(f.Type == "F-16C_50" && f.Tot == tot && Geo.Dist(f.Route[0].X, f.Route[0].Z, b.X, b.Z) < 1 && f.Load != "" && ms.Contains("F-16C_50") && fly.Contains("F-16C_50") && fly.Contains("A-10C_2"),
                $"switch pattern: {f.Callsign} {f.Task} {old} -> F-16C from {b.Name}, TOT {tot:HH:mm} stays, {load} -> {f.Load}; flyable: {fly.Count} patterns");
            var t = w.Flights.First(x => x.Type == "F-14B" && x.Status == "planned");
            var (tr, tl) = (t.Route, t.Load);
            Airframe.Retype(w, t, "F-14A-135-GR");
            bool bad = false; try { Airframe.Retype(w, t, "F-16C_50"); } catch (ArgumentException) { bad = true; }
            check(t.Type == "F-14A-135-GR" && t.Route == tr && t.Load != "" && bad && Airframe.Variants(th, "Su-25T").Contains("Su-25") && Airframe.Variants(th, "F-14B").Length == 5,
                $"variant: {t.Callsign} F-14B -> F-14A, route stays, {tl} -> {t.Load}; F-16C refused; variants: {string.Join(", ", new[] { "F-14B", "A-10C_2", "Su-25T", "MiG-29S", "Su-27" }.Select(x => string.Join("/", Airframe.Variants(th, x))))}");
            var (ai, g) = (w.Flights.First(x => x.Side == Side.Blue && x.Status == "planned" && !x.Player && x.Sqn != q.Id && x != t), w.Flights.Last(x => x.Side == Side.Blue && x.Status == "planned" && !x.Player && x.Sqn != q.Id && x != t));
            Packages.Swap(w, ai, q.Id);
        q.Ac = w.Flights.Where(x => x.Sqn == q.Id && x.Status == "planned").Sum(x => x.N);   // squadron fully booked
            var before = w.Flights.Where(x => x.Sqn == q.Id && x.Status == "planned" && !x.Player).ToList();
            g.Player = true;
            Packages.Swap(w, g, q.Id);
            var moved = before.FirstOrDefault(x => !w.Flights.Contains(x) || x.Sqn != q.Id);
            check(ai != g && g.Sqn == q.Id && moved != null && Stations.Free(w, q) >= 0,
                $"replan to free: {g.Callsign} {g.Task} takes the fully booked {q.Name}, {moved?.Callsign} {moved?.Task} -> {(moved == null ? "-" : w.Flights.Contains(moved) ? Sar.SqnOf(w, moved).Name : "cancelled")}");
            return;
        }
        check(false, "switch pattern: no flight found for the F-16C");
    }

    /// Multiplayer: the host releases a package, each player takes one flight and may only change their own
}
