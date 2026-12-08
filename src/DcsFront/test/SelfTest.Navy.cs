// Navy suite - navy: carriers, patrols, sinking - NavyTest
// Depends on: test/SelfTest.cs helpers and the engine components under test.
// Self-test suite of the campaign engine; run with --test (see test/SelfTest.cs).

using System.Text.RegularExpressions;

namespace DcsFront;

static class NavyTest
{
    internal static void Run(Theater th, Action<bool, string> check)
    {
        var w = OrbatBuild.Create(th, 7);
        var fl = w.Convoys.Where(c => c.Navy).ToList();
        var red = fl.FirstOrDefault(c => c.Side == Side.Red);
        check(fl.Count == 2 && red != null && fl.All(c => th.Water(c.X, c.Z)), $"sea: {string.Join(", ", fl.Select(c => $"{c.Name} ({string.Join("/", c.Types)}, air defence {FrontGeo.NavyRange(c) / 1000:0} km, {c.Missiles} AShM)"))}");
        if (red == null) return;
        var fr = new Convoy { Id = w.NewId(), Side = Side.Blue, From = -1, To = w.Objs.First(o => o.Kind == OK.Port && o.Side == Side.Blue).Id, Tons = 300, Fuel = 300, Trucks = 8, Trucks0 = 8, Ship = true };
        w.Convoys.Add(fr);
        int h = 0;
        for (; h < 12 && w.Convoys.Contains(fr); h++)
        {
            fr.X = red.X + 20000; fr.Z = red.Z;
            w.Intel(Side.Red)[$"C{fr.Id}"] = new Sight { X = fr.X, Z = fr.Z, T = w.Time, Src = "test", Str = 8 };
            NavyOps.Patrol(w, red, 1);
        }
        check(!w.Convoys.Contains(fr) && w.Events.Any(e => e.Kind == "sea" && e.Text.Contains("sunk by " + red.Name)), $"blockade: freighter sunk after {h} h, {red.Name} still {red.Missiles} AShM");
        var hq = w.Sqns.First(q => q.Side == Side.Blue && q.Type == "FA-18C_hornet");
        var pk = Packages.Package(w, Side.Blue, "Antiship", "convoy", red.Id, new P(red.X, red.Z), "test", hq.Id);
        var core = pk == null ? null : w.Flights.FirstOrDefault(f => f.Pkg == pk.Id && f.Task == "Antiship");
        var tp = core?.Route.FirstOrDefault(r => r.Kind == "target");
        double sd = tp == null ? 0 : Geo.Dist(tp.X, tp.Z, red.X, red.Z);
        check(core != null && tp != null && Loadout.Need(core.Load).ContainsKey("AShM") && sd > FrontGeo.NavyRange(red), $"anti-ship package: {core?.N}x {core?.Type} \"{core?.Load}\", launch {sd / 1000:0} km before {red.Name}");
        if (core == null || tp == null) return;
        int n0 = red.Trucks, sunk = 0;
        for (int i = 0; i < 20; i++)
        {
            red.Trucks = n0; if (!w.Convoys.Contains(red)) w.Convoys.Add(red);
            core.Alive = core.N; core.X = tp.X; core.Z = tp.Z; core.Status = "on task";
            AirCombat.Strike(w, core); sunk += n0 - red.Trucks;
        }
        check(sunk > 0 && sunk < 20 * n0, $"anti-ship strike: 20 attacks -> {sunk} ships sunk");
        red.Trucks = n0; if (!w.Convoys.Contains(red)) w.Convoys.Add(red);
        foreach (var f in w.Flights) f.Done = true;
        foreach (var o in w.Objs.Where(o => o.Kind == OK.Sam)) o.Missiles = 0;
        var bl = w.Flights.First(f => f.Side == Side.Blue && f.Sqn >= 0 && f != core);
        int lost = 0;
        for (int i = 0; i < 200; i++)
        {
            var p = Geo.Move(new P(red.X, red.Z), 90, FrontGeo.NavyRange(red) * 0.5);
            bl.Done = false; bl.Status = "airborne"; bl.Task = "Escort"; bl.Alive = bl.N = 2; bl.InDcs = false; bl.Busy = DateTime.MinValue; bl.X = p.X; bl.Z = p.Z; bl.Alt = 6000;
            AirCombat.Engage(w); lost += 2 - bl.Alive;
        }
        check(lost > 0, $"ship air defence {red.Name}: {lost} kills in 200 minutes");
        var w2 = OrbatBuild.Create(th, 7);
        War.Advance(w2, w2.Time.AddDays(2));
        var see = w2.Events.Where(e => e.Kind == "sea").ToList();
        int ash = w2.Events.Count(e => e.Kind == "air" && e.Text.Contains(" attacks ") && e.Text.Contains(" anti-ship missiles"));
        check(ash > 0 && see.Count > 0, $"2 days of war: {ash} anti-ship attacks, {see.Count} sea events, e.g. \"{see.LastOrDefault()?.Text}\"; fleets: {string.Join(", ", w2.Convoys.Where(c => c.Navy).Select(c => $"{c.Name} {c.Trucks} ships/{c.Missiles} AShM"))}");
    }

    /// Air forces from the start dialog: swap patterns, add and remove a squadron - roles, ramp, planning.
}
