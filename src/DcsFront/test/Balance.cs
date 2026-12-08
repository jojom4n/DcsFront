// Balance - developer tool: several seeds over n days, per-day and per-side averages
// Depends on: Scenario, Sim, Theater.

namespace DcsFront;

static class Balance
{
    /// Developer tool: run several seeds for n days, print the per-day and per-side averages.
    internal static void Run(Theater th, int days, int[] seeds, string id = "caucasus")
    {
        var rows = new Dictionary<(int D, Side S), List<double[]>>();
        var over = new List<string>();
        foreach (var seed in seeds)
        {
            var w = OrbatBuild.Create(th, seed, id);
            var prev = new Dictionary<Side, (double Sorties, double Lost)>();
            for (int d = 1; d <= days; d++)
            {
                var t0 = w.Time;
                War.Advance(w, w.Time.AddDays(1));
                var ev = w.Events.Where(e => e.T > t0).ToList();
                foreach (var s in new[] { Side.Red, Side.Blue })
                {
                    var qs = w.Sqns.Where(q => q.Side == s).ToList();
                    double sorties = qs.Sum(q => q.Pilots.Sum(p => p.Sorties)), lost = qs.Sum(q => q.Lost);
                    var (ps, pl) = prev.GetValueOrDefault(s);
                    prev[s] = (sorties, lost);
                    var l = ev.Where(e => e.Side == s && e.Kind == "loss").ToList();
                    var us = w.Units.Where(u => u.Side == s).ToList();
                    (rows.TryGetValue((d, s), out var r) ? r : rows[(d, s)] = []).Add([
                        qs.Sum(q => q.Ac + q.Repair.Count), sorties - ps, lost - pl,
                        l.Count(e => e.Text.Contains("air combat")), l.Count(e => e.Text.Contains("(SA-") || e.Text.Contains("Patriot") || e.Text.Contains("Hawk") || e.Text.Contains("NASAMS")), l.Count(e => e.Text.Contains("air defense")),
                        w.Objs.Count(o => o.Side == s && o.Kind == OK.Sam && o.Health > 0.3 && o.Missiles > 0),
                        us.Count, us.Count == 0 ? 0 : us.Average(u => u.Str), us.Count == 0 ? 0 : us.Average(u => u.Supply), us.Count == 0 ? 0 : us.Average(u => u.Fuel),
                        ev.Count(e => e.Kind == "front" && e.Text.Contains($"captured by {s.Label()}")),
                        w.Nodes.Count(n => n.Owner == s && n.Key == n.Id),
                        w.Objs.Where(o => o.Side == s && o.Kind == OK.Depot).Sum(o => o.Stock), w.Objs.Where(o => o.Side == s && o.Kind == OK.Depot).Sum(o => o.Fuel),
                        w.Objs.Where(o => o.Side == s && o.Kind == OK.Airbase && o.Node >= 0).Sum(o => o.Fuel),
                        ev.Count(e => e.Text.StartsWith($"{s.Label()} attacks on axis") || e.Text.StartsWith($"Local attack by {s.Label()}"))]);
                }
                if (w.Over != "") { over.Add($"seed {seed}, day {d}: {w.Over}"); break; }
            }
            double Econ(Side s) { var l = w.Objs.Where(o => o.Side == s && o.Kind is OK.Port or OK.Factory or OK.Depot or OK.Cp).ToList(); return l.Sum(o => o.Value * o.Health) / Math.Max(0.01, l.Sum(o => o.Value)); }
            Console.WriteLine($"seed {seed}: economy Red {Econ(Side.Red):P0} Blue {Econ(Side.Blue):P0}, missiles {w.Events.Count(e => e.Text.StartsWith("Missile impact"))} hits, {w.Events.Count(e => e.Text.StartsWith("Missile attack"))} intercepted");
            Console.WriteLine($"seed {seed} - operations and front:");
            foreach (var e in w.Events.Where(e => e.Kind == "front" && (e.Text.Contains("axis") || e.Text.Contains("captured") || e.Text.Contains("surrenders"))))
                Console.WriteLine($"  {(e.T - w.Start).TotalHours,5:0} h  {e.Text}");
            if (seed != seeds[0]) continue;
            Console.WriteLine($"seed {seed} at the end - depots and badly supplied units:");
            foreach (var o in w.Objs.Where(o => o.Kind is OK.Depot or OK.Factory or OK.Port).OrderBy(o => o.Side))
                Console.WriteLine($"  {o.Side.Label(),-5} {o.Name,-28} condition {o.Health,4:P0}  ammo {o.Stock,5:0} t  fuel {o.Fuel,5:0} t{(w.Convoys.Any(c => c.From == o.Id) ? "  (transport underway)" : "")}");
            foreach (var u in w.Units.Where(u => u.Supply < 0.6 || u.Fuel < 0.5)) Console.WriteLine($"  {u.Side.Label(),-5} {u.Name,-40} ammo {u.Supply,4:P0} fuel {u.Fuel,4:P0} {u.Why}");
            foreach (var o in w.Objs.Where(o => o.Kind == OK.Bridge).OrderByDescending(o => o.Flow).Take(5)) Console.WriteLine($"  bridge {o.Name,-28} {o.Flow,6:0} t/day  condition {o.Health:P0}");
        }
        Console.WriteLine("Day Side  A/C  sorties lost (air/SAM/AAA)  SAM  units strength ammo fuel  taken key  depot-ammo fuel ramp-fuel attacks");
        foreach (var ((d, s), l) in rows.OrderBy(k => k.Key.D).ThenBy(k => k.Key.S))
        {
            double M(int i) => l.Average(r => r[i]);
            Console.WriteLine($"{d,3} {s.Label(),-5} {M(0),4:0} {M(1),8:0} {M(2),5:0.0} ({M(3):0.0}/{M(4):0.0}/{M(5):0.0}) {M(6),9:0.0} {M(7),5:0.0} {M(8),6:P0} {M(9),4:P0} {M(10),5:P0} {M(11),8:0.0} {M(12),9:0.0} {M(13),9:0} {M(14),5:0} {M(15),11:0} {M(16),8:0.0}  (n={l.Count})");
        }
        foreach (var o in over) Console.WriteLine(o);
        Console.WriteLine("Material flow t/day (mean):");
        foreach (var (k, v) in Logistics.Flow.OrderBy(k => k.Key)) Console.WriteLine($"  {k,-32} {v / days / seeds.Length,7:0}");
    }
}
