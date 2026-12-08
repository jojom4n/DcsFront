// Lift suite - airlift of units - LiftTest
// Depends on: test/SelfTest.cs helpers and the engine components under test.
// Self-test suite of the campaign engine; run with --test (see test/SelfTest.cs).

using System.IO.Compression;
using System.Text.RegularExpressions;

namespace DcsFront;

static class LiftTest
{
    internal static void Run(Theater th, Action<bool, string> check)
    {
        var w = OrbatBuild.Create(th, 3);
        var dst = w.Objs.First(o => o.Kind == OK.Airbase && o.BaseId == 23);   // Senaki: front ramp with squadrons
        dst.Stock = dst.Fuel = 40;
        Sim.Advance(w, w.Time.AddHours(1));
        var lf = w.Flights.FirstOrDefault(f => f.Task == "Transport" && f.Target == dst.Id);
        var land = lf?.Route[^1];
        Sim.Advance(w, w.Time.AddHours(4));
        var ev = w.Events.FirstOrDefault(e => e.Text.StartsWith("Airlift") && e.Text.Contains(dst.Name));
        check(lf != null && land != null && Geo.Dist(land.X, land.Z, dst.X, dst.Z) < 1 && lf.Route.Any(x => x.Kind == "target") && ev != null,
            $"airlift: {lf?.Callsign} ({lf?.Type}) from {lf?.Route[0].Name} to {dst.Name}, lands there - {ev?.Text ?? lf?.Result}");
        var c = OrbatBuild.Create(th, 3);
        var cd = c.Objs.First(o => o.Kind == OK.Airbase && o.BaseId == 23); cd.Stock = cd.Fuel = 40;
        Sim.Advance(c, c.Time.AddMinutes(30));
        if (c.Flights.FirstOrDefault(f => f.Task == "Transport" && f.Type == "C-130J-30" && !f.Done) is not { } pf) { check(false, "airlift: no C-130J flight planned"); return; }
        pf.Player = true;
        var dir = Path.Combine(Path.GetTempPath(), "DcsFront-Lift");
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        Directory.CreateDirectory(dir);
        Mission.Fly(c, dir);
        using var z = ZipFile.OpenRead(Directory.GetFiles(dir, "*.miz")[0]);
        using var rd = new StreamReader(z.GetEntry("mission")!.Open()); var ms = rd.ReadToEnd();
        var dest = c.Objs.First(o => o.Id == pf.Target);
        check(ms.Contains("C-130J-30") && Regex.IsMatch(ms, $"\"airdromeId\"\\]\\s*=\\s*{dest.BaseId}\\b"), $"mission with a playable C-130J {pf.Callsign}: landing at {dest.Name} (ramp {dest.BaseId})");
    }

    /// Switch pattern: a planned flight goes to the F-16C - same task and TOT, route from its ramp, mission with the F-16C as player.
    /// BDA: attacks report unconfirmed (pilots overestimate), the AI then plans photo recon, which confirms the true state.
}
