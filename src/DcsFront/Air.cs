using System.Text.RegularExpressions;

namespace DcsFront;

/// Air war: ATO planning (packages, routes around threats, timing), execution and battle resolution outside of DCS.
static class Air
{
    internal const string MR = "CAP,Escort,Sweep,Strike,SEAD,CAS,BAI,Interdiction,OCA", FTR = "CAP,Escort,Sweep", FS = "CAP,Escort,Sweep,Strike", STK = "Strike,Interdiction,OCA,BAI",
        ATK = "CAS,BAI,Interdiction", CB = "CAS,BAI", FA = "CAP,Escort,Strike,SEAD,CAS,BAI,Interdiction", TR = "Transport";
    /// Helicopters do not get over mountains above their service ceiling (Caucasus main ridge): direct way from the place to the target.
    static bool Reach(World w, Sqn q, P tgt)
    {
        if (!Airframe.Helo(q.Type)) return true;
        var b = new P(BaseOf(w, q).X, BaseOf(w, q).Z);
        int k = (int)(Geo.Dist(b, tgt) / 2000) + 1;                      // gapless: every 2 km, radius 2 km
        for (int i = 0; i <= k; i++) { var p = Geo.Lerp(b, tgt, i / (double)k); if (w.Th.Peak(p.X, p.Z, 2000) + 150 > Airframe.PerfOf(q.Type).Ceil) return false; }
        return true;
    }

    public static readonly string[] BlueCs = ["Enfield", "Springfield", "Uzi", "Colt", "Dodge", "Ford", "Chevy", "Pontiac"];

    // ---------- Bewaffnung ----------


    // ---------- threat map and routes ----------


    /// Altitude plans for a segment: low = terrain + 300 m (MTR), medium = max(3,000, terrain + 300), cruise altitude = max(package, terrain + 700).
    /// Low level is only a candidate where it beats the others; never the preset.
    public static double[] Plans(World w, Obj b, P tgt, double alt, string type)
    {
        var home = new P(b.X, b.Z);
        double safe = 0;
        int n = Math.Max(1, (int)(Geo.Dist(home, tgt) / 5000));
        for (int i = 0; i <= n; i++) { var p = Geo.Lerp(home, tgt, (double)i / n); safe = Math.Max(safe, w.Th.Peak(p.X, p.Z, 3000)); }
        double lowA = safe + 300;
        return Airframe.Helo(type) ? [lowA] : [lowA, Math.Max(3000, lowA), Math.Max(alt, safe + 700)];
    }

    /// Line of sight a to b over the terrain (+2 m), sampled every 200 m.
    static bool CanSee(Theater th, P a, double altA, P b, double altB)
    {
        int n = Math.Max(1, (int)(Geo.Dist(a, b) / 200));
        for (int i = 1; i < n; i++)
        {
            double f = (double)i / n;
            var p = Geo.Lerp(a, b, f);
            if (th.Height(p.X, p.Z) + 2 > altA + (altB - altA) * f) return false;
        }
        return true;
    }

    // ---------- Planning ----------

    record Station(string Name, P Pos, double Alt, string Task, bool Night = false);

    /// CAP: over own front position on an axis (30 km back) or fixed (start layout); Night = held at night too. Never inside the screen of known SAMs.
    static IEnumerable<Station> CapStations(World w, Side s) => RawCaps(w, s).Select(st => st with { Pos = Clear(w, s, st.Pos, st.Alt) });
    static IEnumerable<Station> RawCaps(World w, Side s)
    {
        foreach (var (name, ax, night, side, x, z) in w.S.Caps)
        {
            if (ax < 0) { if (side == s) yield return new Station($"CAP {name}", new(x, z), 8000, "CAP", night); continue; }
            if (ax >= w.Axes.Count || Sim.Front(w, w.Axes[ax]) is not var (rf, bf)) continue;
            var own = w.Nodes[s == Side.Red ? rf : bf]; var en = w.Nodes[s == Side.Red ? bf : rf];
            double brg = Geo.Brg(new P(en.X, en.Z), new P(own.X, own.Z));
            yield return new Station($"CAP {name}", Geo.Move(new P(own.X, own.Z), brg, 30000), 8000, "CAP", night);
        }
    }

    static IEnumerable<Station> SupportStations(World w, Side s) => w.S.Support.Where(t => t.S == s).Select(t => new Station(t.Name, Clear(w, s, new(t.X, t.Z), t.Alt), t.Alt, t.Task));

    /// Push a station out of the rings of known SAM sites (5 km clearance): fighters, AWACS and tankers do not orbit inside the enemy screen.
    static P Clear(World w, Side s, P p, double alt)
    {
        var th = ThreatModel.Threats(w, s, alt);
        for (int i = 0; i < 8 && th.FirstOrDefault(t => Geo.Dist(t.X, t.Z, p.X, p.Z) < t.R + 5000) is { } t; i++)
            p = Geo.Move(new P(t.X, t.Z), Geo.Brg(new P(t.X, t.Z), p), t.R + 5000);
        return p;
    }

    public static int Free(World w, Sqn q) => q.Ac - w.Flights.Where(f => f.Sqn == q.Id && f.Status == "planned").Sum(f => f.N);   // Ac = aircraft on the ground, launched ones are already deducted
    internal static Obj BaseOf(World w, Sqn q) => w.Objs.First(o => o.Id == q.Base);
    /// ai: the AI keeps two aircraft per playable squadron standing for the player task list.
    static bool Usable(World w, Sqn q, int n, bool ai = true) { var b = BaseOf(w, q); return Open(b) && b.Side == q.Side && b.Fuel > Loadout.PolOf(q.Type) * n && b.Stock > 0.4 * n && Free(w, q) >= n + (ai && q.Player ? 2 : 0); }

    /// Base stock per aircraft and sortie: fuel (t) by size, ammunition (t) by task.

    public static void Plan(World w)
    {
        foreach (var s in new[] { Side.Red, Side.Blue })
        {
            Commander(w, s);
            foreach (var st in SupportStations(w, s)) Cover(w, s, st, st.Task == "AWACS" ? 300 : 240, st.Task == "AWACS" ? (4, 24) : (6, 22));
            foreach (var st in CapStations(w, s)) Cover(w, s, st, 90, w.Daylight || st.Night ? (0, 24) : (-1, -1));
            Offensive(w, s);
            Airlift(w, s);
            Assault(w, s);
        }
    }

    public static readonly string[] Phases = ["", "Air superiority", "SEAD corridors", "Interdiction", "Ground offensive"];
    static readonly Dictionary<string, double>[] PhaseW =
    [
        [],
        new() { ["OCA"] = 1.6, ["DEAD"] = 1.0, ["Strike"] = 0.8, ["CAS"] = 1.0, ["BAI"] = 0.8, ["Interdiction"] = 0.7, ["Recon"] = 0.8, ["Antiship"] = 1.0 },
        new() { ["OCA"] = 0.8, ["DEAD"] = 1.8, ["Strike"] = 1.1, ["CAS"] = 1.0, ["BAI"] = 0.8, ["Interdiction"] = 0.8, ["Recon"] = 1.0, ["Antiship"] = 1.0 },
        new() { ["OCA"] = 0.7, ["DEAD"] = 1.0, ["Strike"] = 1.3, ["CAS"] = 1.0, ["BAI"] = 1.3, ["Interdiction"] = 1.7, ["Recon"] = 1.0, ["Antiship"] = 1.0 },
        new() { ["OCA"] = 0.6, ["DEAD"] = 0.9, ["Strike"] = 0.8, ["CAS"] = 1.6, ["BAI"] = 1.4, ["Interdiction"] = 1.0, ["Recon"] = 0.8, ["Antiship"] = 1.0 },
    ];

    /// Commander: phase from own situation picture (fighters per order of battle, known SAMs, reconnoitred ground forces), with reasoning.
    public static void Commander(World w, Side s)
    {
        var c = w.CmdOf(s);
        var know = w.Intel(s);
        int Fighters(Side x) => w.Sqns.Where(q => q.Side == x && q.Roles.Contains("CAP")).Sum(q => q.Ac + q.Repair.Count + w.Flights.Where(f => f.Sqn == q.Id && Up(f)).Sum(f => f.Alive));   // aircraft present incl. airborne
        int ef = Fighters(s.Enemy()), of = Fighters(s);
        int sams = w.Objs.Count(o => o.Side == s.Enemy() && o.Kind == OK.Sam && o.Health > 0.3 && know.ContainsKey($"O{o.Id}"));
        double og = w.Units.Where(u => u.Side == s).Sum(u => u.Str * Sim.Pow[u.Kind]);
        double eg = w.Units.Where(u => u.Side != s && know.ContainsKey($"U{u.Id}")).Sum(u => know[$"U{u.Id}"].Str * Sim.Pow[u.Kind]);
        var (p, why) = w.Time < w.Start.AddHours(24) ? (1, "Opening: win control of the air first")
            : ef > of * 1.2 ? (1, $"Enemy has approx. {ef} fighters against our {of}")
            : sams >= 3 ? (2, $"{sams} known SAM sites")
            : og < eg * 1.2 ? (3, $"Ground forces {og:0.0} vs. {eg:0.0} detected: cut enemy supply first")
            : (4, $"Air superiority secured, ground forces {og:0.0} vs. {eg:0.0} detected");
        if (p >= 3 && w.Axes.FirstOrDefault(a => a.OpSide == s && a.Op == "attack") is { } oa) (p, why) = (4, $"own offensive on axis {oa.Name}");
        else if (p >= 3 && w.Axes.FirstOrDefault(a => a.OpSide == s && a.Op == "staging") is { } ob) (p, why) = (3, $"Staging on axis {ob.Name}: cut enemy supply first");
        if (c.Set > 0) (p, why) = (c.Set, "set by the commander");
        else if (p != c.Phase && w.Time < c.Since.AddHours(12)) (p, why) = (c.Phase, c.Why.Split(" · ")[0]);   // a phase holds for at least 12 h
        if (p != c.Phase) { w.Log(s, "ato", $"Commander {s.Label()}: phase {p} {Phases[p]} – {why}."); c.Since = w.Time; }
        c.Phase = p; c.Why = why;
    }

    static void Cover(World w, Side s, Station st, double minutes, (int From, int To) hours)
    {
        if (hours.From < 0) return;
        var key = "station:" + st.Name;
        var have = w.Flights.Where(f => f.Side == s && f.TargetKind == key && f.Status != "cancelled" && f.Status != "lost").ToList();
        var start = have.Count == 0 ? w.Time.AddMinutes(40) : have.Max(f => OrbitEnd(f));
        if (start < w.Time.AddMinutes(40)) start = w.Time.AddMinutes(40);
        if (start > w.Time.AddHours(3)) return;
        if (start.Hour < hours.From || start.Hour >= hours.To) return;
        var q = w.Sqns.Where(q => q.Side == s && q.Roles.Contains(st.Task) && Usable(w, q, st.Task == "CAP" ? 2 : 1))
            .OrderBy(q => Geo.Dist(BaseOf(w, q).X, BaseOf(w, q).Z, st.Pos.X, st.Pos.Z)).FirstOrDefault(q => Geo.Dist(BaseOf(w, q).X, BaseOf(w, q).Z, st.Pos.X, st.Pos.Z) < Airframe.PerfOf(q.Type).Radius * 1000);
        if (q == null) return;
        var p = NewPkg(w, s, st.Task, key, -1, st.Name, st.Task == "CAP" ? $"{st.Name}: protect the airspace over the front" : $"{st.Name}: continuous support");
        var f = NewFlight(w, p, q, st.Task, st.Task == "CAP" ? 2 : 1, st.Pos, start, st.Alt, minutes);
        f.TargetKind = key;
    }

    static DateTime OrbitEnd(Flight f) => f.Route.LastOrDefault(r => r.Kind == "orbit2")?.T ?? f.Tot;

    public record Cand(string Task, string Kind, int Id, P Pos, double Score, string Why);

    static void Offensive(World w, Side s)
    {
        int busy = w.Pkgs.Count(p => p.Side == s && Loadout.Attack.Contains(p.Task) && p.Flights.Any(id => w.Flights.FirstOrDefault(f => f.Id == id) is { Done: false } f && f.Status != "cancelled"));
        int max = w.Daylight ? 6 : 2;
        if (busy >= max) return;
        if (w.Wx.Cloud > 0.85 && w.Wx.Base < 900 || w.Wx.Vis < 5000) { w.CmdOf(s).Why += " · Weather: no new strikes"; return; }
        var targeted = Targeted(w, s);
        // Balanced target mix like in the BMS ATO: every strike already running on the same target class halves, thirds ... the value of the next
        var act = w.Pkgs.Where(p => p.Side == s && Loadout.Attack.Contains(p.Task) && p.Flights.Any(id => w.Flights.FirstOrDefault(f => f.Id == id) is { Done: false })).GroupBy(p => Class(w, p.Task, p.TargetKind, p.Target)).ToDictionary(g => g.Key, g => g.Count());
        var ranked = Targets(w, s).Where(x => !targeted.Contains((x.Kind, x.Id))).Select(x => x with { Score = x.Score * Weight(w, s, x.Task, x.Pos) * (0.85 + 0.3 * w.Rnd()) }).Where(x => x.Score > 0).ToList();
        for (int made = 0; made < 2 && busy + made < max && ranked.Count > 0;)
        {
            var x = ranked.MaxBy(x => x.Score / (1 + act.GetValueOrDefault(Class(w, x.Task, x.Kind, x.Id))))!;
            ranked.Remove(x);
            if (Package(w, s, x.Task, x.Kind, x.Id, x.Pos, x.Why) == null) continue;
            made++; act[Class(w, x.Task, x.Kind, x.Id)] = act.GetValueOrDefault(Class(w, x.Task, x.Kind, x.Id)) + 1;
        }
    }

    /// Air transport: transport squadrons fly ammunition and fuel from their home base to the tightest own base
    /// (at least 50 km away, clearly tighter than the home base, bases with squadrons first) and land there.
    static void Airlift(World w, Side s)
    {
        static double Have(Obj o) => Math.Min(o.Stock, o.Fuel) / Math.Max(1, o.Cap);
        foreach (var q in w.Sqns.Where(q => q.Side == s && Airframe.Lift(q.Type) > 0 && Usable(w, q, 1)))
        {
            var b = BaseOf(w, q);
            if (Math.Min(b.Stock, b.Fuel) < 200 || w.Flights.Count(f => f.Sqn == q.Id && !f.Done) >= 2) continue;   // home base itself short / two circuits underway
            double Dist(Obj o) => Geo.Dist(b.X, b.Z, o.X, o.Z);
            var d = w.Objs.Where(o => o.Kind == OK.Airbase && o.Side == s && o.BaseId > 0 && o.Health > 0.5 && Have(o) < 0.4 && Have(o) < Have(b) - 0.1
                        && Dist(o) > 50000 && Dist(o) < Airframe.PerfOf(q.Type).Radius * 1000 && !w.Flights.Any(f => f.TargetKind == "lift" && f.Target == o.Id && !f.Done))
                .MaxBy(o => (1 - Have(o)) * (1 + w.Sqns.Count(x => x.Base == o.Id && x.Ac > 0)));
            if (d == null) continue;
            var p = NewPkg(w, s, "Transport", "lift", d.Id, d.Name, $"Airlift: ammo and fuel to {d.Name} ({Math.Min(d.Stock, d.Fuel):0} t on hand)");
            p.Tot = Airframe.Round5(w.Time.AddMinutes(45).AddSeconds(Dist(d) * 1.1 / Airframe.PerfOf(q.Type).Spd));
            NewFlight(w, p, q, "Transport", 1, new(d.X, d.Z), p.Tot, 6000).Why = p.Why;
        }
    }

    /// Air assault (BMS Air Assault): in own offensives by day, troops behind the enemy front – unguarded place, preferably at a bridge, with escort.
    internal static void Assault(World w, Side s)
    {
        if (!w.Daylight || w.Flights.Any(f => f.Side == s && f.TargetKind == "drop" && !f.Done) || !w.Chance(0.04)) return;
        foreach (var ax in w.Axes.Where(a => a.Op == "attack" && a.OpSide == s))
        {
            if (Sim.Front(w, ax) is not { } fr) continue;
            var (own, foe) = s == Side.Red ? (w.Nodes[fr.R], w.Nodes[fr.B]) : (w.Nodes[fr.B], w.Nodes[fr.R]);
            double Far(Node m) => Geo.Dist(own.X, own.Z, m.X, m.Z);
            var n = w.Nodes.Where(m => m.Owner == s.Enemy() && m.Key != m.Id && Far(m) > Far(foe) + 5000 && Far(m) < 45000 && !w.Units.Any(u => u.Side != s && u.Node == m.Id))
                .MaxBy(m => (w.Objs.Any(o => o.Kind == OK.Bridge && Geo.Dist(o.X, o.Z, m.X, m.Z) < 5000) ? 2 : 1) * (0.5 + w.Rnd()));
            if (n == null) continue;
            double To(Sqn x) => Geo.Dist(BaseOf(w, x).X, BaseOf(w, x).Z, n.X, n.Z);
            var q = w.Sqns.Where(x => x.Side == s && (Airframe.Lift(x.Type) > 0 || Airframe.Helo(x.Type) && x.Roles.Any(r => r is "Transport" or "CSAR")) && Usable(w, x, 2) && To(x) < Airframe.PerfOf(x.Type).Radius * 1000 && Reach(w, x, new(n.X, n.Z))).MinBy(To);
            if (q == null) continue;
            bool helo = Airframe.Helo(q.Type);
            var p = NewPkg(w, s, "Transport", "drop", n.Id, n.Name, $"Air assault: seize {n.Name} behind the enemy front ({ax.Name} offensive)");
            p.Tot = Airframe.Round5(w.Time.AddMinutes(45).AddSeconds(To(q) * 1.1 / Airframe.PerfOf(q.Type).Spd));
            var tgt = new P(n.X, n.Z);
            NewFlight(w, p, q, "Transport", 2, tgt, p.Tot, helo ? 100 : 3000).Why = p.Why;
            void Guard(string task, bool rotor, double alt)
            {
                var e = w.Sqns.Where(x => x.Side == s && x.Id != q.Id && x.Roles.Contains(task) && Airframe.Helo(x.Type) == rotor && Usable(w, x, 2) && To(x) < Airframe.PerfOf(x.Type).Radius * 1000 && Reach(w, x, new(n.X, n.Z))).MinBy(To);
                if (e != null) NewFlight(w, p, e, task, 2, tgt, p.Tot, alt).Why = $"Escort for the air assault on {n.Name}";
            }
            Guard("Escort", false, 4500);
            if (helo) Guard("CAS", true, 100);
            return;
        }
    }

    static string Class(World w, string task, string kind, int id) => kind == "obj" && w.Objs.FirstOrDefault(o => o.Id == id) is { } o ? o.Kind.ToString() : task;
    static HashSet<(string, int)> Targeted(World w, Side s) => w.Pkgs.Where(p => p.Side == s && p.Flights.Any(id => w.Flights.FirstOrDefault(f => f.Id == id) is { Done: false })).Select(p => (p.TargetKind, p.Target)).ToHashSet();
    static readonly Dictionary<string, double> RedW = new() { ["CAS"] = 1.5, ["OCA"] = 0.9, ["Strike"] = 0.8, ["DEAD"] = 1.0, ["BAI"] = 1.0, ["Interdiction"] = 0.8, ["Recon"] = 0.8, ["Antiship"] = 1.6 },
        BlueW = new() { ["CAS"] = 1.6, ["OCA"] = 0.7, ["Strike"] = 0.9, ["DEAD"] = 1.3, ["BAI"] = 1.2, ["Interdiction"] = 1.2, ["Recon"] = 1.0, ["Antiship"] = 1.6 };   // warships: few, but valuable targets
    /// Squadron role for a task: DEAD is flown by strike squadrons, photo recon (pod) as well
    public static string RoleOf(string task) => task is "DEAD" or "Recon" or "Antiship" ? "Strike" : task == "Jammer" ? "SEAD" : task;   // jammers: SEAD squadrons with ECM pods
    /// Standoff jamming: own "Jammer" flight covers the package against a radar out to this distance. A property of the
    /// pod and the radar band, not of the site: what the site can still do inside this bubble is governed by the burn-through rule in Flies.
    static readonly double[] PrioW = [0, 1, 1.8];
    /// Weight: side doctrine x phase x commander priority x effort axis (targets within 60 km of the focus axis front x2).
    public static double Weight(World w, Side s, string task, P? at = null)
    {
        var c = w.CmdOf(s);
        double v = (s == Side.Red ? RedW : BlueW)[task] * PhaseW[c.Phase][task] * PrioW[Math.Clamp(c.Prio.GetValueOrDefault(task, 1), 0, 2)];
        if (at is { } p && c.Focus >= 0 && c.Focus < w.Axes.Count && Sim.Front(w, w.Axes[c.Focus]) is var (rf, bf)
            && Math.Min(Geo.Dist(w.Nodes[rf].X, w.Nodes[rf].Z, p.X, p.Z), Geo.Dist(w.Nodes[bf].X, w.Nodes[bf].Z, p.X, p.Z)) < 60000) v *= 2;
        return v;
    }

    /// Targets from own situation picture with base value and reasoning (AI planning and player task list).
    public static List<Cand> Targets(World w, Side s)
    {
        var know = w.Intel(s);
        var c = new List<Cand>();
        bool early = (w.Time - w.Start).TotalHours < 24;
        // close air support at active fronts
        foreach (var ax in w.Axes)
        {
            if (Sim.Front(w, ax) is not var (rf, bf)) continue;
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
            if (w.Axes.Any(ax => Sim.Front(w, ax) is var (rf, bf) && u.Node == (s == Side.Red ? bf : rf))) continue;
            var k = know[$"U{u.Id}"];
            c.Add(new("BAI", "unit", u.Id, new(k.X, k.Z), 3 + 2 * u.Str + (u.Kind == UK.Armor ? 1 : 0), $"{u.Name} spotted behind the front ({k.Src}, {(w.Time - k.T).TotalMinutes:0} min old)"));
        }
        foreach (var cv in w.Convoys.Where(cv => cv.Side != s && know.TryGetValue($"C{cv.Id}", out var k) && k.T > w.Time.AddHours(-1)))
            c.Add(cv.Navy ? new Cand("Antiship", "convoy", cv.Id, new(cv.X, cv.Z), 4 + 2 * cv.Trucks + (w.Objs.Any(o => o.Kind == OK.Port && o.Side == s && Geo.Dist(o.X, o.Z, cv.X, cv.Z) < 80000) ? 4 : 0),
                    $"{cv.Name} ({cv.Trucks} warships) at sea – anti-ship missiles from outside its air defence") : new Cand("Interdiction", "convoy", cv.Id, new(cv.X, cv.Z), 4 + (cv.Tons + cv.Fuel) / 80 + (cv.Reinf >= 0 ? 8 : 0),
                cv.Reinf >= 0 ? $"{Sim.Kind(cv).What} with {w.S.Reinf[cv.Reinf].Name} en route" : $"{Sim.Kind(cv).What} ({cv.Tons + cv.Fuel:0} t) en route to {Sim.ObjName(w, cv.To)}"));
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
        foreach (var o in w.Objs.Where(o => o.Side != s && o.Side != Side.None && know.TryGetValue($"O{o.Id}", out var k) && k.Str > 0.35 && Sim.Roe(w, o)))   // believed state (reports), not the true one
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

    public record Offer(string Task, string Kind, int Id, int Sqn, string Type, string Name, string Why, int Nm, DateTime Tot, double Score, double X, double Z);

    /// Tasks the player can create anew with a flyable squadron: targets of the situation picture (already planned ones further down) and the CAP stations.
    public static List<Offer> Offers(World w)
    {
        var s = w.Player;
        var targeted = Targeted(w, s);
        var cap = CapStations(w, s).ToList();
        var c = Targets(w, s).Select(x => targeted.Contains((x.Kind, x.Id)) ? x with { Score = x.Score * Weight(w, s, x.Task, x.Pos) * 0.5, Why = x.Why + " – package already planned, second strike" } : x with { Score = x.Score * Weight(w, s, x.Task, x.Pos) })
            .Concat(cap.Select((st, i) => new Cand("CAP", "station", i, st.Pos, 6, $"{st.Name}: protect the airspace over the front"))).ToList();
        var res = new List<Offer>();
        List<Threat> low = ThreatModel.Threats(w, s, 5000), high = ThreatModel.Threats(w, s, 7000), jets = ThreatModel.AirThreats(w, s).Where(t => t.Leth >= 3).ToList();
        foreach (var q in w.Sqns.Where(q => q.Side == s && q.Player && Usable(w, q, 2, false) && (w.Daylight || Airframe.PerfOf(q.Type).Night)))
        {
            var b = BaseOf(w, q); var perf = Airframe.PerfOf(q.Type);
            foreach (var x in c.Where(x => q.Roles.Contains(RoleOf(x.Task)) && Loadout.CanDo(w, q, x.Task)))
            {
                double d = Geo.Dist(b.X, b.Z, x.Pos.X, x.Pos.Z);
                if (d > perf.Radius * 1000 || !Reach(w, q, x.Pos)) continue;
                var th = x.Task is "CAS" or "BAI" or "Interdiction" ? low : high;
                var near = th.Where(t => t.Name != TargetName(w, x.Kind, x.Id) && Geo.Dist(t.X, t.Z, x.Pos.X, x.Pos.Z) < t.R).Select(t => t.Name).Take(2).ToList();   // target sits in the screen
                var why = near.Count > 0 ? $"{x.Why} · ⚠ inside coverage of {string.Join(", ", near)} – SEAD required" : x.Why;
                int js = x.Kind == "station" || x.Task == "CAS" ? 0 : jets.Count(t => Geo.SegDist(new P(t.X, t.Z), new(b.X, b.Z), x.Pos) < t.R);
                if (js > 0) why += $" · ⚠ fighters on the route ({js} flight{(js > 1 ? "s" : "")}) – fighter sweep goes first";
                res.Add(new(x.Task, x.Kind, x.Id, q.Id, q.Type, x.Kind == "station" ? cap[x.Id].Name : TargetName(w, x.Kind, x.Id), why, (int)(d / 1852), Airframe.Round5(w.Time.AddMinutes(45).AddSeconds(d * 1.15 / perf.Spd)), Math.Round(x.Score, 2), Math.Round(x.Pos.X), Math.Round(x.Pos.Z)));
            }
        }
        return res.GroupBy(o => o.Type).SelectMany(g => g.OrderByDescending(o => o.Score).ThenBy(o => o.Nm).Take(25)).OrderByDescending(o => o.Score).ThenBy(o => o.Nm).ToList();
    }

    /// Create a task from the list (package like the AI, with SEAD/escort) and return the flight of the chosen squadron.
    public static Flight TakeOffer(World w, string task, string kind, int id, int sqn)
    {
        var s = w.Player;
        var q = w.Sqns.FirstOrDefault(q => q.Id == sqn && q.Side == s && q.Player) ?? throw new ArgumentException("Squadron not flyable");
        if (kind == "station")
        {
            var st = CapStations(w, s).ElementAtOrDefault(id) ?? throw new ArgumentException("CAP station no longer exists");
            var b = BaseOf(w, q); double d = Geo.Dist(b.X, b.Z, st.Pos.X, st.Pos.Z);
            if (!Usable(w, q, 2, false) || d > Airframe.PerfOf(q.Type).Radius * 1000) throw new ArgumentException($"{q.Name}: 2 aircraft not available or station out of range");
            var p = NewPkg(w, s, "CAP", "station:" + st.Name, -1, st.Name, $"{st.Name}: protect the airspace over the front");
            var f = NewFlight(w, p, q, "CAP", 2, st.Pos, Airframe.Round5(w.Time.AddMinutes(45).AddSeconds(d * 1.15 / Airframe.PerfOf(q.Type).Spd)), st.Alt, 90);
            f.TargetKind = "station:" + st.Name; f.Why = p.Why; p.Tot = f.Tot;
            return Lead(w, f);
        }
        var x = Targets(w, s).FirstOrDefault(x => x.Task == task && x.Kind == kind && x.Id == id) ?? throw new ArgumentException("Target no longer in the intel picture");
        var pk = Package(w, s, task, kind, id, x.Pos, x.Why, sqn) ?? throw new ArgumentException("Not feasible: no aircraft available, out of range, night, or no SEAD available");
        return Lead(w, w.Flights.First(f => f.Pkg == pk.Id && f.Sqn == sqn));
    }

    /// New task for the player: at least 30 min until takeoff (cold start 25 min + loading the mission), otherwise the whole package later.
    static Flight Lead(World w, Flight f)
    {
        double late = (w.Time.AddMinutes(30) - f.Takeoff).TotalMinutes;
        if (late <= 0) return f;
        var d = TimeSpan.FromMinutes(Math.Ceiling(late / 5) * 5);
        foreach (var o in w.Flights.Where(o => o.Pkg == f.Pkg && o.Status == "planned")) { o.Tot += d; Retime(o); }
        w.Pkgs.First(p => p.Id == f.Pkg).Tot += d;
        return f;
    }

    static Pkg NewPkg(World w, Side s, string task, string kind, int target, string name, string why)
    {
        var p = new Pkg { Id = w.NewId(), Side = s, Task = task, TargetKind = kind, Target = target, Why = why };
        p.Name = $"Package {p.Id} – {task} {name}";
        w.Pkgs.Add(p);
        return p;
    }

    /// Build a package: core plus where needed SEAD and escort, common TOT. Also used by the user interface.
    public static Pkg? Package(World w, Side s, string task, string kind, int id, P tgt, string why, int? sqnId = null, DateTime? tot = null)
    {
        string role = RoleOf(task);
        var cands = w.Sqns.Where(q => q.Side == s && (sqnId == null ? q.Roles.Contains(role) : q.Id == sqnId) && Usable(w, q, 2, sqnId == null)
                                      && Geo.Dist(BaseOf(w, q).X, BaseOf(w, q).Z, tgt.X, tgt.Z) < Airframe.PerfOf(q.Type).Radius * 1000 && Reach(w, q, tgt)
                                      && (w.Daylight || Airframe.PerfOf(q.Type).Night) && Loadout.CanDo(w, q, task)).ToList();
        if (cands.Count == 0) return null;
        var q = cands.OrderBy(q => Geo.Dist(BaseOf(w, q).X, BaseOf(w, q).Z, tgt.X, tgt.Z) * (Airframe.Helo(q.Type) ? 0.6 : 1) * (0.8 + 0.4 * w.Rnd())).First();   // helicopters hop forward over field strips (FARP): first
        bool jet = !Airframe.Helo(q.Type);
        double alt = AltOf(q.Type, task);
        var ground = ThreatModel.Threats(w, s);
        var air = ThreatModel.AirThreats(w, s);
        var b = BaseOf(w, q);
        if (task == "Antiship" && w.Convoys.FirstOrDefault(c => c.Id == id) is { Navy: true } nv)   // shoot outside the ship-borne air defence
            tgt = Geo.Move(tgt, Geo.Brg(tgt, new P(b.X, b.Z)), Math.Clamp(Sim.NavyRange(nv) + 10000, 40000, 90000));
        var galts = Plans(w, b, tgt, alt, q.Type);
        if (jet) galts = [.. galts, 7500.0];   // SEAD/jammers fly at 7,500 m
        var grid = new ThreatGrid(new(b.X, b.Z), tgt, [.. ground, .. air], galts, w.Th);   // detour around SAM belts and known fighters
        var path = grid.Route(new(b.X, b.Z), tgt, alt);
        double transit = (Geo.Dist(b.X, b.Z, tgt.X, tgt.Z) * 1.15) / Airframe.PerfOf(q.Type).Spd;
        var t0 = tot ?? Airframe.Round5(w.Time.AddMinutes(45).AddSeconds(transit));
        double risk = 0, arisk = 0; var prevP = new P(b.X, b.Z);
        foreach (var pt in path.Append(tgt)) { risk += grid.Risk(prevP, pt, alt, 0, ground.Count, true); arisk += grid.Risk(prevP, pt, alt, ground.Count, grid.Count, false); prevP = pt; }
        string name = TargetName(w, kind, id);
        var p = NewPkg(w, s, task, kind, id, name, why);
        p.Tot = t0;
        int n = task is "Strike" or "OCA" or "DEAD" or "Antiship" && Free(w, q) >= (q.Player ? 6 : 4) && sqnId == null ? 4 : 2;
        var core = NewFlight(w, p, q, task, n, tgt, t0, alt, task == "CAS" ? 30 : 0, grid);
        if ((risk > 15 || task == "DEAD") && jet)
        {
            var sq = w.Sqns.Where(x => x.Side == s && x.Roles.Contains("SEAD") && Usable(w, x, 2) && Geo.Dist(BaseOf(w, x).X, BaseOf(w, x).Z, tgt.X, tgt.Z) < Airframe.PerfOf(x.Type).Radius * 1000)
                .OrderBy(x => Geo.Dist(BaseOf(w, x).X, BaseOf(w, x).Z, tgt.X, tgt.Z)).FirstOrDefault();
            if (sq != null) { var f = NewFlight(w, p, sq, "SEAD", 2, tgt, t0.AddMinutes(-2), 7500, task == "CAS" ? 32 : 0, grid); f.Why = task == "CAS" ? $"SEAD for {p.Name}: suppresses air defenses for the whole station" : $"SEAD for {p.Name}: threat along the route {risk:0}"; }
            else if ((task == "DEAD" || risk > 40) && sqnId == null) { Cancel(w, p, "no SEAD available, risk too high"); return null; }   // ordered: flies without SEAD too
            else why += $" · ⚠ air defenses on the route (risk {risk:0}), no SEAD available";
            var jq = risk > 25 ? w.Sqns.Where(x => x.Side == s && x.Roles.Contains("SEAD") && Free(w, x) >= 2 && Usable(w, x, 2) && Geo.Dist(BaseOf(w, x).X, BaseOf(w, x).Z, tgt.X, tgt.Z) < Airframe.PerfOf(x.Type).Radius * 1000)
                .OrderBy(x => Geo.Dist(BaseOf(w, x).X, BaseOf(w, x).Z, tgt.X, tgt.Z)).FirstOrDefault() : null;
            if (jq != null)                                                     // jammer: stand-off outside the screens, covers the package from TOT -8 to +12 min
            {
                var jb = BaseOf(w, jq); double hb = Geo.Brg(tgt, new P(jb.X, jb.Z));
                var sp = new[] { 40000, 55000, 70000, 85000 }.SelectMany(d => new[] { 0, -35, 35 }.Select(o => (d, p: Geo.Move(tgt, (hb + o + 360) % 360, d)))).MinBy(c => grid.CostAt(c.p, 7500) * 1e6 + c.d).p;
                var f = NewFlight(w, p, jq, "Jammer", 2, sp, t0.AddMinutes(-8), 7500, 20, grid);
                f.Why = $"Stand-off jamming for {p.Name}: enemy radars see the package only inside burn-through range";
            }
        }
        bool fighters = w.Flights.Any(f => f.Side != s && Loadout.A2A.Contains(f.Task) && !f.Done && Geo.Dist(f.X, f.Z, tgt.X, tgt.Z) < 150000)
                        || w.Sqns.Any(x => x.Side != s && x.Roles.Contains("CAP") && x.Ac > 0 && Geo.Dist(BaseOf(w, x).X, BaseOf(w, x).Z, tgt.X, tgt.Z) < 160000);
        if (fighters && task is not "CAS" && jet)
        {
            var eq = w.Sqns.Where(x => x.Side == s && x.Roles.Contains("Escort") && x.Id != q.Id && Usable(w, x, 2) && Geo.Dist(BaseOf(w, x).X, BaseOf(w, x).Z, tgt.X, tgt.Z) < Airframe.PerfOf(x.Type).Radius * 1000)
                .OrderBy(x => Geo.Dist(BaseOf(w, x).X, BaseOf(w, x).Z, tgt.X, tgt.Z)).FirstOrDefault();
            if (eq != null) { var f = NewFlight(w, p, eq, "Escort", 2, tgt, t0, alt + 1500, 0, grid); f.Why = $"Escort for {p.Name}: enemy fighters expected"; }
        }
        if (arisk > 10 && task is not "CAS" && jet)                                // fighters on the route: a fighter sweep clears 8 min before the package
        {
            var used = w.Flights.Where(f => f.Pkg == p.Id).Select(f => f.Sqn).ToHashSet();
            var sq = w.Sqns.Where(x => x.Side == s && x.Roles.Contains("Sweep") && !used.Contains(x.Id) && Usable(w, x, 2) && Geo.Dist(BaseOf(w, x).X, BaseOf(w, x).Z, tgt.X, tgt.Z) < Airframe.PerfOf(x.Type).Radius * 1000)
                .OrderBy(x => Geo.Dist(BaseOf(w, x).X, BaseOf(w, x).Z, tgt.X, tgt.Z)).FirstOrDefault();
            if (sq != null) { var sb = BaseOf(w, sq); var f = NewFlight(w, p, sq, "Sweep", 2, tgt, t0.AddMinutes(-8), alt + 2500, 0, new ThreatGrid(new(sb.X, sb.Z), tgt, ThreatModel.Threats(w, s), Plans(w, sb, tgt, alt + 2500, sq.Type), w.Th)); f.Why = $"Loadout.Fighter sweep ahead of {p.Name}: enemy fighters on the route"; }
            else why += " · ⚠ fighters on the route, no fighter sweep available";
        }
        core.Why = why;
        return p;
    }

    static double AltOf(string type, string task) => Airframe.Helo(type) ? 100 : task is "CAS" or "BAI" or "Interdiction" ? 5000 : task == "OCA" ? 6000 : 7000;

    /// Change pattern: another flyable squadron flies the flight – the player decides freely (range/fuel shown by the check).
    /// If aircraft are missing, later AI flights of the squadron hand theirs over and are re-planned.
    public static void Swap(World w, Flight f, int sqn)
    {
        var q = w.Sqns.FirstOrDefault(q => q.Id == sqn && q.Side == f.Side && q.Player) ?? throw new ArgumentException("Squadron not flyable");
        if (q.Id == f.Sqn) return;
        var b = BaseOf(w, q);
        if (!Open(b) || b.Side != q.Side) throw new ArgumentException($"{q.Name}: airfield closed");
        int mine = w.Flights.Where(x => x.Sqn == q.Id && x.Status == "planned" && x.Player).Sum(x => x.N);
        if (q.Ac - mine < f.N) throw new ArgumentException($"{q.Name}: only {Math.Max(0, q.Ac - mine)} aircraft on the ground");
        foreach (var x in w.Flights.Where(x => x.Sqn == q.Id && x.Status == "planned" && !x.Player).OrderByDescending(x => x.Takeoff).ToList())
        {
            if (Free(w, q) >= f.N) break;
            Replan(w, x, q, $"aircraft taken for {f.Callsign}");
        }
        Move(w, f, q);
    }

    /// AI flight loses its aircraft: the next other squadron with the role takes over, otherwise it drops out (main flight: whole package – the AI re-plans the target).
    static void Replan(World w, Flight x, Sqn from, string why)
    {
        var tw = x.TargetKind == "lift" ? x.Route[^1] : x.Route.First(r => r.Kind is "target" or "orbit");
        double To(Sqn y) => Geo.Dist(BaseOf(w, y).X, BaseOf(w, y).Z, tw.X, tw.Z);
        var y = w.Sqns.Where(y => y.Side == x.Side && y.Id != from.Id && y.Roles.Contains(RoleOf(x.Task)) && Usable(w, y, x.N) && To(y) < Airframe.PerfOf(y.Type).Radius * 1000
            && Reach(w, y, new(tw.X, tw.Z)) && (w.Daylight || Airframe.PerfOf(y.Type).Night)).MinBy(To);
        if (y != null) { Move(w, x, y); w.Log(x.Side, "ato", $"{x.Callsign} ({x.Task}) re-planned with {y.Name} – {why}."); return; }
        var p = w.Pkgs.FirstOrDefault(p => p.Id == x.Pkg);
        if (p != null && p.Task == x.Task && !w.Flights.Any(z => z.Pkg == p.Id && z.Player)) Cancel(w, p, why);
        else { w.Flights.Remove(x); if (p != null && !w.Flights.Any(z => z.Pkg == p.Id)) w.Pkgs.Remove(p); }
        w.Log(x.Side, "ato", $"{x.Callsign} ({x.Task}) stood down – {why}; the AI will re-plan.");
    }

    /// Move a flight to another squadron: same task, package and TOT, route and weapons new.
    static void Move(World w, Flight f, Sqn q)
    {
        var tw = f.TargetKind == "lift" ? f.Route[^1] : f.Route.First(r => r.Kind is "target" or "orbit");
        P tgt = new(tw.X, tw.Z); var b = BaseOf(w, q);
        int o2 = f.Route.FindIndex(r => r.Kind == "orbit2");
        double station = o2 > 0 ? (f.Route[o2].T - f.Route[o2 - 1].T).TotalMinutes : 0;
        double alt = Airframe.Helo(q.Type) || Airframe.Helo(f.Type) ? AltOf(q.Type, f.Task) : f.Route.Max(r => r.Alt);
        f.Sqn = q.Id; f.Type = q.Type; f.Pyl = null;
        f.Load = Loadout.PickLoad(w, q, f.Task, f.N);
        f.Missiles = Loadout.A2aCount(f.Load) * f.N; f.Arm = Loadout.ArmCount(f.Load) * f.N;
        f.Route = BuildRoute(w, f, b, tgt, f.Tot, alt, station, new ThreatGrid(new(b.X, b.Z), tgt, [.. ThreatModel.Threats(w, f.Side), .. ThreatModel.AirThreats(w, f.Side)], Plans(w, b, tgt, alt, q.Type), w.Th));
        f.Takeoff = f.Route[0].T; f.Land = f.Route[^1].T; f.X = f.Route[0].X; f.Z = f.Route[0].Z;
    }


    /// Sea target attack only with anti-ship missiles (Harpoon, Kh-31A, Kh-35, Kh-22) in the loadout of the pattern
    public static string TargetName(World w, string kind, int id) => kind switch { "obj" or "lift" => Sim.ObjName(w, id), "unit" => w.Units.FirstOrDefault(u => u.Id == id)?.Name ?? "Unit", "node" or "drop" => w.Nodes[id].Name, "convoy" => w.Convoys.FirstOrDefault(c => c.Id == id) is { Navy: true } c ? c.Name : "Convoy", _ => "" };

    static void Cancel(World w, Pkg p, string why)
    {
        foreach (var f in w.Flights.Where(f => f.Pkg == p.Id)) { f.Status = "cancelled"; f.Done = true; f.Result = why; }
        w.Flights.RemoveAll(f => f.Pkg == p.Id);
        w.Pkgs.Remove(p);
    }


    public static Flight NewFlight(World w, Pkg p, Sqn q, string task, int n, P tgt, DateTime tot, double alt, double station = 0, ThreatGrid? grid = null)
    {
        var f = new Flight { Id = w.NewId(), Pkg = p.Id, Side = q.Side, Sqn = q.Id, Type = q.Type, N = n, Alive = n, Task = task, Tot = tot, Target = p.Target, TargetKind = p.TargetKind };
        int k = f.Id;
        bool shell = p.Name == "Shell";                                     // tanker to station (radio plan: Texaco 270/51X, Shell 271/52X), relief counts up
        string sc = task == "AWACS" ? "Magic" : shell ? "Shell" : "Texaco";
        if (task is "AWACS" or "Tanker" && q.Side == Side.Blue)
            f.Callsign = $"{sc} {1 + w.Flights.Count(o => !o.Done && o.Side == Side.Blue && o.Task == task && o.Callsign.StartsWith(sc)) % 9}";
        else f.Callsign = q.Side == Side.Blue ? $"{BlueCs[k % 8]} {k / 8 % 9 + 1}" : $"{200 + k % 700}";
        f.Freq = task switch { "AWACS" => 251.0, "Tanker" => shell ? 271.0 : 270.0, _ => 300 + (f.Id % 79) * 1.25 };
        f.Tacan = task == "Tanker" ? (shell ? 52 : 51) : 0;
        f.Load = task is "AWACS" or "Tanker" ? "" : Loadout.PickLoad(w, q, task, n);
        f.Missiles = Loadout.A2aCount(f.Load) * n;
        f.Arm = Loadout.ArmCount(f.Load) * n;
        var b0 = BaseOf(w, q);
        f.Route = BuildRoute(w, f, b0, tgt, tot, alt, station, grid ?? new ThreatGrid(new(b0.X, b0.Z), tgt, ThreatModel.Threats(w, q.Side), Plans(w, b0, tgt, alt, q.Type), w.Th));
        f.Takeoff = f.Route[0].T; f.Land = f.Route[^1].T;
        f.X = f.Route[0].X; f.Z = f.Route[0].Z;
        p.Flights.Add(f.Id);
        w.Flights.Add(f);
        return f;
    }

    /// Route: takeoff – navigation (around threats) – push – IP – target – departure – navigation (same way back) – landing. Times backwards from the TOT.
    /// Waypoint budget: max 8 between takeoff and landing (F-14A/B = 3 numbered + 5 NTP + home base still fit);
    /// navigation points are collapsed, tactical points (push/IP/target/breakout) stay.
    public static List<Wp> BuildRoute(World w, Flight f, Obj b, P tgt, DateTime tot, double alt, double station, ThreatGrid grid)
    {
        var perf = Airframe.PerfOf(f.Type);
        double v = perf.Spd;
        var home = new P(b.X, b.Z);
        double elev = w.Th.Height(b.X, b.Z);
        var r = new List<Wp>();
        var land = f.TargetKind == "lift" && w.Objs.FirstOrDefault(o => o.Id == f.Target) is { } dst ? dst : b;
        var lp = new P(land.X, land.Z);
        bool orbit = station > 0 || f.Task is "CAP" or "AWACS" or "Tanker";
        P? front = orbit && f.TargetKind == "node" && f.Target >= 0 && f.Target < w.Nodes.Count ? new P(w.Nodes[f.Target].X, w.Nodes[f.Target].Z) : null;
        if (front is { } fp) tgt = Hold(w, f.Side, fp);                    // CAS (and their SEAD) waits this side of the line of contact, on call over the front
        bool helo = Airframe.Helo(f.Type);
        bool atk = !orbit && f.Task != "CSAR" && land == b;
        double[] cand = atk ? grid.Alts : [grid.Alts.Max()];
        List<P> Way(P a, P z, double alt)                                            // helicopters: detour over the mountains -> direct (Reach checks the direct way)
        {
            var r = grid.Route(a, z, alt);
            if (!helo) return r;
            var q = r.Prepend(a).Append(z).ToList();
            return Enumerable.Range(1, q.Count - 1).Any(i => Math.Max(w.Th.Peak(q[i].X, q[i].Z, 3000), w.Th.Peak((q[i - 1].X + q[i].X) / 2, (q[i - 1].Z + q[i].Z) / 2, 3000)) + 300 > perf.Ceil) ? [] : r;
        }
        List<P> Merge(List<P> pts, P from, P to, double a, int n)                     // collapse A* points to at most n, replace the cheapest each time (load + length)
        {
            var l = pts.ToList();
            while (l.Count > n)
            {
                int mi = 0; double mc = double.MaxValue;
                for (int i = 0; i < l.Count; i++)
                {
                    var p = i == 0 ? from : l[i - 1];
                    var q2 = i == l.Count - 1 ? to : l[i + 1];
                    double c = grid.LegCost(p, q2, a);
                    if (c < mc) { mc = c; mi = i; }
                }
                l.RemoveAt(mi);
            }
            return l;
        }
        double Len(P from, List<P> pts, P to) { double d = Geo.Dist(from, pts.Count > 0 ? pts[0] : to); for (int i = 1; i < pts.Count; i++) d += Geo.Dist(pts[i - 1], pts[i]); return d + Geo.Dist(pts.Count > 0 ? pts[^1] : from, to); }
        List<P> inb = []; double altLeg = grid.Alts.Max();
        if (atk)
        {
            // altitude plans (Strike/SEAD/...): A* per altitude candidate; low level only where it beats the others (low level only when needed)
            List<P> best = []; double bs = double.MaxValue;
            foreach (double a in cand)
            {
                var path = Way(home, tgt, a);
                double score = Len(home, path, tgt) * (1 + (a == cand[0] ? 0.8 : a == cand[^1] ? 0 : 0.05));
                if (score < bs) { bs = score; best = path; altLeg = a; }
            }
            inb = Merge(best, home, tgt, altLeg, 2);   // waypoint budget: inbound navigation <= 2, the return leg mirrors the approach (<= 1)
        }
        else { altLeg = grid.Alts.Max(); inb = Way(home, tgt, altLeg); }
        var pts = new List<(P P, string Kind, string Name)>();
        foreach (var p in inb) pts.Add((p, "nav", ""));
        if (orbit)
        {
            var brgIn = Geo.Brg(pts.Count > 0 ? pts[^1].P : home, tgt);
            pts.Add((tgt, "orbit", f.Task == "CAS" ? "CAS station" : "Station"));
            double ob = (brgIn + 90) % 360;
            if (front is { } fp2) { double fb = Geo.Brg(tgt, fp2); ob = new[] { (fb + 90) % 360, (fb + 270) % 360 }.MinBy(c => grid.CostAt(Geo.Move(tgt, c, 25000), altLeg) + (Airframe.Helo(f.Type) ? w.Th.Peak(Geo.Move(tgt, c, 10000).X, Geo.Move(tgt, c, 10000).Z, 3000) : 0)); }   // leg parallel to the front, toward the calmer (helicopters: lower) side
            pts.Add((Geo.Move(tgt, ob, f.Task is "Tanker" ? 40000 : Airframe.Helo(f.Type) ? 10000 : 25000), "orbit2", "Station end"));
        }
        else if (f.Task == "CSAR") pts.Add((tgt, "target", "Pilot"));     // rescue: straight there, land, back
        else if (land != b) pts.Add((Geo.Move(tgt, Geo.Brg(tgt, pts.Count > 0 ? pts[^1].P : home), 15000), "target", "Approach"));
        else
        {
            var last = pts.Count > 0 ? pts[^1].P : home;
            double dl = Geo.Dist(last, tgt);
            // A* already found the inbound bearing, so the corner that carries it stays: dropping it (the old
            // case under 30 km) throws the axis back to the base bearing, and IP, breakout and the mirrored return leg
            // would cut straight through the site the route has just flown around. Inside the release ring the point is
            // only pushed out to the release range, never deleted.
            double ib = dl > 8000 ? Geo.Brg(tgt, last) : (Geo.Brg(tgt, home) + 30) % 360;   // approach to the target: the bearing of the way we came in on
            if (!CanSee(w.Th, Geo.Move(tgt, ib, 25000), altLeg, tgt, altLeg))               // no sight of the target: nearest visible bearing (30-degree grid)
                for (int i = 1; i <= 5; i++)
                {
                    double c1 = (ib + 30.0 * i + 360) % 360, c2 = (ib - 30.0 * i + 360) % 360;
                    if (CanSee(w.Th, Geo.Move(tgt, c1, 25000), altLeg, tgt, altLeg)) { ib = c1; break; }
                    if (CanSee(w.Th, Geo.Move(tgt, c2, 25000), altLeg, tgt, altLeg)) { ib = c2; break; }
                }
            var ip = Geo.Move(tgt, ib, 25000);
            if (dl < 25000 && pts.Count > 0) pts[^1] = (ip, "nav", "");   // A* flew into the release ring: keep the axis, push the point out
            if (pts.Count == 0) pts.Add((Geo.Lerp(home, ip, 0.4), "nav", ""));   // direct segment: one made-up push point
            var navIn = pts.Select(x => x.P).ToList();
            pts[^1] = (pts[^1].P, "push", "Push");
            if (Geo.Dist(pts[^1].P, ip) > 1000) pts.Add((ip, "ip", "IP"));        // release point is already in the chain: no second point
            pts.Add((tgt, "target", "Target"));
            var eg = Geo.Move(tgt, ib, 30000);     // breakout on the approach side: the return leg takes the same way
            pts.Add((eg, "egress", "Egress"));
            // return leg: the same way as the outbound (mirror image of the approach, without the push point) – no new A* (no detour around the map)
            foreach (var p in navIn.Take(navIn.Count - 1).Reverse()) pts.Add((p, "nav", ""));
        }
        if (!atk)
        {
            var outb = Way(pts[^1].P, lp, altLeg);
            foreach (var p in outb) pts.Add((p, "nav", ""));
            while (pts.Count > 8)   // waypoint budget: max 8 between takeoff and landing
            {
                int mi = -1; double mc = double.MaxValue;
                for (int i = 0; i < pts.Count; i++)
                {
                    if (pts[i].Kind != "nav") continue;
                    var a = i == 0 ? home : pts[i - 1].P;
                    var bb = i == pts.Count - 1 ? lp : pts[i + 1].P;
                    double c = grid.LegCost(a, bb, altLeg);
                    if (c < mc) { mc = c; mi = i; }
                }
                if (mi < 0) break;
                pts.RemoveAt(mi);
            }
        }
        double safe = 0;
        var prevP = home;
        foreach (var x in pts) { safe = Math.Max(safe, Math.Max(w.Th.Peak(x.P.X, x.P.Z, 3000), w.Th.Peak((prevP.X + x.P.X) / 2, (prevP.Z + x.P.Z) / 2, 3000))); prevP = x.P; }
        double cruise = Math.Max(alt, safe + 700);
        // One height for the whole attack run (push -> IP -> target -> breakout). The heights were chosen per waypoint, which
        // gave sawtooth profiles – dive to the IP, climb to the release point – that no jet flies inside the few
        // kilometres between them, and that Risk rated at the lower end of each mixed leg (a gifted
        // advantage for height the aircraft never has). Instead sum the grid costs (altitude band, radar horizon over the crest,
        // masking) over the attack points and fly the cheapest row as one run; only a clearly
        // cheaper row leaves the cruise altitude, so a route with nothing shooting at it stays high and fast.
        double atkAlt = Math.Max(altLeg, cruise);
        if (atk)
        {
            double Run(double a) => pts.Where(x => x.Kind is "push" or "ip" or "target" or "egress").Sum(x => grid.CostAt(x.P, a));
            double high = Run(atkAlt), best = high;
            foreach (double c in grid.Alts.Reverse())
            {
                double s = Run(c);
                if (s < high - 2 && s < best) { best = s; atkAlt = c; }
            }
        }
        var mtrs = new double[pts.Count];
        prevP = home;
        for (int i = 0; i < pts.Count; i++)
        {
            var p = pts[i].P;
            mtrs[i] = Math.Max(w.Th.Peak(p.X, p.Z, 3000), w.Th.Peak((prevP.X + p.X) / 2, (prevP.Z + p.Z) / 2, 3000)) + 300;
            prevP = p;
        }
        // One low-level pass holds one height over the highest crest it crosses: going down into every valley along the way
        // would demand climb flights no aircraft has in the few kilometres between the waypoints.
        double atkLow = mtrs.Where((m, i) => pts[i].Kind is "push" or "ip" or "target" or "egress").DefaultIfEmpty(0).Max();
        var spd = new double[pts.Count];
        var altF = new double[pts.Count];
        for (int i = 0; i < pts.Count; i++)
        {
            double a = atk && pts[i].Kind is "push" or "ip" or "target" or "egress" ? atkAlt : Math.Max(altLeg, cruise);
            bool lw = a < cruise && !helo;                                     // low: 300 m over the highest terrain of the segment (MTR), 0.85 x full throttle
            altF[i] = a == grid.Alts[0] && grid.Mtr ? atk ? atkLow : mtrs[i] : Math.Max(a, mtrs[i]);   // low = local MTR, not the global candidate
            spd[i] = lw ? v * 0.85 : v;
        }
        // times: arrival at target/station = TOT, before it backwards (speed per waypoint)
        int ti = pts.FindIndex(x => x.Kind is "target" or "orbit");
        var times = new DateTime[pts.Count];
        times[ti] = tot;
        for (int i = ti - 1; i >= 0; i--) times[i] = times[i + 1].AddSeconds(-Geo.Dist(pts[i].P, pts[i + 1].P) / spd[i]);
        for (int i = ti + 1; i < pts.Count; i++)
        {
            double sec = Geo.Dist(pts[i - 1].P, pts[i].P) / spd[i];
            if (pts[i].Kind == "orbit2") sec = Math.Max(sec, station > 0 ? station * 60 : 60 * 60);
            times[i] = times[i - 1].AddSeconds(sec);
        }
        if (orbit && station > 0)
        {
            int oi = pts.FindIndex(x => x.Kind == "orbit2");
            times[oi] = tot.AddMinutes(station);
            for (int i = oi + 1; i < pts.Count; i++) times[i] = times[i - 1].AddSeconds(Geo.Dist(pts[i - 1].P, pts[i].P) / spd[i]);
        }
        var t0 = (pts.Count > 0 ? times[0] : tot).AddSeconds(-Geo.Dist(home, pts[0].P) / spd[0] - 360);
        r.Add(new Wp { Name = b.Name, Kind = "start", X = b.X, Z = b.Z, Alt = elev, Spd = 0, T = t0 });
        int wpi = 0;   // navigation points get standard names (WP1, WP2, ...) in route order
        for (int i = 0; i < pts.Count; i++)
        {
            var p = pts[i].P;
            r.Add(new Wp { Name = pts[i].Name == "" ? $"WP{++wpi}" : pts[i].Name, Kind = pts[i].Kind, X = p.X, Z = p.Z, Alt = Math.Min(altF[i], cruise), Spd = spd[i], T = times[i] });
        }
        var lastT = times[^1].AddSeconds(Geo.Dist(pts[^1].P, lp) / spd[^1] + 300);
        r.Add(new Wp { Name = land.Name, Kind = "land", X = land.X, Z = land.Z, Alt = w.Th.Height(land.X, land.Z), Spd = v * 0.6, T = lastT });
        return r;
    }

    /// CAS hold point: from the enemy front position toward own line, 6 km behind the boundary (Miz: strike radius reaches the target).
    static P Hold(World w, Side s, P en)
    {
        var own = w.Nodes.Where(n => n.Owner == s).MinBy(n => Geo.Dist(n.X, n.Z, en.X, en.Z));
        if (own == null) return en;
        double brg = Geo.Brg(en, new P(own.X, own.Z));
        for (double d = 2000; d <= 40000; d += 2000)
            if (OwnerAt(w, Geo.Move(en, brg, d).X, Geo.Move(en, brg, d).Z) == s) return Geo.Move(en, brg, d + 6000);
        return Geo.Move(en, brg, 20000);
    }

    /// New intermediate points (takeoff and landing stay). The points come without times – remember station duration beforehand.
    public static void SetRoute(Flight f, List<Wp> mid)
    {
        if (!mid.Any(r => r.Kind is "target" or "orbit")) throw new ArgumentException("Target/station waypoint missing");
        int o0 = f.Route.FindIndex(x => x.Kind == "orbit2");
        var station = o0 > 0 ? f.Route[o0].T - f.Route[o0 - 1].T : TimeSpan.Zero;
        f.Route = [f.Route[0], .. mid, f.Route[^1]];
        int oi = f.Route.FindIndex(x => x.Kind == "orbit2");
        if (oi > 0) f.Route[oi].T = f.Route[oi - 1].T + station;
        Retime(f);
    }

    /// Recompute times after a route change: TOT stays fixed, station time is preserved.
    public static void Retime(Flight f)
    {
        var r = f.Route;
        int ti = Math.Max(1, r.FindIndex(x => x.Kind is "target" or "orbit"));
        int oi = r.FindIndex(x => x.Kind == "orbit2");
        double station = oi > 0 ? (r[oi].T - r[oi - 1].T).TotalSeconds : 0;
        double Leg(int i) => Geo.Dist(r[i - 1].X, r[i - 1].Z, r[i].X, r[i].Z) / Math.Max(60, r[i].Kind == "land" ? r[i - 1].Spd : r[i].Spd);
        r[ti].T = f.Tot;
        for (int i = ti - 1; i >= 0; i--) r[i].T = r[i + 1].T.AddSeconds(-Leg(i + 1) - (i == 0 ? 360 : 0));
        for (int i = ti + 1; i < r.Count; i++) r[i].T = r[i - 1].T.AddSeconds(i == oi ? Math.Max(Leg(i), station) : Leg(i) + (r[i].Kind == "land" ? 300 : 0));
        f.Takeoff = r[0].T; f.Land = r[^1].T;
    }

    /// Live check of a flight: fuel, threats, timing.
    public static List<string> Assess(World w, Flight f)
    {
        var l = new List<string>();
        var perf = Airframe.PerfOf(f.Type);
        double len = 0;
        for (int i = 1; i < f.Route.Count; i++) len += Geo.Dist(f.Route[i - 1].X, f.Route[i - 1].Z, f.Route[i].X, f.Route[i].Z);
        var oi = f.Route.FindIndex(x => x.Kind == "orbit2");
        double orbitKm = oi > 0 ? (f.Route[oi].T - f.Route[oi - 1].T).TotalSeconds * perf.Spd * 0.8 / 1000 : 0;
        double reach = perf.Radius * 2.3;
        double need = len / 1000 + orbitKm;
        var tw = f.Route.FirstOrDefault(r => r.Kind is "target" or "orbit") ?? f.Route[^1];
        var tk = w.Flights.Where(o => o.Side == f.Side && o.Task == "Tanker" && !o.Done && o.Route.Any(r => r.Kind == "orbit") && OrbitEnd(o) > tw.T.AddMinutes(-60) && o.Takeoff < tw.T)
            .MinBy(o => Geo.Dist(o.Route.First(r => r.Kind == "orbit").X, o.Route.First(r => r.Kind == "orbit").Z, tw.X, tw.Z));
        l.Add(need <= reach ? $"✓ Fuel: {need:0} km of approx. {reach:0} km"
            : $"⚠ Fuel: {need:0} km route, range approx. {reach:0} km – " + (tk == null ? "no friendly tanker at TOT" : $"Tanker {tk.Callsign} {tk.Freq:0.0} MHz, TACAN {tk.Tacan}X, on station until {OrbitEnd(tk):HH:mm}"));
        var clash = new Dictionary<string, DateTime>();
        bool Near(Flight x, double px, double pz) => Geo.Dist(px, pz, x.Route[0].X, x.Route[0].Z) < 10000 || Geo.Dist(px, pz, x.Route[^1].X, x.Route[^1].Z) < 10000;
        var others = w.Flights.Where(o => o.Side == f.Side && o != f && o.Pkg != f.Pkg && !o.Done && o.Route.Count > 1 && !(o.Task == f.Task && o.TargetKind == f.TargetKind && f.TargetKind.StartsWith("station"))).ToList();
        for (var t = f.Route[0].T.AddMinutes(2); t < f.Route[^1].T; t = t.AddMinutes(2))   // ponytail: sample every 2 min, fast crossings can slip through
        {
            var (x, z, a) = PosAt(f, t);
            if (Near(f, x, z)) continue;
            foreach (var o in others.Where(o => o.Route[0].T < t && o.Route[^1].T > t && !clash.ContainsKey(o.Callsign)))
            {
                var (ox, oz, oa) = PosAt(o, t);
                if (Math.Abs(oa - a) < 300 && Geo.Dist(x, z, ox, oz) < 3000 && !Near(o, ox, oz)) clash[o.Callsign] = t;
            }
        }
        if (f.Status == "planned" && w.Sqns.FirstOrDefault(q => q.Id == f.Sqn) is { } fq && BaseOf(w, fq) is var fb && Loadout.Short(w, fb, f.Load, f.N) is { Length: > 0 } sh) l.Add($"⚠ Not enough weapons at {fb.Name}: {sh} – choose another loadout");
        l.Add(clash.Count == 0 ? "✓ no conflicts with other friendly flights" : "⚠ Conflict (< 3 km, < 300 m): " + string.Join(", ", clash.Select(c => $"{c.Key} {c.Value:HH:mm}")));
        var hits = new Dictionary<string, double>();
        for (int i = 1; i < f.Route.Count; i++)
        {
            var a = f.Route[i - 1]; var b = f.Route[i];
            foreach (var t in ThreatModel.Threats(w, f.Side, Math.Min(a.Alt, b.Alt)))
            {
                double dd = Geo.SegDist(new P(t.X, t.Z), new P(a.X, a.Z), new P(b.X, b.Z));
                if (dd >= t.MinR && dd < t.R) hits[t.Name] = Math.Max(hits.GetValueOrDefault(t.Name), t.Leth);   // below the minimum range the missile cannot launch
            }
        }
        l.Add(hits.Count == 0 ? "✓ no known air defenses on the route" : "⚠ Route through known air defenses: " + string.Join(", ", hits.OrderByDescending(h => h.Value).Select(h => h.Key)));
        for (int i = 1; i < f.Route.Count; i++)
        {
            var a = f.Route[i - 1]; var b = f.Route[i];
            double sec = (b.T - a.T).TotalSeconds, d = Geo.Dist(a.X, a.Z, b.X, b.Z);
            if (b.Kind != "orbit2" && sec > 0 && d / sec > perf.Spd * 1.35) l.Add($"⚠ Timing: {a.Name}→{b.Name} requires {d / sec * 1.944:0} kt");
        }
        if (f.Status == "planned" && f.Takeoff < w.Time.AddMinutes(10)) l.Add("⚠ Takeoff in less than 10 minutes");
        foreach (var r in f.Route.Where(r => r.Kind is not ("start" or "land")))
            if (r.Alt < w.Th.Peak(r.X, r.Z, 2000) + 150) { l.Add($"⚠ Terrain: {(r.Name == "" ? r.Kind : r.Name)} below terrain elevation"); break; }
        return l;
    }

    // ---------- Execution ----------

    public static (double X, double Z, double Alt) PosAt(Flight f, DateTime t)
    {
        var r = f.Route;
        if (t <= r[0].T) return (r[0].X, r[0].Z, r[0].Alt);
        for (int i = 1; i < r.Count; i++)
            if (t <= r[i].T)
            {
                if (r[i].Kind == "orbit2") return (r[i - 1].X, r[i - 1].Z, r[i - 1].Alt);
                double fr = (t - r[i - 1].T).TotalSeconds / Math.Max(1, (r[i].T - r[i - 1].T).TotalSeconds);
                double alt = r[i - 1].Kind == "start" ? r[i - 1].Alt + (r[i].Alt - r[i - 1].Alt) * Math.Min(1, fr * 3) : r[i].Kind == "land" ? r[i - 1].Alt + (r[i].Alt - r[i - 1].Alt) * fr : r[i].Alt;
                return (r[i - 1].X + (r[i].X - r[i - 1].X) * fr, r[i - 1].Z + (r[i].Z - r[i - 1].Z) * fr, alt);
            }
        return (r[^1].X, r[^1].Z, r[^1].Alt);
    }

    public static Sqn SqnOf(World w, Flight f) => w.Sqns.First(q => q.Id == f.Sqn);

    public static void Tick(World w)
    {
        foreach (var f in w.Flights.Where(f => !f.Done && !f.InDcs).ToList()) Step(w, f);
        Engage(w);
        Qra(w);
    }

    /// Quick reaction alert: enemy in own airspace, picked up by radar, under 40 km in front of a base with fighters -> 2 fighters launch against the contact.
    static void Qra(World w)
    {
        foreach (var e in w.Flights.Where(f => Airborne(f) && f.Alive > 0).ToList())
        {
            var s = e.Side.Enemy();
            foreach (var q in w.Sqns.Where(q => q.Side == s && q.Roles.Contains("CAP")))
            {
                var b = BaseOf(w, q);
                double d = Geo.Dist(b.X, b.Z, e.X, e.Z);
                if (d > 40000 || w.Flights.Any(f => f.TargetKind == $"qra:{b.Id}" && !f.Done) || !Usable(w, q, 2)
                    || OwnerAt(w, e.X, e.Z) != s || Sim.Radar(w, s, e.X, e.Z, e.Alt) == null) continue;
                var p = NewPkg(w, s, "CAP", $"qra:{b.Id}", -1, $"QRA {b.Name}", $"Scramble: contact {d / 1000:0} km from {b.Name}");
                var f = NewFlight(w, p, q, "CAP", 2, new(e.X, e.Z), w.Time.AddMinutes(10).AddSeconds(1.3 * d / Airframe.PerfOf(q.Type).Spd), 6000, 20);
                f.Why = p.Why;
                w.Log(s, "air", $"QRA {b.Name}: {f.Callsign} ({q.Type}) scrambles against a contact {d / 1000:0} km from the field.", b.X, b.Z);
                break;
            }
        }
    }

    static void Step(World w, Flight f)
    {
        if (f.Status == "cancelled") { f.Done = true; return; }
        var q = SqnOf(w, f);
        if (f.Status == "planned")
        {
            if (!f.Player && Moot(w, f) is { } why) { f.Status = "cancelled"; f.Done = true; f.Result = why; w.Log(f.Side, "ato", $"{f.Callsign} ({f.Task}) cancelled: {why}."); return; }
            if (w.Time < f.Takeoff || !Launch(w, f)) return;
        }
        (f.X, f.Z, f.Alt) = PosAt(f, w.Time);
        var o1 = f.Route.FirstOrDefault(r => r.Kind == "orbit"); var o2 = f.Route.FirstOrDefault(r => r.Kind == "orbit2");
        if (o1 != null && o2 != null && w.Time >= o1.T && w.Time < o2.T && f.Status != "aborted") f.Status = "on task";
        else if (f.Status == "on task") f.Status = "RTB";
        if (f.Task == "CAP" && f.Missiles == 0 && f.Status == "on task") Abort(w, f, "missiles expended");
        var tw = f.Route.FirstOrDefault(r => r.Kind == "target");
        if (tw != null && !f.Struck && w.Time >= tw.T && f.Status != "aborted") { f.Struck = true; Strike(w, f); }
        if (f.Struck && f.Status == "airborne") f.Status = "RTB";
        if (f.Task == "CAS" && f.Status == "on task" && w.Time.Minute % 10 == 0 && f.Passes < 2) { f.Passes++; Cas(w, f); }
        if (f.Task == "SEAD" && (tw ?? o1) is { } sw && w.Time >= sw.T.AddMinutes(-6) && w.Time <= (o2?.T ?? sw.T.AddMinutes(8)) && (tw != null || w.Time.Minute % 10 == 0)) Harm(w, f, null);   // on station: every 10 min
        if (w.Time >= f.Land) LandFlight(w, f);
    }

    /// Is the planned strike still worth it? Reason to strike it or null.
    static string? Moot(World w, Flight f) => f.TargetKind switch
    {
        "obj" => w.Objs.FirstOrDefault(o => o.Id == f.Target) is not { } o || o.Health <= 0.05 && f.Task != "Recon" ? "target already destroyed" : o.Side == f.Side ? "target now in friendly hands" : null,
        "unit" => w.Units.Any(u => u.Id == f.Target) ? null : "target unit wiped out",
        "convoy" => w.Convoys.Any(c => c.Id == f.Target) ? null : "convoy no longer en route",
        "pilot" => w.Downed.Any(d => d.Id == f.Target) ? null : "pilot already rescued or captured",
        "lift" => w.Objs.FirstOrDefault(o => o.Id == f.Target) is { } o && o.Side == f.Side && o.Health > 0.3 ? null : "destination airfield lost",
        "drop" => w.Nodes[f.Target].Owner == f.Side ? "objective already in friendly hands" : null,
        _ => null,
    };

    /// Takeoff: aircraft, pilots, fuel/ammunition from the base. false = cancelled.
    public static bool Launch(World w, Flight f)
    {
        var q = SqnOf(w, f);
        var b = BaseOf(w, q);
        if (!Open(b, 0.35) || b.Side != f.Side) { f.Status = "cancelled"; f.Done = true; f.Result = $"{b.Name} closed"; return false; }
        if (q.Ac < f.N) { if (q.Ac <= 0) { f.Status = "cancelled"; f.Done = true; f.Result = "no aircraft ready"; return false; } f.N = q.Ac; }
        double pol = Loadout.PolOf(f.Type) * f.N * (f.Task == "Tanker" ? 1.5 : 1), mun = Loadout.MunOf(f.Task) * f.N;    // tankers hand over fuel
        if (b.Fuel < pol) { f.Status = "cancelled"; f.Done = true; f.Result = $"no fuel at {b.Name}"; w.Log(f.Side, "ato", $"{f.Callsign} ({f.Task}) cancelled: no fuel at {b.Name} ({b.Fuel:0} t).", b.X, b.Z); return false; }
        if (!Loadout.Fits(w, b, f.Load, f.N))
        {
            if (!f.Player && f.Pyl == null && Loadout.ChooseLoad(w.Th, f.Type, f.Task, true) is var cheap && Loadout.Fits(w, b, cheap, f.N)) f.Load = cheap;   // AI: sparing loadout
            else
            {
                f.Result = $"not enough weapons at {b.Name}: {Loadout.Short(w, b, f.Load, f.N)}";
                if (f.Player) return false;                                   // player: change the loadout, the flight stays planned
                f.Status = "cancelled"; f.Done = true;
                w.Log(f.Side, "ato", $"{f.Callsign} ({f.Task}) cancelled: {f.Result}.", b.X, b.Z);
                return false;
            }
        }
        foreach (var (c, k) in Loadout.Need(f.Load)) Loadout.Stores(w, b)[c] -= k * f.N;
        if (w.Mission != "" && w.WhStart.ContainsKey(b.BaseId))                       // DCS is running: takeoff already booked, do not deduct twice when reconciling the stock
        {
            var u = w.WhUsed.TryGetValue(b.BaseId, out var d) ? d : w.WhUsed[b.BaseId] = [];
            u["fuel"] = u.GetValueOrDefault("fuel") + pol;
            foreach (var (c, k) in Loadout.Need(f.Load)) u[c] = u.GetValueOrDefault(c) + k * f.N;
        }
        q.Ac -= f.N; f.Alive = f.N;
        f.Missiles = Loadout.A2aCount(f.Load) * f.N; f.Arm = Loadout.ArmCount(f.Load) * f.N;
        Sim.Fl(b.Side, "- Air operations", pol + Math.Min(b.Stock, mun)); b.Fuel -= pol; b.Stock = Math.Max(0, b.Stock - mun);
        if (Airframe.Lift(f.Type) > 0 && f.TargetKind == "lift") { f.Cargo = Math.Max(0, Math.Min(Airframe.Lift(f.Type) * f.N, Math.Min(b.Stock, b.Fuel))); b.Stock -= f.Cargo / 2; b.Fuel -= f.Cargo / 2; }
        f.Pilots = q.Pilots.Select((p, i) => (p, i)).Where(t => t.p.Status == "active").OrderBy(t => t.p.Fatigue).Take(f.N).Select(t => t.i).ToList();
        foreach (var i in f.Pilots) { q.Pilots[i].Sorties++; q.Pilots[i].Fatigue += 0.3; }
        f.Status = "airborne";
        return true;
    }

    public static void LandFlight(World w, Flight f)
    {
        var q = SqnOf(w, f);
        f.Status = "landed"; f.Done = true;
        var hb = BaseOf(w, q);
        double back = Geo.Dist(f.X, f.Z, hb.X, hb.Z) / Airframe.PerfOf(f.Type).Spd / 60;   // landed elsewhere (transports): empty back to the home base, abstract
        for (int i = 0; i < f.Alive; i++) q.Repair.Add(w.Time.AddMinutes(90 + back));
        var need = Loadout.Need(f.Load); int a2a = need.Where(kv => kv.Key.StartsWith("AAM")).Sum(kv => kv.Value);
        var st = Loadout.Stores(w, hb);                                             // unused weapons back into the stock
        foreach (var (c, k) in need)
            st[c] = st.GetValueOrDefault(c) + Math.Min(k * f.Alive, c switch
            {
                "AAM-R" or "AAM-IR" => a2a > 0 ? (int)Math.Round((double)f.Missiles * k / a2a) : 0,
                "ARM" => f.Arm,
                _ => f.Struck || f.Task == "CAS" ? 0 : k * f.Alive,
            });
        if (f.Cargo > 0) Unload(w, f);
        if (string.IsNullOrEmpty(f.Result)) f.Result = "uneventful";
        foreach (var i in f.Pilots) Learn(w, q, q.Pilots[i]);
    }

    /// Credit a kill: from the fifth on the pilot is an ace (report, newspaper)
    public static void Credit(World w, Sqn q, int i)
    {
        var p = q.Pilots[i];
        if (++p.Kills == 5) w.Log(q.Side, "air", $"{p.Name} ({q.Name}) is now an ace – 5 air victories.");
        Learn(w, q, p);
    }

    /// Pilots learn: one step per 8 sorties or 2 kills, up to Excellent
    static void Learn(World w, Sqn q, Pilot p)
    {
        if (p.Skill >= 3 || p.Status != "active" || p.Skill >= 1 + p.Sorties / 8 + p.Kills / 2) return;
        p.Skill++;
        w.Log(q.Side, "air", $"{p.Name} ({q.Name}) gains experience – now {Miz.Skill[p.Skill]}.");
    }

    /// Cargo to own base the transporter landed at; with shot-down aircraft their share was lost.
    static void Unload(World w, Flight f)
    {
        double c = f.Cargo * f.Alive / Math.Max(1, f.N);
        f.Cargo = 0;
        var d = w.Objs.Where(o => o.Kind == OK.Airbase && o.Side == f.Side && o.BaseId > 0).MinBy(o => Geo.Dist(o.X, o.Z, f.X, f.Z));
        if (d == null || Geo.Dist(d.X, d.Z, f.X, f.Z) > 10000 || c <= 0) return;
        d.Stock = Math.Min(d.Cap, d.Stock + c / 2); d.Fuel = Math.Min(d.Cap, d.Fuel + c / 2);
        f.Result += $" {c:0} t delivered to {d.Name}.";
        w.Log(f.Side, "supply", $"Airlift: {f.Callsign} ({f.Type}) delivers {c:0} t of ammo and fuel to {d.Name}.", d.X, d.Z);
    }

    public static void Abort(World w, Flight f, string why)
    {
        var b = BaseOf(w, SqnOf(w, f));
        f.Status = "aborted"; f.Result = why;
        var keep = f.Route.Where(r => r.T <= w.Time).ToList();
        double v = Airframe.PerfOf(f.Type).Spd;
        keep.Add(new Wp { Name = "Abort", Kind = "nav", X = f.X, Z = f.Z, Alt = f.Alt, Spd = v, T = w.Time });
        keep.Add(new Wp { Name = b.Name, Kind = "land", X = b.X, Z = b.Z, Alt = w.Th.Height(b.X, b.Z), Spd = v, T = w.Time.AddSeconds(Geo.Dist(f.X, f.Z, b.X, b.Z) / v + 300) });
        f.Route = keep; f.Land = keep[^1].T;
        f.Struck = true;
    }

    // ---------- Effect at the target ----------

    /// Photo recon at the target: true state of the target and of everything within 15 km (confirmed BDA); in DCS via the position (Bridge, POS).
    public static void Photo(World w, Flight f)
    {
        if (!f.InDcs) PointDefense(w, f);
        if (f.Alive <= 0) return;
        var know = w.Intel(f.Side);
        var tp = f.Route.FirstOrDefault(r => r.Kind == "target") is { } t ? new P(t.X, t.Z) : new P(f.X, f.Z);
        foreach (var o in w.Objs.Where(o => o.Side != f.Side && o.Side != Side.None && !(o.Decoy && o.Exposed) && Geo.Dist(o.X, o.Z, tp.X, tp.Z) < 15000))
        {
            var old = know.GetValueOrDefault($"O{o.Id}");
            know[$"O{o.Id}"] = new Sight { X = o.X, Z = o.Z, T = w.Time, Src = $"Recon {f.Callsign}", Str = o.Health, Parts = o.Parts?.ToArray() };
            if (f.TargetKind == "obj" && o.Id == f.Target)
            {
                f.Result = $"Photos of {o.Name}: condition {o.Health:P0}{(old is { Claim: true } ? $" (claimed {old.Str:P0})" : "")}.";
                w.Log(f.Side, "air", $"{f.Callsign} ({f.Type}) recon: {f.Result}", o.X, o.Z);
            }
        }
        foreach (var u in w.Units.Where(u => u.Side != f.Side && Geo.Dist(u.X, u.Z, tp.X, tp.Z) < 15000))
            know[$"U{u.Id}"] = new Sight { X = u.X, Z = u.Z, T = w.Time, Src = $"Recon {f.Callsign}", Str = u.Str };
        if (f.TargetKind == "obj" && w.Objs.FirstOrDefault(o => o.Id == f.Target) is { } g && Geo.Dist(g.X, g.Z, tp.X, tp.Z) >= 15000)
        {
            know.Remove($"O{g.Id}");                                       // site empty (relocated): sighting discarded
            f.Result = $"{g.Name}: site empty – relocated.";
            w.Log(f.Side, "air", $"{f.Callsign} recon: {g.Name} no longer at the reported position.", tp.X, tp.Z);
        }
        f.Struck = true;
    }

    /// Airfield open: runway at least that intact (other targets: overall state)
    public static bool Open(Obj b, double min = 0.4) => b.P("Runway") >= min;

    /// Aim point of the AI: at airfields block the runway first, then aircraft in the shelters; depots the fuller one; factories the halls.
    public static int AutoPart(World w, Obj o) => o.Kind switch
    {
        OK.Airbase => Open(o) ? 0 : w.Sqns.Any(q => q.Base == o.Id && q.Ac > 0) ? 1 : 2,
        OK.Depot => o.Fuel > o.Stock ? 1 : 0,
        OK.Factory => o.P("Production halls") > 0.3 ? 0 : 1,
        _ => 0,
    };

    /// Aim point for kneeboard/list: " – aim: Runway" or ""
    public static string AimText(World w, Flight f) =>
        f.TargetKind == "obj" && w.Objs.FirstOrDefault(o => o.Id == f.Target) is { } o && Scenario.Parts.TryGetValue(o.Kind, out var l) && f.Task is not ("Recon" or "DEAD" or "SEAD")
            ? $" – aim: {l[f.Part >= 0 && f.Part < l.Length ? f.Part : AutoPart(w, o)].Name}" : "";

    /// Hit on a part with consequences: depots burning, aircraft in the shelters, runway closed. Returns "Runway 100 % -> 30 %" (+ consequences).
    public static string HitPart(World w, Obj o, int part, double dmg)
    {
        var name = Scenario.Parts[o.Kind][part].Name;
        bool open = Open(o);
        double before = o.P(name);
        o.Hit(part, dmg);
        double d = before - o.P(name);
        string extra = "";
        switch (name)
        {
            case "Fuel farm" or "Fuel tanks" or "Fuel terminal":
                double lp = Math.Min(0.6, d * 0.8); Sim.Fl(o.Side, "- Bombs on depot", o.Fuel * lp); o.Fuel *= 1 - lp; break;
            case "Ammo dump" or "Warehouses" or "Cargo handling":
                double lm = Math.Min(0.5, d * 0.6); Sim.Fl(o.Side, "- Bombs on depot", o.Stock * lm); o.Stock *= 1 - lm; break;
            case "Shelters":
                foreach (var q in w.Sqns.Where(q => q.Base == o.Id && q.Ac > 0))
                {
                    int kill = Math.Min(q.Ac, (int)Math.Round(q.Ac * d * 0.5 * (0.5 + w.Rnd())));
                    if (kill > 0) { q.Ac -= kill; q.Lost += kill; extra += $" {kill} {q.Type} destroyed in their shelters."; }
                }
                break;
        }
        if (o.Kind == OK.Airbase && open && !Open(o)) w.Log(o.Side, "supply", $"{o.Name}: runway cut – airfield closed until repaired.", o.X, o.Z);
        return $"{name} {before:P0} → {o.P(name):P0}{extra}";
    }

    static double Wx(World w, string load) => Loadout.Laser(load) && w.Wx.Cloud > 0.75 && w.Wx.Base < 3500 ? 0.35 : w.Wx.Rain ? 0.7 : 1;

    internal static void Strike(World w, Flight f)
    {
        if (f.Task == "CSAR") { Rescue(w, f); return; }
        if (f.Task == "Recon") { Photo(w, f); return; }
        if (f.TargetKind == "drop" && f.Task == "Transport") { Sim.Drop(w, f); return; }
        if (f.Task is "CAS" or "SEAD" or "Escort" or "CAP" or "Sweep" or "AWACS" or "Tanker" or "Transport") return;
        var (ps, pv) = Loadout.Punch(f.Load);
        double wf = Wx(w, f.Load) * (0.7 + 0.6 * w.Rnd());
        var know = w.Intel(f.Side);
        PointDefense(w, f);
        if (f.Alive <= 0) return;
        if (f.TargetKind == "obj" && w.Objs.FirstOrDefault(o => o.Id == f.Target) is { } o)
        {
            if (o.Health <= 0.05) { f.Result = "Target already destroyed"; return; }
            if (o.Kind is OK.Sam or OK.Tel && f.Route.FirstOrDefault(r => r.Kind == "target") is { } tp && Geo.Dist(o.X, o.Z, tp.X, tp.Z) > 3000
                && !(o.Kind == OK.Tel && Geo.Dist(o.X, o.Z, tp.X, tp.Z) < 15000 && w.Chance(0.4)))   // launcher: nearby still a 40 % chance of finding it while sweeping
            {
                know.Remove($"O{o.Id}");                                   // site empty: sighting discarded until it is re-reconnoitred
                f.Result = o.Kind == OK.Tel ? $"{o.Name}: launcher gone – it moved." : $"{o.Name}: site empty – relocated.";
                w.Log(f.Side, "air", $"{f.Callsign}: {o.Name} no longer at the reported position – relocated.", tp.X, tp.Z);
                return;
            }
            double dmg = ps * f.Alive * wf * (o.Kind == OK.Bridge ? 0.8 : o.Kind is OK.Airbase or OK.Depot ? 0.5 : 1);
            double before = o.Health;
            string aim = "";
            if (Scenario.Parts.TryGetValue(o.Kind, out var pl))               // concentrated on one part (aim point)
            {
                int pi = f.Part >= 0 && f.Part < pl.Length ? f.Part : AutoPart(w, o);
                aim = " – " + HitPart(w, o, pi, Math.Min(1, dmg * 0.7 / pl[pi].W));
            }
            else o.Health = Math.Max(0, o.Health - dmg);
            if (o.Kind == OK.Sam && o.Health < 0.3) o.Missiles = 0;
            double claim = 0.25 * w.Rnd() - 0.05;                           // pilots like to overestimate
            know[$"O{o.Id}"] = new Sight { X = o.X, Z = o.Z, T = w.Time, Src = $"Pilot report {f.Callsign}", Str = Math.Clamp(o.Health - claim, 0, 1), Claim = true,
                Parts = o.Parts?.Select(p => Math.Clamp(p - claim * 2, 0, 1)).ToArray() };
            f.Result = $"{o.Name} hit{aim}: condition {before:P0} → {o.Health:P0}.{f.Result}";
            w.Log(f.Side, "air", $"{f.Callsign} ({f.Type}) attacks {o.Name}{aim}: condition {before:P0} → {o.Health:P0}.", o.X, o.Z);
            if (o.Decoy) w.Log(o.Side, "air defense", $"{o.Name} (decoy) attacked by {f.Callsign} – the enemy wasted a sortie.", o.X, o.Z);
            if (o.Kind == OK.Bridge && o.Health < 0.3 && before >= 0.3) w.Log(Side.None, "supply", $"{o.Name} destroyed – supply must be rerouted.", o.X, o.Z);
        }
        else if (f.TargetKind == "convoy" && w.Convoys.FirstOrDefault(c => c.Id == f.Target) is { Navy: true } nv && Geo.Dist(nv.X, nv.Z, f.X, f.Z) < 160000)
        {
            int n = Loadout.Need(f.Load).GetValueOrDefault("AShM") * f.Alive;     // anti-ship missiles from the standoff position
            bool big = Sim.NavyRange(nv) > 40000;
            if (n == 0)                                                     // bombs only: right over the ships, into the middle of the air defence
            {
                for (int i = f.Alive; i > 0; i--) if (w.Chance(big ? 0.3 : 0.15)) Loss(w, f, $"ship air defense ({nv.Name})", nv.Side);
                if (f.Alive <= 0) return;
            }
            string name = nv.Name, ms = n > 0 ? $"{n} anti-ship missiles" : "bombs";
            int hits = Enumerable.Range(0, n > 0 ? n : f.Alive).Count(_ => w.Chance(n > 0 ? (big ? 0.15 : 0.3) : 0.12 * wf));
            int sunk = Sim.Sink(w, nv, hits);
            if (w.Convoys.Contains(nv)) know[$"C{nv.Id}"] = new Sight { X = nv.X, Z = nv.Z, T = w.Time, Src = $"Pilot report {f.Callsign}", Str = nv.Trucks };
            f.Result = $"{name}: {sunk} ship(s) sunk ({ms}).";
            w.Log(f.Side, "air", $"{f.Callsign} ({f.Type}) attacks {name} with {ms}: {sunk} ship(s) sunk.", nv.X, nv.Z);
            if (sunk > 0) w.Log(Side.None, "sea", $"{name}: {sunk} ship(s) sunk by an air strike.", nv.X, nv.Z);
        }
        else if (f.TargetKind == "convoy" && w.Convoys.FirstOrDefault(c => c.Id == f.Target) is { } cv && Geo.Dist(cv.X, cv.Z, f.X, f.Z) < 60000)
        {
            int kill = Math.Min(cv.Trucks, (int)Math.Round(pv * f.Alive * wf));
            Sim.Fl(cv.Side, "- Transport destroyed", (cv.Tons + cv.Fuel) * kill / Math.Max(1, cv.Trucks));
            double keep = 1 - (double)kill / Math.Max(1, cv.Trucks);
            cv.Tons *= keep; cv.Fuel *= keep; cv.Trucks -= kill;
            var (what, items) = Sim.Kind(cv);
            f.Result = $"{what} hit: {kill} {items} destroyed.";
            w.Log(f.Side, "air", $"{f.Callsign} hits {what.ToLowerInvariant()} bound for {Sim.ObjName(w, cv.To)}: {kill} {items} destroyed.", cv.X, cv.Z);
            if (cv.Trucks <= 0) w.Convoys.Remove(cv);
        }
        else if (f.TargetKind is "unit" or "node") Cas(w, f);
        else f.Result = "Target not found";
    }

    static void Cas(World w, Flight f)
    {
        var (_, pv) = Loadout.Punch(f.Load);
        var tw = f.Route.FirstOrDefault(r => r.Kind is "target" or "orbit");
        if (tw == null) return;
        var tgt = f.TargetKind == "node" && f.Target >= 0 && f.Target < w.Nodes.Count ? new P(w.Nodes[f.Target].X, w.Nodes[f.Target].Z) : new P(tw.X, tw.Z);   // CAS orbits at the rear, works at the front
        bool Mine(Unit u) => f.TargetKind == "unit" && u.Id == f.Target;
        var foes = w.Units.Where(u => u.Side != f.Side && !u.InDcs && Geo.Dist(u.X, u.Z, tgt.X, tgt.Z) < (Mine(u) ? 30000 : 15000))
            .OrderBy(u => Mine(u) ? 0 : u.Kind == UK.Shorad ? 2 : 1).ToList();
        if (foes.Count == 0) { if (f.Task != "CAS") f.Result = "no targets found"; return; }
        PointDefense(w, f);
        if (f.Alive <= 0) return;
        var u = foes[0];
        double kills = pv * f.Alive * Wx(w, f.Load) * (0.3 + 0.5 * w.Rnd()) * (f.Task == "CAS" ? 0.6 : 0.8);
        double before = u.Str;
        Sim.Hit(w, u, kills / 40);                                         // battalion ~ 40 vehicles
        u.Morale = Math.Max(0, u.Morale - 0.08);
        f.Result = $"{u.Name}: {kills:0.#} vehicles destroyed.";
        w.Log(f.Side, "air", $"{f.Callsign} ({f.Type}) attacks {u.Name}: ~{kills:0.#} vehicles destroyed ({before:P0} → {Math.Max(0, u.Str):P0}).", u.X, u.Z);
    }

    static void PointDefense(World w, Flight f)
    {
        if (f.Alt > 4500) return;
        int shorad = w.Units.Count(u => u.Side != f.Side && u.Kind == UK.Shorad && Geo.Dist(u.X, u.Z, f.X, f.Z) < 12000);
        double p = 0.01 + 0.015 * Math.Min(3, shorad);
        for (int i = f.Alive; i > 0; i--) if (w.Chance(p)) Loss(w, f, "air defense at the target", f.Side.Enemy());
    }

    // ---------- Air battles and air defence ----------

    public static bool Up(Flight f) => !f.Done && f.Alive > 0 && f.Status is "airborne" or "on task" or "RTB" or "aborted";
    static bool Airborne(Flight f) => Up(f) && !f.InDcs;

    internal static void Engage(World w)
    {
        var air = w.Flights.Where(Airborne).ToList();
        if (air.Count == 0) return;
        // air defence
        foreach (var o in w.Objs.Where(o => o.Kind == OK.Sam && o.Health > 0.3 && o.Missiles > 0 && o.QuietUntil <= w.Time && !o.InDcs))
            foreach (var f in air.Where(f => f.Side != o.Side && f.Alive > 0))
            {
                double d = Geo.Dist(o.X, o.Z, f.X, f.Z);
                double rr = ThreatModel.RangeAt(o, f.Alt, w.Th.Height(o.X, o.Z));
                if (rr <= 0 || d > rr || d < o.MinRange) continue;   // below the minimum range the missile cannot launch
                if (f.Alt < w.Th.Peak(f.X, f.Z, 3000) + 400 && d > 15000) continue;     // low level (as planned in BuildRoute) flies under the radar
                bool cue = Sim.Radar(w, o.Side, f.X, f.Z, f.Alt) != null;
                if (!cue && d > rr * 0.5) continue;                       // EMCON: without a target assignment (early warning radar/AWACS) the battery only switches on late
                if (air.Any(s => s.Side == f.Side && s.Task == "SEAD" && s.Arm > 0 && s.Alive > 0 && Geo.Dist(s.X, s.Z, o.X, o.Z) < 80000) && w.Chance(0.5))
                {
                    if (o.QuietUntil < w.Time.AddMinutes(-30)) w.Log(o.Side, "air defense", $"{o.Name} goes dark: enemy SEAD with anti-radiation missiles nearby.", o.X, o.Z);
                    o.QuietUntil = w.Time.AddMinutes(10);                       // dark = no target for HARM, but it does not shoot either
                    break;
                }
                bool jam = air.Any(s => s.Side == f.Side && s.Task == "Jammer" && s.Alive > 0 && Geo.Dist(s.X, s.Z, o.X, o.Z) < ThreatModel.JamStandoff);
                if (jam && d > rr * 0.4) continue;                         // jammed radar: it only shoots in the inner part of its own envelope (burn-through)
                if (o.Decoy && o.Exposed) break;                                // unmasked decoy: nobody falls for it any more
                if (!w.Chance(cue ? 0.35 : 0.2)) continue;
                w.Intel(f.Side)[$"O{o.Id}"] = new Sight { X = o.X, Z = o.Z, T = w.Time, Src = $"RWR {f.Callsign}", Str = o.Health };
                if (w.Chance(0.7) && Harm(w, null, o)) break;
                if (o.Decoy) { o.QuietUntil = w.Time.AddMinutes(10); break; }   // decoy only emits, never shoots
                bool big = o.Sys is "SA-10" or "Patriot";
                int shots = Math.Min(big ? 2 : 1, o.Missiles);
                o.Missiles -= shots;
                o.QuietUntil = w.Time.AddMinutes(5);                       // re-aim / reload
                double pk = (big ? 0.15 : o.Sys is "SA-11" or "Hawk" ? 0.12 : 0.1) * (f.Task == "SEAD" ? 0.5 : 0.7) * (jam ? 0.6 : 1);   // countermeasures, maneuvering, jamming: most shots miss
                for (int i = 0; i < shots && f.Alive > 0; i++) if (w.Chance(pk)) Loss(w, f, $"{o.Sys} ({o.Name})", o.Side);
                if (f.Alive > 0 && Loadout.Attack.Contains(f.Task) && !f.Struck && w.Chance(0.25)) Abort(w, f, $"aborted after {o.Sys} fire");
                break;
            }
        foreach (var u in w.Units.Where(u => u.Kind == UK.Shorad && !u.InDcs && u.Str > 0.2))
            foreach (var f in air.Where(f => f.Side != u.Side && f.Alive > 0 && f.Alt < 3500 && Geo.Dist(u.X, u.Z, f.X, f.Z) < 8000))
                if (w.Chance(0.2)) { if (w.Chance(0.15)) Loss(w, f, $"air defense {u.Name}", u.Side); w.Intel(f.Side)[$"U{u.Id}"] = new Sight { X = u.X, Z = u.Z, T = w.Time, Src = $"Ground fire {f.Callsign}", Str = u.Str }; }
        foreach (var c in w.Convoys.Where(c => c.Navy && !c.InDcs && c.Trucks > 0))       // ship-borne air defence: one target per formation
        {
            double r = Sim.NavyRange(c);
            if (w.Time.Minute % 5 != 0 || air.FirstOrDefault(f => f.Side != c.Side && f.Alive > 0 && f.Alt < 15000 && Geo.Dist(c.X, c.Z, f.X, f.Z) < r) is not { } f || !w.Chance(0.5)) continue;   // every 5 min: aiming, reloading
            w.Intel(f.Side)[$"C{c.Id}"] = new Sight { X = c.X, Z = c.Z, T = w.Time, Src = $"RWR {f.Callsign}", Str = c.Trucks };
            if (w.Chance((r > 40000 ? 0.12 : 0.08) * (f.Task == "SEAD" ? 0.5 : 0.7))) Loss(w, f, $"ship air defense ({c.Name})", c.Side);
        }
        // air-to-air: fighters protect their station or their package; escort intercepts attackers
        foreach (var a in air.Where(a => a.Alive > 0 && a.Missiles > 0 && Loadout.A2A.Contains(a.Task) && a.Busy <= w.Time))
        {
            var station = a.Route.FirstOrDefault(r => r.Kind is "orbit" or "target");
            Flight? best = null; double bd = double.MaxValue;
            foreach (var b in air.Where(b => b.Side != a.Side && b.Alive > 0 && b.Busy <= w.Time))
            {
                double d = Geo.Dist(a.X, a.Z, b.X, b.Z);
                bool commit = a.Task switch
                {
                    "CAP" => station != null && Geo.Dist(b.X, b.Z, station.X, station.Z) < 50000 && d < 70000,
                    "Sweep" => d < 90000,
                    _ => d < 30000 && Loadout.A2A.Contains(b.Task),
                };
                if (!commit || (Sim.Radar(w, a.Side, b.X, b.Z, b.Alt) == null && d > 80000)) continue;
                if (d < bd) { bd = d; best = b; }
            }
            if (best == null) continue;
            // escort of the target gets in between
            var esc = air.FirstOrDefault(e => e.Pkg == best.Pkg && e.Task == "Escort" && e.Alive > 0 && e.Missiles > 0 && e.Busy <= w.Time && Geo.Dist(e.X, e.Z, best.X, best.Z) < 40000);
            if (esc != null && esc != best) best = esc;
            a.Busy = best.Busy = w.Time.AddMinutes(20);
            Dogfight(w, a, best);
        }
    }

    static double Skill(World w, Flight f)
    {
        var q = SqnOf(w, f);
        return f.Pilots.Count == 0 ? 1.5 : f.Pilots.Average(i => q.Pilots[i].Skill);
    }

    static void Dogfight(World w, Flight a, Flight b)
    {
        double ka = Skill(w, a), kb = Skill(w, b);
        bool bFighter = Loadout.A2A.Contains(b.Task) || b.Missiles > 0;
        int shots = Math.Min(a.Alive, a.Missiles);
        a.Missiles -= shots;
        int hitsA = 0, hitsB = 0;
        for (int i = 0; i < shots && b.Alive > 0; i++)
            if (w.Chance(0.035 * ka / kb * (b.Task is "AWACS" or "Tanker" or "Transport" ? 3 : bFighter ? 1 : 1.5))) { Loss(w, b, $"air combat with {a.Callsign} ({a.Type})", a.Side); hitsA++; }
        if (b.Alive > 0 && b.Missiles > 0 && bFighter)
        {
            int ret = Math.Min(b.Alive, b.Missiles);
            b.Missiles -= ret;
            for (int i = 0; i < ret && a.Alive > 0; i++)
                if (w.Chance((Loadout.A2A.Contains(b.Task) ? 0.035 : 0.02) * kb / ka)) { Loss(w, a, $"air combat with {b.Callsign} ({b.Type})", b.Side); hitsB++; }
        }
        if (hitsA > 0) a.Result += $" {hitsA} kill(s).";
        if (hitsB > 0) b.Result += $" {hitsB} kill(s).";
        if (a.Alive > 0 && hitsA > 0) foreach (var i in a.Pilots.Take(hitsA)) Credit(w, SqnOf(w, a), i);
        if (b.Alive > 0 && hitsB > 0) foreach (var i in b.Pilots.Take(hitsB)) Credit(w, SqnOf(w, b), i);
        w.Log(Side.None, "air", $"Air combat: {a.Callsign} ({a.Side.Label()}, {a.Type}) vs. {b.Callsign} ({b.Side.Label()}, {b.Type}) – losses {b.Callsign}: {hitsA}, {a.Callsign}: {hitsB}.", b.X, b.Z);
        if (b.Alive > 0 && Loadout.Attack.Contains(b.Task) && !b.Struck && w.Chance(0.45)) Abort(w, b, $"aborted after intercept by {a.Callsign}");
    }

    /// HARM against an emitting site. With flight = SEAD searches itself, without flight = reaction to emission by o.
    static bool Harm(World w, Flight? sead, Obj? site)
    {
        var shooters = sead != null ? [sead] : w.Flights.Where(f => Airborne(f) && f.Arm > 0 && site != null && f.Side != site.Side && Geo.Dist(f.X, f.Z, site.X, site.Z) < 90000).ToList();
        foreach (var f in shooters)
        {
            if (f.Arm <= 0 || f.Alive <= 0) continue;
            var o = site ?? w.Objs.Where(o => o.Kind == OK.Sam && o.Side != f.Side && o.Health > 0.3 && o.QuietUntil <= w.Time && Geo.Dist(f.X, f.Z, o.X, o.Z) < 90000).MinBy(o => Geo.Dist(f.X, f.Z, o.X, o.Z));
            if (o == null || o.InDcs) return false;
            f.Arm--;
            // a HARM only hits the radar: launchers stay, a replacement radar comes (Sim.Hourly); only DEAD destroys it for good
            if (w.Chance(0.4)) { o.Health = Math.Max(0.1, o.Health - 0.6); w.Log(f.Side, "air", $"{f.Callsign} hits the radar of {o.Name} with a HARM.", o.X, o.Z); f.Result += $" HARM hit on {o.Name}."; }
            else { o.QuietUntil = w.Time.AddMinutes(10); f.Result += $" {o.Name} suppressed."; }
            return true;
        }
        return false;
    }

    public static Pilot PilotOf(World w, Downed d) => d.Pilot < 0 ? w.Logbook.First(c => c.Id == ~d.Pilot) : w.Sqns.First(q => q.Id == d.Sqn).Pilots[d.Pilot];

    public static void Loss(World w, Flight f, string how, Side killer, int pilot = -1, bool? ejected = null, Career? human = null)
    {
        if (f.Alive <= 0) return;
        f.Alive--;
        var q = SqnOf(w, f);
        q.Lost++;
        string who = "";
        Pilot? p = null;
        if (f.Pilots.Count > 0)
        {
            int k = pilot >= 0 ? f.Pilots.IndexOf(pilot) : -1;   // DCS reports which aircraft (pilot) it was
            if (k < 0) k = f.Pilots.Count - 1;
            p = q.Pilots[f.Pilots[k]];
            f.Pilots.RemoveAt(k);
        }
        p = human ?? p;                                         // human in the cockpit: their logbook carries the fate, the squadron pilot of the base stays unharmed
        if (p != null)
        {
            bool home = OwnerAt(w, f.X, f.Z) == f.Side;
            p.Status = (ejected ?? w.Chance(0.75)) ? (home ? "active" : "missing") : "KIA";
            if (p.Status == "active") p.Fatigue = 2;
            if (p.Status == "missing") w.Downed.Add(new Downed { Id = w.NewId(), Side = f.Side, Sqn = q.Id, Pilot = p is Career c ? ~c.Id : q.Pilots.IndexOf(p), X = f.X, Z = f.Z, T = w.Time });
            who = $" Pilot {p.Name}: {(p.Status == "active" ? "recovered" : p.Status == "missing" ? "ejected over enemy territory – CSAR under way" : "KIA")}.";
        }
        w.Log(f.Side, "loss", $"{f.Callsign} ({f.Side.Label()}, {f.Type}) loses an aircraft: {how}.{who}", f.X, f.Z);
        f.Result += $" Loss: {how}.";
        if (f.Alive <= 0) { f.Status = "lost"; f.Done = true; }
    }

    /// CSAR (hourly): pilots over enemy territory. With a rescue squadron a sortie flies there (rescue at the target, air defence can get it);
    /// without a rescue squadron a helicopter near the front and without known air defence gets them out sooner (dice). After 4 h without rescue on the way: captured.
    public static void Csar(World w)
    {
        foreach (var d in w.Downed.ToList())
        {
            var q = w.Sqns.First(q => q.Id == d.Sqn);
            var p = PilotOf(w, d);
            bool going = w.Flights.Any(f => f.TargetKind == "pilot" && f.Target == d.Id && !f.Done && f.Status != "cancelled");
            if (w.Sqns.Any(x => x.Side == d.Side && x.Roles.Contains("CSAR")))
            {
                if (!going) going = Rescuers(w, d, p);
                if (!going && w.Time - d.T >= TimeSpan.FromHours(4)) Captured(w, d, p, q);
                continue;
            }
            double front = w.Nodes.Where(n => n.Owner == d.Side).Select(n => new P(n.X, n.Z)).Concat(w.Objs.Where(o => o.Side == d.Side && o.Kind == OK.Airbase).Select(o => new P(o.X, o.Z)))
                .Select(n => Geo.Dist(n.X, n.Z, d.X, d.Z)).DefaultIfEmpty(1e9).Min();   // own territory: places or airfields (without a land front)
            bool sam = ThreatModel.Threats(w, d.Side, 300).Any(t => Geo.Dist(t.X, t.Z, d.X, d.Z) < t.R);
            double ch = front < 25000 ? (sam ? 0.15 : 0.4) : front < 60000 ? (sam ? 0.05 : 0.2) : 0.02;
            if (w.Chance(ch)) Saved(w, d, $"CSAR: helicopter extracts {p.Name} ({q.Name}) {front / 1000:0} km beyond the front line.");
            else if (w.Time - d.T >= TimeSpan.FromHours(4)) Captured(w, d, p, q);
        }
    }

    static void Captured(World w, Downed d, Pilot p, Sqn q)
    {
        p.Status = "captured"; w.Downed.Remove(d);
        if (p is Career c) Career.Captured(w, c);
        w.Log(d.Side, "loss", $"{p.Name} ({q.Name}) taken prisoner – rescue did not get through.", d.X, d.Z);
    }

    /// Rescue sortie: nearest rescue squadron in range, 2 helicopters, takeoff in about 20 min. false = none free.
    static bool Rescuers(World w, Downed d, Pilot p)
    {
        double Dist(Sqn x) => Geo.Dist(BaseOf(w, x).X, BaseOf(w, x).Z, d.X, d.Z);
        var q = w.Sqns.Where(x => x.Side == d.Side && x.Roles.Contains("CSAR") && Usable(w, x, 2) && (w.Daylight || Airframe.PerfOf(x.Type).Night) && Dist(x) < Airframe.PerfOf(x.Type).Radius * 1000 && Reach(w, x, new(d.X, d.Z))).MinBy(Dist);
        if (q == null) return false;
        var pk = NewPkg(w, d.Side, "CSAR", "pilot", d.Id, p.Name, $"CSAR: {p.Name} ejected beyond the front line – extract");
        pk.Tot = Airframe.Round5(w.Time.AddMinutes(20).AddSeconds(Dist(q) * 1.15 / Airframe.PerfOf(q.Type).Spd));
        var f = NewFlight(w, pk, q, "CSAR", 2, new(d.X, d.Z), pk.Tot, 100);
        f.Why = pk.Why;
        w.Log(d.Side, "ato", $"CSAR: {f.Callsign} ({q.Type}) en route to {p.Name}, arrival {pk.Tot:HH:mm}.", d.X, d.Z);
        return true;
    }

    /// Pilot back in the squadron (rescue sortie, dice, a player landing at their position).
    public static void Saved(World w, Downed d, string text)
    {
        var p = PilotOf(w, d);
        p.Status = "active"; p.Fatigue = 2; w.Downed.Remove(d);
        w.Log(d.Side, "loss", text, d.X, d.Z);
    }

    static void Rescue(World w, Flight f)
    {
        PointDefense(w, f);                                                 // air defence at the landing site
        if (f.Alive <= 0) return;
        if (w.Downed.FirstOrDefault(d => d.Id == f.Target) is not { } d) { f.Result = "pilot no longer there"; return; }
        var q = w.Sqns.First(q => q.Id == d.Sqn);
        var name = PilotOf(w, d).Name;
        f.Result = $"{name} rescued.";
        Saved(w, d, $"CSAR: {f.Callsign} ({f.Type}) extracts {name} ({q.Name}).");
    }

    public static Side OwnerAt(World w, double x, double z)
    {
        var n = w.Nodes.MinBy(n => Geo.Dist(n.X, n.Z, x, z));
        return n == null || Geo.Dist(n.X, n.Z, x, z) > 40000 ? Scenario.Owner(w, x, z) : n.Owner;
    }
}
