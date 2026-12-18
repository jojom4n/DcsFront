// Supply suite - supply network, depots, blockade - SupplyTest
// Depends on: test/SelfTest.cs helpers and the engine components under test.
// Self-test suite of the campaign engine; run with --test (see test/SelfTest.cs).

using System.Text.RegularExpressions;

namespace DcsFront;

static class SupplyTest
{
    internal static void Run(Theater th, Action<bool, string> check)
    {
        string at = "";                                       // the Red front place of the western axis, as this war generated it
        // Western blockade: the spearhead of the western axis has shot itself out (20 %). Without a blockade the supply line
        // refills within 24 h; with the bridges near it destroyed and the depots feeding it nearly empty only the slow detour
        // gets through. Front frozen. Places, bridges and depots are taken from the war as the campaign file generates it.
        double Run(bool cut)
        {
            var w = OrbatBuild.Create(th, 8);
            foreach (var a in w.Axes) a.Pause = w.Time.AddDays(9);
            w.CmdRed.NextOp = w.CmdBlue.NextOp = w.Time.AddDays(9);
            var gali = FrontGeo.Front(w, w.Axes[0])!.Value.R; at = w.Nodes[gali].Name;        // the Red front place of the western axis
            double Far(double x, double z) => Geo.Dist(x, z, w.Nodes[gali].X, w.Nodes[gali].Z);   // bridges hang off an edge, so measure from the object itself
            var br = w.Objs.Where(o => o.Kind == OK.Bridge && Far(o.X, o.Z) < 130000).ToList();
            if (cut) foreach (var o in w.Objs.Where(o => o.Side == Side.Red && o.Kind == OK.Depot && Far(o.X, o.Z) < 130000)) { o.Stock = 10; o.Fuel = 10; }
            var f = w.Units.Where(u => u.Side == Side.Red && u.Node == gali).ToList();
            foreach (var u in f) u.Supply = 0.2;
            for (int h = 0; h < 24; h++) { if (cut) foreach (var b in br) b.Health = 0; War.Advance(w, w.Time.AddHours(1)); }
            return f.Average(u => u.Supply);
        }
        double cm = Run(true), nm = Run(false);
        check(cm < nm - 0.3 && nm > 0.8, $"Western blockade: Red at {at} after 24 h ammunition {cm:P0} (bridges destroyed, only the detour), without blockade {nm:P0}");

        var k = OrbatBuild.Create(th, 9);
        var u0 = k.Units.First(u => u.Side == Side.Red && u.Role == "reserve");
        var dest = k.Nodes.Where(n => n.Owner == Side.Red && Geo.Dist(n.X, n.Z, u0.X, u0.Z) > 30000).MinBy(n => Geo.Dist(n.X, n.Z, u0.X, u0.Z))!;
        u0.Fuel = 0; var (x0, z0) = (u0.X, u0.Z);
        GroundWar.Order(k, u0, dest.Id, "redeploy", "Test");
        for (int h = 0; h < 24; h++) { foreach (var o in k.Objs.Where(o => o.Side == Side.Red && o.Kind == OK.Depot)) o.Health = 0.1; War.Advance(k, k.Time.AddHours(1)); }
        var red = k.Units.Where(u => u.Side == Side.Red).ToList();
        check(red.All(u => u.Line == 0) && red.Average(u => u.Supply) < 0.95 && Geo.Dist(u0.X, u0.Z, x0, z0) < 3000 && u0.Fuel == 0 && u0.Why.Contains("fuel 0 %"),
            $"Without a depot: Red cut off (ammunition avg {red.Average(u => u.Supply):P0}), a unit without fuel stays put: {u0.Why}");

        var g = OrbatBuild.Create(th, 10);
        Scenario.Town(g, "Golovinka").Owner = Side.Blue;
        War.Advance(g, g.Time.Date.AddHours(17).AddMinutes(10));             // trains depart at 17:00
        bool mv = g.Convoys.Any(c => c.Origin == Scenario.Town(g, "Mineral'nye Vody").Id), ru = g.Convoys.Any(c => c.Rail && c.Origin == Scenario.Town(g, "Rustavi").Id && c.From < 0),
             gv = g.Events.Any(e => e.Text.Contains("Supply feed via Golovinka cut"));
        check(mv && ru && gv, $"feed from the map edge (train, truck when the rail is destroyed), cut when the town falls (Mineralnye Vody {mv} {string.Join("", g.Convoys.Where(c => c.Origin == Scenario.Town(g, "Mineral'nye Vody").Id).Select(c => c.Rail ? "train" : "truck"))}, Rustavi {ru}, Golovinka {gv})");

        g.Wx.SnowUntil = g.Time.AddHours(5); g.Wx.Snow = true;
        bool closed = FrontGeo.Path(g, Scenario.Town(g, "Kazbegi").Id, Scenario.Town(g, "Pasanauri").Id, Side.Blue, true) is not { } sp || !sp.Contains(Scenario.Town(g, "Pasanauri").Id) || sp.Count > 1;
        g.Wx.Snow = false;
        check(closed && FrontGeo.Path(g, Scenario.Town(g, "Kazbegi").Id, Scenario.Town(g, "Pasanauri").Id, Side.Blue, true) is [_], "snow closes the cross pass, open again afterwards");

        var ow = OrbatBuild.Create(th, 11); War.Advance(ow, ow.Time.AddHours(3));
        var offers = MissionBoard.Offers(ow);
        var of = offers.FirstOrDefault(o => o.Kind != "station");
        var tf = of == null ? null : MissionBoard.TakeOffer(ow, of.Task, of.Kind, of.Id, of.Sqn, of.Task, of.Sqn);
        var cs = MissionBoard.Offers(ow).FirstOrDefault(o => o.Kind == "station");
        var cf = cs == null ? null : MissionBoard.TakeOffer(ow, "CAP", "station", cs.Id, cs.Sqn, "CAP", cs.Sqn);
        check(offers.Select(o => o.Type).Distinct().Count() >= 3 && tf?.Sqn == of!.Sqn && tf.Task == of.Task && tf.Status == "planned" && cf?.Task == "CAP" && cf.Takeoff > ow.Time
              && MissionBoard.Offers(ow).Where(o => o.Kind == of.Kind && o.Id == of.Id).All(o => o.Why.Contains("second strike")),
            $"task list: {offers.Count} tasks ({string.Join(", ", offers.Select(o => o.Type).Distinct())}), {of?.Task} {of?.Name} created as {tf?.Callsign}, CAP {cf?.Callsign}");
    }

    /// Mission generator + return channel without DCS: build the .miz and check it, then feed in the DCS reports.
}
