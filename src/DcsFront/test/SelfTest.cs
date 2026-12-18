// Self-test framework - the suite tables, the dispatcher, the shared helpers (Report, Dawn, Over)
// Depends on: the suite components in test/ and the engine under test.

using System.Text.RegularExpressions;
using System.IO.Compression;

namespace DcsFront;

static class SelfTest
{
    /// Keyword -> suites for `--test <keyword>` (AGENTS.md keeps these keywords); order is the old if-chain.
    static readonly (string Key, Action<Theater, Action<bool, string>> Run)[] Suites =
    [
        ("supply", (th, c) => SupplyTest.Run(th, c)),
        ("plan", (th, c) => PlanTest.Run(th, c)),
        ("bda", (th, c) => BdaTest.Run(th, c)),
        ("heli", (th, c) => { HeloTest.Run(th, c); LiftTest.Run(th, c); RetypeTest.Run(th, c); OobTest.Run(th, c); JtacTest.Run(th, c); }),
        ("carrier", (th, c) => CarrierTest.Run(c)),
        ("mp", (th, c) => MpTest.Run(th, c)),
        ("ew", (th, c) => EwTest.Run(th, c)),
        ("navy", (th, c) => NavyTest.Run(th, c)),
        ("auto", (th, c) => AutoTest.Run(c)),
        ("mix", (th, c) => MixTest.Run(th, c)),
        ("syria", (th, c) => SyriaTest.Run(c)),
        ("war", (th, c) => WarTest.Run(th, c)),
        ("data", (th, c) => DataTest.Run(c)),
    ];

    /// Every suite, in the order the full run executes them; Base and SupplyTest run their own share.
    static readonly Action<Theater, Action<bool, string>>[] All =
    [
        (th, c) => SamTest.Run(c), (th, c) => PlanTest.Run(th, c), (th, c) => MixTest.Run(th, c),
        (th, c) => HeloTest.Run(th, c), (th, c) => LiftTest.Run(th, c), (th, c) => WarTest.Run(th, c),
        (th, c) => RetypeTest.Run(th, c), (th, c) => OobTest.Run(th, c), (th, c) => JtacTest.Run(th, c),
        (th, c) => MpTest.Run(th, c), (th, c) => EwTest.Run(th, c), (th, c) => NavyTest.Run(th, c),
        (th, c) => BdaTest.Run(th, c), (th, c) => CarrierTest.Run(c), (th, c) => LuaTest.Run(c),
        (th, c) => GulfTest.Run(c), (th, c) => SyriaTest.Run(c), (th, c) => AutoTest.Run(c), (th, c) => DataTest.Run(c),
    ];

    // ---------- Self-test: setup, save/load, determinism, 72 h of war, bridges, speed ----------

    internal static int Test(Theater th, bool gulfOnly = false)
    {
        int fail = 0;
        void Check(bool ok, string what) { Console.WriteLine((ok ? "OK    " : "ERROR ") + what); if (!ok) fail++; }
        if (gulfOnly) { SamTest.Run(Check); GulfTest.Run(Check); return fail; }
        foreach (var (key, run) in Suites) if (Environment.GetCommandLineArgs().Contains(key)) { run(th, Check); return fail; }
        BaseTest.Run(th, Check);
        foreach (var run in All) run(th, Check);

        Console.WriteLine(fail == 0 ? "ALL OK" : $"{fail} ERRORS");
        return fail == 0 ? 0 : 1;
    }

    /// Number of flights of one task that are still out, for the "what is flying" checks.
    internal static int Over(World w, HashSet<int> seen, Func<Flight, bool> which) =>
        w.Flights.Count(f => which(f) && f.TargetKind == "node" && f.Route.FirstOrDefault(r => r.Kind == "orbit") is { } o && seen.Add(f.Id) && Sar.OwnerAt(w, o.X, o.Z) != f.Side);


    /// Target mix as in BMS: over three days both sides also hit factories, bridges, depots, ports, command posts and ramps, not only SAMs and troops.
    /// Mechanics tests with windows from 05:00 (freighters 06, trains 05/17, daily balance 06) - the campaign itself starts at 10 by default.
    internal static readonly TimeSpan Dawn = TimeSpan.FromHours(5);

    internal static void Report(World w, int day)
    {
        Console.WriteLine($"--- day {day}: {w.Time:dd.MM. HH:mm}, weather clouds {w.Wx.Cloud:P0}{(w.Wx.Rain ? " rain" : "")}");
        foreach (var ax in w.Axes)
        {
            string Side(int n) => string.Join(" ", w.Units.Where(u => u.Node == n && u.Next < 0).Select(u => $"{u.Kind}/{u.Order}/{GroundWar.Power(u):0.00}"));
            Console.WriteLine($"       {ax.Name,-18} front: {(FrontGeo.Front(w, ax) is var (r, b) ? $"{w.Nodes[r].Name} [{Side(r)}] | {w.Nodes[b].Name} [{Side(b)}]" : "broken through")}");
        }
        foreach (var s in new[] { Side.Red, Side.Blue })
        {
            var us = w.Units.Where(u => u.Side == s).ToList();
            var qs = w.Sqns.Where(q => q.Side == s).ToList();
            var fl = w.Flights.Where(f => f.Side == s).ToList();
            Console.WriteLine($"       {s.Label(),-5} {us.Count} units avg strength {us.Average(u => u.Str):P0} avg supply {us.Average(u => u.Supply):P0} | aircraft {qs.Sum(q => q.Ac)} serviceable, {qs.Sum(q => q.Lost)} lost | flights {fl.Count(f => f.Status == "landed")} landed, {fl.Count(f => !f.Done)} open | depots {w.Objs.Where(o => o.Side == s && o.Kind == OK.Depot).Sum(o => o.Stock):0} t ({string.Join(", ", w.Objs.Where(o => o.Side == s && o.Kind == OK.Depot).Select(o => $"{o.Name.Split(' ')[^1]} {o.Stock:0}"))})");
        }
        foreach (var g in w.Flights.GroupBy(f => (f.Side, f.Task)).OrderBy(g => g.Key.Side).ThenBy(g => g.Key.Task))
            Console.Write($"{g.Key.Side.Label()[0]}:{g.Key.Task} {g.Count()}  ");
        Console.WriteLine();
        var today = w.Events.Where(e => e.T > w.Time.AddHours(-24)).ToList();
        foreach (var s in new[] { Side.Red, Side.Blue })
        {
            var l = today.Where(e => e.Side == s && e.Kind == "loss").ToList();
            Console.WriteLine($"       losses {s.Label()}: air combat {l.Count(e => e.Text.Contains("air combat"))}, SAM {l.Count(e => e.Text.Contains("(SA-") || e.Text.Contains("Patriot") || e.Text.Contains("Hawk") || e.Text.Contains("NASAMS"))}, flak {l.Count(e => e.Text.Contains("air defense"))}"
                + $" | SAM {w.Objs.Count(o => o.Side == s && o.Kind == OK.Sam && o.Health > 0.3 && o.Missiles > 0)}/{w.Objs.Count(o => o.Side == s && o.Kind == OK.Sam)} ready to fire, {w.Objs.Count(o => o.Side == s && o.Kind == OK.Sam && o.Health > 0.3 && o.Missiles == 0)} empty"
                + $" | airfields: {string.Join(", ", w.Objs.Where(o => o.Kind == OK.Airbase && o.Side == s && w.Sqns.Any(q => q.Base == o.Id)).Select(o => $"{o.Name.Split('-')[0]} {o.Health:P0}/{o.Stock:0}t"))}");
        }
        foreach (var e in w.Events.Where(e => e.T > w.Time.AddHours(-24) && e.Kind is "front" or "loss").TakeLast(6)) Console.WriteLine($"       {e.T:HH:mm} {e.Text}");
    }
}
