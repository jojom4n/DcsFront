namespace DcsFront;

public record Cand(string Task, string Kind, int Id, P Pos, double Score, string Why);

/// Targeting: what the AI and the player are offered to attack - the phase weights,
/// the side doctrine, the value of a target in the own picture and the reasoning.

static class Targeting
{
    public static List<Cand> Targets(World w, Side s)
    {
        var know = w.Intel(s);
        var c = new List<Cand>();
        bool early = (w.Time - w.Start).TotalHours < 24;
        // close air support at active fronts
        foreach (var ax in w.Axes)
        {
            if (FrontGeo.Front(w, ax) is not var (rf, bf)) continue;
            int en = s == Side.Red ? bf : rf, own = s == Side.Red ? rf : bf;
            var enemyAtt = w.Units.Any(u => u.Side != s && u.Order == "attack" && u.Node == en);
            var ownAtt = w.Units.Any(u => u.Side == s && u.Order == "attack" && u.Node == own);
            var n = w.Nodes[en];
            if (!enemyAtt && !ownAtt)
            {
                bool prep = ax.Op == "staging" && (ax.OpSide == s || ax.Warned);   // own or detected enemy staging
                if (w.Units.Any(u => u.Side != s && u.Node == en))                       // line of contact: CAS on call over the front
                    c.Add(new("CAS", "node", en, new(n.X, n.Z), !prep ? 3.5 : ax.OpSide == s ? 5 : 6,
                        !prep ? $"Line of contact at {n.Name}: CAS on call"
                        : ax.OpSide == s ? $"Own staging on axis {ax.Name}: soften up the enemy at {n.Name}"
                        : $"Enemy staging at {n.Name} – CAS on call"));
                continue;
            }
            c.Add(new("CAS", "node", en, new(n.X, n.Z), enemyAtt ? 9 : 7, enemyAtt ? $"Enemy attacking at {w.Nodes[own].Name} – close air support" : $"Own attack on {n.Name} needs air support"));
        }
        foreach (var u in w.Units.Where(u => u.Side != s && know.TryGetValue($"U{u.Id}", out var k) && k.T > w.Time.AddHours(-2)))
        {
            if (w.Axes.Any(ax => FrontGeo.Front(w, ax) is var (rf, bf) && u.Node == (s == Side.Red ? bf : rf))) continue;
            var k = know[$"U{u.Id}"];
            c.Add(new("BAI", "unit", u.Id, new(k.X, k.Z), 3 + 2 * u.Str + (u.Kind == UK.Armor ? 1 : 0), $"{u.Name} spotted behind the front ({k.Src}, {(w.Time - k.T).TotalMinutes:0} min old)"));
        }
        foreach (var cv in w.Convoys.Where(cv => cv.Side != s && know.TryGetValue($"C{cv.Id}", out var k) && k.T > w.Time.AddHours(-1)))
            c.Add(cv.Navy ? new Cand("Antiship", "convoy", cv.Id, new(cv.X, cv.Z), 4 + 2 * cv.Trucks + (w.Objs.Any(o => o.Kind == OK.Port && o.Side == s && Geo.Dist(o.X, o.Z, cv.X, cv.Z) < 80000) ? 4 : 0),
                    $"{cv.Name} ({cv.Trucks} warships) at sea – anti-ship missiles from outside its air defence") : new Cand("Interdiction", "convoy", cv.Id, new(cv.X, cv.Z), 4 + (cv.Tons + cv.Fuel) / 80 + (cv.Reinf >= 0 ? 8 : 0),
                cv.Reinf >= 0 ? $"{FrontGeo.Kind(cv).What} with {w.S.Reinf[cv.Reinf].Name} en route" : $"{FrontGeo.Kind(cv).What} ({cv.Tons + cv.Fuel:0} t) en route to {Intel.ObjName(w, cv.To)}"));
        // Roll-back: SAMs from outside in – near the front first, a site in the screen of a forward one only once that one has fallen
        var mine = w.Nodes.Where(n => n.Owner == s).ToList();
        double Depth(P p) => mine.Count == 0 ? 0 : mine.Min(n => Geo.Dist(n.X, n.Z, p.X, p.Z)) / 1000;
        var sams = w.Objs.Where(o => o.Side == s.Enemy() && o.Kind == OK.Sam && o.Health > 0.3 && o.Missiles > 0 && know.ContainsKey($"O{o.Id}")).Select(o => (o, P: ThreatModel.Seen(w, s, o))).ToList();
        var depth = sams.ToDictionary(x => x.o.Id, x => Depth(x.P));
        (double, string) Dead(Obj o)
        {
            var at = ThreatModel.Seen(w, s, o); double dp = depth.GetValueOrDefault(o.Id, Depth(at));
            var shield = sams.Where(x => x.o != o && depth[x.o.Id] < dp - 10 && Geo.Dist(x.P.X, x.P.Z, at.X, at.Z) < x.o.Range).Select(x => x.o.Name).ToList();
            double v = Math.Max(1, o.Value + (early ? 1 : 0) + 3 - Math.Min(5, dp / 12) - 2 * Math.Min(2, shield.Count));
            return (v, $"{o.Name} ({o.Sys}) threatens our missions" + (shield.Count > 0 ? $" · covered by {shield[0]} – take that one first" : dp < 50 ? " · near the front: roll back from the outside in" : ""));
        }
        foreach (var o in w.Objs.Where(o => o.Side != s && o.Side != Side.None && know.TryGetValue($"O{o.Id}", out var k) && k.Str > 0.35 && CampaignOps.Roe(w, o)))   // believed state (reports), not the true one
        {
            (string task, double v, string why) = o.Kind switch
            {
                OK.Sam => Dead(o) is var (dv, dw) ? ("DEAD", dv, dw) : default,
                OK.Ewr => ("Strike", o.Value + 0.5 + (early ? 2 : 0), early ? $"{o.Name}: blind them first – take out enemy early warning" : $"{o.Name}: take out enemy early warning"),
                OK.Cp => ("Strike", o.Value * 1.2, $"{o.Name}: disrupt enemy command and control"),
                OK.Depot => ("Strike", o.Value * (0.8 + (o.Stock + o.Fuel) / Math.Max(1, 2 * o.Cap)), $"{o.Name}: approx. {o.Stock:0} t ammo, {o.Fuel:0} t fuel for the front"),
                OK.Factory => ("Strike", o.Value * 1.2, $"{o.Name}: strategic strike – cut the enemy's arms production"),
                OK.Port => ("Strike", o.Value * 1.1, $"{o.Name}: strategic strike – close the port to supply ships"),
                OK.Bridge => ("Interdiction", o.Value * (early ? 0.7 : 0.8 + Math.Min(1.5, o.Flow / 400)),
                    o.Flow > 50 ? $"{o.Name}: chokepoint, approx. {o.Flow:0} t of enemy supply daily" : $"{o.Name}: enemy supply route"),
                OK.Tel => know[$"O{o.Id}"].T > w.Time.AddHours(-3) ? ("BAI", o.Value * 1.5, $"{o.Name}: missile launch detected – hunt the launcher before it moves") : default,
                OK.Airbase => ("OCA", w.Sqns.Any(q => q.Base == o.Id) ? o.Value * (early && s == Side.Red ? 1.3 : 0.8) : 0, $"{o.Name}: hit squadrons on the ground, close the runway"),
                _ => ("", 0.0, ""),
            };
            if (v > 0) c.Add(new(task, "obj", o.Id, ThreatModel.Seen(w, s, o), v, why));
        }
        foreach (var o in w.Objs.Where(o => o.Side != s && o.Side != Side.None && know.TryGetValue($"O{o.Id}", out var k) && k.Claim && k.Str <= 0.5 && k.T < w.Time.AddMinutes(-30)))   // reported destroyed: photos before crossing it off
        {
            var k = know[$"O{o.Id}"];
            c.Add(new("Recon", "obj", o.Id, new(k.X, k.Z), 2 + o.Value, $"{o.Name}: strike results unconfirmed ({k.Src} claims {k.Str:P0}) – photo recon"));
        }
        return c;
    }
    static readonly double[] PrioW = [0, 1, 1.8];
    /// Weight: side doctrine x phase x commander priority x effort axis (targets within 60 km of the focus axis front x2).
    public static double Weight(World w, Side s, string task, P? at = null)
    {
        var c = w.CmdOf(s);
        double v = (s == Side.Red ? RedW : BlueW)[task] * PhaseW[c.Phase][task] * PrioW[Math.Clamp(c.Prio.GetValueOrDefault(task, 1), 0, 2)];
        if (at is { } p && c.Focus >= 0 && c.Focus < w.Axes.Count && FrontGeo.Front(w, w.Axes[c.Focus]) is var (rf, bf)
            && Math.Min(Geo.Dist(w.Nodes[rf].X, w.Nodes[rf].Z, p.X, p.Z), Geo.Dist(w.Nodes[bf].X, w.Nodes[bf].Z, p.X, p.Z)) < 60000) v *= 2;
        return v;
    }
    internal static string Class(World w, string task, string kind, int id) => kind == "obj" && w.Objs.FirstOrDefault(o => o.Id == id) is { } o ? o.Kind.ToString() : task;
    /// Weapon hits the target takes: the strike points of the place (Scenario.Parts, a SAM
    /// battery its launchers and radars), the strength of a field unit, the size of a convoy.
    /// Packages.Size divides this by what a pair delivers, so the flight grows with the target.
    internal static double Demand(World w, string kind, int id) => kind switch
    {
        "obj" => w.Objs.FirstOrDefault(o => o.Id == id) is not { } o ? 4
            : (o.Kind is OK.Sam or OK.Tel) && Scenario.Sams.TryGetValue(o.Sys, out var sm) ? 2 * sm.Parts.Sum(p => p.N)
            : Scenario.Parts.TryGetValue(o.Kind, out var pl) ? pl.Sum(p => 2 + 4 * p.W) * (0.5 + o.Health)
            : 4 * (0.5 + o.Health),
        "unit" => w.Units.FirstOrDefault(u => u.Id == id) is { } u ? 3 + 6 * u.Str : 6,
        "convoy" => w.Convoys.FirstOrDefault(c => c.Id == id) is not { } c ? 4 : c.Navy ? 2.0 * c.Trucks : Math.Max(3, c.Trucks / 4.0),
        _ => 4,
    };
    static readonly Dictionary<string, double> RedW = new() { ["CAS"] = 1.5, ["OCA"] = 0.9, ["Strike"] = 0.8, ["DEAD"] = 1.0, ["BAI"] = 1.0, ["Interdiction"] = 0.8, ["Recon"] = 0.8, ["Antiship"] = 1.6 },
        BlueW = new() { ["CAS"] = 1.6, ["OCA"] = 0.7, ["Strike"] = 0.9, ["DEAD"] = 1.3, ["BAI"] = 1.2, ["Interdiction"] = 1.2, ["Recon"] = 1.0, ["Antiship"] = 1.6 };   // warships: few, but valuable targets
    /// Squadron role for a task: DEAD is flown by strike squadrons, photo recon (pod) as well
    public static string RoleOf(string task) => task is "DEAD" or "Recon" or "Antiship" ? "Strike" : task == "Jammer" ? "SEAD" : task;   // jammers: SEAD squadrons with ECM pods
    public static readonly string[] Phases = ["", "Air superiority", "SEAD corridors", "Interdiction", "Ground offensive"];
    static readonly Dictionary<string, double>[] PhaseW =
    [
        [],
        new() { ["OCA"] = 1.6, ["DEAD"] = 1.0, ["Strike"] = 0.8, ["CAS"] = 1.0, ["BAI"] = 0.8, ["Interdiction"] = 0.7, ["Recon"] = 0.8, ["Antiship"] = 1.0 },
        new() { ["OCA"] = 0.8, ["DEAD"] = 1.8, ["Strike"] = 1.1, ["CAS"] = 1.0, ["BAI"] = 0.8, ["Interdiction"] = 0.8, ["Recon"] = 1.0, ["Antiship"] = 1.0 },
        new() { ["OCA"] = 0.7, ["DEAD"] = 1.0, ["Strike"] = 1.3, ["CAS"] = 1.0, ["BAI"] = 1.3, ["Interdiction"] = 1.7, ["Recon"] = 1.0, ["Antiship"] = 1.0 },
        new() { ["OCA"] = 0.6, ["DEAD"] = 0.9, ["Strike"] = 0.8, ["CAS"] = 1.6, ["BAI"] = 1.4, ["Interdiction"] = 1.0, ["Recon"] = 0.8, ["Antiship"] = 1.0 },
    ];
}
