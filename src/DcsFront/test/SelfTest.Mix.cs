// Mix suite - Target mix as in BMS: factories, bridges, depots, ports, command posts and ramps over three days - MixTest
// Depends on: test/SelfTest.cs helpers and the engine components under test.
// Self-test suite of the campaign engine; run with --test (see test/SelfTest.cs).

using System.Text.RegularExpressions;

namespace DcsFront;

static class MixTest
{
    internal static void Run(Theater th, Action<bool, string> check)
    {
        var w = OrbatBuild.Create(th, 7, at: SelfTest.Dawn);
        var seen = new Dictionary<int, string>();
        for (int h = 0; h < 72; h++)
        {
            War.Advance(w, w.Time.AddHours(1));
            foreach (var p in w.Pkgs.Where(p => !seen.ContainsKey(p.Id) && Loadout.Attack.Contains(p.Task)))
                seen[p.Id] = p.TargetKind == "obj" && w.Objs.FirstOrDefault(o => o.Id == p.Target) is { } o ? o.Kind.ToString() : p.Task;
        }
        var mix = seen.Values.GroupBy(v => v).ToDictionary(g => g.Key, g => g.Count());
        // away from the land battle: industry, ports, shipping, supply, command, radar, airfields
        int strat = new[] { "Factory", "Bridge", "Depot", "Port", "Cp", "Ewr", "Airbase", "Antiship" }.Sum(k => mix.GetValueOrDefault(k));
        check(new[] { "Factory", "Bridge", "Depot", "Cp" }.All(mix.ContainsKey) && strat >= seen.Count * 0.3,
            $"target mix 3 days: {seen.Count} attacks, {strat} strategic - {string.Join(", ", mix.OrderByDescending(k => k.Value).Select(k => $"{k.Key} {k.Value}"))}");
        // force curve, new squadrons, pilots gain experience, aces
        int Ev(string s) => w.Events.Count(e => e.Text.Contains(s));
        var q = w.Sqns.First(x => x.Side == Side.Red && x.Roles.Contains("CAP"));
        for (int i = 0; i < 5; i++) FlightOps.Credit(w, q, 0);
        var air = Decl.Of(w.Scen)!.AirReinf.Where(a => a.H >= 0 && a.H <= 72).ToList();      // the squadrons the campaign file says arrive in these three days
        check(w.History.Count == 3 && w.History[^1].RedS < w.History[0].RedS && air.Count > 0
              && air.All(a => w.Sqns.Any(x => x.Name == (a.Name.Length > 0 ? a.Name : a.Type) && x.Type == a.Type))
              && Ev("gains experience") > 0 && Ev("is now an ace") > 0,
            $"curve {string.Join(" -> ", w.History.Select(h => $"{h.BlueG:0}:{h.RedG:0} ground / {h.BlueA}:{h.RedA} air / {h.BlueS}:{h.RedS} SAM"))}; new squadrons {Ev("joins the air war")} ({string.Join(", ", air.Select(a => a.Name))}), " +
            $"promotions {Ev("gains experience")}, aces {Ev("is now an ace")} ({w.Events.Last(e => e.Text.Contains("is now an ace")).Text})");
        // difficulty: enemy (Red) half the air force and air defence, ground 150 % (own side weaker), recruits, half the supply
        var n = OrbatBuild.Create(th, 7); var d = OrbatBuild.Create(th, 7);
        OrbatBuild.Difficulty(d, 50, 150, 50, -1, 50);
        int Ac(World x, Side s) => x.Sqns.Where(s2 => s2.Side == s && s2.Roles.Contains("CAP")).Sum(s2 => s2.Ac);
        double G(World x, Side s) => x.Units.Where(u => u.Side == s).Sum(u => u.Str);
        double Sk(World x) => x.Sqns.Where(s2 => s2.Side == Side.Red).SelectMany(s2 => s2.Pilots).Average(p => p.Skill);
        int Sams(World x) => x.Objs.Count(o => o.Side == Side.Red && o.Kind == OK.Sam && !o.Decoy);
        check(Ac(d, Side.Red) < Ac(n, Side.Red) * 0.6 && G(d, Side.Blue) < G(n, Side.Blue) * 0.75 && Sams(d) < Sams(n) * 0.6 && Sk(d) < Sk(n) && Ac(d, Side.Blue) == Ac(n, Side.Blue) && d.History.Count == 1,
            $"difficulty: red fighters {Ac(n, Side.Red)} -> {Ac(d, Side.Red)}, blue ground strength {G(n, Side.Blue):0.0} -> {G(d, Side.Blue):0.0}, red SAMs {Sams(n)} -> {Sams(d)}, skill {Sk(n):0.00} -> {Sk(d):0.00}");
    }

}
