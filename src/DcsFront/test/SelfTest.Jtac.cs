// Jtac suite - JTAC call and CAS tasking - JtacTest
// Depends on: test/SelfTest.cs helpers and the engine components under test.
// Self-test suite of the campaign engine; run with --test (see test/SelfTest.cs).

using System.IO.Compression;
using System.Text.RegularExpressions;

namespace DcsFront;

static class JtacTest
{
    internal static void Run(Theater th, Action<bool, string> check)
    {
        var w = OrbatBuild.Create(th, 1, "caucasus");
        if (MissionBoard.Offers(w).FirstOrDefault(o => o.Task == "CAS") is not { } of) { check(false, "JTAC: no CAS offer"); return; }
        var pf = MissionBoard.TakeOffer(w, of.Task, of.Kind, of.Id, of.Sqn, of.Task, of.Sqn);
        pf.Player = true; pf.Start = "cold";
        var dir = Path.Combine(Path.GetTempPath(), "DcsFront-TestJtac");
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        Mission.Fly(w, dir);
        var j = MissionComms.JtacOf(w, pf);
        using var z = ZipFile.OpenRead(Directory.GetFiles(dir, "*.miz")[0]);
        using var rd = new StreamReader(z.GetEntry("mission")!.Open());
        var ms = rd.ReadToEnd();
        check(j != null && MissionComms.Los(th, j.Pos, j.Tgt) && ms.Contains($"\"JTAC {j.Cs}\"") && ms.Contains($"\"FACA {j.Faca}\"") && ms.Contains("\"AFAC\"") && ms.Contains("\"FAC\"") && ms.Contains("\"MQ-9 Reaper\"")
              && MissionComms.Comm(w, pf, 1).Any(c => c.N == "JTAC " + j.Cs && c.F == MissionComms.JtacF),
            $"CAS {pf.Callsign}: JTAC {j?.Cs} {(j == null ? 0 : Geo.Dist(j.Pos.X, j.Pos.Z, j.Tgt.X, j.Tgt.Z) / 1000):0.0} km before {w.Nodes[pf.Target].Name} with sight, FAC(A) {j?.Faca} MQ-9, {MissionComms.JtacF} AM channel {MissionComms.Comm(w, pf, 1).FindIndex(c => c.N.StartsWith("JTAC")) + 1}");
    }

}
