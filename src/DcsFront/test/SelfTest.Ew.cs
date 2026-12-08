// Ew suite - electronic warfare: jamming, IADS, HARM - EwTest
// Depends on: test/SelfTest.cs helpers and the engine components under test.
// Self-test suite of the campaign engine; run with --test (see test/SelfTest.cs).

using System.Text.RegularExpressions;

namespace DcsFront;

static class EwTest
{
    internal static void Run(Theater th, Action<bool, string> check)
    {
        var w = OrbatBuild.Create(th, 7); War.Advance(w, w.Time.AddMinutes(30));
        var o = w.Objs.Where(o => o.Kind == OK.Sam && o.Side == Side.Red && o.Range > 30000).MaxBy(o => o.Range);
        var bl = w.Flights.Where(f => f.Side == Side.Blue && f.Sqn >= 0).Take(2).ToList();
        if (o == null || bl.Count < 2) { check(false, "EW: no SAMs or flights"); return; }
        foreach (var f in w.Flights) f.Done = true;
        int Shots(bool jam)
        {
            int n = 0;
            for (int i = 0; i < 80; i++)
            {
                o.Health = 1; o.Missiles = 8; o.QuietUntil = DateTime.MinValue; o.InDcs = false; o.Decoy = false;
                foreach (var (f, task, d) in new[] { (bl[0], "Escort", o.Range * 0.45), (bl[1], jam ? "Jammer" : "Recon", o.Range * 1.3) })
                {
                    var p = Geo.Move(new P(o.X, o.Z), 90, d);
                    f.Done = false; f.Status = "airborne"; f.Task = task; f.Alive = f.N = 2; f.Missiles = 0; f.Arm = 0; f.InDcs = false; f.Busy = DateTime.MinValue; f.X = p.X; f.Z = p.Z; f.Alt = 7000;
                }
                AirCombat.Engage(w); n += 8 - o.Missiles;
            }
            return n;
        }
        int free = Shots(false), jammed = Shots(true);
        var w2 = OrbatBuild.Create(th, 7);
        War.Advance(w2, w2.Time.AddHours(8));
        var js = w2.Flights.Where(f => f.Task == "Jammer").ToList();
        check(free > 0 && jammed == 0 && js.Count > 0 && js.All(f => f.Load != "" && f.Route.Any(r => r.Kind == "orbit")),
            $"EW: {o.Sys} at {o.Range * 0.45 / 1000:0} km - without jammer {free} shots, with jammer {jammed}; 8 h of war: {js.Count} jammer flights, e.g. {js.FirstOrDefault()?.Type} \"{js.FirstOrDefault()?.Load}\"");
    }

    /// Naval war: one formation per side at sea; blockade sinks freighters; the anti-ship package fires outside the ship's air defence and sinks ships; ship air defence shoots
}
