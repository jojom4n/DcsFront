// Carrier suite - carrier deck starts and recovery - CarrierTest
// Depends on: test/SelfTest.cs helpers and the engine components under test.
// Self-test suite of the campaign engine; run with --test (see test/SelfTest.cs).

using System.IO.Compression;
using System.Text.RegularExpressions;

namespace DcsFront;

static class CarrierTest
{
    internal static void Run(Action<bool, string> check)
    {
        foreach (var set in Scenario.All.Where(s => s.Cv.Lat != 0 && Theater.Installed(s.Map)).GroupBy(s => s.Map).Select(g => g.First()))
            foreach (var type in new[] { "CVN_75", "Stennis" })
            {
                var th = Theater.Get(set.Map);
                var w = OrbatBuild.Create(th, 3, set.Id, type);
                var cv = w.Objs.First(o => o.Kind == OK.Airbase && o.BaseId < 0);
                double sam = w.Objs.Where(o => o.Side == Side.Red && o.Kind == OK.Sam).Min(o => Geo.Dist(o.X, o.Z, cv.X, cv.Z) - o.Range) / 1000;
                var navy = w.Sqns.Where(q => q.Base == cv.Id).Select(q => q.Type).ToList();
                Sim.Advance(w, w.Time.AddHours(3));
                var of = MissionBoard.Offers(w).FirstOrDefault(o => o.Kind != "station" && w.Sqns.First(q => q.Id == o.Sqn).Base == cv.Id);   // like the player: task from the list
                var pf = of == null ? null : MissionBoard.TakeOffer(w, of.Task, of.Kind, of.Id, of.Sqn);
                string ms = "";
                if (pf != null)
                {
                    pf.Player = true; pf.Start = "cold";
                    var dir = Path.Combine(Path.GetTempPath(), "DcsFront-TestCv");
                    if (Directory.Exists(dir)) Directory.Delete(dir, true);
                    Directory.CreateDirectory(dir);
                    Mission.Fly(w, dir);
                    using var z = ZipFile.OpenRead(Directory.GetFiles(dir, "*.miz")[0]);
                    using var r = new StreamReader(z.GetEntry("mission")!.Open()); ms = r.ReadToEnd();
                    w.Mission = "";
                }
                check(th.Water(cv.X, cv.Z) && sam > 20 && navy.Contains("FA-18C_hornet") && navy.Contains("F-14B") && pf != null
                      && ms.Contains($"\"{type}\"") && ms.Contains("\"linkUnit\"") && ms.Contains("\"parking_id\"") && ms.Contains("\"TakeOffParking\"") && ms.Contains("ActivateICLS") && ms.Contains("ActivateLink4") == (type != "Stennis"),
                    $"carrier {set.Map} {type}: at sea, {sam:0} km outside the red SAM rings, aboard {string.Join(", ", navy.Distinct())}, player flight {pf?.Callsign} {pf?.Type} from the deck");
            }
    }

    /// Mission script and hook: check the Lua syntax with the Lua of the DCS installation (binluae.exe); skipped without DCS.
}
