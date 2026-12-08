// Helo suite - helicopter CAS, assault, altitude and route - HeloTest
// Depends on: test/SelfTest.cs helpers and the engine components under test.
// Self-test suite of the campaign engine; run with --test (see test/SelfTest.cs).

using System.IO.Compression;
using System.Text.RegularExpressions;

namespace DcsFront;

static class HeloTest
{
    internal static void Run(Theater th, Action<bool, string> check)
    {
        var w = OrbatBuild.Create(th, 1);
        var hs = w.Sqns.Where(q => Airframe.Helo(q.Type)).ToList();
        var old = World.FromJson(w.ToJson(), th); old.Sqns.RemoveAll(q => Airframe.Helo(q.Type)); old.Version = 4; OrbatBuild.Upgrade(old);
        check(hs.Count >= 5 && old.Sqns.Count(q => Airframe.Helo(q.Type)) == hs.Count && th.Payloads["AH-64D_BLK_II"].Count > 0,
            $"helicopter squadrons: {string.Join(", ", hs.Select(q => q.Type).Distinct())}; old save retrofitted");
        List<Flight> hc = []; int over = 0; var seen = new HashSet<int>();
        foreach (var seed in new[] { 1, 2, 3 })
        {
            var x = seed == 1 ? w : OrbatBuild.Create(th, seed);
            for (int h = 0; h < 16; h++) { War.Advance(x, x.Time.AddMinutes(30)); over += SelfTest.Over(x, seen, f => Airframe.Helo(f.Type) && f.Task == "CAS"); }
            hc = x.Flights.Where(f => Airframe.Helo(f.Type) && f.Task == "CAS" && f.Route.Any(r => r.Kind == "orbit")).ToList();
            w = x;
            if (hc.Count > 0) break;
        }
        int high = hc.Count(f => f.Route.Max(r => r.Alt) > 4000);                                   // not over the main ridge
        int sead = w.Flights.Count(x => x.Task == "SEAD" && hc.Any(f => f.Pkg == x.Pkg));
        check(hc.Count > 0 && over + high + sead == 0, $"helicopter CAS: {hc.Count} flights ({string.Join(", ", hc.Select(f => f.Type).Distinct())}) low ({high} above 4000 m) on one's own side ({over} beyond it), without SEAD ({sead})");
        if (hc.Where(f => !f.Done).OrderBy(f => Sar.SqnOf(w, f).Player ? 0 : 1).FirstOrDefault() is { } pf)
        {
            pf.Player = true;
            var dir = Path.Combine(Path.GetTempPath(), "DcsFront-Heli");
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(dir);
            Mission.Fly(w, dir);
            using var z = ZipFile.OpenRead(Directory.GetFiles(dir, "*.miz")[0]);
            using var rd = new StreamReader(z.GetEntry("mission")!.Open()); var ms = rd.ReadToEnd();
            check(ms.Contains("[\"helicopter\"]") && ms.Contains(pf.Type), $"mission with a playable helicopter {pf.Callsign} ({pf.Type}) as group \"helicopter\"");
        }
        var c = OrbatBuild.Create(th, 2);
        var en = c.Nodes[FrontGeo.Front(c, c.Axes[0])!.Value.R];
        var dq = c.Sqns.First(q => q.Side == Side.Blue && q.Type == "F-16C_50");
        var dn = new Downed { Id = c.NewId(), Side = Side.Blue, Sqn = dq.Id, Pilot = 0, X = en.X, Z = en.Z, T = c.Time };
        dq.Pilots[0].Status = "missing"; c.Downed.Add(dn);
        War.Advance(c, c.Time.AddHours(1));
        var cf = c.Flights.FirstOrDefault(f => f.Task == "CSAR" && f.Target == dn.Id);
        War.Advance(c, c.Time.AddHours(3));
        var pn = dq.Pilots[0];
        check(cf != null && Airframe.Helo(cf.Type) && (pn.Status == "active" && cf.Result.Contains("rescued") || cf.Alive < cf.N),
            $"CSAR task: {cf?.Callsign} ({cf?.Type}) to {pn.Name} at {en.Name} - {pn.Status}, {cf?.Result}");
    }

    /// Carrier: on the open sea, out of range of red SAMs, navy aboard; mission: launch from the deck (linkUnit), TACAN/ICLS, supercarrier with link 4.
}
