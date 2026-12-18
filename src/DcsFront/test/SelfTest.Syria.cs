// Syria suite - Syria theatre setup - SyriaTest
// Depends on: test/SelfTest.cs helpers and the engine components under test.
// Self-test suite of the campaign engine; run with --test (see test/SelfTest.cs).

using System.Diagnostics;
using System.IO.Compression;
using System.Text.RegularExpressions;

namespace DcsFront;

static class SyriaTest
{
    internal static void Run(Action<bool, string> check)
    {
        if (!Theater.Installed("Syria")) { Console.WriteLine("       (Syria map not installed - skipped)"); return; }
        var set = Scenario.All.First(s => s.Map == "Syria");
        var w = OrbatBuild.Create(Theater.Get("Syria"), 1, set.Id);
        string Side0(int id) => w.Base(id)?.Side.Label() ?? "neutral";
        check(Side0(7) == "Red" && Side0(21) == "Red" && Side0(30) == "Blue" && Side0(16) == "neutral" && Side0(6) == "neutral" && w.Units.All(u => w.Nodes[u.Node].Owner == u.Side) && w.Axes.All(a => FrontGeo.Front(w, a) != null)
              && !Scenario.All.Any(s => s.Id == "auto-Syria"),
            $"{set.Name}: {w.Th.Bases.Count} ramps (Damascus {Side0(7)}, Hmeimim {Side0(21)}, Ramat David {Side0(30)}, Incirlik {Side0(16)}, Beirut {Side0(6)}), {w.Nodes.Count} places, {w.Objs.Count} targets, {w.Units.Count} units, {w.Sqns.Count} squadrons, axes {string.Join(", ", w.Axes.Select(a => $"{a.Name} {(FrontGeo.Front(w, a) is var (r, b) ? w.Nodes[r].Name + "/" + w.Nodes[b].Name : "-")}"))}");
        var sw = Stopwatch.StartNew();
        War.Advance(w, w.Time.AddDays(2));
        check(w.Over == "" && w.Events.Count(e => e.Kind == "front") > 10 && w.Sqns.Where(q => q.Country == w.S.BlueC).Any(q => q.Pilots[0].Name.Split(' ')[^1] is "Cohen" or "Levi" or "Mizrahi" or "Peretz" or "Biton" or "Friedman" or "Shapiro" or "Katz" or "Avraham" or "Dahan" or "Golan" or "Ben-David" or "Segal" or "Ashkenazi" or "Barak" or "Navon"),
            $"{set.Name}: two days in {sw.Elapsed.TotalSeconds:0.0} s, {w.Events.Count(e => e.Kind == "air")} air events, {w.Events.Count(e => e.Kind == "front")} front reports, e.g. {w.Events.LastOrDefault(e => e.Kind == "front")?.Text}{(w.Over == "" ? "" : " - " + w.Over)}");
        var pf = w.Flights.Where(f => f.Side == Side.Blue && f.Status == "planned" && Sar.SqnOf(w, f).Player && f.Task is not ("Antiship" or "CAS") && Loadout.Attack.Contains(f.Task) && f.Route.Any(r => r.Kind == "target")).MinBy(f => f.Takeoff)
            ?? (MissionBoard.Offers(w).FirstOrDefault(o => o.Task is not ("CAS" or "CAP" or "Antiship")) is { } of ? MissionBoard.TakeOffer(w, of.Task, of.Kind, of.Id, of.Sqn, of.Task, of.Sqn) : null);
        if (pf == null) { check(false, $"{set.Name}: no playable attack flight"); return; }
        pf.Player = true; pf.Start = "cold";
        var dir = Path.Combine(Path.GetTempPath(), "DcsFront-TestSyria");
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        Directory.CreateDirectory(dir);
        Mission.Fly(w, dir);
        using var z = ZipFile.OpenRead(Directory.GetFiles(dir, "*.miz")[0]);
        string Entry(string n) { using var rd = new StreamReader(z.GetEntry(n)!.Open()); return rd.ReadToEnd(); }
        var (ms, data) = (Entry("mission"), Entry("l10n/DEFAULT/DcsFrontData.lua"));
        var types = new[] { "Merkava_Mk4", "leopard-2A4", "Challenger2", "T155_Firtina", "BMP-1", "T-55" }.Where(data.Contains).ToList();
        check(ms.Contains("\"Syria\"") && ms.Contains("[1] = 47") && ms.Contains("[3] = 2") && types.Count > 0,   // Syria (47) leads the red coalition, the USA (2) is its third blue member
            $"{set.Name}: mission built ({pf.Callsign} {pf.Type} {pf.Task} from {w.Objs.First(o => o.Id == Sar.SqnOf(w, pf).Base).Name}, ground units {string.Join(", ", types)})");
        Theater.Get("Caucasus");
    }

    /// Persian Gulf: build every start layout, run two days, build one mission. Then Caucasus again (the projection is global).
    /// War start: short- and medium-range SAMs (decoys too) do not stand on the border - their ring reaches at most 10 km past the front.
    /// Roll-back: the first DEAD packages go at SAMs near the front, not deep ones under the umbrella; fighters on the route = fighter sweep.
}
