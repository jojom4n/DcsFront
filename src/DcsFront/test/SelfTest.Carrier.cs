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
            foreach (var type in new[] { "CVN_75", "Stennis", "Tarawa" })
            {
                var th = Theater.Get(set.Map);
                var d = Decl.Of(set.Id);
                int want = (d?.Sqns ?? []).Where(q => set.CarrierSqns.Length == 0 || set.CarrierSqns.Contains(q.Name, StringComparer.OrdinalIgnoreCase)).Count(q => Scenario.Deck(type, q.Type));
                if (want == 0) continue;                                        // no airframe in this campaign that the deck could launch
                var w = OrbatBuild.Create(th, 3, set.Id, type);
                var cv = w.Objs.First(o => o.Kind == OK.Airbase && o.BaseId < 0);
                double sam = w.Objs.Where(o => o.Side == Side.Red && o.Kind == OK.Sam).Min(o => Geo.Dist(o.X, o.Z, cv.X, cv.Z) - o.Range) / 1000;
                var navy = w.Sqns.Where(q => q.Base == cv.Id).Select(q => q.Type).ToList();
                War.Advance(w, w.Time.AddHours(3));
                Flight? pf = null;
                foreach (var of in MissionBoard.Offers(w).Where(o => o.Kind != "station" && w.Sqns.First(q => q.Id == o.Sqn).Base == cv.Id))   // like the player: task from the list
                    try { pf = MissionBoard.TakeOffer(w, of.Task, of.Kind, of.Id, of.Sqn, of.Task, of.Sqn); break; }
                    catch (ArgumentException) { }                                                   // the AI planned it in the meantime, the list is a moment old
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
                check(th.Water(cv.X, cv.Z) && sam > 20 && navy.Count > 0 && navy.Count <= 2 && navy.All(t => Scenario.Deck(type, t)) && navy.Count == Math.Min(2, want) && pf != null
                      && ms.Contains($"\"{type}\"") && ms.Contains("\"linkUnit\"") && ms.Contains("\"parking_id\"") && ms.Contains("\"TakeOffParking\"")
                      && ms.Contains("ActivateICLS") == Scenario.Catapult(type) && ms.Contains("ActivateLink4") == (type == "CVN_75"),
                    $"carrier {set.Map} {type}: at sea, {sam:0} km outside the red SAM rings, aboard {string.Join(", ", navy.Distinct())} ({want} on the list), player flight {pf?.Callsign} {pf?.Type} from the deck");
            }
    }

    /// Mission script and hook: check the Lua syntax with the Lua of the DCS installation (binluae.exe); skipped without DCS.
}
