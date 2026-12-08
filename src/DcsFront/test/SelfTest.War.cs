// War suite - one war day - WarTest
// Depends on: test/SelfTest.cs helpers and the engine components under test.
// Self-test suite of the campaign engine; run with --test (see test/SelfTest.cs).

using System.Text.RegularExpressions;

namespace DcsFront;

static class WarTest
{
    internal static void Run(Theater th, Action<bool, string> check)
    {
        var w = OrbatBuild.Create(th, 1, "caucasus-counter");
        string Own(string t) => Scenario.Town(w, t).Owner.Label();
        check(Own("Zugdidi") == "Red" && Own("Gori") == "Red" && w.Units.All(u => w.Nodes[u.Node].Owner == u.Side) && w.Axes.All(a => FrontGeo.Front(w, a) != null) && w.Objs.Count(o => o.Kind == OK.Tel) >= 4,
            $"start layout {w.S.Name}: Zugdidi {Own("Zugdidi")}, Gori {Own("Gori")}, {w.Objs.Count(o => o.Kind == OK.Tel)} launchers");
        var fac = w.Objs.First(o => o.Kind == OK.Factory);
        bool before = CampaignOps.Roe(w, fac);
        CampaignOps.Escalate(w, 1, "Test");
        check(!before && CampaignOps.Roe(w, fac) && w.Events.Any(e => e.Text.StartsWith("Escalation")), "war phases: factories a target only from phase 2");
        var ax = w.Axes[0];
        (ax.Op, ax.OpSide, w.Time) = ("attack", Side.Blue, w.Time.Date.AddHours(10));
        for (int i = 0; i < 300 && !w.Flights.Any(f => f.TargetKind == "drop"); i++) MissionPlan.Assault(w, Side.Blue);
        var lf = w.Flights.FirstOrDefault(f => f.TargetKind == "drop" && f.Task == "Transport");
        if (lf != null) CampaignOps.Drop(w, lf);
        check(lf != null && w.Nodes[lf.Target].Owner == Side.Blue && w.Units.Any(u => u.Name.StartsWith("Air assault")),
            $"air assault: {lf?.Callsign} ({lf?.Type}) at {(lf != null ? w.Nodes[lf.Target].Name : "-")}, {w.Flights.Count(f => f.TargetKind == "drop")} flights in the package");
        CampaignOps.Escalate(w, 2, "Test");
        War.Advance(w, w.Time.AddHours(24));
        var launch = w.Events.FirstOrDefault(e => e.Text.Contains("launcher") && e.Text.StartsWith("Missile"));
        check(w.JoinBlue >= 0 && w.Events.Any(e => e.Text.Contains("Turkish 1st Armored")) && launch != null,
            $"ally from hour {w.JoinBlue}, Turkey moves in; launchers: {launch?.Text ?? "no launch"}");
        check(w.Pkgs.Any(p => p.Side == Side.Blue && p.TargetKind == "obj" && w.Objs.Any(o => o.Id == p.Target && o.Kind == OK.Tel)),
            $"Scud hunt: {w.Pkgs.Count(p => p.Side == Side.Blue && p.TargetKind == "obj" && w.Objs.Any(o => o.Id == p.Target && o.Kind == OK.Tel))} packages against launchers");
    }

    /// Air transport: short on a front ramp -> the transporter flies over from its home ramp, lands there, the cargo arrives; a playable C-130J lands at the target ramp in the mission.
}
